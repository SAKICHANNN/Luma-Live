"""Offline, isolated JVM tests for the Android simple flow. No SDK, ADB or media needed."""
from pathlib import Path
import argparse, hashlib, json, os, re, runpy, shutil, subprocess, tempfile

HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[2] if HERE.parent.name=='android-jvm' else HERE.parent
UNTOUCHED=('SimpleBatch','SimpleFiles','Storage','Start','Recipe','SizeRule')
INPUTS=UNTOUCHED+('Home','Codec','SimplePage')
SCRIPTS=('run.py','android_fixtures.py','Harness.java.in','ContentResolver.java','SimpleCases.java','ContinuityCases.java')
EXPECTED=106
CONTINUITY=33
CONTINUITY_LABELS="11d47bdffb8792b02a97fda6cf786f158a0dc945d132f230b09b1dd2f6da3fdc"
LABELS="bc771a7ed98da77ba404fb4d70ec887fbf05ef0ff5d049ebeb60a3582a46b426"
def need(ok,msg):
    if not ok:raise RuntimeError(msg)
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def put(p,s):
    with p.open("x",encoding="utf8",newline="\n") as stream:stream.write(s)
def main():
    cli=argparse.ArgumentParser(allow_abbrev=False)
    cli.add_argument("--android",type=Path,default=ROOT/"android")
    cli.add_argument("--out",type=Path,default=(ROOT/".build") if HERE.parent.name=="android-jvm" else HERE/".build")
    args=cli.parse_args()
    src=args.android.resolve(strict=True)
    dest=args.out.absolute();dest.mkdir(exist_ok=True)
    need(dest.resolve()==dest,"redirected evidence")
    work=Path(tempfile.mkdtemp(prefix="simple-",dir=dest))
    print("Evidence",work,flush=True)
    tmp=work/"tmp";tmp.mkdir()
    originals=work/"android";originals.mkdir()
    files=work/"src";files.mkdir()
    classes=work/"classes";classes.mkdir()
    sources={name+".java":sha(src/(name+".java")) for name in INPUTS}
    scripts={name:sha(HERE/name) for name in SCRIPTS}
    for name,pin in sources.items():
        shutil.copyfile(src/name,originals/name)
        need(sha(originals/name)==pin,"snapshot drift")
    for name in SCRIPTS:shutil.copyfile(HERE/name,work/name)
    for name in UNTOUCHED:shutil.copyfile(originals/(name+".java"),files/(name+".java"))
    codec=(originals/"Codec.java").read_text("utf8")
    old="private static synchronized native byte[][] transform(byte[] source,int[] lengths,int[] options,int[] stats,Observer cb);"
    new=old.replace(" native "," ")[:-1]+"{return Harness.transform(source,options,cb);}"
    need(codec.count(old)==1,"JNI boundary changed")
    put(files/"Codec.java",codec.replace(old,new))
    key=re.findall(r"^\s*static String key\(byte\[\] hash,int\[\] o\)\{[^\n]+\}",(originals/"Home.java").read_text("utf8"),re.M)
    need(len(key)==1,"Home.key changed")
    page=(originals/"SimplePage.java").read_text("utf8")
    summary=[]
    for method in ("nothing","reason"):
        block=re.findall(r"^    private String "+method+r"\(SimpleBatch b,Totals t\)\{.*?^    \}",page,re.M|re.S)
        need(len(block)==1,"summary method changed "+method)
        summary.append(block[0])
    put(files/"Harness.java",(work/"Harness.java.in").read_text("utf8")
        .replace("@@KEY@@",key[0].strip()).replace("@@SUMMARY@@","\n".join(summary)))
    runpy.run_path(str(work/"android_fixtures.py"))["generate"](files)
    for name in ("ContentResolver.java","SimpleCases.java","ContinuityCases.java"):shutil.copyfile(work/name,files/name)
    fixture={f.name:sha(f) for f in sorted(files.glob("*.java"))}
    need(all(fixture[n+".java"]==sources[n+".java"] for n in UNTOUCHED),"modified source")
    env=dict(os.environ,TEMP=str(tmp),TMP=str(tmp),TMPDIR=str(tmp))
    for name in ("JDK_JAVA_OPTIONS","JAVA_TOOL_OPTIONS","_JAVA_OPTIONS","JDK_JAVAC_OPTIONS","CLASSPATH"):env.pop(name,None)
    def invoke(label,cmd):
        log=work/(label+".log")
        with log.open("xb") as f:
            code=subprocess.run([shutil.which(cmd[0]),*cmd[1:]],cwd=work,env=env,timeout=120,
                stdin=subprocess.DEVNULL,stdout=f,stderr=subprocess.STDOUT).returncode
        return code,log.read_text("utf8",errors="replace")
    result={"expected":EXPECTED,"expected_labels":LABELS,"android":sources,"scripts":scripts,"fixtures":fixture,"device":False,"media":False,"native":False}
    jvm=["-Dfile.encoding=UTF-8","-XX:-UsePerfData","-Djava.io.tmpdir="+str(tmp)]
    c,out=invoke("compile",["javac",*["-J"+o for o in jvm],"--release","17","-proc:none","-encoding","UTF-8",
        "-cp","classes","-d","classes",*["src/"+n for n in fixture]])
    need(c==0,out[:1800])
    c,out=invoke("cases",["java",*jvm,"-Xmx256m","-cp","classes","studio.luma.live.SimpleCases"])
    extra,extra_text=invoke("continuity",["java",*jvm,"-Xmx256m","-cp","classes","studio.luma.live.ContinuityCases"])
    names=re.findall("^PASS (.+)$",extra_text,re.M)
    bad=re.findall("^FAIL (.+)$",extra_text,re.M)
    result.update(continuity_count=len(names),continuity_errors=bad,continuity_returncode=extra,
        continuity_labels=hashlib.sha256("\n".join(names).encode()).hexdigest())
    print(extra_text)
    passed=re.findall("^PASS (.+)$",out,re.M)
    failed=re.findall("^FAIL (.+)$",out,re.M)
    result.update(total_expected=EXPECTED+CONTINUITY,total_passed=len(passed)+len(names),continuity_expected=CONTINUITY,
        continuity_expected_labels=CONTINUITY_LABELS,passed=len(passed),failed=failed,returncode=c,labels_sha256=hashlib.sha256("\n".join(passed).encode()).hexdigest(),
        logs={p.name:sha(p) for p in work.glob("*.log")})
    result["unchanged"]=(all(sha(src/name)==h==sha(originals/name) for name,h in sources.items()) and
        all(sha(HERE/n)==h==sha(work/n) for n,h in scripts.items()) and all(sha(files/n)==h for n,h in fixture.items()))
    put(work/"result.json",json.dumps(result,indent=2,sort_keys=True))
    print(out)
    need(result["unchanged"],"input changed; rerun on stable snapshot")
    need(extra==0 and not bad and len(set(names))==len(names)==CONTINUITY and
        result["continuity_labels"]==CONTINUITY_LABELS and extra_text.splitlines()[-1]==f"COMPLETE {CONTINUITY}/{CONTINUITY}",
        "continuity tests failed or labels changed")
    need(c==0 and not failed and len(set(passed))==len(passed)==EXPECTED and
        result["labels_sha256"]==LABELS and out.splitlines()[-1]==f"COMPLETE {EXPECTED}/{EXPECTED}",
        "cases failed or labels changed")
    print(f'Android simple OK {EXPECTED} + {CONTINUITY} = {EXPECTED+CONTINUITY}')
if __name__=="__main__":main()
