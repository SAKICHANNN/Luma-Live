"""Offline OLive v2 transcoder. Only explicit inputs are processed."""
import hashlib
import io
import json
import re
import subprocess
import tempfile
import sys
import os
import shutil
import uuid
import xml.etree.ElementTree as ET
from engine import Settings, encode
import dimensions
from pathlib import Path
from PIL import Image

TARGET = 3_000_000
SUB = "live.subVideo"
SIZE = SUB + "Size"


def check(ok, reason):
    if not ok:
        raise ValueError(reason)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def be(n):
    return n.to_bytes(4, "big")


def header(data):
    check(data.startswith(b"\xff\xd8") and data.endswith(b"\xff\xd9"), "JPEG boundary")
    pos = 2
    while data[pos] == 255 and 224 <= data[pos+1] <= 239:
        size = int.from_bytes(data[pos+2:pos+4], "big")
        check(size >= 2, "APP size")
        pos += size + 2
    check(data[pos:pos+2] == b"\xff\xdb", "unexpected JPEG markers")
    return data[:pos]


def validate_xmp(block):
    marker=b"http://ns.adobe.com/xap/1.0/\0"
    check(block.count(marker)==1,"XMP marker")
    p=block.index(marker)
    end=p-2+int.from_bytes(block[p-2:p],"big")
    check(p>=4 and block[p-4:p-2]==b"\xff\xe1" and p+len(marker)<end<=len(block),"XMP size")
    xml=block[p+len(marker):end]
    check(not any(x in xml for x in (b"<!DOCTYPE",b"<!ENTITY",b"\0")),"unsupported XMP declarations")
    try:
        ET.fromstring(xml)
    except ET.ParseError as error:
        raise ValueError("照片的 XMP 信息不完整，已跳过") from error


def parse(data, original=False):
    j = data.index(b"MPF\0MM\0*")
    def word(offset):
        return int.from_bytes(data[offset:offset+4], "big")
    g = j + 4 + word(j+78)
    v = g + word(j+74)
    base, gain = data[:g], data[g:v]
    h = header(base)
    validate_xmp(h)
    validate_xmp(header(gain))
    check(j+86 <= len(h) and (original or word(j+58) == g), "MPF size")
    check(b'hdrgm:GainMapMax=' in header(gain) and b'OpCamera:OLivePhotoVersion="2"' in h, "HDR/OLive")
    check([int(x) for x in re.findall(rb'Item:Length="(\d+)"', h)] == [0,len(gain),len(data)-v], "XMP directory")
    a = v + int(re.search(rb'OpCamera:VideoLength="(\d+)"', h)[1])
    check(data[-8:-4] == b"jxrs" and data[-9] == 0 and word(a) == len(data)-a, "footer size")
    end = len(data)-int.from_bytes(data[-4:], "little")
    entries = json.loads(data[end:-9])
    parts = {}
    pos = a
    for entry in sorted(entries, key=lambda e:-e["offset"]):
        name = entry["name"]
        check(entry["version"] == 1 and name not in parts and pos == end-entry["offset"] and entry["length"] > 0, "footer offsets")
        parts[name] = data[pos:pos+entry["length"]]
        pos += entry["length"]
    check(pos == end and len(parts["private.emptyspace"]) == 4, "footer extent")
    check(set(parts) == {"private.emptyspace","watermark.device","hdr.transform.data","capture.mode","fb.param","master.mode.preset.info"} | ({SUB,SIZE} if SUB in parts else set()), "unknown private layout")
    videos = [data[v:a]]
    if SUB in parts:
        check(parts[SIZE] == str(len(parts[SUB])).encode()+b"\0", "subVideoSize")
        videos.append(parts[SUB])
    for movie in videos:
        check(movie[4:12] == b"ftypmp42", "MP4 brand")
    return base, gain, videos, parts, entries


def footer(parts, entries, videos):
    p = parts.copy()
    if len(videos) == 2:
        p[SUB] = videos[1]
        p[SIZE] = str(len(videos[1])).encode()+b"\0"
    offsets = {}
    total = 0
    for k in reversed(p):
        total += len(p[k])
        offsets[k] = total
    index = [dict(e,length=len(p[e["name"]]),offset=offsets[e["name"]]) for e in entries]
    blob = json.dumps(index,separators=(",",":")).encode()+b"\0jxrs"
    p["private.emptyspace"] = be(total+len(blob)+4)
    return b"".join(p.values())+blob+(len(blob)+4).to_bytes(4,"little")


