using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Luma;

// The only authority is the file list compiled into the application.
// Never execute the archive directly, use a sibling EXE, or repair an existing tree.
internal sealed class PortableComponents : IDisposable {
    internal const string Recovery="请关闭所有 Luma 窗口，检查电脑的剩余空间后重试。如果仍打不开，请使用 ZIP 版并全部解压。";
    // Lifetime is the entire process. Windows releases these read-only file
    // handles on exit, including abnormal exits. No per-photo payload hash.
    static readonly Lazy<PortableComponents> Session=new(Acquire);
    internal static bool Ready(){
        try{Session.Value.Check();return true;}catch(Exception){return false;}
    }
    internal static string MediaDirectory {
        get {
            var session=Session.Value;
            session.Check();
            return Local(session.cache,"luma-engine/media");
        }
    }
    internal static Process Launch(IEnumerable<string> args){
        try{return Session.Value.Start(args);}
        catch(Exception){throw new System.ComponentModel.Win32Exception(2,Recovery);}
    }
    void Check(){
        Require(held.Count>0);
        Inventory(cache);
        foreach(var stream in held.OfType<FileStream>())CheckHandle(stream.SafeFileHandle,false);
    }
    readonly List<IDisposable> held=[];
    readonly string cache;
    readonly string home;
    readonly string name;
    static readonly StringComparer Exact=StringComparer.Ordinal;
    static readonly Dictionary<string,int> Lengths=PortableIndex.Files.ToDictionary(x=>x.Name,x=>x.Size,Exact);
    static readonly HashSet<string> Names=PortableIndex.Files.Select(x=>x.Name).ToHashSet(Exact);
    static readonly HashSet<string> Dirs=Parents();
    static HashSet<string> Parents(){
        HashSet<string> result=new(Exact);
        foreach(string n in Names){
            for(int i=n.IndexOf('/');i>=0;i=n.IndexOf('/',i+1))result.Add(n[..i]);
        }
        return result;
    }
    static void Require(bool ok){if(!ok)throw new InvalidDataException(Recovery);}
    // Hold directories without FILE_SHARE_DELETE and all files with FileShare.Read.
    // Reparse points and shared file identities are never accepted as components.
    [StructLayout(LayoutKind.Sequential)]
    struct Info {
        public uint attrs,created1,created2,access1,access2,write1,write2,volume,high,low,links,index1,index2;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,
                                              uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle,out Info data);
    static void CheckHandle(SafeFileHandle handle,bool directory){
        if(handle.IsInvalid || !GetFileInformationByHandle(handle,out Info data))throw new IOException(Recovery);
        Require((data.attrs&0x400)==0 && ((data.attrs&0x10)!=0)==directory && (directory || data.links==1));
    }
    void PinDirectory(string path){
        var handle=CreateFileW(path,0x80,3,IntPtr.Zero,3,0x02200000,IntPtr.Zero);
        held.Add(handle);
        CheckHandle(handle,true);
    }
    void PinFile(string file,long length,string digest){
        Require((File.GetAttributes(file)&(FileAttributes.Directory|FileAttributes.ReparsePoint))==0);
        var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.SequentialScan);
        held.Add(stream);
        CheckHandle(stream.SafeFileHandle,false);
        Require(stream.Length==length && Convert.ToHexStringLower(SHA256.HashData(stream))==digest);
    }
    static bool Exists(string path){
        try {var attrs=File.GetAttributes(path);Require(!attrs.HasFlag(FileAttributes.ReparsePoint));return true;}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    static FileStream Gate(string path){
        long until=Environment.TickCount64+30000;
        while(true){
            if(Exists(path))Require(File.GetAttributes(path).HasFlag(FileAttributes.Directory)==false);
            FileStream file;
            try {file=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException e) when((e.HResult&0xffff)==32 && Environment.TickCount64<until){
                Thread.Sleep(60); continue;
            }
            try{CheckHandle(file.SafeFileHandle,false);Require(file.Length==0);return file;}
            catch{file.Dispose();throw;}
        }
    }
    static string Local(string root,string relative){
        string full=Path.Combine(root,relative.Replace('/','\\'));
        Require(Path.GetFullPath(full)==full && full.StartsWith(root+"\\",StringComparison.Ordinal) && full.Length<255);
        return full;
    }
    PortableComponents(string parent){
        string version=typeof(PortableComponents).Assembly.GetName().Version!.ToString(3);
        name=version+"-"+PortableIndex.Hash[..24];
        home=Path.Combine(parent,"Luma","Components");
        cache=Path.Combine(home,name);
    }
    static PortableComponents Acquire(){
        string local=PortableProfile.Root();
        Require(!string.IsNullOrWhiteSpace(local) && Path.IsPathFullyQualified(local) &&
                !local.StartsWith('\\') && Path.GetFullPath(local)==local && local.Length>3);
        string drive=Path.GetPathRoot(local)!;
        Require(drive.Length==3 && new DriveInfo(drive).DriveType==DriveType.Fixed);
        var c=new PortableComponents(local);
        try {
            var parents=new Stack<DirectoryInfo>();
            for(var d=new DirectoryInfo(local);d?.Parent!=null;d=d.Parent)parents.Push(d);
            foreach(var d in parents)c.PinDirectory(d.FullName);
            foreach(string n in new[]{Path.Combine(local,"Luma"),c.home}){
                if(!Exists(n))Directory.CreateDirectory(n);
                c.PinDirectory(n);
            }
            using(var gate=Gate(Path.Combine(c.home,c.name+".lock"))){
                string marker=Path.Combine(c.home,c.name+".ready");
                bool ready=Exists(marker);
                Require(Exists(c.cache)==ready);
                if(!ready){
                    c.Install(drive);
                    using var commit=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    commit.Write(Convert.FromHexString(PortableIndex.Hash));
                }
                c.PinFile(marker,32,Convert.ToHexStringLower(SHA256.HashData(Convert.FromHexString(PortableIndex.Hash))));
            }
            c.Verify(c.cache);
            return c;
        }catch{c.Dispose();throw;}
    }
    void Install(string drive){
        string work=Path.Combine(home,"new-"+Guid.NewGuid().ToString("N"));
        Require(!Exists(work) && new DriveInfo(drive).AvailableFreeSpace>=PortableIndex.Total+16*1024*1024);
        using Stream stream=typeof(PortableComponents).Assembly.GetManifestResourceStream("Luma.Payload")!;
        Require(stream.CanSeek && stream.Length==PortableIndex.Bytes &&
                Convert.ToHexStringLower(SHA256.HashData(stream))==PortableIndex.Hash);
        stream.Position=0;
        using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        Require(zip.Entries.Count==PortableIndex.Files.Length && Names.Count==zip.Entries.Count);
        for(int i=0;i<zip.Entries.Count;i++){
            var entry=zip.Entries[i];
            var spec=PortableIndex.Files[i];
            Require(entry.FullName==spec.Name && entry.Length==spec.Size && entry.ExternalAttributes==(int)FileAttributes.Normal);
            _=Local(work,spec.Name);
            _=Local(cache,spec.Name);
        }
        // New scratch tree on the same volume. No overwrite, cleanup or use of partial trees.
        Directory.CreateDirectory(work);
        using(var staged=new PortableComponents(Path.GetDirectoryName(Path.GetDirectoryName(home))!)){
            staged.PinDirectory(work);
            foreach(var rel in Dirs.OrderBy(n=>n.Length)){
                string dir=Local(work,rel);
                Require(!Exists(dir));
                Directory.CreateDirectory(dir);
                staged.PinDirectory(dir);
            }
            byte[] buf=new byte[81920];
            for(int i=0;i<zip.Entries.Count;i++){
                var spec=PortableIndex.Files[i];
                using var input=zip.Entries[i].Open();
                using var output=new FileStream(Local(work,spec.Name),FileMode.CreateNew,FileAccess.Write,FileShare.None);
                int left=spec.Size;
                while(left>0){
                    int n=input.Read(buf,0,Math.Min(left,buf.Length));
                    Require(n>0);output.Write(buf,0,n);left-=n;
                }
                Require(input.ReadByte()==-1);
            }
            staged.Verify(work);
        }
        Directory.Move(work,cache);
    }
    void Verify(string root){
        PinDirectory(root);
        foreach(string dir in Dirs.OrderBy(s=>s.Length))PinDirectory(Local(root,dir));
        foreach(var spec in PortableIndex.Files)PinFile(Local(root,spec.Name),spec.Size,spec.Sha);
        Inventory(root);
    }
    static void Inventory(string root){
        int files=0,dirs=0;
        foreach(string dir in Dirs.Prepend("")){
            string here=dir==""?root:Local(root,dir);
            foreach(var item in new DirectoryInfo(here).EnumerateFileSystemInfos("*",new EnumerationOptions{
                AttributesToSkip=0,IgnoreInaccessible=false,RecurseSubdirectories=false})){
                Require(!item.Attributes.HasFlag(FileAttributes.ReparsePoint));
                string n=dir==""?item.Name:dir+"/"+item.Name;
                if(item is DirectoryInfo){Require(Dirs.Contains(n));dirs++;}
                else{Require(item is FileInfo f && Lengths.TryGetValue(n,out int size) && f.Length==size);files++;}
            }
        }
        Require(files==Names.Count && dirs==Dirs.Count);
    }
    Process Start(IEnumerable<string> args){
        Require(held.Count>0);
        string root=Local(cache,"luma-engine");
        var info=new ProcessStartInfo(Path.Combine(root,"luma-engine.exe")){
            WorkingDirectory=root,CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true};
        foreach(string value in args)info.ArgumentList.Add(value);
        info.Environment["PATH"]=string.Join(';',Path.Combine(root,"media"),Environment.SystemDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        foreach(string key in new[]{"PYTHONPATH","PYTHONHOME","FFREPORT"})info.Environment.Remove(key);
        Check();
        return Process.Start(info)??throw new IOException(Recovery);
    }
    public void Dispose(){
        for(int i=held.Count-1;i>=0;i--)held[i].Dispose();
        held.Clear();
    }
}
