#!/usr/bin/env python3
"""Optional macOS SDCA diagnostic, separate from and never substituting platform gate evidence."""
from __future__ import annotations
import argparse
import hashlib
import json
import os
import platform
import re
import shutil
import subprocess
import sys
import time
import uuid
import xml.etree.ElementTree as ET
from datetime import datetime, timezone
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
if str(TOOLS) not in sys.path:
    sys.path.append(str(TOOLS))
from cloud_acceptance import resolve, describe_environment, checkout_state
from cloud_acceptance_process import child_environment, run_step

CASE = "API-MOD-272-boundary"
SOURCE_SHA = "734182ed5d54571d5a416958ff2f9071409865065db774f61fbac95568e5dc54"
MODES = {"Interpreter", "Il", "Vm", "VmRoundTrip"}
STDOUT = r"MlModelHandle\ntrue\n"
ASSEMBLY = "Old8Lang.Tests.Conformance"
WRAPPER = "Old8Lang.SdcaDiagnostic"
METHOD = "Old8Lang.SdcaDiagnostic.OriginalSdcaCase.OriginalSdcaBoundary"
NAMESPACE = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
STATE = "DIAGNOSTIC_ONLY_NOT_PLATFORM_ACCEPTANCE"

def sha(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()

def write(path: Path, value: dict) -> None:
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding="utf-8")

def require(condition: bool, reason: str) -> None:
    if not condition:
        raise ValueError(reason)

def utc() -> str:
    return datetime.now(timezone.utc).isoformat()

def inspect_trx(path: Path, started: str, finished: str) -> dict:
    payload = path.read_bytes()
    require(not re.search(rb"<!\s*(?:DOCTYPE|ENTITY)\b", payload, re.I), "TRX DTD/entity")
    root = ET.fromstring(payload)
    require(root.tag == NAMESPACE + "TestRun" and bool(root.get("id")), "invalid TRX run")
    times = root.find(NAMESPACE + "Times")
    require(times is not None, "missing TRX times")
    def instant(value: str) -> datetime:
        return datetime.fromisoformat(value.replace("Z", "+00:00"))
    require(instant(started) <= instant(times.get("start", "")) <= instant(times.get("finish", "")) <= instant(finished),
            "TRX not from this execution window")
    units = root.findall(".//" + NAMESPACE + "UnitTest")
    rows = root.findall(".//" + NAMESPACE + "UnitTestResult")
    require(len(units) == len(rows) == 1, "expected exactly one real wrapper test")
    method = units[0].find(NAMESPACE + "TestMethod")
    require(method is not None and method.get("className", "") + "." + method.get("name", "") == METHOD,
            "wrong TRX test method")
    require(Path(units[0].get("storage", "")).name.lower() == (WRAPPER + ".dll").lower(), "wrong TRX test assembly")
    require(rows[0].get("testId") == units[0].get("id"), "unmatched TRX result")
    result = root.find(NAMESPACE + "ResultSummary")
    require(result is not None, "missing TRX summary")
    counters = result.find(NAMESPACE + "Counters")
    require(counters is not None and counters.get("total") == "1" and counters.get("executed") == "1", "invalid TRX counters")
    require(all(counters.get(k, "0") == "0" for k in ("error", "timeout", "aborted", "notExecuted", "inconclusive", "notRunnable", "disconnected")), "abnormal TRX counter")
    outcome = rows[0].get("outcome")
    require(outcome in ("Passed", "Failed"), "not a terminal real TRX test")
    require(counters.get("passed") == ("1" if outcome == "Passed" else "0") and
            counters.get("failed") == ("1" if outcome == "Failed" else "0"), "TRX counter mismatch")
    require(result.get("outcome") == ("Completed" if outcome == "Passed" else "Failed"), "TRX summary mismatch")
    return {"id": root.get("id"), "outcome": outcome, "sha256": sha(path)}

def inspect_jsonl(path: Path, run_id: str, started: str, finished: str) -> list[dict]:
    rows = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines()]
    require(len(rows) == 4 and {r.get("mode") for r in rows} == MODES, "expected four unique modes")
    for row in rows:
        require(row.get("caseId") == CASE and row.get("runId") == run_id and row.get("scenarioIds") == ["API-MOD-272:boundary"] and row.get("apiIds") == ["API-MOD-272"], "wrong case/run/scenario")
        stamp = datetime.fromisoformat(row["timestampUtc"].replace("Z", "+00:00"))
        require(datetime.fromisoformat(started) <= stamp <= datetime.fromisoformat(finished), "stale JSONL")
        require(row.get("policy") == "FullRegression" and not any(row.get(k) for k in ("knownDefectLink", "awaitingDefect", "openQuestion")), "mode waiver/changed policy")
        require(type(row.get("durationMs")) is int and row["durationMs"] >= 0, "invalid mode timing")
    require(len({r.get("catalogVersion") for r in rows}) == 1 and bool(rows[0].get("catalogVersion")), "catalog identity mismatch")
    return rows

