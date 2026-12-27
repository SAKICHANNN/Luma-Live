"""Offline only. Stage Java text, fail closed on changed 0.5.0 tests, keep every attempt."""
import argparse, hashlib, json, os, re, runpy, shutil, subprocess, tempfile
from pathlib import Path

HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[2]
TESTS=HERE.parent
PIN="37db1e0650af86d768083d58d21ec1a6a77ba6d6248056a47776b55c682886fc"
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def need(ok,msg):
    if not ok:raise RuntimeError(msg)
def put(p,x):
    with p.open("x",encoding="utf8") as f:f.write(x)
def report(p,x):put(p,json.dumps(x,sort_keys=True,indent=2))
def pinned(p):return hashlib.sha256(p.read_bytes().replace(b"\r\n",b"\n")).hexdigest()
def original():
    m=HERE/"reference.json"
    need(pinned(m)==PIN,"0.5.0 reference drift")
    pins={TESTS/name:pin for name,pin in json.loads(m.read_text("utf8"))["sources"].items()}
    need(len(pins)==12 and all(pinned(p)==v for p,v in pins.items()),"original JVM tests drifted")
    return runpy.run_path(str(TESTS/"run.py")),pins
def tools(work):
    env=dict(os.environ,TEMP=str(work/"tmp"),TMP=str(work/"tmp"),TMPDIR=str(work/"tmp"))
    for name in ("JAVA_TOOL_OPTIONS","JDK_JAVA_OPTIONS","_JAVA_OPTIONS","JDK_JAVAC_OPTIONS","CLASSPATH"):env.pop(name,None)
    def invoke(tool,args,folder,label):
        path=folder/(label+".log")
        with path.open("xb") as sink:
            result=subprocess.run([shutil.which(tool),*args],stdin=subprocess.DEVNULL,stdout=sink,stderr=subprocess.STDOUT,
                env=env,cwd=folder,timeout=120)
        return result.returncode,path.read_text("utf8",errors="replace")
    def compile_test(folder,sources):
        code,out=invoke("javac",["-J-Dfile.encoding=UTF-8","-J-XX:-UsePerfData","-J-Djava.io.tmpdir="+env["TMP"],"-proc:none","--release","17",
                "-encoding","UTF-8","-cp",".","-d",".",*sources],folder,"compile")
        need(code==0,"compile error "+str(folder)+" "+out[:800])
    def run(folder,entry,heap,label,total,summary):
        code,out=invoke("java",["-XX:-UsePerfData","-Dfile.encoding=UTF-8","-Djava.io.tmpdir="+env["TMP"],
                "-Xmx"+heap,"-cp",".","studio.luma.live."+entry],folder,label)
        n=len(re.findall("^PASS ",out,re.M))
        need(not code and not re.search("^FAIL ",out,re.M) and n==total and summary in out,
            label+" "+str(n)+"/"+str(total)+" "+str(re.findall("^FAIL .+$",out,re.M)))
        return n
    return compile_test,run
def injection(s,home,method,full,plus=False):
    edits=[]
    def add(anchor,code):
        nonlocal s
        need(s.count(anchor)==1,"ambiguous mock "+anchor)
        insert="\n/* independent fixture */\n"+code+"\n/* end fixture */\n"
        edits.append(insert)
        s=s.replace(anchor,anchor+insert)
    original=s
    fields="final BatchTrial.Memory trialMemory=new BatchTrial.Memory();boolean background,protectSingle;"
    if full:fields+="java.lang.ref.WeakReference<CheckBox> keepChoice;java.lang.ref.WeakReference<Button> releaseButton;\n"+method(home,"beginTrial")
    if plus:
        fields+="\nDialog dialog;\n"
        for name in ("releaseBatchMemory","onStart","onPause","onResume","onLowMemory","onTrimMemory","onStop","onDestroy"):
            fields+=method(home.replace("@Override ",""),name)+"\n"
        add("class Context {","""
            protected void onStart(){} protected void onResume(){} protected void onPause(){}
            public void onTrimMemory(int level){} public void onLowMemory(){}
            protected void onStop(){} protected void onDestroy(){}
        """)
    add("class Home extends Context {",fields)
    add("class Trials {","int reserved; int cachedBytes(){return reserved;}")
    add("class AlertDialog {static class Builder {","Builder setOnCancelListener(Consumer<Object> c){return this;}")
    if full:add("class Dialog {","Consumer<Object> onCancel;void setOnCancelListener(Consumer<Object> c){onCancel=c;}")
    raw=s
    for x in edits:
        need(raw.count(x)==1,"fixture drift")
        raw=raw.replace(x,"")
    need(raw==original,"original source unexpectedly changed")
    # Keep the original assertions on app-authored simulated diagnostics.
    # Raw provider errors must not gain this marker.
    s=s.replace('throw new IllegalArgumentException("bad row "+sourceReads);','throw new Storage.Notice("bad row "+sourceReads);')
    s=s.replace('throw new IllegalArgumentException("模拟编码失败");','throw new Storage.Notice("模拟编码失败");')
    if plus:
        def once(old,new):
            nonlocal s
            need(s.count(old)==1,"missing mock "+old)
            s=s.replace(old,new)
        once("class Home extends Context {","""class BatchStart {
            static void show(Home h,LinearLayout controls,String plan,Runnable trial,Runnable cancel,Runnable save){
                new AlertDialog.Builder(h).setTitle(plan).setView(controls)
                    .setNeutralButton("只试算",(a,b)->trial.run()).setNegativeButton("取消",(a,b)->cancel.run())
                    .setPositiveButton("开始另存",(a,b)->save.run()).show();
            }
        }
        class Home extends Context {""")
        once("void release(){}","int releases;void release(){releases++;reserved=0;}")
        once("void confirmAll(){allPrompts++;}", "LinearLayout confirmControls;String summary(int[] p){return \"mock\";} String sizeLabel(int[] p){return \"mock\";}\n"+method(home,"confirmAll"))
        once("class CheckBox extends Button {","class CheckBox extends Button {boolean saveEnabled=true;void setSaveEnabled(boolean yes){saveEnabled=yes;}")
        once("Builder setTitle(String s){return this;}","Builder setTitle(String s){return this;} Builder setView(LinearLayout v){h.confirmControls=v;return this;}")
        once("final Executor worker=Runnable::run;","class Sync implements Executor {public void execute(Runnable r){r.run();}void shutdown(){}} final Sync worker=new Sync();")
        once("static void checkPair(Live source,Live result){}","static Runnable inspect=()->{}; static void checkPair(Live source,Live result){inspect.run();}")
    return s
