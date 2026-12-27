"""Self-contained, synthetic JVM verification. No SDK, Android compiler, media or device."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import shutil
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
JAVA = ("Home", "Storage", "BatchStats", "SavedCopies", "BatchTrial", "BatchScopeSheet", "BatchRetry",
        "SizeRule", "Recipe", "RetrySteps", "Sheet", "PhotoSize", "Codec")
TESTS = ("batch_safety44.py", "session46.py", "range46.py", "adapter.py", "Session46.java.in", "Range46.java.in",
         "Retry47.java.in", "Steps48.java.in", "Choose49.java.in", "Picked50.java.in", "Verify.java.in")
GROUPS = {"legacy": {"batch_safety44": 90}, "session": {"session46": 28},
          "picked": {"range46": 33, "retry47": 37, "steps48": 30, "choose49": 23, "picked50": 30},
          "readback": {"verified": 33}}


def need(ok, msg):
    if not ok:
        raise RuntimeError(msg)


def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()


def write_json(path, obj):
    with path.open('x', encoding='utf8') as stream:
        json.dump(obj, stream, indent=2, sort_keys=True)


def assemble(work, src):
    inputs = {"android/"+key+".java": src/(key+".java") for key in JAVA}
    inputs.update({"tests/"+name: HERE/name for name in TESTS})
    hashes = {key: digest(path) for key,path in inputs.items()}
    for name in ("android", "tests", "tmp"):
        (work/name).mkdir()
    for name, path in inputs.items():
        shutil.copyfile(path, work/name)
        need(digest(work/name) == hashes[name], "Source changed: "+name)
    write_json(work/"inputs.json", hashes)
    generated = {}
    for group in GROUPS:
        folder = work/group
        folder.mkdir()
        if group == "legacy":
            cfg = runpy.run_path(str(work/"tests/batch_safety44.py"))
            text = cfg["assemble"]()
            # Same worker envelope as the baseline safety adapter.
            need(text.count("boolean busy=true,inBatch;") == 1 and text.count("Runnable complete=work.run();") == 1,
                 "Worker fixture drift")
            text = text.replace("boolean busy=true,inBatch;", "boolean busy,inBatch;")
            text = text.replace("Runnable complete=work.run();", "busy=true; Runnable complete=work.run(); busy=false;")
        elif group == "session":
            text = runpy.run_path(str(work/"tests/session46.py"))["ns"]["assemble"]()
        else:
            text = runpy.run_path(str(work/"tests/adapter.py"))["assemble"](group == "readback")
        path = folder/"BatchSafety44.java"
        with path.open("x", encoding="utf8") as f:
            f.write(text)
        generated[group] = digest(path)
        if group == "readback":
            shutil.copyfile(work/"tests/Verify.java.in", folder/"Verify.java")
            need("runs!=33" in (folder/"Verify.java").read_text("utf8"), "Missing readback suite")
        for label, n in GROUPS[group].items():
            if label != "verified":
                need(label+":" in text, "Missing group "+label)
    return inputs, hashes, generated


def execute(work):
    env = dict(os.environ, TMP=str(work/"tmp"), TEMP=str(work/"tmp"), TMPDIR=str(work/"tmp"))
    for key in ("JAVA_TOOL_OPTIONS", "JDK_JAVA_OPTIONS", "_JAVA_OPTIONS", "JDK_JAVAC_OPTIONS", "CLASSPATH"):
        env.pop(key, None)
    javac, java = shutil.which("javac"), shutil.which("java")
    need(javac and java, "Use JDK 17 on PATH")
    results = {}
    for group, expected in GROUPS.items():
        folder = work/group
        sources = ["BatchSafety44.java"]
        if group in ("picked","readback"):
            sources.extend(str(work/"android"/(name+".java")) for name in ("SizeRule","Recipe","RetrySteps"))
        if group == "readback":
            sources.append("Verify.java")
        entry = ("studio.luma.live." if group in ("picked","readback") else "") + ("Verify" if group=="readback" else "BatchSafety44")
        cmd = [javac, "-J-XX:-UsePerfData", "-J-Djava.io.tmpdir="+env["TMP"], "-proc:none", "-encoding", "UTF-8",
               "--release", "17", "-classpath", ".", "-d", ".", *sources]
        run = [java, "-XX:-UsePerfData", "-Xmx256m", "-Dfile.encoding=UTF-8", "-Djava.io.tmpdir="+env["TMP"], "-cp", ".", entry]
        for name, args in (("compile",cmd), ("test",run)):
            log = folder/(name+".log")
            with log.open("xb") as stream:
                code = subprocess.run(args, cwd=folder, env=env, stdin=subprocess.DEVNULL, stdout=stream,
                                      stderr=subprocess.STDOUT, timeout=150).returncode
            need(code == 0, "Failure in "+str(log))
        text = log.read_text("utf8")
        counts = [(key,int(count)) for key,count in re.findall(r"^(\w+): (\d+)/\2 passed$", text, re.M)]
        counts.extend(("verified", int(n)) for n in re.findall(r"^verified (\d+)$", text, re.M))
        need(sorted(counts) == sorted(expected.items()) and len(re.findall("^PASS ", text, re.M)) == sum(expected.values())
             and not re.search("^FAIL ", text, re.M), "Incomplete checks in "+group)
        results.update(expected)
        print(group, sum(expected.values()), "passed")
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--android", type=Path, default=ROOT/"android")
    parser.add_argument("--output", type=Path)
    parser.add_argument("--assemble-only", action="store_true")
    opts = parser.parse_args()
    source = opts.android.resolve(strict=True)
    if opts.output:
        work = opts.output.absolute()
        need(work.resolve() == work and work.parent.is_dir(), "Use a new output under an existing real directory")
        work.mkdir(exist_ok=False)
    else:
        parent = ROOT/".build"
        parent.mkdir(exist_ok=True)
        need(parent.resolve() == parent, "Redirected default directory")
        work = Path(tempfile.mkdtemp(prefix="android-jvm-", dir=parent))
    print("Evidence", work, flush=True)
    try:
        inputs, hashes, generated = assemble(work, source)
        results = {} if opts.assemble_only else execute(work)
        need(all(digest(path) == hashes[name] == digest(work/name) for name,path in inputs.items()), "Input drift")
        need(all(digest(work/group/"BatchSafety44.java") == pin for group,pin in generated.items()), "Generated source drift")
        evidence = dict(synthetic=True, real_app_compiled=False, generated=generated, inputs=digest(work/"inputs.json"),
                        driver=digest(Path(__file__)), groups=results, total=sum(results.values()),
                        logs={p.relative_to(work).as_posix():digest(p) for p in work.glob("*/*.log")})
        if opts.assemble_only:
            write_json(work/"assembled.json", evidence)
            print("Static assembly only. No JVM execution.")
        else:
            need(evidence["total"] == 304, "Incomplete test count")
            write_json(work/"passed.json", evidence)
            print("304 synthetic checks passed")
    except Exception as error:
        write_json(work/"failed.json", {"error": type(error).__name__})
        raise


if __name__ == "__main__":
    main()
