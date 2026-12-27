"""Prepare pinned, local upstream sources and toolchains on Linux/WSL2.

No installer, elevation or writes to system directories. Obtain the files in
SOURCES from the listed upstream URLs into .build/v03 first.
"""
import argparse
import hashlib
import os
from pathlib import Path
import stat
import subprocess
import zipfile

SOURCES = [
    ("android-ndk-r29-linux.zip","4abbbcdc842f3d4879206e9695d52709603e52dd68d3c1fff04b3b5e7a308ecf",
     "https://dl.google.com/android/repository/"),
    ("llvm-mingw-20261215-ucrt-ubuntu-22.04-x86_64.tar.xz","7f4e94c4c3a22644d55d161c15c3c0cb4aae2373a83af87e460bb8c0af7058be",
     "https://github.com/mstorsjo/llvm-mingw/releases/download/20261215/"),
    ("cmake-3.31.10-py3-none-manylinux_2_12_x86_64.manylinux2010_x86_64.whl","3c17bb24dba15f8ecc3fd706afe04264410ef88796f4115c119327c961d5dc57",
     "https://pypi.org/project/cmake/3.31.10/#files"),
    ("nasm_2.15.05-1_amd64.deb","3e2725cfcb308642e1de289e749ad3aad90266d1d6db7f9261ed45ce8f3d734d",
     "https://archive.ubuntu.com/ubuntu/pool/universe/n/nasm/"),
    ("SDL2-devel-2.32.10-mingw.tar.gz","83a5d74012311edc3c0d40ea6faecbe57ad692aa033fa5dc273cc937e3938ff2",
     "https://github.com/libsdl-org/SDL/releases/download/release-2.32.10/"),
    ("x265_4.2.tar.gz","40b1ea0453e0309f0eba934e0ddf533f8f6295966679e8894e8f1c1c8d5e1210",
     "https://api.bitbucket.org/2.0/repositories/multicoreware/x265_git/downloads/"),
    ("libjpeg-turbo-3.2.2.tar.gz","6d47c2b56790451c118a7a5d6a905c7a0f0ca51ba7adeaf5321f576d95ed385a",
     "https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/3.2.2/"),
    ("ffmpeg-8.1.4.tar.xz","8155bdaf6640bfcec206d543a152832d1737a225eb64edf7d9e4f912f0f04bac",
     "https://ffmpeg.org/releases/"),
]


def prepare():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cache", type=Path, default=Path(__file__).resolve().parents[1]/".build"/"v03")
    parser.add_argument("--target", choices=("android", "windows", "all"), default="all")
    parser.add_argument("--verify", action="store_true", help="Only check files; do not extract")
    args = parser.parse_args()
    cache = args.cache.resolve(strict=True)
    dest=Path(os.environ.get("LUMA_BUILD",Path.home()/"luma03")).resolve()
    verify=args.verify
    if not verify and dest.exists() and any(dest.iterdir()):
        raise SystemExit("Select a new empty LUMA_BUILD directory")
    if not verify:
        dest.mkdir(parents=True,exist_ok=True)
    for name,digest,url in SOURCES:
        if args.target == "android" and name.startswith(("llvm-mingw-", "SDL2-")):
            continue
        if args.target == "windows" and name.startswith("android-ndk-"):
            continue
        archive=cache/name
        if not archive.is_file():
            raise SystemExit("Missing "+name+" from "+url)
        h=hashlib.sha256()
        with archive.open("rb") as f:
            for block in iter(lambda:f.read(1048576),b""):
                h.update(block)
        if h.hexdigest()!=digest:
            raise SystemExit("Digest mismatch for "+name)
        print(name,"OK",flush=True)
        if verify:continue
        if name.endswith(".zip"):
            with zipfile.ZipFile(archive) as z:
                for info in z.infolist():
                    if not info.filename.startswith(tuple("android-ndk-r29/"+s for s in ("toolchains/","build/","meta/","source.properties"))):
                        continue
                    d=dest/info.filename
                    if dest not in d.resolve().parents:raise ValueError("NDK path")
                    mode=info.external_attr>>16
                    if stat.S_ISLNK(mode):
                        d.parent.mkdir(parents=True,exist_ok=True)
                        target=z.read(info).decode()
                        if dest not in (d.parent/target).resolve().parents:raise ValueError("NDK symlink")
                        os.symlink(target,d)
                    else:
                        z.extract(info,dest)
                        if mode&511:os.chmod(d,mode&511)
        elif name.endswith(".deb"):
            subprocess.run(["dpkg-deb","-x",archive,dest/"tools"],check=True)
        elif name.endswith(".whl"):
            with zipfile.ZipFile(archive) as z:z.extractall(dest/"tools")
            for p in (dest/"tools/cmake/data/bin").iterdir():p.chmod(0o755)
        else:
            subprocess.run(["tar","xf",archive,"-C",dest],check=True)


if __name__=="__main__":prepare()
