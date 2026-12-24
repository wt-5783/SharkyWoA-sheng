#!/usr/bin/env python3
"""Prepare the SM8550Perf sources in a separate build directory.

Retain all EPSS requests, including boost rows. The cached telemetry
records the hardware response separately. Only the diagnostic build
provides the on-demand interrupt status read.
"""
import argparse
import os
import shutil
from pathlib import Path
import subprocess

UPSTREAM_VER = "DriverVer   = 12/21/2026,2.3.4.0"
THERMAL_HEADERS = ("sm8550_thermal_policy.h", "sm8550_thermal_nt.h")


def stage_perf(root: Path, output: Path, diagnostics: bool = False) -> Path:
    output = output.resolve()
    if root.resolve() == output:
        raise ValueError("Use a separate staging directory for SM8550Perf")
    c = Path("src/SM8550Perf.c")
    inf = Path("SM8550Perf.inf")
    source = (root / c).read_text(encoding="utf-8")
    meta = (root / inf).read_text(encoding="utf-8")
    if meta.count(UPSTREAM_VER) != 1:
        raise ValueError("Expected the pinned SM8550Perf 2.3.4.0 sources with thermal profiles")
    (output / c.parent).mkdir(parents=True, exist_ok=True)
    for header in THERMAL_HEADERS:
        shutil.copyfile(root / c.parent / header, output / c.parent / header)
    (output / c).write_bytes(source.encode())
    (output / inf).write_bytes(meta.encode())
    patches = ["boost", "feedback"]
    if diagnostics:
        patches.append("diagnostics")
    for patch in patches:
        diff = Path(__file__).resolve().with_name(f"sm8550perf-{patch}.patch")
        subprocess.run(["git", "-c", "core.autocrlf=false", "apply", "--whitespace=error", diff], cwd=output,
                       env={**os.environ, "GIT_CEILING_DIRECTORIES": str(output.parent)}, check=True)
    final = (output / c).read_text(encoding="utf-8")
    version = "2.3.12.0" if diagnostics else "2.3.11.0"
    if ("#define IOCTL_PERF_GET_EPSS" not in final or
            ("#define IOCTL_PERF_SAMPLE_IRQ" in final) != diagnostics or
            "best_non_turbo" in final or "best_requestable" not in final or
            "if (d > 0 && (((row >> 16) & 7U) == 1U)) continue;" in final or
            f"[SM8550Perf] v{version}" not in final or
            "," + version not in (output / inf).read_text(encoding="utf-8")):
        raise ValueError(f"Incomplete SM8550Perf {version} build inputs")
    return output


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--root", type=Path, default=Path("drivers/SM8550Perf"))
    ap.add_argument("--output", type=Path, required=True)
    ap.add_argument("--diagnostics", action="store_true")
    args = ap.parse_args()
    print(stage_perf(args.root, args.output, args.diagnostics))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
