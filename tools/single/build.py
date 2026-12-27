"""Offline Windows x64 six-file build. Use --single-exe for the self-extracting variant."""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import struct
import subprocess
import sys

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
PACKAGES_SHA = "6b08fb8b7d8d419ac024220e0a386f6404d6214c3b453c31194fcc8955956a4c"
DRIVER_FILES = ("desktop.json", "approved.json", "integrate.py", "PortableComponents.cs", "PortableProfile.cs")
PREVIEW = "luma-engine/media/luma-preview.exe"
NATIVE = "microsoft.windowsdesktop.app.runtime.win-x64/10.0.12/runtimes/win-x64/native/"

def need(ok, reason):
    if not ok:
        raise ValueError(reason)

def sha(data):
    return hashlib.sha256(data).hexdigest()

def path(value):
    p = Path(os.path.abspath(value))
    need(not str(p).startswith("\\\\") and p.resolve() == p, "Local, unredirected paths only")
    return p

def read(p, expected=None):
    need(path(p) == p and p.is_file() and not p.is_symlink(), "Missing or redirected file")
    data = p.read_bytes()
    need(expected is None or sha(data) == expected, f"Changed input: {p.name}")
    return data

def unique(pairs):
    result = dict(pairs)
    need(len(result) == len(pairs), "Duplicate JSON keys")
    return result

def manifest(raw):
    return json.loads(raw.decode("utf-8"), object_pairs_hook=unique)

def canonical(values):
    return sha(json.dumps(values, sort_keys=True, separators=(",", ":")).encode())

def approved(approval, digest, driver):
    required = set(manifest(read(HERE/"approved.json", driver["approved.json"])))
    need(re.fullmatch("[a-fA-F0-9]{64}", digest), "Invalid approval digest")
    supplied = manifest(read(approval, digest.lower()))
    need(isinstance(supplied, dict) and required <= set(supplied), "Incomplete component list")
    need(len({n.lower() for n in supplied}) == len(supplied), "Case collision")
    for name, value in supplied.items():
        need(isinstance(value, str) and re.fullmatch("[a-f0-9]{64}", value), "Invalid file SHA-256")
        # Additional CPython modules vary by Python patch level. All must be explicitly approved.
        need(name in required or name.startswith("luma-engine/_internal/"), "Unexpected component")
        need(all(re.fullmatch(r"[\w.-]+", part, re.ASCII) and not part.startswith(".")
                 and not part.endswith(".") and not Path(part).is_reserved()
                 for part in name.split("/")), "Invalid component name")
    need(supplied["notices/Luma-LICENSE.txt"] == sha(read(ROOT/"LICENSE")), "License mismatch")
    return supplied

def validate_tree(root, expected, top_exe=False):
    need(root.is_dir() and path(root) == root, "Invalid input directory")
    allowed_dirs = {p.as_posix() for n in expected for p in Path(n).parents}
    seen = set()
    for p in root.rglob("*"):
        key = p.relative_to(root).as_posix()
        need(not p.is_junction() and not p.is_symlink() and path(p) == p, "Redirected content")
        if p.is_dir():
            need(key in allowed_dirs, "Unexpected directory")
        elif not (top_exe and key == "Luma.exe"):
            need(key in expected and key not in seen, "Unexpected component")
            read(p, expected[key])
            seen.add(key)
    need(seen == set(expected), "Incomplete inventory")

def check_sources():
    driver = {name:sha(read(HERE/name)) for name in DRIVER_FILES}
    inventory = manifest(read(HERE/"desktop.json", driver["desktop.json"]))
    actual = {"desktop/" + p.name for p in (ROOT/"desktop").iterdir()
              if p.suffix.lower() in (".cs", ".xaml", ".csproj", ".ico", ".png")}
    need(sorted(inventory) == sorted(actual | {"catalog/3MB.txt", "catalog/measured.tsv"}),
         "Unexpected desktop source")
    return driver, {name:sha(read(ROOT/name)) for name in inventory}

def check_packages(root, packages):
    # Validate each full package tree without walking unrelated packages in the global NuGet cache.
    for prefix in {"/".join(name.split("/")[:2]) + "/" for name in packages}:
        validate_tree(root/prefix, {n[len(prefix):]:d for n,d in packages.items() if n.startswith(prefix)})

def staged_sources(module, driver, desktop, files):
    result = {}
    for n, digest in desktop.items():
        if n == "catalog/3MB.txt":
            continue
        data = module.transform(Path(n).name, read(ROOT/n, digest), files)
        if n.endswith(".cs"):
            need(b"AppContext.BaseDirectory" not in data and b'"luma-engine.exe"' not in data, "Unexpected loose resolver")
        result[n] = sha(data)
    for n in ("PortableProfile.cs", "PortableComponents.cs"):
        result["desktop/"+n] = driver[n]
    return result

def publish_files(packages, single_exe):
    native = {n[len(NATIVE):]:d for n,d in packages.items() if n.startswith(NATIVE)}
    need(len(native) == 5 and all('/' not in n and n.endswith(".dll") for n in native), "Native runtime inventory")
    return {} if single_exe else native

def env(work, packages):
    tmp = str(work/"tmp")
    home = str(work/"profile")
    return dict(os.environ, TEMP=tmp, TMP=tmp, TMPDIR=tmp, USERPROFILE=home, LOCALAPPDATA=home,
                APPDATA=home, DOTNET_CLI_HOME=home, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1",
                DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1", DOTNET_GENERATE_ASPNET_CERTIFICATE="false",
                DOTNET_ADD_GLOBAL_TOOLS_TO_PATH="false", DOTNET_CLI_USE_MSBUILD_SERVER="0",
                NUGET_PACKAGES=str(packages), NUGET_SCRATCH=tmp, NUGET_HTTP_CACHE_PATH=str(work/"profile/http"),
                NUGET_PLUGINS_CACHE_PATH=str(work/"profile/plugins"), DOTNET_EnableDiagnostics="0",
                PYTHONDONTWRITEBYTECODE="1", MSBUILDDISABLENODEREUSE="1", DOTNET_PROCESSOR_COUNT="2")

