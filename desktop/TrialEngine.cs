using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

public partial class Shell {
    enum Group {Size,Shares,Pixels,Encoding}

    // Use the same three starting points as Android. These are immutable:
    // a changed row can never alter another trial or the queue.
    static Recipe[] StartingPlans(Recipe o, Group group,int longest) {
        if(group==Group.Encoding){
            if(!o.CanCompareEncoding())throw new ArgumentException(EncodingUnavailable(o));
            return new[]{0,1,5}.Select(flags=>o with {adaptive=(o.adaptive&2)|flags}).ToArray();
        }
        if(group==Group.Shares) {
            if(o.mode==2)throw new ArgumentException("按画质模式没有固定体积");
            return new[]{1,0,2}.Select(i=>{
                var (motion,hdr,gain)=styles[i];
                return o with {motion=motion,hdr=hdr,gain_q=gain,main=0};
            }).ToArray();
        }
        if(group==Group.Pixels){
            if(o.rule!=0)throw new ArgumentException("请先按原片换算尺寸");
            if((o.locked&3)!=0)throw new ArgumentException("请先解锁主图和 HDR 增益图");
            if(longest<=1282 || longest>8192)throw new ArgumentException("原片尺寸不足以比较三档");
            int largest=(longest-1)&~1;
            int mid=Math.Min(2560,largest),small=Math.Min(1920,mid-2);
            if(mid<2560){
                mid=Math.Min(mid,Math.Max(1282,longest*4/5&~1));
                small=Math.Min(mid-2,Math.Max(1280,longest*3/5&~1));
            }
            if(o.edge>=1280 && o.edge<longest){
                if((o.edge&~1)<mid)small=o.edge;
                else mid=o.edge;
            }
            return [o with {edge=small},o with {edge=mid},o with {edge=0,adaptive=o.adaptive&~2}];
        }
        if(o.mode==2){
            Recipe Quality(int n)=>o with {
                photo_q=(o.locked&1)==0?Math.Clamp(o.photo_q+5*n,40,100):o.photo_q,
                gain_q=(o.locked&2)==0?Math.Clamp(o.gain_q+5*n,40,100):o.gain_q,
                video_q=(o.locked&12)!=12?Math.Clamp(o.video_q-4*n,12,51):o.video_q
            };
            if(Quality(-1)==o)return [o,Quality(1),Quality(2)];
            if(Quality(1)==o)return [Quality(-2),Quality(-1),o];
            return [Quality(-1),o,Quality(1)];
        }
        bool ratio=o.ratio!=0;
        int step=ratio?10:Math.Clamp((o.target+1500)/3000*1000,250000,4000000);
        int cur=ratio?o.ratio:o.target,lo=ratio?5:500000,hi=ratio?95:64000000;
        if(cur==lo)cur+=step;
        else if(cur==hi)cur-=step;
        return new[]{Math.Max(lo,cur-step),cur,Math.Min(hi,cur+step)}
            .Select(x=>ratio?o with {ratio=x}:o with {target=x}).ToArray();
    }

    sealed record Outcome(int Bytes,int[] Parts,int[] FrameCounts,int W,int H,int GainW,int GainH,int PhotoQ,int GainQ,bool Over,byte[] Jpeg,string Hash){
        public int Frames=>FrameCounts.Sum();
    }
    sealed class Choice(Recipe recipe){
        public Recipe Plan=recipe;
        public bool Enabled=true,Custom,Expanded;
        public string Error="";
        public Outcome Result;
    }

    static bool OriginalMatches(Photo p){
        using var f=File.OpenRead(p.path);
        return f.Length==p.size && Convert.ToHexString(SHA256.HashData(f)).Equals(p.hash,StringComparison.OrdinalIgnoreCase);
    }

    static BitmapSource ReadStill(Stream data,int orientation,int maxWidth=0){
        var b=new BitmapImage();
        b.BeginInit();b.StreamSource=data;b.CacheOption=BitmapCacheOption.OnLoad;
        if(maxWidth>0)b.DecodePixelWidth=maxWidth;
        b.EndInit();b.Freeze();
        if(orientation==1)return b;
        var ops=new TransformGroup();
        ops.Children.Add(new RotateTransform(orientation switch{5 or 6=>90,7 or 8=>270,3=>180,_=>0}));
        ops.Children.Add(new ScaleTransform(orientation is 2 or 5 or 7?-1:1,orientation==4?-1:1));
        var rotated=new TransformedBitmap(b,ops);rotated.Freeze();return rotated;
    }

