#!/usr/bin/env python3
"""D2 startup rotation: process-level end-to-end measurements for every CLI entry."""
import json
import os
import platform
import random
import statistics
import subprocess
import sys
import time
from datetime import datetime, timezone
from pathlib import Path

CHANGE = Path(__file__).resolve().parents[1]
ROOT = CHANGE.parents[1]
ART = CHANGE / "artifacts" / "d2"
DIAG = CHANGE / "diagnostics"
APP = ROOT / "Old8Lang.App" / "bin" / "Release" / "net10.0" / "Old8Lang.App.dll"
MIN = DIAG / "Minimal" / "bin" / "Release" / "net10.0" / "Minimal.dll"
TINY = ART / "tiny.old8"
O8C = ART / "tiny.o8c"
DOTNET = "dotnet"

ROUNDS = 7          # round 0 is warmup, excluded from medians
ENV_ROUNDS = 3


def cmd(args, expect, env_extra=None):
    return {"args": args, "expect": expect, "env": env_extra or {}}


def entries():
    return {
        "minimal": cmd([DOTNET, str(MIN)], "minimal-ok"),
        "version": cmd([DOTNET, str(APP), "--version"], "Old8Lang"),
        "syntax": cmd([DOTNET, str(APP), "-s", str(TINY)], "Syntax Test Result"),
        "interpret": cmd([DOTNET, str(APP), "-f", str(TINY)], "3745"),
        "il": cmd([DOTNET, str(APP), "-il", str(TINY)], "3745"),
        "vm": cmd([DOTNET, str(APP), "-vm", str(TINY)], "3745"),
        "execute": cmd([DOTNET, str(APP), "-execute", str(O8C)], "3745"),
    }


def run_one(spec, env_extra=None):
    env = os.environ.copy()
    env.update(spec["env"])
    if env_extra:
        env.update(env_extra)
    sw = time.perf_counter()
    proc = subprocess.run(spec["args"], capture_output=True, text=True, env=env, timeout=120)
    wall_ms = (time.perf_counter() - sw) * 1000.0
    ok = proc.returncode == 0 and spec["expect"] in (proc.stdout + proc.stderr)
    return {
        "wallMs": round(wall_ms, 3),
        "exit": proc.returncode,
        "ok": ok,
        "stdoutTail": proc.stdout.strip().splitlines()[-3:],
        "stderrTail": proc.stderr.strip().splitlines()[-3:],
    }


def summarize(runs, names):
    out = {}
    for name in names:
        vals = [r["wallMs"] for r in runs if r["entry"] == name and r["round"] > 0]
        first = [r["wallMs"] for r in runs if r["entry"] == name and r["round"] == 0]
        out[name] = {
            "rounds": len(vals),
            "medianMs": round(statistics.median(vals), 3),
            "meanMs": round(statistics.mean(vals), 3),
            "minMs": round(min(vals), 3),
            "maxMs": round(max(vals), 3),
            "firstLaunchMs": first[0] if first else None,
        }
    return out


def ensure_bytecode():
    sw = time.perf_counter()
    proc = subprocess.run([DOTNET, str(APP), "-compile", str(TINY), str(O8C)],
                          capture_output=True, text=True, timeout=120)
    return {
        "command": f"dotnet {APP} -compile {TINY} {O8C}",
        "wallMs": round((time.perf_counter() - sw) * 1000.0, 3),
        "exit": proc.returncode,
        "outputTail": proc.stdout.strip().splitlines()[-3:],
    }


def env_variants(seed):
    specs = {
        "syntax-tc0": cmd([DOTNET, str(APP), "-s", str(TINY)], "Syntax Test Result",
                          {"DOTNET_TieredCompilation": "0"}),
        "syntax-r2r0": cmd([DOTNET, str(APP), "-s", str(TINY)], "Syntax Test Result",
                           {"DOTNET_ReadyToRun": "0"}),
        "interpret-tc0": cmd([DOTNET, str(APP), "-f", str(TINY)], "3745",
                             {"DOTNET_TieredCompilation": "0"}),
        "interpret-r2r0": cmd([DOTNET, str(APP), "-f", str(TINY)], "3745",
                              {"DOTNET_ReadyToRun": "0"}),
    }
    names = list(specs)
    runs = []
    for rnd in range(ENV_ROUNDS):
        random.Random(seed + rnd).shuffle(names)
        for name in names:
            res = run_one(specs[name])
            res.update({"entry": name, "round": rnd})
            runs.append(res)
    summary = {}
    for name in specs:
        vals = [r["wallMs"] for r in runs if r["entry"] == name]
        summary[name] = {"medianMs": round(statistics.median(vals), 3),
                         "runs": vals, "allOk": all(r["ok"] for r in runs if r["entry"] == name)}
    return runs, summary


