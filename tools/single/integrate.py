"""Transform a fresh, isolated desktop source copy. No in-place edits."""
from pathlib import Path
import hashlib,json,re,zipfile
HERE=Path(__file__).resolve().parent
def require(ok,msg):
    if not ok:raise ValueError(msg)
def sha(data):return hashlib.sha256(data).hexdigest()
def read(p):
    require(p.is_file() and p.resolve(strict=True)==p,"local file only")
    return p.read_bytes()
def write(path,data):
    require(path.resolve()==path,"redirect")
    path.parent.mkdir(parents=True,exist_ok=True)
    with path.open("xb") as f:f.write(data if isinstance(data,bytes) else data.encode("utf8"))
def runtime(payload,out,approved):
    files={}
    for part in ("luma-engine","notices"):
        root=payload/part
        require(root.resolve(strict=True)==root and root.is_dir(),"payload root")
        for path in root.rglob("*"):
            require(not path.is_junction() and not path.is_symlink() and path.resolve()==path,"redirected resource")
            if path.is_dir():continue
            name=path.relative_to(payload).as_posix()
            require(all(re.fullmatch(r"[\w.-]+",s,re.ASCII) and not s.startswith(".")
                        and not s.endswith(".") and not Path(s).is_reserved() for s in name.split("/")),"portable name")
            data=read(path)
            files[name]=(sha(data),len(data))
    hashes={n:h for n,(h,size) in files.items()}
    require(len({n.lower() for n in files})==len(files) and hashes==approved,"unapproved dependency set")
    bundle=out/"payload.zip"
    with zipfile.ZipFile(bundle,"x") as z:
        for name in sorted(files):
            data=read(payload/name)
            require((sha(data),len(data))==files[name],"resource drift")
            info=zipfile.ZipInfo(name,(2026,12,27,0,0,0))
            info.create_system=0
            info.external_attr=128
            z.writestr(info,data,compress_type=zipfile.ZIP_DEFLATED,compresslevel=5)
    digest=sha(read(bundle))
    with zipfile.ZipFile(bundle) as z:
        require(z.namelist()==sorted(files) and all(sha(z.read(n))==files[n][0] for n in files),"embedded inventory")
    total=sum(v[1] for v in files.values())
    items="\n".join(f'        ("{n}",{files[n][1]},"{files[n][0]}"),' for n in sorted(files))
    source=f"""namespace Luma;
internal static class PortableIndex {{
    internal const string Hash="{digest}";
    internal const int Bytes={bundle.stat().st_size},Total={total};
    internal static readonly (string Name,int Size,string Sha)[] Files=[
{items}
    ];
}}
"""
    write(out/"desktop/PortableIndex.cs",source)
    write(out/"inventory.json",json.dumps(dict(hash=digest,bytes=bundle.stat().st_size,total=total,files=files),indent=2,sort_keys=True))
def replace(text,old,new):
    require(text.count(old)==1,"integration point changed: "+old[:48])
    return text.replace(old,new)
def inline_hashes(data, reviewed=None):
    """Read or replace the complete set of SHA-256 constants embedded in the desktop app."""
    pattern = rb'\("([\w.-]+)", "([a-f0-9]{64})"\),'
    rows = re.findall(pattern, data)
    defaults = {name.decode("ascii"):digest.decode("ascii") for name,digest in rows}
    expected = {"SDL2.dll","avcodec-62.dll","avfilter-11.dll","avformat-62.dll","avutil-60.dll",
                "ffmpeg.exe","ffplay.exe","ffprobe.exe","luma-preview.exe","luma.dll",
                "swresample-6.dll","swscale-9.dll"}
    require(set(defaults)==expected and len(rows)==len(expected), "Invalid inline media inventory")
    if reviewed is None:
        return defaults
    require(set(reviewed)==expected and all(isinstance(h,str) and re.fullmatch("[0-9a-f]{64}", h)
                                           for h in reviewed.values()), "Invalid reviewed media pins")
    def replace_digest(match):
        name = match[1].decode("ascii")
        return match[0].replace(match[2], reviewed[name].encode("ascii"))
    return re.sub(pattern, replace_digest, data)