    static BitmapSource ReadOriginal(Photo photo){
        // Deny concurrent writes until the digest and the display bytes have
        // both been read from this exact handle.
        using var f=File.OpenRead(photo.path);
        if(f.Length!=photo.size || !Convert.ToHexString(SHA256.HashData(f)).Equals(photo.hash,StringComparison.OrdinalIgnoreCase))
            throw new IOException("原片已变化，请重新添加");
        f.Position=0;
        using var jpeg=DisplayPayload(f,photo.sizes[0]);
        return ReadStill(jpeg,photo.orientation);
    }

    // Compare has no output directory. Read the small header first, then
    // a metadata-stripped display JPEG, without creating a temporary photo.
    static Outcome MeasureOne(Photo photo,Recipe recipe){
        recipe=recipe.ForFile(photo.width,photo.height);
        var si=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"luma-engine","luma-engine.exe")){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true};
        foreach(string value in new[]{"compare",photo.path,"-",JsonSerializer.Serialize(recipe),photo.hash})
            si.ArgumentList.Add(value);
        using var p=Process.Start(si);
        using var wire=p.StandardOutput.BaseStream;
        using var reader=new BinaryReader(wire);
        int head=reader.ReadInt32(),length=reader.ReadInt32();
        if(head<2 || head>65536 || length<0 || length>photo.size)throw new InvalidDataException("试算回执大小异常");
        using var meta=JsonDocument.Parse(reader.ReadBytes(head));
        var r=meta.RootElement;
        if(r.TryGetProperty("error",out var error))throw new InvalidDataException(error.GetString());
        int Read(string key)=>r.GetProperty(key).GetInt32();
        string Text(string key)=>r.GetProperty(key).GetString();
        int count=Read("output"),w=Read("width"),h=Read("height"),primary=Read("primary");
        int[] parts=[primary,Read("gain"),Read("main"),Read("sub")];
        int main=Read("main_frames"),sub=Read("sub_frames");
        int gainW=Read("gain_width"),gainH=Read("gain_height");
        int Quality(string name,string adaptive){
            int q=Read(name),a=Read(adaptive);
            if(q<0 || q>100 || a<0 || a>1 || q==0 && a>0)throw new InvalidDataException("质量记录异常");
            return a==1?-q:q;
        }
        int photoQ=Quality("quality","adaptive_photo"),gainQ=Quality("gain_quality","adaptive_gain");
        string hash=Text("output_sha256");
        bool over=recipe.mode!=2 && count>recipe.Limit(photo.size);
        if(Text("file")!="" || Text("source_sha256")!=photo.hash || Read("original")!=photo.size ||
           Read("mode")!=recipe.mode || Read("locked")!=recipe.locked || Read("edge")!=recipe.edge ||
           photo.Geometry(recipe.edge)!=$"{w} × {h}" || count<=0 || count>=photo.size || over&&recipe.mode==1 ||
           main<1 || sub<0 || (sub>0)!=(photo.videos==2) || (parts[3]>0)!=(photo.videos==2) ||
           main>2048 || sub>2048 || length<8 || length>primary || parts[1]<=0 || parts[2]<=0 ||
           gainW is <1 or >8192 || gainH is <1 or >8192 || hash==null || hash.Length!=64 || !hash.All(Uri.IsHexDigit) ||
           parts[3]<0 || parts.Sum(k=>(long)k)>count)
            throw new InvalidDataException("试算结果与设置不符");
        var bytes=GC.AllocateUninitializedArray<byte>(length);
        wire.ReadExactly(bytes);
        if(wire.ReadByte()!=-1 || bytes[0]!=255 || bytes[1]!=216 || bytes[^2]!=255 || bytes[^1]!=217)
            throw new InvalidDataException("预览数据不完整");
        p.WaitForExit();
        if(p.ExitCode!=0)throw new IOException("试算进程未正常结束");
        return new Outcome(count,parts,[main,sub],w,h,gainW,gainH,photoQ,gainQ,over,bytes,hash);
    }
}
