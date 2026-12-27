"""Offline Windows build driver and read-only checks for a source checkout."""
import argparse
import ast
from hashlib import file_digest
import importlib.metadata as metadata
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import uuid
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
RUNTIME = "10.0.12"
PACKS = ("Microsoft.NETCore.App.Runtime.win-x64", "Microsoft.WindowsDesktop.App.Runtime.win-x64")
CLI = ("bridge.py", "dimensions.py", "engine.py", "live.py")
ARCHIVES = ("x265_4.2.tar.gz", "ffmpeg-8.1.4.tar.xz", "libjpeg-turbo-3.2.2.tar.gz",
            "SDL2-devel-2.32.10-mingw.tar.gz", "llvm-mingw-20261215-ucrt-ubuntu-22.04-x86_64.tar.xz")
sys.path.insert(0, str(ROOT / "tools/single"))
from integrate import inline_hashes

PACKAGES_SHA = "6b08fb8b7d8d419ac024220e0a386f6404d6214c3b453c31194fcc8955956a4c"


def require(value, reason):
    if not value:
        raise ValueError(reason)


def local(path):
    p = Path(path)
    require((p.is_absolute() or not p.anchor) and not p.drive.startswith("\\") and ".." not in p.parts,
            f"Use a local absolute path or a checkout-relative path without traversal: {path}")
    p = ROOT / p
    require(all(not part.endswith((" ", ".")) and not set(part).intersection('<>:"|?*') and
                not Path(part).is_reserved() for part in p.parts[1:]), f"Invalid Windows path: {path}")
    for node in [*reversed(p.parents), p]:
        if os.path.lexists(node):
            require(not (node.lstat().st_file_attributes & 0x400), f"Reparse point: {node}")
    return p


def sha(path):
    with path.open("rb") as stream:
        return file_digest(stream, "sha256").hexdigest()


def checked(path, expected=None):
    path = local(path)
    require(path.is_file() and path.stat().st_size, f"Missing or empty input: {path}")
    if expected is not None:
        require(sha(path) == expected.lower(), f"SHA-256 mismatch: {path}")
    return path


def sources():
    xml = ET.parse(checked("desktop/Luma.csproj"))
    require(xml.findtext(".//TargetFramework") == "net10.0-windows" and
            xml.findtext(".//Version") == "0.6.3" and xml.findtext(".//UseWPF") == "true",
            "Expected the 0.6.3 WPF project")
    project = [checked(p) for p in local("desktop").iterdir()
               if p.suffix.lower() in {".xaml", ".cs", ".csproj", ".ico", ".png"}]
    inventory = json.loads(checked("tools/single/desktop.json").read_bytes())
    require(sorted(inventory) == sorted(["catalog/3MB.txt", "catalog/measured.tsv"] +
                                        ["desktop/" + p.name for p in project]), "Unexpected WPF sources")
    inline_hashes(checked("desktop/InlineBinaries.cs").read_bytes())
    presets = checked("catalog/measured.tsv").read_text(encoding="utf-8").splitlines()
    require(len(presets) == 15 and all(len(s.split("\t")) == 14 for s in presets), "Invalid preset inventory")
    for part in xml.findall(".//Resource"):
        checked("desktop/" + part.attrib["Include"])
    require(any(x.get("Include") == "../catalog/measured.tsv" and x.get("LogicalName") == "Luma.measured.tsv"
                for x in xml.findall(".//EmbeddedResource")), "Missing built-in catalog")
    links = sorted(x.get("Include") for x in xml.findall(".//Compile"))
    require(links == ['../tests/BookCheck.cs', '../tests/PersistenceCheck.cs', '../tests/PickerCheck50.cs', '../tests/QueueCheck46.cs', '../tests/RefineCheck.cs', '../tests/RetryCheck47.cs', '../tests/RetryCheck49.cs', '../tests/SimpleCheck.cs', '../tests/SizingCheck.cs', '../tests/TrialCheck.cs'], "Debug link inventory")
    for part in xml.findall(".//Compile"):
        name = part.attrib["Include"]
        require(name.startswith("../tests/") and part.get("Condition", "").startswith("\x27$(Configuration)\x27==\x27Debug\x27"), f"Unexpected link: {name}")
        checked(name[3:])
    for name in (*CLI, "native/notices.py", "native/prepare.py"):
        ast.parse(checked(name).read_bytes(), filename=name)
    inputs = [*inventory, *CLI, "native/notices.py", "native/prepare.py", "LICENSE"]
    snapshot = {name: sha(checked(name)) for name in inputs}
    print(f"Checked WPF ({len(project)} files), Debug links, CLI syntax and preset inventory")
    return snapshot


