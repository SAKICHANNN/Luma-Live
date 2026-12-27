"""Build the Windows x64 LMP1 helper using pinned local FFmpeg headers and MSVC."""
import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tarfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
FFMPEG = "8155bdaf6640bfcec206d543a152832d1737a225eb64edf7d9e4f912f0f04bac"
HEADERS = "5e9d6e4080557cc2f8c222476b6dcc554d09263aac9ac9db9e5fe7a78f299ac9"
EXE = "9646d71052a572d5c01cbaf247daee42d74030aef44b5f30d26eabc040fea4e7"
TOOLS = {
    "cl.exe": "a80f5e7a24049a8f9a8931f83fc3d13ca417ad901e074c50cca71fcb12ba10be",
    "link.exe": "e388eb34fe4d280633609f6acec12a3e73c288f8b69ce402c3d24c0d0f5524f3",
}
VC = "14.44.35207"
SDK = "10.0.26100.0"

def need(ok, reason):
    if not ok:
        raise ValueError(reason)

def sha(data):
    return hashlib.sha256(data).hexdigest()

def group(files):
    return sha(json.dumps(files, sort_keys=True, separators=(",", ":")).encode())

def local(value):
    p = Path(os.path.abspath(value))
    need(not str(p).startswith("\\\\") and p.resolve() == p and not p.is_symlink() and not p.is_junction(),
         "Expected local, unredirected path")
    return p

def read(p, pin=None):
    need(local(p) == p and p.is_file(), "Missing file: " + p.name)
    data = p.read_bytes()
    need(pin is None or sha(data) == pin, "Unexpected file: " + p.name)
    return data

def headers(archive):
    pool = {}
    with tarfile.open(fileobj=io.BytesIO(read(archive, FFMPEG)), mode="r:xz") as tar:
        for item in tar:
            match = re.fullmatch(r"ffmpeg-8\.1\.4/(libav(?:codec|util)/[\w.-]+\.h)", item.name)
            if match and item.isfile():
                need(item.size <= 2_000_000 and match[1] not in pool, "Header archive")
                pool[match[1]] = tar.extractfile(item).read()
    # configure: HAVE_LIST_PUB for little-endian x64.
    pool["libavutil/avconfig.h"] = b"#pragma once\n#define AV_HAVE_BIGENDIAN 0\n#define AV_HAVE_FAST_UNALIGNED 1\n"
    needed = ["libavcodec/avcodec.h", "libavutil/mem.h", "libavutil/log.h"]
    result = {}
    while needed:
        k = needed.pop()
        if k in result:
            continue
        result[k] = pool[k]
        for raw in re.findall(rb'^\s*#\s*include\s*"([^"]+)"', pool[k], re.M):
            name = raw.decode("ascii")
            if "/" not in name:
                name = k.split("/")[0]+"/"+name
            if name in pool:
                needed.append(name)
    need(len(result) == 31 and group({n:sha(v) for n,v in result.items()}) == HEADERS, "FFmpeg headers")
    return result

def toolchain(msvc, sdk):
    roots = [local(os.environ[k]) for k in ("ProgramFiles(x86)", "ProgramFiles") if os.environ.get(k)]
    if msvc is None:
        candidates = (root/"Microsoft Visual Studio"/edition/flavor/"VC/Tools/MSVC"/VC
                      for edition in ("2022", "18") for root in roots
                      for flavor in ("BuildTools", "Community", "Professional", "Enterprise"))
        msvc = next((local(p) for p in candidates if (p/"bin/Hostx64/x64/cl.exe").is_file()), None)
    if sdk is None:
        sdk = next((local(root/"Windows Kits/10") for root in roots
                    if (root/"Windows Kits/10/Include"/SDK/"um/Windows.h").is_file()), None)
    need(msvc is not None and msvc.name == VC and sdk is not None, "Provide --msvc and --sdk")
    host = msvc/"bin/Hostx64/x64"
    for name,pin in TOOLS.items():
        read(host/name, pin)
    inc = [msvc/"include", *(sdk/"Include"/SDK/x for x in ("ucrt", "shared", "um", "winrt"))]
    lib = [msvc/"lib/x64", sdk/"Lib"/SDK/"ucrt/x64", sdk/"Lib"/SDK/"um/x64"]
    need(all(local(p) == p and p.is_dir() and ";" not in str(p) for p in [host,*inc,*lib]), "SDK or MSVC layout")
    return host, inc, lib

