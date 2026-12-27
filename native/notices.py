"""Collect local third-party notices for local builds. No downloads."""
import argparse
import hashlib
import importlib.metadata as md
from pathlib import Path
import sys
import tarfile
from prepare import SOURCES

def main():
    p=argparse.ArgumentParser()
    p.add_argument("folder",type=Path)
    p.add_argument("--windows",action="store_true")
    p.add_argument("--archives",type=Path,help="Directory containing the verified source archives")
    opts=p.parse_args()
    root=Path(__file__).resolve().parent.parent
    base=opts.archives or root/".build"/"v03"
    folder=opts.folder
    folder.mkdir(parents=True,exist_ok=False)
    required={"x265_4.2.tar.gz":("COPYING",),
              "ffmpeg-8.1.4.tar.xz":("COPYING.LGPLv2.1","LICENSE.md"),
              "libjpeg-turbo-3.2.2.tar.gz":("LICENSE.md","README.ijg")}
    if opts.windows:
        required["SDL2-devel-2.32.10-mingw.tar.gz"]=("LICENSE.txt",)
        required["llvm-mingw-20261215-ucrt-ubuntu-22.04-x86_64.tar.xz"]=("LICENSE.TXT",)
    (folder/"Luma-LICENSE.txt").write_bytes((root/"LICENSE").read_bytes())
    index=["Luma Live  |  GNU GPL version 2 only",
           "This software is based in part on the work of the Independent JPEG Group.",
           "This software uses libraries from the FFmpeg project under the LGPLv2.1.",
           "The native Luma library includes x265 (GPLv2).",
           "Consult the project source for the build settings and dependency pins.",
           "If distributing binaries, supply corresponding source and all required third-party notices.",""]
    for name,digest,url in SOURCES:
        if name not in required:continue
        archive=base/name
        with archive.open("rb") as src:
            if hashlib.file_digest(src,"sha256").hexdigest()!=digest:raise ValueError(name+" checksum")
        index.extend([name,url+name,digest,""])
        pending=set(required[name])
        with tarfile.open(archive,"r|*") as tar:
            for member in tar:
                parts=Path(member.name).parts
                if len(parts)!=2 or parts[1] not in pending or not member.isfile():continue
                (folder/(parts[0]+"-"+parts[1])).write_bytes(tar.extractfile(member).read())
                pending.remove(parts[1])
                if not pending:break
        if pending:raise ValueError((name,pending))
    if opts.windows:
        (folder/"Python-LICENSE.txt").write_bytes((Path(sys.base_prefix)/"LICENSE.txt").read_bytes())
        for package,filename in [("Pillow","LICENSE"),("PyInstaller","COPYING.txt")]:
            meta=md.distribution(package)
            part=next(f for f in meta.files if f.name==filename and "licenses" in f.parts)
            (folder/(package+"-"+filename)).write_bytes(part.locate().read_bytes())
            index.append(package+" "+meta.version)
    (folder/"NOTICE.txt").write_text("\n".join(index)+"\n",encoding="utf-8")

if __name__=="__main__":main()