def media_hashes(args):
    pins = inline_hashes(checked("desktop/InlineBinaries.cs").read_bytes())
    require(bool(args.media_manifest) == bool(args.media_manifest_sha256),
            "Provide both -MediaManifest and its independently reviewed -MediaManifestSha256")
    if args.media_manifest:
        require(not args.native_sha256, "Supply the native digest in the media manifest only")
        require(re.fullmatch("[0-9a-fA-F]{64}", args.media_manifest_sha256), "Invalid manifest digest")
        def unique(pairs):
            require(len(dict(pairs)) == len(pairs), "Duplicate media keys")
            return dict(pairs)
        approved = json.loads(checked(args.media_manifest, args.media_manifest_sha256).read_bytes(),
                              object_pairs_hook=unique)
        require(isinstance(approved, dict) and set(approved) == set(pins), "Incorrect media inventory")
        pins = approved
    if args.native_sha256:
        pins["luma.dll"] = args.native_sha256.lower()
    require(all(isinstance(value, str) and re.fullmatch("[0-9a-f]{64}", value) for value in pins.values()),
            "Invalid media SHA-256")
    return pins


def check_packages(packages):
    pins = json.loads(checked("tools/single/packages.json", PACKAGES_SHA).read_bytes())
    for name, digest in pins.items():
        # The ILLink SDK uses a zero-byte useSharedDesignerContext.txt marker.
        source = local(packages / name)
        require(source.is_file() and sha(source) == digest, f"NuGet input mismatch: {name}")


def runtime_notices(packages):
    for pack in PACKS:
        folder = packages / pack.lower() / RUNTIME
        checked(folder / f"{pack.lower()}.{RUNTIME}.nupkg")
        entries = [p for p in folder.iterdir() if p.name.upper().startswith(("LICENSE", "THIRD-PARTY"))]
        require(any(p.name.upper().startswith("LICENSE") for p in entries), f"Missing notices: {pack}")
        for item in entries:
            yield checked(item), f"{pack}-{RUNTIME}-{item.name}"


def dependencies(args):
    require(sys.version_info[:2] == (3, 12) and sys.maxsize > 2**32, "Use x64 Python 3.12")
    for package, version in (("Pillow", "12.1.1"), ("PyInstaller", "6.22.3")):
        require(metadata.version(package) == version, f"Expected {package} {version}")
    checked(Path(sys.base_prefix) / "LICENSE.txt")
    require(shutil.which("dotnet.exe"), "Install .NET 10 SDK first")
    args.pins = media_hashes(args)
    native = checked(args.native / "win64/luma.dll", args.pins["luma.dll"])
    media = []
    for name, digest in args.pins.items():
        if name == "luma.dll":
            continue
        if name == "luma-preview.exe" and args.preview:
            helper = checked(args.preview, digest)
            require(helper.name == name, "Expected luma-preview.exe")
            media.append(helper)
        else:
            media.append(checked(args.media / name, digest))
    source = ast.parse((ROOT / "native/prepare.py").read_bytes())
    pins = next(ast.literal_eval(n.value) for n in source.body if isinstance(n, ast.Assign)
                and isinstance(n.targets[0], ast.Name) and n.targets[0].id == "SOURCES")
    hashes = {name: digest for name, digest, _ in pins}
    for file in ARCHIVES:
        checked(args.archives / file, hashes[file])
    if not args.framework_dependent:
        check_packages(args.packages)
        list(runtime_notices(args.packages))
    print("Checked local Python packages, native DLL, media, upstream archives and required runtime notices")
    return [native, *media]



def planned_commands(args, work, target):
    py = sys.executable
    publish = [shutil.which("dotnet.exe"), "publish", work / "desktop/Luma.csproj",
               "-c", "Release", "--nologo", "--disable-build-servers", "-o", target,
               "-p:NuGetAudit=false", "-p:UseSharedCompilation=false",
               f"-p:RestoreConfigFile={work / 'NuGet.Config'}", f"-p:RestoreSources={work / 'empty'}"]
    if not args.framework_dependent:
        publish += ["-r", "win-x64", "--self-contained", "true", "-p:PublishSingleFile=true",
                    "-p:IncludeNativeLibrariesForSelfExtract=true", "-p:EnableCompressionInSingleFile=true",
                    "-p:DebugType=None", f"-p:RuntimeFrameworkVersion={RUNTIME}"]
    else:
        publish += ["--self-contained", "false", "-p:DebugType=None"]
    engine = [py, "-E", "-s", "-B", "-m", "PyInstaller", "--onedir", "--name", "luma-engine",
              "--workpath", work / "pyi", "--distpath", target, "--specpath", work,
              "--exclude-module", "numpy", "--exclude-module", "tkinter",
              "--exclude-module", "matplotlib", "--exclude-module", "scipy", "bridge.py"]
    notices = [py, "-E", "-s", "-B", work / "native/notices.py", target / "notices", "--windows", "--archives", args.archives]
    return engine, notices, publish