def pack(base, gain, videos, parts, entries):
    tail = videos[0]+footer(parts,entries,videos)
    h = header(base)
    x = h.index(b"http://ns.adobe.com/xap/1.0/")-2
    end = x+int.from_bytes(h[x:x+2],"big")
    xml = h[x+2:end]
    lengths = iter([0,len(gain),len(tail)])
    xml = re.sub(rb'Item:Length="\d+"',lambda m:b'Item:Length="%d"' % next(lengths),xml)
    xml = re.sub(rb'OpCamera:VideoLength="\d+"',b'OpCamera:VideoLength="%d"' % len(videos[0]),xml)
    base = bytearray(base[:x]+(len(xml)+2).to_bytes(2,"big")+xml+base[end:])
    j = base.index(b"MPF\0MM\0*")
    base[j+58:j+62] = be(len(base))
    base[j+74:j+82] = be(len(gain))+be(len(base)-j-4)
    return bytes(base)+gain+tail


def jpeg(data, budget, low, high, sampling):
    h = header(data)
    im = Image.open(io.BytesIO(data))
    im.load()
    best = None
    while low <= high:
        q = (low+high)//2
        buf = io.BytesIO()
        im.save(buf,"JPEG",quality=q,subsampling=sampling,optimize=True)
        raw = buf.getvalue()
        candidate = h+raw[len(header(raw)):]
        err = len(candidate)-budget
        if best is None or abs(err)<best[0]:
            best = abs(err),candidate,q
        if abs(err)<35000:
            break
        if err>0:
            high = q-1
        else:
            low = q+1
    return best[1:]


def run(*args):
    tool = executable(args[0])
    result = subprocess.run([tool,*args[1:]],stdout=subprocess.PIPE,stderr=subprocess.PIPE,
                            creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0),timeout=180)
    if result.returncode or result.stderr.strip():
        raise ValueError(result.stderr.decode(errors="replace")[:260] or f"{args[0]} failed")
    return result.stdout


def executable(name):
    if getattr(sys,"frozen",False):
        bundled = Path(sys.executable).parent / "media" / (name+".exe")
        check(bundled.is_file(),f"缺少随附的 {name}，请使用完整的 Luma 文件夹")
        return str(bundled)
    found = shutil.which(name)
    check(found and Path(found).is_absolute(),f"找不到 {name}")
    return found


def probe(path):
    return json.loads(run("ffprobe","-v","error","-show_streams","-of","json",path))["streams"]


def validate_movie(src,dst):
    before,after = probe(src),probe(dst)
    check(len(before)==len(after),"track count")
    for a,b in zip(before,after):
        for key in ("codec_name","codec_tag_string","width","height","pix_fmt","color_range",
                    "color_space","color_transfer","color_primaries","nb_frames","channels","sample_rate"):
            check(a.get(key)==b.get(key),f"{key}: {a.get(key)} -> {b.get(key)}")
        def rotation(s):
            return [x["rotation"] for x in s.get("side_data_list",[]) if "rotation" in x]
        check(rotation(a)==rotation(b),"rotation")
        for key in ("duration","start_time"):
            check(abs(float(a[key])-float(b[key]))<0.0011,f"{key}: {a[key]} -> {b[key]}")
        if a["codec_type"]=="audio":
            def audio(path):
                return run("ffmpeg","-v","error","-i",path,"-map","0:a","-c","copy","-f","adts","-")
            check(audio(src)==audio(dst),"AAC changed")
    def timestamps(path):
        raw = run("ffprobe","-v","error","-show_entries","packet=stream_index,pts,dts,duration,flags","-of","json",path)
        return json.loads(raw)["packets"]
    check(timestamps(src)==timestamps(dst),"frame timing or keyframes")
    run("ffmpeg","-v","error","-xerror","-i",dst,"-map","0","-fps_mode","passthrough",
        "-enc_time_base:v","demux","-f","null","-")