def verdict(rows: list[dict], trx: dict, test_exit: int) -> tuple[bool, list[str]]:
    problems = []
    for row in rows:
        assertions = row.get("assertions", [])
        by_id = {a.get("assertionId"): a for a in assertions}
        if not (row.get("modePassed") is True and row.get("modeOutcome") == "Passed" and
                row.get("caseOutcome") == "Passed" and row.get("executionStatus") == "Succeeded" and
                row.get("actualStage") == "Observe" and row.get("postconditionsPassed") is True and
                row.get("failureReasons") == [] and row.get("crossModeDiscrepancies") == [] and
                len(assertions) == len(by_id) == 3 and set(by_id) == {"cleanup", "status", "stdout"} and
                all(a.get("status") == "Passed" for a in assertions) and
                by_id["cleanup"].get("stage") == "Cleanup" and by_id["status"].get("stage") == "Execute" and
                by_id["stdout"].get("stage") == "Observe" and
                by_id["status"].get("expected") == by_id["status"].get("actual") == "Succeeded" and
                by_id["stdout"].get("expected") == by_id["stdout"].get("actual") == STDOUT and
                row["durationMs"] < 60000):
            problems.append(f"{row.get('mode')}: original 60s mode/status/output/cleanup condition not met")
    if trx.get("outcome") != "Passed" or test_exit != 0:
        problems.append("actual TRX/test command did not pass")
    return not problems, problems

def safe_path_under(root: Path, path: Path) -> None:
    relative = path.relative_to(root)
    current = root
    require(not current.is_symlink(), "symlink candidate root")
    for part in relative.parts:
        current = current / part
        require(not current.is_symlink(), "symlink in candidate path")


def sdk_paths(candidate: Path) -> tuple[Path, Path]:
    version = subprocess.check_output(["dotnet", "--version"], cwd=candidate, text=True, timeout=20).strip()
    listed = subprocess.check_output(["dotnet", "--list-sdks"], cwd=candidate, text=True, timeout=20)
    hits = re.findall(r"^" + re.escape(version) + r" \[(.+)\]$", listed, re.M)
    require(len(hits) == 1, "cannot identify existing SDK")
    sdk = Path(hits[0]) / version
    # xUnit 2.9.3 core references the legacy System.Runtime contract. The installed
    # netstandard2.1 reference pack provides that compatibility facade without CS1701.
    # The wrapper reflects into the already-built net10 test assembly at runtime.
    ref = sdk.parent.parent / "packs" / "NETStandard.Library.Ref" / "2.1.0" / "ref" / "netstandard2.1"
    require((sdk / "Roslyn/bincore/csc.dll").is_file() and (ref / "System.Runtime.dll").is_file(), "existing target SDK/ref pack missing")
    return sdk, ref