def verify(args, target, tools):
    checked(target / "Luma.exe")
    engine = target / "luma-engine"
    checked(engine / "luma-engine.exe")
    checked(engine / "_internal/base_library.zip")
    checked(engine / "_internal/python312.dll")
    media = engine / "media"
    require({p.name for p in media.iterdir()} == {f.name for f in tools}, "Unexpected media inventory")
    for f in tools:
        expected = args.pins[f.name]
        checked(f, expected)
        checked(media / f.name, expected)
    notices = target / "notices"
    checked(notices / "Luma-LICENSE.txt", sha(checked("LICENSE")))
    for name in ("NOTICE.txt", "Pillow-LICENSE", "Python-LICENSE.txt", "PyInstaller-COPYING.txt",
                 "ffmpeg-8.1.4-COPYING.LGPLv2.1", "ffmpeg-8.1.4-LICENSE.md", "x265_4.2-COPYING",
                 "SDL2-2.32.10-LICENSE.txt", "libjpeg-turbo-3.2.2-LICENSE.md", "libjpeg-turbo-3.2.2-README.ijg",
                 "llvm-mingw-20261215-ucrt-ubuntu-22.04-x86_64-LICENSE.TXT"):
        checked(notices / name)
    if args.framework_dependent:
        runtime_files = {"Luma.dll", "Luma.runtimeconfig.json", "Luma.deps.json"}
        require({p.name for p in target.iterdir()} == {"Luma.exe", "luma-engine", "notices"} | runtime_files,
                "Unexpected framework-dependent output")
        for name in runtime_files:
            checked(target / name)
    else:
        for path, name in runtime_notices(args.packages):
            checked(notices / name, sha(path))
        require({p.name for p in target.iterdir()} == {"Luma.exe", "luma-engine", "notices"},
                "Unexpected single-file output")
    print("Verified output inventory and dependency hashes:", target)