def transform(name,data,approved):
    if name=="InlineBinaries.cs":
        prefix="luma-engine/media/"
        pins={n[len(prefix):]:digest for n,digest in approved.items() if n.startswith(prefix)}
        return inline_hashes(data,pins)
    if name=="InlineMovie.cs":
        old=b'    static string MediaDirectory=>Path.Combine(AppContext.BaseDirectory,"luma-engine","media");'
        require(data.splitlines().count(old)==1 and data.count(old)==1,"InlineMovie media anchor changed")
        result=data.replace(old,b'    static string MediaDirectory=>PortableComponents.MediaDirectory;')
        require(b"AppContext.BaseDirectory" not in result,"unexpected loose preview resolver")
        return result
    if name not in ("Shell.xaml.cs","Simple.cs","TrialEngine.cs","Luma.csproj"):return data
    text=data.decode("utf-8-sig").replace("\r\n","\n")
    if name=="Luma.csproj":
        text=replace(text,'</Project>','''<ItemGroup>
  <EmbeddedResource Include="../payload.zip" LogicalName="Luma.Payload" />
</ItemGroup>
</Project>''')
    elif name=="Simple.cs":
        text=replace(text,'    const string ComponentHelp="请完整解压 Luma，保留 Luma.exe 旁的 luma-engine 文件夹及其中的文件，然后重试。";',
            '    const string ComponentHelp=PortableComponents.Recovery;')
        text=replace(text,'if(File.Exists(EnginePath))return true;', 'if(PortableComponents.Ready())return true;')
        text=replace(text,'Explain("缺少处理组件",ComponentHelp,', 'Explain("处理组件不可用",ComponentHelp,')
    elif name=="Shell.xaml.cs":
        text=replace(text,'        var app=new Application();','''        if(!PortableComponents.Ready()){
            MessageBox.Show(PortableComponents.Recovery,"Luma · 处理组件不可用",MessageBoxButton.OK,MessageBoxImage.Warning);return;
        }
        var app=new Application();''')
        text=replace(text,'    static string EnginePath=>Path.Combine(AppContext.BaseDirectory,"luma-engine","luma-engine.exe");\n','')
        text=replace(text,'''        var si=new ProcessStartInfo(EnginePath){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true};
        foreach(var a in args)si.ArgumentList.Add(a);
        using var p=Process.Start(si);''','''        using var p=PortableComponents.Launch(args);''')
    else:
        text=replace(text,'''        var si=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"luma-engine","luma-engine.exe")){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true};
        foreach(string value in new[]{"compare",photo.path,"-",JsonSerializer.Serialize(recipe),photo.hash})
            si.ArgumentList.Add(value);
        using var p=Process.Start(si);''','''        using var p=PortableComponents.Launch(["compare",photo.path,"-",JsonSerializer.Serialize(recipe),photo.hash]);''')
    return text.encode("utf8")
def integrate(src,payload,out,approved):
    require(out.resolve()==out and not out.exists() and out.parent.is_dir(),"new output only")
    require((not out.is_relative_to(src) or out.is_relative_to(src/".build")) and not out.is_relative_to(payload),"separate build area")
    out.mkdir()
    for p in (src/"desktop").iterdir():
        if p.suffix in (".cs",".xaml",".csproj",".ico",".png"):
            write(out/"desktop"/p.name,transform(p.name,read(p),approved))
    write(out/"catalog/measured.tsv",read(src/"catalog/measured.tsv"))
    for n in ("PortableComponents.cs","PortableProfile.cs"):
        write(out/"desktop"/n,read(HERE/n))
    require('<Version>0.6.3</Version>' in read(out/"desktop/Luma.csproj").decode("utf-8"),"expected 0.6.3")
    for p in (out/"desktop").glob("*.cs"):
        require(b"AppContext.BaseDirectory" not in read(p) and b'"luma-engine.exe"' not in read(p) if p.name!="PortableComponents.cs" else True,
                "unexpected loose component resolver")
    runtime(payload,out,approved)
if __name__=="__main__":
    raise SystemExit("Run build.py to verify the source and payload pins before integration.")