def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    for key in ("archive", "output"):
        parser.add_argument("--"+key, type=local, required=True)
    parser.add_argument("--sha256", default=EXE, help="Expected SHA-256 for an independently reviewed helper build")
    parser.add_argument("--msvc", type=local, help="MSVC toolset directory ending in "+VC)
    parser.add_argument("--sdk", type=local, help="Windows Kits/10 directory")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--check", action="store_true", help="verify inputs only, create nothing")
    modes.add_argument("--smoke", action="store_true", help="also check two invalid inputs, no media")
    args = parser.parse_args()
    need(os.name == "nt" and sys.version_info[:2] == (3,12), "Requires Windows and Python 3.12")
    out = args.output
    need(not os.path.lexists(out) and out.parent.is_dir(), "Specify a fresh output under an existing directory")
    host, inc, lib = toolchain(args.msvc, args.sdk)
    need((not out.is_relative_to(ROOT) or out.is_relative_to(ROOT/".build")) and
         not any(out.is_relative_to(p) for p in (host.parents[2], inc[1].parents[2])),
         "Output must be separate from source and toolchain. Use .build/ for in-tree builds.")
    expected = args.sha256.lower()
    need(re.fullmatch("[0-9a-f]{64}", expected), "Invalid helper SHA-256")
    inputs = {k:read(ROOT/"native"/k) for k in ("core.h", "track.h", "movie.cpp")}
    native = {k:sha(data) for k, data in inputs.items()}
    movie = inputs["movie.cpp"]
    monitor = movie[movie.index(b"struct Monitor {"):movie.index(b"void preview(")]
    cpp = read(HERE/"inline.cpp")
    ff = headers(args.archive)
    receipt = dict(compiler=VC, sdk=SDK, tools=TOOLS, native=native, source=sha(cpp), monitor=sha(monitor),
                   expected=expected, ffmpeg=FFMPEG, headers=HEADERS, driver=sha(read(Path(__file__).resolve())))
    if args.check:
        print(json.dumps(receipt, sort_keys=True))
        return

    out.mkdir()
    def write(name, data):
        p = out/name
        need(local(p) == p and p.is_relative_to(out), "Redirected output")
        p.parent.mkdir(parents=True, exist_ok=True)
        with p.open("xb") as stream:
            stream.write(data)
    for name,data in ff.items():
        write("ff/"+name,data)
    for name in ("core.h", "track.h"):
        write("native/"+name, inputs[name])
    write("inline.cpp", cpp)
    write("monitor.generated.h", monitor)
    tmp = out/"tmp"
    tmp.mkdir()
    env = {k:os.environ[k] for k in ("SystemRoot","WINDIR","ComSpec") if k in os.environ}
    env.update(TEMP=str(tmp), TMP=str(tmp), INCLUDE=";".join(map(str,inc)), LIB=";".join(map(str,lib)),
               PATH=str(host)+";"+os.environ["SystemRoot"]+"\\System32")
    exe = out/"luma-preview.exe"
    command = [host/"cl.exe", "/nologo", "/utf-8", "/std:c++20", "/permissive-", "/O2", "/MT", "/EHsc",
               "/W4", "/WX", "/guard:cf", "/sdl", "/I"+str(out), "/external:I"+str(out/"ff"),
               "/external:I"+str(out/"native"), "/external:W0", str(out/"inline.cpp"), "/Fe:"+str(exe),
               "/link", "/SUBSYSTEM:WINDOWS", "/DYNAMICBASE", "/NXCOMPAT", "/HIGHENTROPYVA", "/guard:cf",
               "/Brepro", "/INCREMENTAL:NO", "/OPT:REF", "/OPT:ICF"]
    with (out/"compile.log").open("xb") as log:
        subprocess.run(command, cwd=out, env=env, stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT,
                       timeout=120, check=True, creationflags=subprocess.CREATE_NO_WINDOW)
    binary = read(exe)
    need(sha(binary) == expected, "Unreviewed helper SHA-256: " + sha(binary) + ". No smoke test or output promotion.")
    read(HERE/"inline.cpp", receipt["source"])
    for k,h in native.items():
        read(ROOT/"native"/k,h)
    if args.smoke:
        for data in (b"",b"not a movie"*5):
            run = subprocess.run([exe], cwd=out, env=env, input=data, capture_output=True, timeout=10,
                                 creationflags=subprocess.CREATE_NO_WINDOW)
            need(run.returncode == 2 and not run.stdout and not run.stderr, "Invalid-input rejection")
    need(read(exe, expected) == binary, "Executable drift")
    (out/"bin").mkdir()
    exe.rename(out/"bin/luma-preview.exe")
    read(out/"bin/luma-preview.exe",expected)
    receipt.update(result=expected, size=len(binary), no_media_checks=2 if args.smoke else 0)
    write("completed.json",(json.dumps(receipt, indent=2, sort_keys=True)+"\n").encode())
    print(expected,len(binary))

if __name__ == "__main__":
    main()