def build(args, snapshot, tools, work, target, commands):
    work.mkdir(parents=True, exist_ok=False)
    target.mkdir(parents=True, exist_ok=False)
    print("New work directory:", work, flush=True)
    print("New target:", target, flush=True)
    for folder in ("cli", "desktop", "catalog", "native", "temp", "user", "empty"):
        (work / folder).mkdir(parents=True)
    staged = {}
    for name, digest in snapshot.items():
        source = checked(name, digest)
        dest = work / ("cli/" + name if name in CLI else name)
        if name == "desktop/InlineBinaries.cs":
            data = inline_hashes(source.read_bytes(), args.pins)
            with dest.open("xb") as f:
                f.write(data)
            require(inline_hashes(dest.read_bytes()) == args.pins, "Incorrect preview hashes")
            digest = sha(dest)
        else:
            shutil.copyfile(source, dest)
        staged[checked(dest, digest)] = digest
    with (work / "source.json").open("x", encoding="utf-8") as manifest:
        json.dump(snapshot, manifest, indent=2, sort_keys=True)
    env = os.environ.copy()
    for name in ("PYTHONPATH", "PYTHONHOME", "PYTHONSTARTUP"):
        env.pop(name, None)
    env.update(PYTHONUTF8="1", PYTHONDONTWRITEBYTECODE="1", PYINSTALLER_CONFIG_DIR=str(work / "cache"),
               TMP=str(work / "temp"), TEMP=str(work / "temp"), TMPDIR=str(work / "temp"),
               DOTNET_CLI_HOME=str(work / "user"), USERPROFILE=str(work / "user"),
               APPDATA=str(work / "user"), LOCALAPPDATA=str(work / "user"),
               DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true",
               DOTNET_GENERATE_ASPNET_CERTIFICATE="false", DOTNET_ADD_GLOBAL_TOOLS_TO_PATH="false",
               DOTNET_NOLOGO="1", NUGET_PACKAGES=str(args.packages), NUGET_HTTP_CACHE_PATH=str(work/"http"),
               NUGET_PLUGINS_CACHE_PATH=str(work/"plugins"), NUGET_SCRATCH=str(work/"scratch"))
    (work / "NuGet.Config").write_text("<configuration><packageSources><clear/></packageSources></configuration>")
    engine, notices, publish = commands
    subprocess.run(engine, check=True, cwd=work / "cli", env=env)
    media = target / "luma-engine/media"
    media.mkdir()
    for path in tools:
        shutil.copyfile(path, media / path.name)
    subprocess.run(notices, check=True, cwd=work, env=env)
    subprocess.run(publish, check=True, cwd=work, env=env)
    if not args.framework_dependent:
        check_packages(args.packages)
        release = work / "desktop/bin/Release/net10.0-windows/win-x64"
        deps = json.loads((release / "Luma.deps.json").read_bytes())["libraries"]
        for pack in PACKS:
            require(f"runtimepack.{pack}/{RUNTIME}" in deps, f"Unexpected runtime pack: {pack}")
        for path, name in runtime_notices(args.packages):
            shutil.copyfile(path, target / "notices" / name)
        require((target / "Luma.exe").read_bytes().count((release / "Luma.dll").read_bytes()) == 1,
                "The WPF assembly does not match the single-file bundle")
    verify(args, target, tools)
    require(sources() == snapshot, "Source changed during build")
    for path, digest in staged.items():
        checked(path, digest)
    component_hashes = {p.relative_to(target).as_posix():sha(checked(p))
                        for folder in ("luma-engine", "notices")
                        for p in (target / folder).rglob("*") if p.is_file()}
    with (work / "components.json").open("x", encoding="utf-8") as manifest:
        json.dump(component_hashes, manifest, indent=2, sort_keys=True)
    with (work / "output.sha256").open("x", encoding="utf-8") as manifest:
        for item in sorted(p for p in target.rglob("*") if p.is_file()):
            print(sha(item), item.relative_to(target).as_posix(), sep="  ", file=manifest)
    print(target / "Luma.exe")


def main():
    parser = argparse.ArgumentParser(allow_abbrev=False)
    group = parser.add_mutually_exclusive_group()
    for flag in ("source-only", "check-only", "verify"):
        group.add_argument("--" + flag, action="store_true")
    parser.add_argument("--target")
    parser.add_argument("--preview")
    parser.add_argument("--media-manifest")
    parser.add_argument("--media-manifest-sha256")
    parser.add_argument("--work-root", default=".build")
    parser.add_argument("--framework-dependent", action="store_true")
    parser.add_argument("--native", default=".build/native045a")
    parser.add_argument("--native-sha256")
    parser.add_argument("--archives", default=".build/v03")
    parser.add_argument("--media", default=".build/native/media")
    parser.add_argument("--packages", default=os.environ.get("NUGET_PACKAGES") or str(Path.home() / ".nuget/packages"))
    args = parser.parse_args()
    require(sys.platform == "win32", "Windows only")
    uid = uuid.uuid4().hex[:12]
    work = local(args.work_root) / ("w-" + uid)
    require(not args.verify or args.target, "Specify a built directory with -Target")
    target = local(args.target or "dist/Luma-" + uid)
    require(args.verify or not os.path.lexists(target), f"Existing target refused: {target}")
    if args.target:
        require(target.parent.is_dir(), "Create the output parent first, leaving the target absent")
    require(not work.is_relative_to(target) and not target.is_relative_to(work),"Output overlaps work")
    for name in ("desktop", "tests", "tools", "catalog", "native", "android", ".git"):
        require(not work.is_relative_to(ROOT / name), f"Work inside source: {work}")
        require(not target.is_relative_to(ROOT / name), f"Output inside source: {target}")
    snapshot = sources()
    if args.source_only:
        return
    for key in ("native", "archives", "media", "packages"):
        folder = local(getattr(args, key))
        require(not work.is_relative_to(folder) and not target.is_relative_to(folder), f"Output inside dependency: {folder}")
        setattr(args, key, folder)
    tools = dependencies(args)
    if args.verify:
        verify(args, target, tools)
        return
    commands = planned_commands(args, work, target)
    if args.check_only:
        print(json.dumps(commands, default=str, indent=2, ensure_ascii=False))
        return
    build(args, snapshot, tools, work, target, commands)


if __name__ == "__main__":
    main()