def main():
    cli=argparse.ArgumentParser(allow_abbrev=False)
    cli.add_argument("--android",type=Path,default=ROOT/"android")
    opts=cli.parse_args()
    src=opts.android.resolve(strict=True)
    base,pins=original()
    parent=ROOT/".build"
    parent.mkdir(exist_ok=True)
    need(parent.resolve()==parent,"redirected build directory")
    folder=Path(tempfile.mkdtemp(prefix="android-cache-",dir=parent))
    print("Evidence",folder,flush=True)
    result={"original_manifest":PIN,"production_android":False,"media":False,"device":False,"failures":{}}
    raw={src/(name+".java") for name in base["JAVA"]+("Trials",)}
    scripts=[Path(__file__),HERE/"MemoryCases.java"]
    scripts.extend([HERE/"CacheIntegration.java",HERE/"reference.json"])
    hashes={p:digest(p) for p in sorted(raw)}
    report(folder/"source.json",{p.name:pin for p,pin in hashes.items()})
    result["scripts"]={p.name:digest(p) for p in scripts}
    _,_,generated=base["assemble"](folder,src)
    for path,pin in hashes.items():
        cp=folder/"android"/path.name
        if not cp.exists():shutil.copyfile(path,cp)
        need(digest(cp)==pin,"source snapshot changed")
    compile_test,run=tools(folder)
    def attempt(name,fn):
        try:
            result[name]=fn()
            print(name,result[name],flush=True)
        except Exception as e:
            result["failures"][name]=str(e)
            print("FAILED",name,str(e)[:700],flush=True)
    method=runpy.run_path(str(folder/"tests/batch_safety44.py"))["method"]
    home=(folder/"android/Home.java").read_text("utf8")
    result["raw_generated"]=generated
    result["fixtures"]={}
    for group in base["GROUPS"]:
        p=folder/group/"BatchSafety44.java"
        raw=p.read_text("utf8")
        if group=="readback":full_raw=raw
        p.rename(folder/group/"original.java.txt")
        put(p,injection(raw,home,method,group in ("picked","readback")))
        result["fixtures"][group]=digest(p)
    def integrate():
        work=folder/"integration"
        work.mkdir()
        put(work/"BatchSafety44.java",injection(full_raw,home,method,True,True))
        shutil.copyfile(HERE/"CacheIntegration.java",work/"CacheIntegration.java")
        compile_test(work,["BatchSafety44.java","CacheIntegration.java",*(folder/"android"/(name+".java") for name in ("SizeRule","Recipe","RetrySteps"))])
        return run(work,"CacheIntegration","256m","test",32,"integration 32/32")
    attempt("integration",integrate)
    mem=folder/"memory"
    mem.mkdir()
    put(mem/"Uri.java","package android.net; public record Uri(int n){}\n")
    shutil.copyfile(HERE/"MemoryCases.java",mem/"MemoryCases.java")
    attempt("memory_compile",lambda:compile_test(mem,["Uri.java","MemoryCases.java",folder/"android/BatchTrial.java"]) or True)
    if result.get("memory_compile"):
        attempt("pressure",lambda:run(mem,"Pressure","32m","pressure",1,"pressure 1/1"))
        for heap in ("128m","320m"):
            attempt("memory_"+heap,lambda:run(mem,"MemoryCases",heap,heap,29,"memory 29/29"))
    attempt("regression",lambda:base["execute"](folder))
    need(all(pinned(path)==h for path,h in pins.items()),"test reference drift")
    result["source_unchanged"]=all(digest(p)==v for p,v in hashes.items())
    result["logs"]={p.relative_to(folder).as_posix():digest(p) for p in folder.glob("*/*.log")}
    if not result["source_unchanged"]:result["failures"]["drift"]="Source changed during test. Recheck a fresh snapshot."
    if not result["failures"]:
        reference=json.loads((HERE/"reference.json").read_text("utf8"))
        for group in base["GROUPS"]:
            lines=re.findall(r"^PASS (.+)$",(folder/group/"test.log").read_text("utf8"),re.M)
            if hashlib.sha256("\n".join(lines).encode()).hexdigest()!=reference["labels"][group]:
                result["failures"][group]="baseline label mismatch"
        need(sum(result["regression"].values())==304,"original checks incomplete")
        need(all(digest(HERE/name)==pin for name,pin in result["scripts"].items()),"test source drift")
        if not result["failures"]:
            result["unique"]=366
            result["executed"]=395
            print("304 original + 62 additional unique checks passed, 395 executions")
    report(folder/"result.json",result)
    if result["failures"]:raise SystemExit(1)
if __name__=="__main__":main()
