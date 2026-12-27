"""Offline scalar rule parity. Host JVM and the exact DLL embedded in the Windows app."""
import argparse, hashlib, json, os, shutil, subprocess
from pathlib import Path

HERE=Path(__file__).resolve().parent
ROOT=HERE.parent
VECTORS={
    "legacy":(7048,"d147de9d98f5be9ec5c2ad16677f1bf3004d56a2551990ffd028935e70d65824",
              "616074ef8d6fc3c997988ead5ae3d887c02dffb40396a917d3dde3a5e9e10748"),
    "protocol7":(3061,"f4d82fe277401762a67e9b137fbca631515099641afc5811c1ac00082d5a1159",
                 "c0b17b0574a278aa8a9c8fc263c22e880426e7cf6ab0a4d85e6e8f56ec4c3c43")
}
PS=r"""
$ErrorActionPreference='Stop'
$lib=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $env:LUMA_TEST_LIBRARY).Path)
if($lib.GetName().Version.ToString() -ne '0.6.3.0'){throw 'version'}
$recipe=$lib.GetType('Luma.Shell+Recipe',$true)
$names='target mode locked photo_q gain_q video_q motion hdr main speed threads ratio adaptive edge'.Split(' ')
while($null -ne ($line=[Console]::ReadLine())){
    $data=$line.Split([char]9)
    if($data.Length -eq 2){
        [Console]::WriteLine('integer '+$recipe::Quantity($data[0],$data[1] -eq '1'))
        continue
    }
    if($data.Length -ne 8){throw 'invalid row'}
    $value=$recipe::FromShare($data[0])
    if(!$value){[Console]::WriteLine('invalid');continue}
    if($value.Share() -cne $data[0]){throw 'not canonical'}
    $w=[int]$data[1]
    $h=[int]$data[2]
    try{$resolved=$value.ForFile($w,$h)}
    catch{
        if($_.Exception.InnerException -isnot [ArgumentException]){throw}
        [Console]::WriteLine('skip')
        continue
    }
    $local=$resolved.Share()
    $check=$recipe::FromShare($local)
    if(!$check -or !$check.Equals($resolved) -or $resolved.rule){throw 'bad output'}
    $json=$value.EngineJson($w,$h)|ConvertFrom-Json -AsHashtable
    if($json.Count -ne 14){throw 'unexpected engine parameters'}
    foreach($key in $names){if(!$json.Contains($key) -or $json[$key] -ne $resolved.$key){throw 'engine desync'}}
    $edge=$resolved.edge
    $m=[Math]::Max($w,$h)
    if($edge -gt 0 -and $edge -lt $m){
        $w=[int](2*[Math]::Floor(($w*($edge -band -2)+$m)/(2.0*$m)))
        $h=[int](2*[Math]::Floor(($h*($edge -band -2)+$m)/(2.0*$m)))
    }
    $out=@($data[0],$local,$edge,$w,$h)
    if($value.mode -ne 2){
        $a=$value.Initial([int]$data[3],[int[]]$data[4..7])
        $out+=$a.Item1
        $out+=@($a.Item2,$a.Item3,$a.Item4)
    }
    if($value.Share() -cne $data[0]){throw 'preset mutated'}
    [Console]::WriteLine($out -join ' ')
}
"""

def digest(data):
    return hashlib.sha256(data).hexdigest()

def need(ok,description):
    if not ok:raise RuntimeError(description)

def main():
    parser=argparse.ArgumentParser(allow_abbrev=False)
    for name in ("exe","dll","out"):parser.add_argument("--"+name,type=Path,required=True)
    args=parser.parse_args()
    exe,dll,out=[p.absolute() for p in (args.exe,args.dll,args.out)]
    need(all(p==p.resolve() for p in (exe,dll,out)) and out.parent.is_dir(),"local output under an existing directory")
    need(not any(out.is_relative_to(ROOT/n) for n in ("desktop","catalog","tests","android","native",".git")),"source overlap")
    need(exe.read_bytes().count(dll.read_bytes())==1,"expected unique embedded assembly")
    files=[ROOT/"android"/(name+".java") for name in ("Live","PhotoSize","Codec","Recipe","SizeRule","Allocation","BatchPlan")]
    files.extend(HERE/name for name in ("RuleProbe.java","PolishProbe.java"))
    def pins():
        return {p.name:digest(p.read_bytes()) for p in [exe,dll,*files,Path(__file__)]}
    inputs=pins()
    out.mkdir()
    tmp=out/"tmp"
    tmp.mkdir()
    classes=out/"classes"
    classes.mkdir()
    env=dict(os.environ,TEMP=str(tmp),TMP=str(tmp),TMPDIR=str(tmp),LUMA_TEST_LIBRARY=str(dll))
    for n in ("JAVA_TOOL_OPTIONS","JDK_JAVA_OPTIONS","_JAVA_OPTIONS","JDK_JAVAC_OPTIONS","CLASSPATH"):
        env.pop(n,None)
    def invoke(tag,cmd,feed=b""):
        proc=subprocess.run(cmd,input=feed,capture_output=True,timeout=300,env=env,cwd=out)
        data=proc.stdout.replace(b"\r\n",b"\n")
        (out/(tag+".txt")).write_bytes(data)
        (out/(tag+".err")).write_bytes(proc.stderr)
        need(not proc.returncode and not proc.stderr,tag)
        return data
    invoke("compile",["javac","-J-XX:-UsePerfData","-J-Djava.io.tmpdir="+str(tmp),"-proc:none","-encoding","UTF-8",
                      "--release","17","-cp",classes,"-d",classes,*files])
    java=["java","-XX:-UsePerfData","-Djava.io.tmpdir="+str(tmp),"-Xmx256m","-cp",classes]
    need(invoke("polish",java+["studio.luma.live.PolishProbe"]).strip()==b"PASS 1440 56","JPEG modes")
    summary=dict(host_jvm=True,device=False,ui=False,files=inputs,contexts=1440,valid_extra_combinations=56,sets={})
    for name,(count,source,pin) in VECTORS.items():
        data=(HERE/"rules60"/(name+"-input.tsv")).read_bytes().replace(b"\r\n",b"\n")
        need(len(data.splitlines())==count and digest(data)==source,"vector drift")
        answer=invoke(name+"-jvm",java+["studio.luma.live.RuleProbe"],data)
        need(digest(answer)==pin and len(answer.splitlines())==count,"host JVM results")
        other=invoke(name+"-windows",["pwsh","-NoProfile","-NonInteractive","-Command",PS],data)
        need(other==answer,"Windows mismatch")
        lines=answer.splitlines()
        summary["sets"][name]=dict(total=count,input=source,output=pin,invalid=lines.count(b"invalid"),
            skipped=lines.count(b"skip"),valid=sum(s.startswith(b"LUMA") for s in lines))
        print("PASS",name,count,flush=True)
    need(inputs==pins(),"changed input")
    with (out/"done.json").open("x",encoding="utf8") as f:json.dump(summary,f,sort_keys=True,indent=2)
if __name__=="__main__":main()