def convert(source,out,target=TARGET,keep=False,settings=None,*,trial=False,preview=None,expected=None):
    check(preview is None or (trial and callable(preview)), "只允许在内存试算时读取预览")
    check(not trial or (out is None and not keep),"试算不能指定输出位置")
    path, selected_digest = source
    path = Path(path)
    data = path.read_bytes()
    digest = sha(data)
    check(digest == selected_digest, "预览后源文件已变化，请重新添加")
    if expected is not None:
        check(not keep and not trial and settings is not None and out is not None and
              type(expected) is tuple and len(expected)==2 and type(expected[0]) is int and
              0<expected[0]<len(data) and type(expected[1]) is str and
              re.fullmatch(r"[0-9a-f]{64}",expected[1]),"试算凭据无效，请重新试算")
    base,gain,vid,parts,entries = parse(data,True)
    check(footer(parts,entries,vid)==data[len(base)+len(gain)+len(vid[0]):],"footer roundtrip")
    cfg=(settings or Settings(target=target)).resolved(len(data))
    if keep:
        # Compatibility with the 0.2 command line's explicit static-only mode.
        # Never used as a fallback for codec or validation failures.
        small,q = jpeg(base,1_450_000,70,95,2)
        small_gain,gq,encoded = gain,0,vid
        stats=[q,0,0,0,0,0]
    else:
        sub=len(parts.get(SUB,b""))
        offsets=[len(base),len(gain),len(vid[0]),sub,len(data)-int.from_bytes(data[-4:],"little")-sub]
        payloads,stats=encode(data,offsets,cfg)
        small,small_gain=payloads[:2]
        encoded=payloads[2:2+len(vid)]
        q,gq=stats[:2]
        if cfg.edge:small=dimensions.update(base,gain,small,small_gain,cfg.edge,header)
        for i,(orig,changed) in enumerate(zip([base,gain,*vid],payloads)):
            if cfg.locked & (1<<i):
                check(orig==changed,"锁定内容出现变化")
    result = pack(small,small_gain,encoded,parts,entries)
    if cfg.mode==1:
        check(len(result)<=cfg.target,f"当前画质下成品 {len(result)/1e6:.3f} MB，超过上限。未保存，请提高上限或调整保留选项")
    check(len(result)<len(data),"成品不比原件小，已跳过")
    new,ng,movies,np,ne = parse(result)
    check(new[len(header(new)):] == small[len(header(small)):] and ng==small_gain and movies==encoded,"payload")
    def stable_metadata(image):
        h = header(image)
        j = h.index(b"MPF\0MM\0*")
        x = h.index(b"http://ns.adobe.com/xap/1.0/")-2
        h = h[:x]+h[x+2:j+58]+h[j+62:j+74]+h[j+82:]
        return re.sub(rb'(OpCamera:VideoLength|Item:Length)="\d+"',rb'\1',h)
    check(stable_metadata(small if cfg.edge and not keep else base)==stable_metadata(new),"metadata changed")
    check(header(gain)==header(ng),"HDR metadata changed")
    for key in parts.keys()-{SUB,SIZE,"private.emptyspace"}:
        check(parts[key]==np[key],key)
    for a,b in [(base,new),(gain,ng)]:
        im = Image.open(io.BytesIO(b))
        im.load()
        before=dimensions.size(a)
        if cfg.edge and not keep:
            wanted=dimensions.fit(dimensions.size(base),cfg.edge)
            if a is gain:wanted=before if wanted==dimensions.size(base) else tuple(v//2 for v in wanted)
        else:wanted=before
        check(im.size==wanted,"image dimensions")
    record = dict(file="",original=len(data),output=len(result),quality=abs(q),gain_quality=abs(gq),
                adaptive_photo=int(q<0),adaptive_gain=int(gq<0),edge=0 if keep else cfg.edge,
                width=dimensions.size(new)[0],height=dimensions.size(new)[1],
                primary=len(new),gain=len(ng),main=len(movies[0]),sub=len(movies[1]) if len(movies)>1 else 0,
                main_frames=stats[2],sub_frames=stats[3],main_passes=stats[4],sub_passes=stats[5],
                target=cfg.target,ratio=cfg.ratio,mode=cfg.mode,locked=14 if keep else cfg.locked,
                source_sha256=digest,output_sha256=sha(result))
    # Compare before even creating a temporary file. In particular a smaller
    # but different JPEG must not silently replace the approved rehearsal.
    if expected is not None:
        check((record["output"],record["output_sha256"])==expected,
              "另存结果与试算不一致，已跳过。请重新试算")
    if trial:
        # A measured byte count from a fresh encoding, no filesystem staging.
        # A real export also gets independent ffprobe and on-disk checks below.
        check(sha(path.read_bytes())==digest,"source changed")
        if preview is not None:
            record["gain_width"],record["gain_height"]=dimensions.size(ng)
            preview(new)
        return record
    with tempfile.TemporaryDirectory(dir=out) as tmp:
        sources = []
        for i,m in enumerate(vid):
            src = Path(tmp)/f"in{i}.mp4"
            src.write_bytes(m)
            sources.append(src)
        dst = out/(path.stem+"_lite.jpg")
        if dst.exists():
            dst = out/(path.stem+"_"+digest[:12]+"_lite.jpg")
        while dst.exists():
            dst=out/(path.stem+"_"+uuid.uuid4().hex[:12]+"_lite.jpg")
        stage = Path(tmp)/"candidate.jpg"
        stage.write_bytes(result)
        check(sha(stage.read_bytes())==record["output_sha256"],"staging readback")
        for i,m in enumerate(movies):
            verify = Path(tmp)/f"check{i}.mp4"
            verify.write_bytes(m)
            validate_movie(sources[i],verify)
        check(sha(path.read_bytes())==digest,"source changed")
        if expected is not None:
            check(stage.stat().st_size==expected[0] and sha(stage.read_bytes())==expected[1],
                  "写出前的复核与试算不一致，未保存")
        if os.name=="nt":
            stage.rename(dst)
        else:
            with dst.open("xb") as file:
                file.write(result)
        check(sha(dst.read_bytes())==sha(result),"readback")
        record["file"]=dst.name
        return record