def execute(args: argparse.Namespace) -> int:
    candidate, evidence = Path(args.candidate).resolve(), Path(args.evidence).resolve()
    require(not evidence.exists(), "evidence already exists (no repeat or mixing)")
    evidence.mkdir(parents=True)
    result = {"schemaVersion": 1, "scope": STATE, "status": "BLOCKED", "caseId": CASE,
              "timeoutMs": 60000, "platformGateOverride": False, "startedAt": utc(), "commands": []}
    rc = 2
    try:
        require(platform.system() == "Darwin", "requires real macOS")
        require(not any(k.startswith(("DOTNET_ThreadPool", "DOTNET_PROCESSOR_COUNT", "COMPlus_")) for k in os.environ), "non-default CPU/thread setting")
        before = checkout_state(candidate)
        if args.local:
            require(not os.getenv("GITHUB_ACTIONS"), "local mode forbidden under GitHub Actions")
            require(before["head"] == args.candidate_sha, "wrong local candidate")
            result["identity"] = {"candidateSha": before["head"], "runnerEnvironment": "local-diagnostic-only", "runId": "local-" + uuid.uuid4().hex}
            # Record the exact dirty candidate (local trial only), never label as cloud acceptance.
            diff = subprocess.check_output(["git", "-C", str(candidate), "diff", "--binary", "HEAD"])
            result["localTrackedPatchSha256"] = hashlib.sha256(diff).hexdigest()
        else:
            request, review = resolve(dict(os.environ))
            require(request.profile == "platform" and request.role == "macos", "wrong trusted worker/profile")
            require(before == {"head": request.candidate, "shallow": False, "trackedChanges": []}, "candidate identity/dirty checkout")
            result["identity"] = request.identity()
            result["gateReview"] = review
            require(args.platform_evidence is not None, "missing same-worker original platform evidence")
            normal = Path(args.platform_evidence).resolve()
            require(normal != evidence and normal not in evidence.parents and evidence not in normal.parents,
                    "diagnostic evidence must be independent")
            normal_manifest = json.loads((normal / "manifest.json").read_text(encoding="utf-8"))
            require(normal_manifest.get("status") == "complete", "normal gate evidence not complete")
            normal_entries = {entry["path"]: entry for entry in normal_manifest["files"]}
            require(len(normal_entries) == len(normal_manifest["files"]), "duplicate original manifest path")
            for name in ("context.json", "execution.json"):
                p = normal / name
                require(not p.is_symlink() and name in normal_entries and normal_entries[name]["sha256"] == sha(p),
                        "normal manifest integrity mismatch")
            context = json.loads((normal / "context.json").read_text(encoding="utf-8"))
            execution = json.loads((normal / "execution.json").read_text(encoding="utf-8"))
            require(context["identity"] == request.identity(), "normal gate identity mismatch")
            steps = [step for step in execution["steps"] if step["name"] == "platform-gate"]
            require(len(steps) == 1 and steps[0]["finishedAt"] and type(steps[0]["exitCode"]) is int,
                    "original gate did not finish; do not rebuild or retry")
            result["originalPlatformGate"] = {"exitCode": execution["exitCode"],
                                              "stepExitCode": steps[0]["exitCode"],
                                              "contextSha256": sha(normal / "context.json"),
                                              "executionSha256": sha(normal / "execution.json"),
                                              "manifestSha256": sha(normal / "manifest.json")}
        result["environment"] = describe_environment(dict(os.environ))
        result["checkoutBefore"] = before
        untracked_before = subprocess.check_output(["git", "-C", str(candidate), "ls-files", "--others", "--exclude-standard", "-z"])
        require(args.local or not untracked_before, "untracked candidate content")
        result["untrackedListingSha256"] = hashlib.sha256(untracked_before).hexdigest()
        run_id = "sdca-" + str(result["identity"]["runId"]) + "-" + str(result["identity"].get("runAttempt", "1"))
        result["diagnosticRunId"] = run_id
        existing = candidate / "tests/Old8Lang.Tests.Conformance/bin/Release/net10.0"
        safe_path_under(candidate, existing)
        original = existing / (ASSEMBLY + ".dll")
        require(original.is_file() and not original.is_symlink(), "existing Release build absent (no rebuild)")
        originals = {p.name: sha(p) for p in existing.glob("*.dll") if p.is_file() and not p.is_symlink()}
        result["buildAssemblySha256"] = originals[original.name]
        result["releaseDlls"] = originals
        require(not any(p.is_symlink() or not (p.is_file() or p.is_dir()) for p in existing.rglob("*")),
                "unsafe release tree entry")
        work = candidate / "tests/artifacts" / run_id
        safe_path_under(candidate, work)
        require(not work.exists(), "diagnostic workdir already exists")
        work.mkdir(parents=True)
        dlls = work / "bin"
        # Copy existing build once to an isolated directory, preserving original binaries.
        shutil.copytree(existing, dlls)
        require(all(sha(dlls / name) == digest for name, digest in originals.items()), "copy mismatch")
        sdk, ref = sdk_paths(candidate)
        env = child_environment(dict(os.environ), role="macos", profile="platform")
        env.update(O8_CONFORMANCE_RUN_ID=run_id, O8_CONFORMANCE_EVIDENCE_FILE=str(evidence / "modes.jsonl"),
                   O8_SDCA_METADATA=str(evidence / "case.json"), O8_TEST_ARTIFACTS_ROOT=str(work / "test-artifacts"),
                   DOTNET_CLI_TELEMETRY_OPTOUT="1")
        for suffix in (".deps.json", ".runtimeconfig.json"):
            shutil.copyfile(dlls / (ASSEMBLY + suffix), dlls / (WRAPPER + suffix))
        wrapper = dlls / (WRAPPER + ".dll")
        require(not wrapper.exists(), "unexpected pre-existing wrapper")
        compile_command = ["dotnet", str(sdk / "Roslyn/bincore/csc.dll"), "-nologo", "-target:library", "-out:" + str(wrapper),
                           *["-r:" + str(p) for p in sorted(ref.glob("*.dll"))],
                           *["-r:" + str(dlls / f) for f in ("xunit.core.dll",)],
                           str(TOOLS / "macos_sdca_diagnostic.cs")]
        result["wrapperSourceSha256"] = sha(TOOLS / "macos_sdca_diagnostic.cs")
        result["compileExitCode"] = run_step(compile_command, work, env, evidence / "compile.log", time.monotonic() + 45)
        require(result["compileExitCode"] == 0 and wrapper.is_file(), "wrapper compilation failed")
        require_clean_compilation(evidence / "compile.log")
        result["wrapperAssemblySha256"] = sha(wrapper)
        arch = {"arm64": "ARM64", "x86_64": "X64"}.get(platform.machine())
        require(arch is not None, "unsupported native macOS architecture")
        command = ["dotnet", "vstest", str(wrapper), "/Platform:" + arch, "/Framework:net10.0",
                   "/TestAdapterPath:" + str(dlls), "/Tests:OriginalSdcaBoundary",
                   "/Logger:trx;LogFileName=target.trx", "/ResultsDirectory:" + str(evidence)]
        started = utc()
        test_exit = run_step(command, work, env, evidence / "test.log", time.monotonic() + 285)
        finished = utc()
        result.update(testExitCode=test_exit, testStartedAt=started, testFinishedAt=finished)
        result["commands"] = [["csc", "wrapper-only", "existing Release references"], command]
        require(checkout_state(candidate) == before and subprocess.check_output(
            ["git", "-C", str(candidate), "ls-files", "--others", "--exclude-standard", "-z"]) == untracked_before,
            "candidate changed")
        if not args.local:
            require(all(sha(normal / f) == result["originalPlatformGate"][k] for f, k in
                        (("context.json", "contextSha256"), ("execution.json", "executionSha256"), ("manifest.json", "manifestSha256"))),
                    "original normal platform evidence changed")
        require(all(sha(existing / name) == digest and sha(dlls / name) == digest for name, digest in originals.items()), "release build changed")
        metadata = json.loads((evidence / "case.json").read_text())
        require(metadata["caseId"] == CASE and metadata["sourceSha256"] == SOURCE_SHA and metadata["timeoutMs"] == 60000 and
                set(metadata["modes"]) == MODES and metadata["policy"] == "FullRegression" and
                metadata["expectedStdout"] == "MlModelHandle\ntrue\n" and metadata["assemblySha256"] == result["buildAssemblySha256"],
                "actual executed contract metadata mismatch")
        require(metadata["logicalProcessorCount"] == os.cpu_count(), "process logical CPU count mismatch")
        trx = inspect_trx(evidence / "target.trx", started, finished)
        rows = inspect_jsonl(evidence / "modes.jsonl", run_id, started, finished)
        # Strictly independent diagnostic, never modify the original platform run/summary/TRX/verdict.
        passed, problems = verdict(rows, trx, test_exit)
        result.update(status="DIAGNOSTIC_PASS" if passed else "DIAGNOSTIC_FAILED", trx=trx, modeEvidence=rows,
                      diagnosticProblems=problems, actualCase=metadata)
        rc = 0 if passed else 1
    except Exception as exc:
        result.update(status="DIAGNOSTIC_BLOCKED", reason=str(exc))
    finally:
        result.update(finishedAt=utc(), exitCode=rc)
        write(evidence / "diagnostic.json", result)
        file_manifest = [{"path": p.name, "size": p.stat().st_size, "sha256": sha(p)} for p in sorted(evidence.iterdir())
                         if p.is_file() and not p.is_symlink()]
        write(evidence / "manifest.json", {"scope": STATE, "files": file_manifest})
        print(f"{result['status']} diagnostic-only, platform gate unchanged; manifest SHA-256={sha(evidence / 'manifest.json')}", flush=True)
    return rc