def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    for name in ("payload", "packages", "output", "approval"):
        parser.add_argument("--"+name, required=True, type=path)
    parser.add_argument("--approval-sha256", required=True)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--single-exe", action="store_true")
    args = parser.parse_args()
    need(sys.version_info[:2] == (3, 12) and os.name == "nt", "Requires Python 3.12 on Windows")
    out = args.output
    need(not os.path.lexists(out) and out.parent.is_dir(), "Use a new work directory under an existing parent")
    need((not out.is_relative_to(ROOT) or out.is_relative_to(ROOT/".build")) and
         not any(out.is_relative_to(p) for p in (args.payload, args.packages)), "Use separate work area")
    driver, desktop = check_sources()
    files = approved(args.approval, args.approval_sha256, driver)
    validate_tree(args.payload, files, top_exe=True)
    packages = manifest(read(HERE/"packages.json", PACKAGES_SHA))
    check_packages(args.packages, packages)
    external = publish_files(packages, args.single_exe)
    receipt = dict(version="0.6.3", components=canonical(files), count=len(files),
                   layout="single-exe" if args.single_exe else "six", preview=files[PREVIEW],
                   approval=args.approval_sha256.lower(),
                   source=canonical(desktop), tools=canonical(driver), packages=PACKAGES_SHA)
    # An isolated module instance shares exactly this invocation's verified component set.
    # The checked bytes below avoid import-side .pyc files and search path fallbacks.
    spec = importlib.util.spec_from_file_location("single_integration", HERE/"integrate.py")
    module = importlib.util.module_from_spec(spec)
    exec(compile(read(HERE/"integrate.py", driver["integrate.py"]), spec.origin, "exec"), module.__dict__)
    expected = staged_sources(module, driver, desktop, files)
    if args.check:
        print(json.dumps(receipt, sort_keys=True))
        return
    module.integrate(ROOT, args.payload, out, files)
    expected["desktop/PortableIndex.cs"] = sha(read(out/"desktop/PortableIndex.cs"))
    validate_tree(out/"desktop", {n[8:]:d for n,d in expected.items() if n.startswith("desktop/")})
    read(out/"catalog/measured.tsv", expected["catalog/measured.tsv"])
    inventory = manifest(read(out/"inventory.json"))
    need({n: item[0] for n, item in inventory["files"].items()} == files, "Archive inventory mismatch")
    need(check_sources() == (driver, desktop), "Sources changed during build")
    for name in ("tmp", "profile", "empty"):
        (out/name).mkdir()
    config = out/"NuGet.Config"
    config.write_text("<configuration><packageSources><clear/></packageSources></configuration>", encoding="utf-8")
    command = ["dotnet", "publish", out/"desktop/Luma.csproj", "-r", "win-x64", "--self-contained", "true",
               "-c", "Release", "-o", out/"single", "--disable-build-servers", "--nologo", "-m:1",
               "-p:NuGetAudit=false", "-p:UseSharedCompilation=false", "-p:DebugType=None",
               "-p:IncludeNativeLibrariesForSelfExtract="+str(args.single_exe).lower(), "-p:PublishSingleFile=true",
               "-p:EnableCompressionInSingleFile=true", "-p:RuntimeFrameworkVersion=10.0.12",
               "-p:RestoreConfigFile="+str(config), "-p:RestoreSources="+str(out/"empty")]
    with (out/"publish.log").open("xb") as log:
        subprocess.run(command, env=env(out, args.packages), cwd=out, stdin=subprocess.DEVNULL, stdout=log,
                       stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW, check=True, timeout=360)
    exe = out/"single/Luma.exe"
    raw = read(exe)
    dll = read(out/"desktop/bin/Release/net10.0-windows/win-x64/Luma.dll")
    archive = read(out/"payload.zip", inventory["hash"])
    need(exe.name == "Luma.exe" and raw.count(dll) == 1 and dll.count(archive) == 1, "Embedded content mismatch")
    pe, = struct.unpack_from("<I", raw, 60)
    need(raw[pe:pe+6] == b"PE\x00\x00\x64\x86" and struct.unpack_from("<H", raw, pe+24+68)[0] == 2,
         "Expected Windows x64 GUI executable")
    need(b"LabProof" not in dll and str(out).encode("utf-16le") not in dll, "Unexpected test build")
    need(check_sources() == (driver, desktop), "Sources changed during build")
    check_packages(args.packages, packages)
    validate_tree(args.payload, files, top_exe=True)
    for n,d in expected.items():
        read(out/n,d)
    distribution = {"Luma.exe":sha(raw), **external}
    validate_tree(out/"single", distribution)
    with (out/"distribution.json").open("x",encoding="utf-8") as f:
        json.dump(distribution, f, sort_keys=True, indent=2)
    receipt.update(distribution=sha(read(out/"distribution.json")), output_count=len(distribution),
                   installed_bytes=sum((out/"single"/n).stat().st_size for n in distribution))
    receipt.update(bytes=len(raw), sha256=sha(raw), dll=sha(dll), inventory=sha(read(out/"inventory.json")),
                   payload=inventory["hash"], payload_bytes=len(archive))
    with (out/"completed.json").open("x", encoding="utf-8") as f:
        json.dump(receipt, f, sort_keys=True, indent=2)
    print(json.dumps(receipt, sort_keys=True))

if __name__ == "__main__":
    main()
