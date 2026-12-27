using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Globalization;
using System.Security.Cryptography;

namespace Luma;

// The preview never accepts a filesystem path from the decoder. Only the verified
// movie crosses stdin. Pixels, timestamps and any original sound return in memory.
internal sealed record InlineMovie(int Width,int Height,int Rotation,int Millis,
                                   byte[] Pcm,int[] Times,byte[][] Frames) {
    internal const int Limit=80_000_000;
    static void Require(bool ok){
        if(!ok)throw new InvalidDataException("实况预览数据不完整");
    }
    internal static byte[] MainVideo(ReadOnlySpan<byte> source,int primary,string digest)=>
        Extract(source,primary,digest,null);

    // Always verify the entire owner before following offsets, including the private tail.
    static byte[] Extract(ReadOnlySpan<byte> source,int primary,string digest,int? second){
        if(source.Length is <256 or >Limit || primary<100 || primary>=source.Length ||
           digest is not {Length:64} ||
           !Convert.ToHexString(SHA256.HashData(source)).Equals(digest,StringComparison.OrdinalIgnoreCase))
            throw new IOException("照片已变化");
        var photo=source[..primary];
        int j=photo.IndexOf("MPF\0MM\0*"u8);
        Require(j>=0 && j+86<=primary);
        int gain=BinaryPrimitives.ReadInt32BigEndian(photo.Slice(j+74,4));
        int start=BinaryPrimitives.ReadInt32BigEndian(photo.Slice(j+78,4));
        Require(start>=0 && j+4L+start==primary && gain>0 && gain<=source.Length-primary-16);
        ReadOnlySpan<byte> attr="OpCamera:VideoLength=\""u8;
        int tag=photo.IndexOf(attr);Require(tag>=0);
        var text=photo[(tag+attr.Length)..];
        int end=text.IndexOf((byte)'"');Require(end is >=1 and <=9);
        int len=0;
        foreach(byte b in text[..end]){
            Require(b is >=48 and <=57);
            len=checked(len*10+(b-48));
        }
        int off=primary+gain;
        Require(len>=12 && len<=source.Length-off-9 &&
                source.Slice(off+4,8).SequenceEqual("ftypmp42"u8) &&
                BinaryPrimitives.ReadInt32BigEndian(source[(off+len)..])==source.Length-off-len &&
                source[^8..^4].SequenceEqual("jxrs"u8));
        if(!second.HasValue)return source.Slice(off,len).ToArray();
        return SecondVideo(source,off+len,second.Value);
    }
    static byte[] SecondVideo(ReadOnlySpan<byte> source,int start,int expected){
        int footer=BinaryPrimitives.ReadInt32LittleEndian(source[^4..]);
        Require(footer is >10 and <=65536 && footer<=source.Length-start && source[^9]==0);
        int end=source.Length-footer;
        using var index=JsonDocument.Parse(source.Slice(end,footer-9).ToArray(),new JsonDocumentOptions{MaxDepth=4});
        var parts=index.RootElement;
        Require(parts.ValueKind==JsonValueKind.Array && parts.GetArrayLength()==8);
        var spans=new Dictionary<string,(int Offset,int Count)>(StringComparer.Ordinal);
        foreach(var entry in parts.EnumerateArray()){
            Require(entry.ValueKind==JsonValueKind.Object && entry.EnumerateObject().Count()==4 &&
                    entry.GetProperty("version").GetInt32()==1);
            string name=entry.GetProperty("name").GetString();
            int skip=entry.GetProperty("offset").GetInt32();
            int bytes=entry.GetProperty("length").GetInt32();
            Require(name is "private.emptyspace" or "watermark.device" or "hdr.transform.data" or
                    "capture.mode" or "fb.param" or "master.mode.preset.info" or "live.subVideo" or "live.subVideoSize");
            Require(skip>0 && skip<=end-start && bytes>0 && bytes<=skip && spans.TryAdd(name,(end-skip,bytes)));
        }
        int pos=start;
        foreach(var (offset,bytes) in spans.Values.OrderBy(v=>v.Offset)){
            Require(offset==pos);
            pos=checked(pos+bytes);
        }
        var item=spans["live.subVideo"];
        var size=spans["live.subVideoSize"];
        Require(pos==end && spans["private.emptyspace"]==(start,4) &&
                item.Count>=12 && (expected==0 || expected==item.Count));
        var video=source.Slice(item.Offset,item.Count);
        var declared=System.Text.Encoding.ASCII.GetBytes(item.Count.ToString(CultureInfo.InvariantCulture)+"\0");
        Require(video.Slice(4,8).SequenceEqual("ftypmp42"u8) &&
                source.Slice(size.Offset,size.Count).SequenceEqual(declared));
        return video.ToArray();
    }
    internal static byte[] ReadVideo(Stream input,int size,int primary,string digest,CancellationToken token)=>
        ReadOwner(input,size,primary,digest,null,token);
    internal static byte[] ReadSecondary(Stream input,int size,int primary,string digest,int expected,CancellationToken token)=>
        ReadOwner(input,size,primary,digest,expected,token);
    static byte[] ReadOwner(Stream input,int size,int primary,string digest,int? second,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(size is <=0 or >Limit || !input.CanSeek || input.Position!=0 || input.Length!=size)
            throw new IOException("无法核对这张照片");
        var data=GC.AllocateUninitializedArray<byte>(size);
        input.ReadExactly(data);token.ThrowIfCancellationRequested();
        return Extract(data,primary,digest,second);
    }
    internal static async Task<InlineMovie> Receive(Stream source,CancellationToken token,bool secondary=false){
        var header=new byte[32];
        await source.ReadExactlyAsync(header,token).ConfigureAwait(false);
        int Field(int offset)=>BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(offset,4));
        int w=Field(4),h=Field(8),angle=Field(12),ms=Field(16),n=Field(20),rate=Field(24),count=Field(28);
        Require(header.AsSpan(0,4).SequenceEqual("LMP1"u8) &&
            w is >0 and <=800 && h is >0 and <=800 && angle is 0 or 90 or 180 or 270 &&
            n is >0 and <=180 && ms is >0 and <=10000 && (long)w*h*n<=15_000_000 &&
            (secondary ? rate==0 && count==0 : rate==16000 && count is >0 and <=320000 && count%2==0 && (count+16)/32<=ms));
        int[] times=new int[n];
        byte[] pcm=new byte[count];var frames=new byte[n][];
        await source.ReadExactlyAsync(pcm,token).ConfigureAwait(false);
        var clock=new byte[4];
        for(int i=0;i<n;i++){
            token.ThrowIfCancellationRequested();
            await source.ReadExactlyAsync(clock,token).ConfigureAwait(false);
            int when=BinaryPrimitives.ReadInt32LittleEndian(clock);
            Require(when>=0 && when<ms && (i==0?when==0:when>times[i-1]));
            times[i]=when;
            var frame=GC.AllocateUninitializedArray<byte>(checked(w*h*4));
            await source.ReadExactlyAsync(frame,token).ConfigureAwait(false);
            for(int k=3;k<frame.Length;k+=4)Require(frame[k]==255);
            frames[i]=frame;
        }
        Require(await source.ReadAsync(clock.AsMemory(0,1),token).ConfigureAwait(false)==0);
        return new InlineMovie(w,h,angle,ms,pcm,times,frames);
    }
    internal int FrameAt(int positionMs){
        int i=Array.BinarySearch(Times,Math.Clamp(positionMs,0,Millis));
        return i>=0?i:~i-1;
    }

    // A packaged build resolves this directory through its already-verified cache.
    static string MediaDirectory=>Path.Combine(AppContext.BaseDirectory,"luma-engine","media");
    static FileStream Pin(string path,string hash){
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException();
        var f=File.OpenRead(path);
        try{
            Require(Convert.ToHexStringLower(SHA256.HashData(f))==hash);
            return f;
        }catch{f.Dispose();throw;}
    }
    static void Stop(Process p){
        try{if(!p.HasExited)p.Kill();}
        catch(InvalidOperationException){}
        catch(System.ComponentModel.Win32Exception){}
    }
    internal static Task<InlineMovie> Decode(byte[] movie,CancellationToken token)=>DecodeCore(movie,false,token);
    internal static Task<InlineMovie> DecodeSecondary(byte[] movie,CancellationToken token)=>DecodeCore(movie,true,token);
    static async Task<InlineMovie> DecodeCore(byte[] movie,bool secondary,CancellationToken token){
        token.ThrowIfCancellationRequested();
        Require(movie.Length is >=12 and <=Limit && movie.AsSpan(4,8).SequenceEqual("ftypmp42"u8));
        string folder=MediaDirectory;
        string exe=Path.Combine(folder,InlineBinaries.Helper);
        var info=new ProcessStartInfo(exe){
            WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new System.Text.UTF8Encoding(false)};
        if(secondary)info.ArgumentList.Add("--secondary");
        info.Environment["PATH"]=string.Join(';',folder,Environment.SystemDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        info.Environment.Remove("FFREPORT");
        var files=new List<FileStream>();
        using var watchdog=CancellationTokenSource.CreateLinkedTokenSource(token);
        watchdog.CancelAfter(TimeSpan.FromSeconds(25));
        var stop=watchdog.Token;
        try{
            foreach(var (name,hash) in InlineBinaries.Files){
                stop.ThrowIfCancellationRequested();
                files.Add(Pin(Path.Combine(folder,name),hash));
            }
            stop.ThrowIfCancellationRequested();
            using var child=Process.Start(info)??throw new IOException();
            using var cancel=stop.Register(()=>Stop(child));
            Task stderr=child.StandardError.BaseStream.CopyToAsync(Stream.Null,stop);
            try{
                using(var writer=child.StandardInput){
                    await writer.BaseStream.WriteAsync(movie,stop).ConfigureAwait(false);
                }
                var result=await Receive(child.StandardOutput.BaseStream,stop,secondary).ConfigureAwait(false);
                await child.WaitForExitAsync(stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                Require(child.ExitCode==0);
                return result;
            }finally{
                Stop(child);
                try{await stderr.ConfigureAwait(false);}
                catch(IOException){}
                catch(OperationCanceledException){}
            }
        }finally{foreach(var f in files)f.Dispose();}
    }
}