def require_clean_compilation(log: Path) -> None:
    # csc is invoked with -nologo and emits no output on a clean build.
    # Reject any diagnostics, including localized warnings, without suppression.
    require(log.is_file() and not log.is_symlink() and log.stat().st_size == 0,
            "wrapper compilation emitted diagnostics; refusing diagnostic PASS")


def canonical_artifact_root(path: Path) -> Path:
    """Reject root/ancestor aliases, including macOS /var and /tmp; use /private/var or /private/tmp."""
    absolute = path if path.is_absolute() else Path.cwd() / path
    require(".." not in absolute.parts, "artifact path parent traversal")
    root = Path(absolute.anchor)
    safe_path_under(root, absolute)
    require(absolute.is_dir() and absolute.resolve(strict=True) == absolute, "artifact root is not canonical")
    return absolute


def verify_existing(evidence: Path, expected_manifest: str, candidate_sha: str) -> dict:
    """Read-only validation of a downloaded diagnostic artifact (never a platform verdict)."""
    evidence = canonical_artifact_root(evidence)
    manifest = evidence / "manifest.json"
    require(not manifest.is_symlink() and sha(manifest) == expected_manifest, "manifest digest mismatch")
    content = json.loads(manifest.read_text(encoding="utf-8"))
    require(content.get("scope") == STATE, "not a diagnostic manifest")
    declared = content["files"]
    names = {r["path"] for r in declared}
    require(len(names) == len(declared) and all(Path(n).name == n and n != "manifest.json" for n in names), "unsafe manifest paths")
    actual = {p.name for p in evidence.iterdir() if p.name != "manifest.json"}
    require(names == actual, "missing/extra artifact files")
    for record in declared:
        path = evidence / record["path"]
        require(path.is_file() and not path.is_symlink() and path.stat().st_size == record["size"] and sha(path) == record["sha256"],
                "artifact hash mismatch")
    require_clean_compilation(evidence / "compile.log")
    result = json.loads((evidence / "diagnostic.json").read_text(encoding="utf-8"))
    require(result.get("scope") == STATE and result.get("platformGateOverride") is False and
            result["identity"]["candidateSha"] == candidate_sha, "wrong candidate/scope")
    require(result.get("status") in ("DIAGNOSTIC_PASS", "DIAGNOSTIC_FAILED"), "diagnostic did not complete")
    metadata = json.loads((evidence / "case.json").read_text(encoding="utf-8"))
    require(metadata.get("caseId") == CASE and metadata.get("sourceSha256") == SOURCE_SHA and metadata.get("timeoutMs") == 60000 and
            metadata.get("policy") == "FullRegression" and set(metadata.get("modes", [])) == MODES and
            metadata.get("expectedStdout") == "MlModelHandle\ntrue\n" and metadata.get("assemblySha256") == result.get("buildAssemblySha256"),
            "case metadata mismatch")
    trx = inspect_trx(evidence / "target.trx", result["testStartedAt"], result["testFinishedAt"])
    rows = inspect_jsonl(evidence / "modes.jsonl", result["diagnosticRunId"], result["testStartedAt"], result["testFinishedAt"])
    passed, problems = verdict(rows, trx, result["testExitCode"])
    require(result["status"] == ("DIAGNOSTIC_PASS" if passed else "DIAGNOSTIC_FAILED") and result["trx"] == trx and
            result["modeEvidence"] == rows and result["actualCase"] == metadata, "reported verdict differs from raw evidence")
    canonical_artifact_root(evidence)
    return {"scope": STATE, "status": result["status"], "diagnosticProblems": problems, "candidateSha": candidate_sha,
            "platformGateOverride": False, "runnerEnvironment": result["identity"].get("runnerEnvironment", "github-worker"),
            "modeDurationsMs": {r["mode"]: r["durationMs"] for r in rows}}

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--candidate")
    parser.add_argument("--evidence", required=True)
    parser.add_argument("--local", action="store_true")
    parser.add_argument("--candidate-sha")
    parser.add_argument("--platform-evidence")
    parser.add_argument("--verify-manifest-sha", help="read-only verify existing artifact; requires expected candidate SHA")
    parsed = parser.parse_args()
    if parsed.verify_manifest_sha:
        require(bool(parsed.candidate_sha), "verify needs candidate SHA")
        checked = verify_existing(Path(parsed.evidence), parsed.verify_manifest_sha, parsed.candidate_sha)
        print(json.dumps(checked, ensure_ascii=False))
        sys.exit(0 if checked["status"] == "DIAGNOSTIC_PASS" else 1)
    require(bool(parsed.candidate), "execute needs candidate checkout")
    sys.exit(execute(parsed))
