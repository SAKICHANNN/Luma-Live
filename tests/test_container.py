"""OLive layout and copy safety checks. No device, FFmpeg or personal data.

The tiny MP4 headers are parser fixtures, not playable media. Encoder and
video readback are substituted only for the file-publication tests below.
"""
import io
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import bridge
import live


def segment(marker, data):
    return bytes((255, marker)) + (len(data) + 2).to_bytes(2, "big") + data


def jpeg(width, height, metadata):
    output = io.BytesIO()
    Image.new("RGB", (width, height), (64, 144, 211)).save(output, "JPEG")
    data = output.getvalue()
    return b"\xff\xd8" + metadata + data[len(live.header(data)):]


def example(dual=True):
    xmp = b"http://ns.adobe.com/xap/1.0/\0"
    xml = (b'<xml xmlns:OpCamera="urn:demo:camera" xmlns:Item="urn:demo:item" '
           b'OpCamera:OLivePhotoVersion="2" OpCamera:VideoLength="0">'
           b'<a Item:Length="0"/><b Item:Length="0"/><c Item:Length="0"/></xml>')
    mpf = bytes.fromhex("4d5046004d4d002a000000080003b00000070000000430313030"
                        "b00100040000000100000002b002000700000020000000320000000000030000") + bytes(28)
    photo = jpeg(96, 64, segment(225, xmp + xml) + segment(226, mpf))
    hdr = b'<xml xmlns:hdrgm="urn:demo:gain" hdrgm:GainMapMax="2"/>'
    gain = jpeg(48, 32, segment(225, xmp + hdr))
    videos = [b"\0\0\0\x10ftypmp42" + bytes(1280)]
    parts = {"private.emptyspace": bytes(4), "watermark.device": b"demo",
             "hdr.transform.data": b"fixture", "capture.mode": b"0",
             "fb.param": b"0", "master.mode.preset.info": b"test"}
    if dual:
        videos.append(b"\0\0\0\x10ftypmp42" + bytes(336))
        parts.update({live.SIZE: b"0", live.SUB: videos[1]})
    entries = [dict(length=len(v), name=k, offset=0, version=1) for k, v in sorted(parts.items())]
    return live.pack(photo, gain, videos, parts, entries)


class ContainerTests(unittest.TestCase):
    def test_round_trip(self):
        for dual in (True, False):
            with self.subTest(dual=dual):
                raw = example(dual)
                parsed = live.parse(raw)
                self.assertEqual(len(parsed[2]), 2 if dual else 1)
                self.assertEqual(live.pack(*parsed), raw)

    def test_changed_secondary_length(self):
        main, gain, videos, parts, entries = live.parse(example())
        videos[1] = videos[1][:99]
        result = live.parse(live.pack(main, gain, videos, parts, entries))
        self.assertEqual(result[3][live.SIZE], b"99\0")
        self.assertEqual(result[2], videos)
        self.assertEqual(result[3]["hdr.transform.data"], parts["hdr.transform.data"])

    def test_inconsistent_layout_rejected(self):
        raw = example()
        for bad in (raw[:-1], raw.replace(b"jxrs", b"jxrt"),
                    raw.replace(b'Item:Length="0"', b'Item:Length="1"'),
                    raw.replace(b"live.subVideoSize", b"lost.subVideoSize")):
            with self.assertRaises(ValueError):
                live.parse(bad)

    def test_no_implicit_samples(self):
        with self.assertRaises(ValueError):
            bridge.dispatch("samples")

    def test_changed_selection_rejected(self):
        with tempfile.TemporaryDirectory() as folder:
            src = Path(folder) / "source.jpg"
            src.write_bytes(example(False))
            pin = bridge.dispatch("inspect", str(src))["digest"]
            src.write_bytes(example(True))
            with self.assertRaises(ValueError):
                bridge.dispatch("encode", str(src), folder, "{}", pin)
            self.assertEqual(list(src.parent.iterdir()), [src])

    def test_publish_as_copy_only(self):
        raw = example()
        photo, gain, videos, _, _ = live.parse(raw)
        payloads = [photo, gain, videos[0][:128], videos[1]]
        with tempfile.TemporaryDirectory() as folder, \
             patch.object(live, "encode", return_value=(payloads, [72, 76, 1, 1, 1, 1])), \
             patch.object(live, "validate_movie") as validate:
            out = Path(folder)
            src, prior = out / "original.jpg", out / "original_lite.jpg"
            src.write_bytes(raw)
            prior.write_bytes(b"keep")
            pin = bridge.dispatch("inspect", str(src))["digest"]
            trial = bridge.dispatch("trial", str(src), "-", "{}", pin)
            self.assertEqual(len(list(out.iterdir())), 2)
            with self.assertRaises(ValueError):
                bridge.dispatch("publish-trial", str(src), folder, "{}", pin, str(trial["output"]), "0"*64)
            self.assertEqual(len(list(out.iterdir())), 2)
            receipt = bridge.dispatch("publish-trial", str(src), folder, "{}", pin,
                                      str(trial["output"]), trial["output_sha256"])
            self.assertEqual(validate.call_count, 2)
            self.assertEqual(src.read_bytes(), raw)
            self.assertEqual(prior.read_bytes(), b"keep")
            reread = (out / receipt["file"]).read_bytes()
            self.assertEqual(live.sha(reread), trial["output_sha256"])
            self.assertEqual(live.parse(reread)[2], payloads[2:])


if __name__ == "__main__":
    unittest.main()
