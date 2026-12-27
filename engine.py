"""Offline codec shared by the desktop application and Android JNI."""
from __future__ import annotations
import ctypes as c
from dataclasses import dataclass, fields, replace
from pathlib import Path
import sys


@dataclass(frozen=True)
class Settings:
    target: int = 3_000_000
    mode: int = 0          # approximate target, strict upper bound, fixed quality
    locked: int = 0        # 1 photo, 2 gain map, 4 main video, 8 secondary video
    photo_q: int = 72
    gain_q: int = 76
    video_q: int = 41      # max QP in size mode or CRF in quality mode
    motion: int = 46
    hdr: int = 19
    main: int = 0          # auto proportional, or manual share of video budget
    speed: int = 1
    threads: int = 4
    ratio: int = 0        # 0 = decimal MB, otherwise percent of each input's full byte size

    adaptive: int = 1      # bit flags: adaptive JPEG, HDR resize, optional JPEG refinement
    edge: int = 0          # max still long edge in pixels, 0 leaves dimensions intact

    def resolved(self, size):
        if type(self.ratio)!=int or (self.ratio and not 5<=self.ratio<=95):
            raise ValueError("目标比例需为原片大小的 5% 至 95%")
        if not self.ratio or self.mode==2:
            return self
        return replace(self,target=size*self.ratio//100)

    def values(self):
        values=[getattr(self,f.name) for f in fields(self) if f.name!="ratio"]
        if any(type(x)!=int or abs(x)>80_000_000 for x in values):
            raise ValueError("压缩选项无效")
        return values


def library():
    if getattr(sys,"frozen",False):
        path=Path(sys.executable).parent/"media"/"luma.dll"
    else:
        path=Path(__file__).resolve().parent/".build"/"native045a"/("win64/luma.dll" if sys.platform=="win32" else "linux/libluma.so")
    if not path.is_file():
        raise RuntimeError("未找到本地 10 位压缩组件，请使用完整的 Luma 文件夹")
    lib=c.CDLL(str(path))
    lib.luma_encode4.argtypes=[c.c_char_p,c.c_int,c.POINTER(c.c_int),c.POINTER(c.c_int),
                              c.POINTER(c.c_void_p),c.POINTER(c.c_int),c.c_char_p,c.c_int]
    lib.luma_encode4.restype=c.c_void_p
    lib.luma_free.argtypes=[c.c_void_p]
    lib.luma_free.restype=None
    return lib


def encode(data, lengths, options):
    if len(lengths)!=5 or not all(0<=x<=len(data)<=80_000_000 for x in lengths):
        raise ValueError("文件长度不符")
    lib=library()
    results=(c.c_void_p*4)()
    stats=(c.c_int*10)()
    msg=c.create_string_buffer(512)
    resolved=options.resolved(len(data))
    # Keep the exact byte limit for the writer, including tiny percentage targets.
    if resolved.ratio:resolved=replace(resolved,target=max(500000,min(64000000,resolved.target)))
    token=lib.luma_encode4(data,len(data),(c.c_int*5)(*lengths),(c.c_int*13)(*resolved.values()),
                          results,stats,msg,len(msg))
    if not token:
        raise ValueError(msg.value.decode("utf-8","replace") or "编码失败，未写入文件")
    try:
        payloads=[]
        offset=0
        for i,ptr in enumerate(results):
            if i==3: offset=lengths[4]
            n=stats[6+i]
            if not 0<=n<=lengths[i] or (ptr is None and n!=lengths[i]):
                raise ValueError("压缩组件返回的长度不符")
            payloads.append(c.string_at(ptr,n) if ptr else data[offset:offset+n])
            offset+=lengths[i]
        return payloads,list(stats)
    finally:
        lib.luma_free(token)
