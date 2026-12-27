"""Private process interface between the desktop window and the verified codec."""
import sys
import json
import struct
import re
import io
from PIL import Image
import tempfile
import subprocess
from pathlib import Path
import live


def display_jpeg(primary):
    """Send only the main JPEG scan and ICC profile to the private WPF pipe."""
    app=live.header(primary)
    data=bytearray(app[:2])
    i=2
    while i<len(app):
        end=i+2+int.from_bytes(app[i+2:i+4],"big")
        live.check(i+4<=end<=len(app),"无法核对预览标记")
        if app[i+1]==226 and app[i+4:i+16]==b"ICC_PROFILE\0":
            data+=app[i:end]
        i=end
    data+=primary[len(app):]
    return bytes(data)


def dispatch(op, *args):
    # No ambient catalog of photo paths. Require a user-selected input even
    # for read-only inspection. The digest is checked again during conversion.
    live.check(op in ("inspect", "play", "compare", "trial", "encode", "publish-trial")
               and args, "请选择要处理的实况照片")
    path = Path(args[0]).resolve(strict=True)
    live.check(path.is_file() and path.suffix.lower() in (".jpg",".jpeg") and path.stat().st_size<=80_000_000,"请选择 80 MB 以内的 JPG 实况照片")
    data = path.read_bytes()
    try:
        base,gain,movies,_,_ = live.parse(data,True)
    except Exception as e:
        raise ValueError("不支持此文件或实况结构不完整 · "+str(e)) from e
    digest = live.sha(data)
    if op == "inspect":
        with Image.open(io.BytesIO(base)) as im:
            orientation=int(im.getexif().get(274,1))
            live.check(im.width*im.height<=27_000_000 and 1<=orientation<=8,"不支持此照片尺寸或方向")
        return {"size":len(data),"videos":len(movies),"gain":len(gain),"digest":digest,"orientation":orientation,"width":im.width,"height":im.height,
                "sizes":[len(base),len(gain),len(movies[0]),len(movies[1]) if len(movies)>1 else 0]}
    if op == "play":
        with tempfile.TemporaryDirectory() as d:
            clip = Path(d)/"preview.mp4"
            clip.write_bytes(movies[int(args[1])])
            subprocess.run([live.executable("ffplay"),"-v","error","-autoexit","-window_title","Luma · Live","-x","720","-y","540",clip],
                           check=True,timeout=90,creationflags=subprocess.CREATE_NO_WINDOW)
        return {}
    # The older engine must reject a filtered save it cannot verify.
    live.check(op in ("encode","trial","compare","publish-trial") and
               len(args)==(6 if op=="publish-trial" else 4),"无法核对这次另存请求")
    live.check(digest==args[3],"预览后源文件已变化，请重新添加")
    source = (path, digest)
    if op in ("trial","compare"):
        live.check(len(args)==4 and args[1]=="-" and args[2].startswith("{"),"试算参数无效")
        image=[]
        record=live.convert(source,None,settings=live.Settings(**json.loads(args[2])),trial=True,
                            preview=image.append if op=="compare" else None)
        if op=="compare":
            primary,=image
            record["preview"]=display_jpeg(primary)
        return record
    out = Path(args[1]).resolve(strict=True)
    if op=="publish-trial":
        live.check(args[2].startswith("{") and re.fullmatch(r"[1-9][0-9]{0,7}",args[4])
                   and re.fullmatch(r"[a-fA-F0-9]{64}",args[5]),"试算凭据不完整，请重新试算")
        return live.convert(source,out,settings=live.Settings(**json.loads(args[2])),
                            expected=(int(args[4]),args[5].lower()))
    if args[2].startswith("{"):
        settings=live.Settings(**json.loads(args[2]))
        return live.convert(source,out,settings=settings)
    mode = int(args[2])
    return live.convert(source,out,mode or live.TARGET,keep=not mode)


if __name__=="__main__":
    try:
        value = dispatch(*sys.argv[1:])
    except Exception as e:
        value = {"error":str(e)[:320] or type(e).__name__}
    if sys.argv[1:2]==["compare"]:
        # A compact length-prefixed header plus a binary image avoids base64
        # copies. Never mix preview pixels into a log, a report or an export.
        preview=value.pop("preview",b"")
        text=json.dumps(value,ensure_ascii=True).encode("ascii")
        pipe=sys.stdout.buffer
        pipe.write(struct.pack("<II",len(text),len(preview)))
        pipe.write(text)
        pipe.write(preview)
        pipe.flush()
    else:
        print(json.dumps(value,ensure_ascii=True))
