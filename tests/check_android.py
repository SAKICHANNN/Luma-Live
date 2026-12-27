"""Run current offline Android behavior tests with a JDK, no device or media.

The frozen 0.5.0 fixture builder under android-jvm/run.py is used as a
library by cache/run.py. Its original stand-alone mock predates the cache.
"""
from __future__ import annotations

import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
SUITES = ROOT / "tests" / "android-jvm"
BUILD = ROOT / ".build"


def run(output: Path, suite: str, prefix: str, *args: str) -> Path:
    """Use the evidence path printed by this process, even with concurrent runs."""
    log = output / (prefix.rstrip("-") + ".log")
    with log.open("xb") as stream:
        job = subprocess.run(
            [sys.executable, "-I", "-B", "-X", "utf8", SUITES / suite, *args],
            cwd=ROOT,
            stdin=subprocess.DEVNULL,
            stdout=stream,
            stderr=subprocess.STDOUT,
        )
    if job.returncode:
        raise RuntimeError(f"{suite} failed. See {log}")
    rows = log.read_text(encoding="utf-8").splitlines()
    paths = [Path(line.removeprefix("Evidence ")) for line in rows if line.startswith("Evidence ")]
    if len(paths) != 1 or not re.fullmatch(prefix + r"[a-z0-9_]+", paths[0].name):
        raise RuntimeError(f"Unexpected evidence location. See {log}")
    folder = BUILD / paths[0]
    if folder.parent != BUILD or folder.resolve(strict=True) != folder:
        raise RuntimeError(f"Unexpected evidence directory. See {log}")
    return folder


def main() -> None:
    BUILD.mkdir(exist_ok=True)
    if BUILD.resolve() != BUILD:
        raise RuntimeError("Use a local .build directory.")
    output = Path(tempfile.mkdtemp(prefix="android-check-", dir=BUILD))
    print("Logs", output, flush=True)
    legacy = run(output, "cache/run.py", "android-cache-")
    advanced = run(output, "cache/profix_checks.py", "verify-profix-", legacy.name)
    simple = run(output, "simple/run.py", "simple-")
    reports = {}

    def read(path: Path) -> dict:
        data = path.read_bytes()
        reports[path.relative_to(BUILD).as_posix()] = hashlib.sha256(data).hexdigest()
        return json.loads(data)

    cache = read(legacy / "result.json")
    professional = read(advanced / "observed.json")
    basic = read(simple / "result.json")
    if (cache["failures"] or not cache["source_unchanged"]
            or professional["reference_run"] != legacy.name
            or not basic["unchanged"] or basic["total_expected"] != basic["total_passed"]):
        raise RuntimeError("Inconsistent test evidence.")
    counts = {
        "batch_and_cache": cache["unique"],
        "professional": len(professional["observations"]),
        "simple": basic["total_passed"],
    }
    total = sum(counts.values())
    runs = total + cache["executed"] - cache["unique"]
    with (output / "passed.json").open("x", encoding="utf-8") as receipt:
        json.dump(dict(cases=counts, total=total, executions=runs, reports=reports,
                       device=False, real_photos=False), receipt, indent=2)
    print(f"Passed {total} synthetic checks ({runs} executions).")


if __name__ == "__main__":
    main()
