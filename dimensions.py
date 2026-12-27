"""Size checks and a narrow EXIF patch on newly created in-memory images only."""
import io
import struct
from PIL import Image


def require(b):
    if not b:
        raise ValueError("无法安全更新照片尺寸，请改用原分辨率")


def size(jpeg):
    with Image.open(io.BytesIO(jpeg)) as im:
        return im.size


def fit(old, edge):
    maximum=max(old)
    if not edge or maximum<=edge:return old
    require(1280<=edge<=8192)
    return tuple(2*((v*(edge&~1)+maximum)//(2*maximum)) for v in old)


def adjust_header(head,old,new):
    """Only single SHORT/LONG values in the original IFD and Exif IFD.
    No change to thumbnail, GPS, MakerNote, offsets, byte order, or orientation.
    A header without EXIF (e.g. our synthetic fixture) needs no edit.
    """
    if old==new:return head
    result=bytearray(head)
    cursor=2
    seen=False
    while cursor<len(head):
        require(cursor+4<=len(head) and head[cursor]==255 and 224<=head[cursor+1]<=239)
        end=cursor+2+int.from_bytes(head[cursor+2:cursor+4],"big")
        require(cursor+4<=end<=len(head))
        if head[cursor+1]==225 and head[cursor+4:cursor+10]==b"Exif\0\0":
            require(not seen)
            seen=True
            patch_exif(memoryview(result)[cursor+10:end],old,new)
        cursor=end
    return bytes(result)


def patch_exif(b,old,new):
    require(bytes(b[:2]) in (b"II",b"MM"))
    order="<" if b[:2]==b"II" else ">"
    def read(pos,fmt):
        require(0<=pos<=len(b)-struct.calcsize(order+fmt))
        return struct.unpack_from(order+fmt,b,pos)
    def table(off):
        require(off>=8)
        n,=read(off,"H")
        require(0<n<=512 and off+6+12*n<=len(b))
        fields={}
        for j in range(n):
            cur=off+2+j*12
            tag,kind,count=read(cur,"HHI")
            require(tag not in fields)
            fields[tag]=(kind,count,cur+8)
        return fields,off+6+12*n
    magic,first=read(2,"HI")
    require(magic==42)
    root,end=table(first)
    nested={}
    if 34665 in root:
        require(root[34665][:2]==(4,1))
        sub,=read(root[34665][-1],"I")
        require(sub>=end)
        nested,_=table(sub)
    for fields,names in [(root,(256,257)),(nested,(40962,40963))]:
        if not any(k in fields for k in names):continue
        for i,key in enumerate(names):
            require(key in fields)
            code,count,at=fields[key]
            require(code in (3,4) and count==1)
            fmt="H" if code==3 else "I"
            require(read(at,fmt)==(old[i],))
            struct.pack_into(order+fmt,b,at,new[i])


def update(base,gain,changed,other,edge,header):
    """Validate both SOF dimensions before patching a fresh byte string."""
    before=size(base)
    after=fit(before,edge)
    require(size(changed)==after)
    if before==after:
        require(size(gain)==size(other))
        return changed
    require(tuple(2*n for n in size(gain))==before)
    require(tuple(2*n for n in size(other))==after)
    original=header(base)
    require(header(changed)==original and header(gain)==header(other))
    return adjust_header(original,before,after)+changed[len(original):]