def trace_entry(name, args, expect, env_path):
    spec = cmd([DOTNET, str(APP)] + args, expect)
    env = os.environ.copy()
    env.update({
        "DOTNET_EnableEventPipe": "1",
        "DOTNET_EventPipeOutputPath": str(env_path),
        "DOTNET_EventPipeConfig":
            "Microsoft-Windows-DotNETRuntime:0x40000018:5,Microsoft-DotNETCore-SampleProfiler:0x0:5",
    })
    sw = time.perf_counter()
    proc = subprocess.run(spec["args"], capture_output=True, text=True, env=env, timeout=120)
    wall_ms = (time.perf_counter() - sw) * 1000.0
    summary_path = env_path.with_suffix(".summary.json")
    summary = None
    if env_path.exists():
        trace_tool = DIAG / "bin" / "Release" / "net10.0" / "Diagnostics.dll"
        if trace_tool.exists():
            subprocess.run([DOTNET, str(trace_tool), "trace-summary", str(env_path), str(summary_path)],
                           capture_output=True, text=True, timeout=300)
            if summary_path.exists():
                summary = json.loads(summary_path.read_text())
    return {
        "entry": name,
        "wallMs": round(wall_ms, 3),
        "ok": proc.returncode == 0 and expect in (proc.stdout + proc.stderr),
        "exit": proc.returncode,
        "nettrace": str(env_path),
        "traceBytes": env_path.stat().st_size if env_path.exists() else 0,
        "traceSummary": summary,
    }


def main():
    ART.mkdir(parents=True, exist_ok=True)
    host = {
        "timestampUtc": datetime.now(timezone.utc).isoformat(),
        "dotnet": subprocess.run([DOTNET, "--version"], capture_output=True, text=True).stdout.strip(),
        "os": platform.platform(),
        "machine": platform.machine(),
        "cpu": subprocess.run(["sysctl", "-n", "machdep.cpu.brand_string"],
                              capture_output=True, text=True).stdout.strip(),
        "logicalCpu": os.cpu_count(),
        "python": sys.version.split()[0],
        "app": str(APP),
        "appMtime": datetime.fromtimestamp(APP.stat().st_mtime, timezone.utc).isoformat() if APP.exists() else None,
        "minimal": str(MIN),
        "rounds": ROUNDS,
        "envRounds": ENV_ROUNDS,
        "note": "round 0 is warmup and excluded from medians; entries are shuffled per round",
    }

    compile_info = ensure_bytecode()
    specs = entries()
    names = list(specs)
    runs = []
    for rnd in range(ROUNDS):
        order = names[:]
        random.Random(20261205 + rnd).shuffle(order)
        for name in order:
            res = run_one(specs[name])
            res.update({"entry": name, "round": rnd})
            runs.append(res)

    env_runs, env_summary = env_variants(20261205)
    traces = []
    for name, args, expect in [
        ("minimal-trace", [], None),
        ("syntax-trace", ["-s", str(TINY)], "Syntax Test Result"),
        ("interpret-trace", ["-f", str(TINY)], "3745"),
    ]:
        if name.startswith("minimal"):
            continue
        traces.append(trace_entry(name, args, expect, ART / f"{name}.nettrace"))

    out = {
        "host": host,
        "compile": compile_info,
        "warmupRound": [r for r in runs if r["round"] == 0],
        "runs": runs,
        "summary": summarize(runs, names),
        "envVariants": {"runs": env_runs, "summary": env_summary},
        "startupTraces": traces,
    }
    out_path = ART / "startup-rotation.json"
    out_path.write_text(json.dumps(out, indent=1, ensure_ascii=False))
    print(json.dumps({"wrote": str(out_path), "summary": out["summary"],
                      "env": env_summary, "compileMs": compile_info["wallMs"]}, indent=1, ensure_ascii=False))


if __name__ == "__main__":
    main()
