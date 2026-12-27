"""Offline Android builder. No SDK management, device commands or key creation."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
ABI = {"arm64-v8a": 183, "x86_64": 62}  # ELF e_machine
CATALOG = "cca1e310b0a778ccf54c6cc3938796c675688b11fea0f98860ed306cc02dffa3"
# URLs are text in NOTICE.txt only.
ARCHIVES = {
    "x265_4.2.tar.gz": ("40b1ea0453e0309f0eba934e0ddf533f8f6295966679e8894e8f1c1c8d5e1210",
                        "https://api.bitbucket.org/2.0/repositories/multicoreware/x265_git/downloads/", ("COPYING",)),
    "libjpeg-turbo-3.2.2.tar.gz": ("6d47c2b56790451c118a7a5d6a905c7a0f0ca51ba7adeaf5321f576d95ed385a",
                                  "https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/3.2.2/", ("LICENSE.md", "README.ijg")),
    "ffmpeg-8.1.4.tar.xz": ("8155bdaf6640bfcec206d543a152832d1737a225eb64edf7d9e4f912f0f04bac",
                            "https://ffmpeg.org/releases/", ("COPYING.LGPLv2.1", "LICENSE.md")),
}
NAME = "Luma-Android-0.6.3"


def need(ok, message):
    if not ok:
        raise ValueError(message)


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def save(path, obj):
    with path.open("x", encoding="utf8") as f:
        json.dump(obj, f, indent=2, ensure_ascii=False, sort_keys=True)


def require_file(path):
    need(path.is_file(), "Missing input " + path.name)
    return path


def require_native(path, abi):
    # Local rebuilds can differ byte-for-byte. Catch swapped or unrelated
    # libraries here. Only package code you built from trusted sources.
    data = require_file(path).read_bytes()
    need(len(data) >= 64 and data.startswith(b"\x7fELF\x02\x01\x01")
         and int.from_bytes(data[16:18], "little") == 3
         and int.from_bytes(data[18:20], "little") == ABI[abi],
         "Expected a 64-bit Android shared object for " + abi)
    for symbol in (b"Java_studio_luma_live_Codec_transform", b"Java_studio_luma_live_OfflinePlayer_frames"):
        need(symbol + b"\0" in data, "Missing Luma JNI name in " + abi)
    return path


def arguments(argv=None):
    parser = argparse.ArgumentParser(allow_abbrev=False, description=__doc__)
    parser.add_argument("--sdk", type=Path, default=ROOT/".build/android-sdk")
    parser.add_argument("--native", type=Path, default=ROOT/".build/native045a")
    parser.add_argument("--archives", type=Path, default=ROOT/".build/v03")
    parser.add_argument("--artwork", type=Path, default=ROOT/"desktop")
    parser.add_argument("--output", type=Path)
    parser.add_argument("--sign-debug", action="store_true")
    parser.add_argument("--debugstore", type=Path)
    parser.add_argument("--plan", action="store_true")
    opts = parser.parse_args(argv)
    need(opts.sign_debug == (opts.debugstore is not None), "Debug signing needs explicit opt-in and an existing debug store")
    for name in ("sdk", "native", "archives", "artwork", "debugstore"):
        value = getattr(opts, name)
        if value is not None:
            setattr(opts, name, value.absolute())
    return opts


def allocate(output):
    if output is None:
        parent = ROOT/".build"
        parent.mkdir(exist_ok=True)
        need(parent.resolve() == parent, "Redirected default work directory")
        return Path(tempfile.mkdtemp(prefix="android-", dir=parent))
    output = output.absolute()
    need(output.parent.is_dir() and output.resolve() == output, "Use a new path under a real existing directory")
    need(all(not output.is_relative_to(ROOT/name) for name in ("android","desktop","catalog","native","tests",".git")),
         "Output inside source")
    output.mkdir(exist_ok=False)
    return output


def sdk_files(sdk, signed):
    tools = sdk/"android-15"
    if not (tools/"aapt2.exe").is_file():
        tools = sdk/"build-tools/35.0.0"
    jar = sdk/"android-35/android.jar"
    if not jar.is_file():
        jar = sdk/"platforms/android-35/android.jar"
    result = {"android.jar": require_file(jar)}
    required = ["aapt2.exe", "aapt.exe", "zipalign.exe", "lib/d8.jar", "core-lambda-stubs.jar"]
    if signed:
        required.append("lib/apksigner.jar")
    for item in required:
        result[item] = require_file(tools/item)
    return result


def inputs(opts):
    base = ROOT/"android"
    manifest = require_file(base/"AndroidManifest.xml")
    doc = ET.parse(manifest).getroot()
    android = "{http://schemas.android.com/apk/res/android}"
    sdk = doc.find("uses-sdk")
    need(doc.get("package") == "studio.luma.live" and doc.get(android+"versionCode") == "21"
         and doc.get(android+"versionName") == "0.6.3" and sdk is not None
         and sdk.get(android+"minSdkVersion") == "29" and sdk.get(android+"targetSdkVersion") == "35",
         "Expected Luma 0.6.3, version 21, min 29 and target 35")
    sources = {p.name: p for p in sorted(base.glob("*.java")) if p.name != "Verify.java"}
    app = doc.find("application")
    need(app is not None and app.get(android+"allowBackup") == "false"
         and app.get(android+"usesCleartextTraffic") == "false"
         and [e.tag for e in doc] == ["uses-sdk", "application"]
         and [e.tag for e in app] == ["activity", "activity-alias"], "Unexpected manifest entries")
    activity, alias = list(app)
    need(activity.get(android+"name") == ".Start" and activity.get(android+"exported") == "false"
         and alias.get(android+"name") == ".Home" and alias.get(android+"targetActivity") == ".Start"
         and alias.get(android+"exported") == "true"
         and [s.get(android+"name") for s in alias.findall("intent-filter/action")] == ["android.intent.action.MAIN"]
         and [s.get(android+"name") for s in alias.findall("intent-filter/category")] == ["android.intent.category.LAUNCHER"],
         "Invalid .Home launcher alias")
    need(sorted(sources) == ['Allocation.java', 'AllocationView.java', 'BatchPlan.java', 'BatchRetry.java', 'BatchScopeSheet.java', 'BatchStart.java', 'BatchStats.java', 'BatchTrial.java', 'Book.java', 'Codec.java', 'Home.java', 'Imaging.java', 'LibraryPage.java', 'Live.java', 'OfflinePlayer.java', 'PhotoSize.java', 'ReceiptSheet.java', 'Recipe.java', 'RetrySteps.java', 'ReviewSheet.java', 'SavedCopies.java', 'Sheet.java', 'SimpleBatch.java', 'SimpleDetail.java', 'SimpleFiles.java', 'SimpleMenus.java', 'SimplePage.java', 'SimpleStyle.java', 'SizeRule.java', 'SizingPane.java', 'Start.java', 'Storage.java', 'Trials.java', 'Tuner.java', 'Viewer.java'], "Unexpected Android source inventory")
    res = base/"res"
    resources = {f.relative_to(res).as_posix(): f for f in sorted(res.rglob("*")) if f.is_file()}
    need(sorted(resources) == ['drawable-hdpi/luma.png', 'drawable-mdpi/luma.png', 'drawable-xhdpi/luma.png', 'drawable-xxhdpi/luma.png', 'drawable-xxxhdpi/luma.png', 'drawable-xxxhdpi/luma_background.png', 'drawable-xxxhdpi/luma_foreground.png', 'drawable/luma_mono.xml', 'mipmap-anydpi-v26/ic_launcher.xml', 'mipmap-anydpi-v33/ic_launcher.xml'], "Unexpected Android resources")
    for name in ("air.png", "hero.png"):
        entry = "drawable-nodpi/"+name
        if entry not in resources:
            resources[entry] = require_file(opts.artwork/name)
    files = {"AndroidManifest.xml": manifest, "catalog/measured.tsv": require_file(ROOT/"catalog/measured.tsv"),
             "LICENSE": require_file(ROOT/"LICENSE")}
    files.update({"src/"+name: path for name, path in sources.items()})
    files.update({"res/"+name: path for name, path in resources.items()})
    expected = {"catalog/measured.tsv": CATALOG}
    for abi in ABI:
        entry = "lib/"+abi+"/libluma.so"
        files[entry] = require_native(opts.native/abi/"libluma.so", abi)
    for name, (pin, _, _) in ARCHIVES.items():
        files["upstream/"+name] = require_file(opts.archives/name)
        expected["upstream/"+name] = pin
    for name, path in sdk_files(opts.sdk, opts.sign_debug).items():
        files["sdk/"+name] = path
    hashes = {name: digest(path) for name, path in files.items()}
    for name, pin in expected.items():
        need(hashes[name] == pin, "Unexpected dependency "+name)
    return files, hashes


def notices(folder, files):
    folder.mkdir()
    shutil.copyfile(files["LICENSE"], folder/"LICENSE.txt")
    lines = ["Luma 0.6.3 | GPL-2.0-only (see LICENSE.txt)",
             "This software is based in part on the work of the Independent JPEG Group.",
             "This software uses libraries from the FFmpeg project under the LGPLv2.1.",
             "The native Luma library includes x265 (GPLv2).",
             "See native/build.sh and native/prepare.py in the source tree for build settings and dependencies.", ""]
    for name, (pin, url, names) in ARCHIVES.items():
        pending = set(names)
        lines.extend((name, url+name, pin, ""))
        with files["upstream/"+name].open("rb") as f:
            need(hashlib.file_digest(f, "sha256").hexdigest() == pin, "Changed archive "+name)
            f.seek(0)
            with tarfile.open(fileobj=f, mode="r|*") as archive:
                for member in archive:
                    parts = member.name.split("/")
                    if len(parts) != 2 or parts[1] not in pending or not member.isfile():
                        continue
                    target = folder/(parts[0]+"-"+parts[1])
                    need(target.resolve().parent == folder and 0 < member.size <= 2_000_000, "Unexpected notice path or size")
                    with target.open("xb") as dst:
                        shutil.copyfileobj(archive.extractfile(member), dst)
                    pending.remove(parts[1])
                    if not pending:
                        break
        need(not pending, "Incomplete notice archive "+name)
    with (folder/"NOTICE.txt").open("x", encoding="utf8") as f:
        f.write("\n".join(lines)+"\n")


def steps(out, files, signed):
    sdk = lambda name: files["sdk/"+name]
    jar = sdk("android.jar")
    javac = ["javac", "-J-XX:-UsePerfData", "-J-Djava.io.tmpdir="+str(out/"tmp")]
    java = ["java", "-XX:-UsePerfData", "-Djava.io.tmpdir="+str(out/"tmp")]
    aligned = "aligned.apk" if signed else NAME+"-unsigned.apk"
    final = NAME+"-debug.apk" if signed else aligned
    yield "resources", [sdk("aapt2.exe"), "compile", "--dir", "res", "-o", "res.zip"]
    yield "link", [sdk("aapt2.exe"), "link", "-I", jar, "--manifest", files["AndroidManifest.xml"],
                   "--java", "gen", "-o", "base.apk", "res.zip"]
    yield "classes", javac+["-encoding", "UTF-8", "-source", "8", "-target", "8", "-bootclasspath",
                            str(jar)+os.pathsep+str(sdk("core-lambda-stubs.jar")), "-d", "classes",
                            *(path for key, path in files.items() if key.startswith("src/")), "gen/studio/luma/live/R.java"]
    yield "jar", ["jar", "-J-XX:-UsePerfData", "cf", "app.jar", "-C", "classes", "."]
    yield "dex", java+["-cp", sdk("lib/d8.jar"), "com.android.tools.r8.D8", "--min-api", "29",
                       "--lib", jar, "--output", "dex", "app.jar"]
    # Naming each library avoids a lib/ directory entry that aapt reports as an ABI.
    libs = [part for abi in ABI for part in ("-C", "ndk", f"lib/{abi}/libluma.so")]
    yield "package", ["jar", "-J-XX:-UsePerfData", "uf", "base.apk", "-C", "dex", "classes.dex",
                      *libs, "-C", "ndk", "assets"]
    yield "align", [sdk("zipalign.exe"), "-P", "16", "4", "base.apk", aligned]
    if signed:
        # Only the execution branch below substitutes the user-selected keystore path.
        yield "debug-sign", java+["-jar", sdk("lib/apksigner.jar"), "sign", "--ks", "<debug-store>",
                                  "--ks-key-alias", "androiddebugkey", "--ks-pass", "stdin", "--key-pass", "stdin",
                                  "--out", final, aligned]
        yield "verify", java+["-jar", sdk("lib/apksigner.jar"), "verify", "--verbose", final]
    yield "alignment", [sdk("zipalign.exe"), "-c", "-P", "16", "4", final]
    yield "badging", [sdk("aapt.exe"), "dump", "badging", final]
    yield "tree", [sdk("aapt.exe"), "dump", "xmltree", final, "AndroidManifest.xml"]


def validate_package(path, out):
    with zipfile.ZipFile(path) as z:
        names = z.namelist()
        need(len(names) == len(set(names)) and z.testzip() is None, "Duplicate or corrupted APK entry")
        need("classes.dex" in names and "AndroidManifest.xml" in names, "Missing application content")
        native = {f for f in names if f.startswith("lib/") and not f.endswith("/")}
        need(native == {"lib/"+abi+"/libluma.so" for abi in ABI}, "Wrong native payload")
        for src in (out/"ndk").rglob("*"):
            if src.is_file():
                need(z.read(src.relative_to(out/"ndk").as_posix()) == src.read_bytes(), "Changed package payload")


def execute(opts):
    files, hashes = inputs(opts)
    if opts.plan:
        print(json.dumps({"stages": [name for name, _ in steps(Path("."), files, opts.sign_debug)],
                          "files": len(files), "sign_debug": opts.sign_debug, "writes": False}))
        return
    if opts.sign_debug:
        need(sys.stdin.isatty() and opts.debugstore.is_file(), "Use an interactive console and existing local debug store")
    for tool in ("java", "jar", "javac"):
        need(shutil.which(tool), "JDK tool missing: "+tool)
    out = allocate(opts.output)
    print("Work directory", out, flush=True)
    for sub in ("tmp", "gen", "classes", "dex", "ndk/assets"):
        (out/sub).mkdir(parents=True)
    save(out/"inputs.json", hashes)
    for key, src in files.items():
        if key.startswith(("res/", "lib/")) or key == "catalog/measured.tsv":
            dest = out/key if key.startswith("res/") else out/"ndk"/("assets/measured.tsv" if key.startswith("catalog/") else key)
            dest.parent.mkdir(exist_ok=True, parents=True)
            with src.open("rb") as stream, dest.open("xb") as target:
                shutil.copyfileobj(stream, target)
            need(digest(dest) == hashes[key], "Changed input "+key)
    notices(out/"ndk/assets/notices", files)
    env = dict(os.environ, TEMP=str(out/"tmp"), TMP=str(out/"tmp"), TMPDIR=str(out/"tmp"))
    for key in ("JAVA_TOOL_OPTIONS", "JDK_JAVA_OPTIONS", "_JAVA_OPTIONS", "JDK_JAVAC_OPTIONS", "CLASSPATH"):
        env.pop(key, None)
    for stage, cmd in steps(out, files, opts.sign_debug):
        print(stage, flush=True)
        if stage == "debug-sign":
            import getpass
            import warnings
            with warnings.catch_warnings():
                warnings.simplefilter("error", getpass.GetPassWarning)
                store = getpass.getpass("Debug store password: ")
                key_pass = getpass.getpass("Key password (Enter to reuse): ") or store
            need(store and "\n" not in store+key_pass and "\r" not in store+key_pass, "Invalid debug input")
            cmd[cmd.index("<debug-store>")] = opts.debugstore
            try:
                code = subprocess.run(cmd, cwd=out, env=env, input=(store+"\n"+key_pass+"\n").encode("utf8"),
                                      stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL).returncode
            except OSError:
                raise ValueError("Cannot launch debug signer") from None
            finally:
                del store, key_pass
        else:
            if stage == "package":
                need([p.name for p in (out/"dex").glob("*.dex")] == ["classes.dex"], "Unexpected dex set")
            with (out/(stage+".log")).open("xb") as log:
                code = subprocess.run(cmd, cwd=out, env=env, stdin=subprocess.DEVNULL,
                                      stdout=log, stderr=subprocess.STDOUT).returncode
        need(code == 0, "Failed step "+stage)
    final = out/(NAME+("-debug.apk" if opts.sign_debug else "-unsigned.apk"))
    validate_package(final, out)
    tree = (out/"tree.log").read_text("utf-8", errors="replace")
    badge = (out/"badging.log").read_text("utf-8", errors="replace")
    need("name='studio.luma.live' versionCode='21' versionName='0.6.3'" in badge and
         "sdkVersion:'29'" in badge and "targetSdkVersion:'35'" in badge and
         "uses-permission" not in tree+badge and tree.count("E: activity-alias ") == 1 and
         'android:name(0x01010003)=".Home"' in tree and 'android:targetActivity(0x01010202)=".Start"' in tree,
         "Unexpected compiled manifest")
    need("native-code: 'arm64-v8a' 'x86_64'" in badge.splitlines(), "Unexpected native ABI list")
    need(hashes == {key: digest(src) for key, src in files.items()}, "Build inputs changed")
    save(out/"completed.json", dict(apk=final.name, signed_debug=opts.sign_debug, sha256=digest(final),
                                   inputs_sha256=digest(out/"inputs.json")))
    print(final)


if __name__ == "__main__":
    try:
        execute(arguments())
    except (ValueError, OSError) as error:
        raise SystemExit(str(error)) from None
