"""Compile isolated synthetic controls against the production-method JVM fixture already built here."""
import json, hashlib, os, shutil, tempfile, subprocess, sys
from pathlib import Path

here=Path(__file__).resolve().parent
def load(path):return json.loads(path.read_text("utf8"))
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def need(ok,msg):
    if not ok:raise RuntimeError(msg)
def main():
    root=here.parents[2]
    base=root/".build"/sys.argv[1]
    need(base.resolve().parent==root/".build" and base.name.startswith("android-cache-"),"not isolated")
    sources=load(base/"source.json")
    for name,pin in sources.items():
        need(sha(root/"android"/name)==pin==sha(base/"android"/name),"source drift "+name)
    reference=load(base/"result.json")
    need(not reference["failures"] and reference["unique"]==366 and reference["executed"]==395,"incomplete reference")
    for name,digest in reference["logs"].items():need(sha(base/name)==digest,"log drift")
    for name,pin in reference["scripts"].items():need(sha(here/name)==pin,"test adapter drift")
    work=Path(tempfile.mkdtemp(prefix="verify-profix-",dir=root/".build"))
    print("Evidence",work.name,flush=True)
    tmp=work/"tmp";tmp.mkdir()
    env=dict(os.environ,TEMP=str(tmp),TMP=str(tmp),TMPDIR=str(tmp))
    for key in ("JAVA_TOOL_OPTIONS","JDK_JAVA_OPTIONS","JDK_JAVAC_OPTIONS","_JAVA_OPTIONS","CLASSPATH"):env.pop(key,None)
    files=[here/"ProFixCases.java",base/"integration/BatchSafety44.java",base/"integration/CacheIntegration.java",
        *[root/"android"/(name+".java") for name in ["Recipe","RetrySteps","SizeRule"]]]
    pins={p.name:sha(p) for p in files}
    need(pins["CacheIntegration.java"]==sha(here/"CacheIntegration.java"),"wrong adapter")
    for src in files:shutil.copyfile(src,work/src.name)
    for label,args in (("compile",[shutil.which("javac"),"-J-XX:-UsePerfData","-J-Dfile.encoding=UTF-8","-J-Djava.io.tmpdir="+str(tmp),
        "-proc:none","--release","17","-encoding","UTF-8","-cp",".","-d",".",*pins]),
        ("probe",[shutil.which("java"),"-XX:-UsePerfData","-Dfile.encoding=UTF-8","-Djava.io.tmpdir="+str(tmp),
        "-Xmx256m","-cp",".","studio.luma.live.ProFixCases"])):
        out=work/(label+".log")
        with out.open("xb") as stream:
            status=subprocess.run(args,env=env,cwd=work,stdout=stream,stderr=subprocess.STDOUT,stdin=subprocess.DEVNULL,timeout=120)
        print(out.read_text("utf8",errors="replace"))
        need(status.returncode==0,label+" failed")
    log=out.read_text("utf8")
    need(log.count("PASS ")==34 and "COMPLETE 34" in log,"incomplete probe")
    need(all(sha(work/n)==h for n,h in pins.items()),"changed test input")
    with (work/"observed.json").open("x",encoding="utf8") as f:
        json.dump(dict(offline=True,real_media=False,device=False,reference_run=base.name,source_sha256=sha(base/"source.json"),
            script_sha256=sha(Path(__file__)),inputs=pins,log=sha(out),observations=log.splitlines()[:-1]),f,indent=2)
if __name__=="__main__":main()
