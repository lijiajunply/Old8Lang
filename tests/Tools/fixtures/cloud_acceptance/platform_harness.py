"""platform 档离线模拟的共用夹具：真实临时 bare git + 固定角色 worker + fresh verify。"""
from __future__ import annotations

import hashlib
import json
import os
import shutil
import subprocess
import tempfile
from pathlib import Path

from test_cloud_acceptance import SLUG, Sandbox, workflow_command

ROLES = ("linux", "windows", "macos")
WINDOWS_ENV = {
    "SystemRoot": r"C:\Windows",
    "windir": r"C:\Windows",
    "ComSpec": r"C:\Windows\System32\cmd.exe",
    "TEMP": r"C:\Temp",
    "TMP": r"C:\Temp",
    "USERPROFILE": r"C:\Users\runner",
    "APPDATA": r"C:\Users\runner\AppData\Roaming",
    "LOCALAPPDATA": r"C:\Users\runner\AppData\Local",
    "PATHEXT": ".COM;.EXE;.BAT;.CMD",
}


def sha256_file(path: Path) -> str:
    with open(path, "rb") as handle:
        return hashlib.file_digest(handle, "sha256").hexdigest()


class PlatformSandbox(Sandbox):
    def platform_inputs(self, scenario: str = "good", files: dict[str, str] | None = None) -> dict[str, str]:
        inputs = self.candidate(scenario, files)
        inputs["O8_PROFILE"] = "platform"
        return inputs

    def worker_env(self, inputs: dict[str, str], role: str, **overrides: str) -> dict[str, str]:
        env = self.github({**inputs, "O8_PROFILE": "platform"})
        env["O8_WORKER_ROLE"] = role
        env.pop("PYTHONNET_PYDLL", None)
        if role == "linux":
            env.update(RUNNER_OS="Linux", RUNNER_ARCH="X64", ImageOS="ubuntu24", ImageVersion="synthetic")
        elif role == "windows":
            env.update(RUNNER_OS="Windows", RUNNER_ARCH="X64", ImageOS="win24", ImageVersion="synthetic")
            env.update(WINDOWS_ENV)
        else:
            env.update(RUNNER_OS="macOS", RUNNER_ARCH="ARM64", ImageOS="macos15", ImageVersion="synthetic")
        env.update(overrides)
        return env


def run_command(cwd: Path, subcommand: str, env: dict[str, str]) -> tuple[subprocess.CompletedProcess, dict[str, str]]:
    output = cwd / f"output-{subcommand}"
    output.write_text("", encoding="utf-8")
    result = subprocess.run(
        ["bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", workflow_command(subcommand)],
        cwd=cwd, env={**env, "GITHUB_OUTPUT": str(output)}, capture_output=True, text=True, timeout=180)
    outputs = {}
    for line in output.read_text(encoding="utf-8").splitlines():
        if "=" in line:
            key, value = line.split("=", 1)
            outputs[key] = value
    return result, outputs


def clone_trusted(sandbox: Sandbox, workspace: Path, env: dict[str, str]) -> None:
    sandbox.git(workspace, "clone", "-q", f"https://github.com/{SLUG}.git", "trusted")
    sandbox.git(workspace / "trusted", "checkout", "-q", "--detach", env["O8_WORKFLOW_SHA"])
    sandbox.install_trusted_tools(workspace / "trusted" / "tests" / "Tools")


def clone_candidate(sandbox: Sandbox, workspace: Path, candidate: str) -> None:
    sandbox.git(workspace, "clone", "-q", f"https://github.com/{SLUG}.git", "candidate")
    sandbox.git(workspace / "candidate", "checkout", "-q", "--detach", candidate)


class PlatformRun:
    def __init__(self, sandbox: PlatformSandbox, inputs: dict[str, str], *,
                 env_overrides: dict[str, str] | None = None,
                 worker_env_overrides: dict[str, dict[str, str]] | None = None,
                 skip_roles: tuple[str, ...] = ()):
        self.sandbox = sandbox
        self.inputs = {**inputs, "O8_PROFILE": "platform"}
        self.env_overrides = env_overrides or {}
        self.worker_env_overrides = worker_env_overrides or {}
        self.skip_roles = set(skip_roles)
        self.root = Path(tempfile.mkdtemp(dir=sandbox.root))
        self.workers: dict[str, dict] = {}
        self.validate = None
        self.validate_outputs: dict[str, str] = {}
        self.verify = None
        self.verdict: dict = {}
        self.evidence: Path | None = None

    def base_env(self) -> dict[str, str]:
        return self.sandbox.github(self.inputs, **self.env_overrides)

    def workspace(self, name: str, env: dict[str, str]) -> Path:
        path = self.root / name
        path.mkdir(parents=True, exist_ok=True)
        clone_trusted(self.sandbox, path, env)
        return path

    def execute(self, between=None) -> "PlatformRun":
        env = self.base_env()
        validate_dir = self.workspace("validate", env)
        self.validate, self.validate_outputs = run_command(validate_dir, "preflight", env)
        for role in ROLES:
            if self.validate.returncode != 0 or role in self.skip_roles:
                self.workers[role] = {
                    "result": "skipped" if self.validate.returncode == 0 or role in self.skip_roles else "skipped",
                    "outputs": {}, "context": None, "gate": None, "collect": None, "evidence": None,
                    "artifact_id": "", "artifact_digest": "", "artifact_name": "",
                }
                continue
            worker_env = self.sandbox.worker_env(self.inputs, role, **self.worker_env_overrides.get(role, {}))
            if self.env_overrides:
                worker_env.update({key: value for key, value in self.env_overrides.items() if key.startswith(("RUNNER_", "GITHUB_"))})
            work = self.workspace(f"worker-{role}", worker_env)
            clone_candidate(self.sandbox, work, self.validate_outputs["candidate_sha"])
            context_result, context_outputs = run_command(work, "worker-context", worker_env)
            gate_result, gate_outputs = None, {}
            if context_result.returncode == 0:
                gate_result, gate_outputs = run_command(work, "run", worker_env)
            collect_result, collect_outputs = run_command(work, "collect", worker_env)
            evidence_dir = work / "evidence"
            upload_ok = evidence_dir.is_dir()
            result = "success" if (context_result.returncode == 0 and gate_result is not None
                                   and gate_result.returncode == 0 and collect_result.returncode == 0
                                   and upload_ok) else "failure"
            if context_result.returncode == 0:
                artifact_id = str(71 + ROLES.index(role))
                artifact_digest = hashlib.sha256(f"{role}-{self.validate_outputs['candidate_sha']}".encode()).hexdigest()
            else:
                artifact_id, artifact_digest = "", ""
            name = self.validate_outputs.get(f"artifact_name_platform_{role}", "")
            self.workers[role] = {
                "result": result, "outputs": {**context_outputs, **gate_outputs, **collect_outputs},
                "attempt": context_outputs.get("attempt", ""), "runner_os": context_outputs.get("runner_os", ""),
                "runner_arch": context_outputs.get("runner_arch", ""), "platform": context_outputs.get("platform", ""),
                "python_runtime": context_outputs.get("python_runtime", ""),
                "artifact_name": context_outputs.get("artifact_name", name),
                "artifact_id": artifact_id, "artifact_digest": artifact_digest,
                "context": context_result, "gate": gate_result, "collect": collect_result,
                "evidence": evidence_dir if upload_ok else None,
            }
        return self

    def verify_env(self) -> dict[str, str]:
        env = self.base_env()
        env["O8_VALIDATE_RESULT"] = "success" if self.validate is not None and self.validate.returncode == 0 else "failure"
        env["O8_VALIDATE_ATTEMPT"] = self.validate_outputs.get("attempt", "")
        env["O8_STRICT_RESULT"] = "success"
        env["O8_STRICT_ATTEMPT"] = env.get("GITHUB_RUN_ATTEMPT", "")
        env["O8_MANIFEST_SHA256"] = ""
        env["O8_ARTIFACT_ID"] = ""
        env["O8_ARTIFACT_NAME"] = ""
        env["O8_ARTIFACT_DIGEST"] = ""
        for role in ROLES:
            worker = self.workers.get(role) or {}
            prefix = f"O8_PLATFORM_{role.upper()}_"
            env[prefix + "RESULT"] = worker.get("result", "skipped")
            env[prefix + "ATTEMPT"] = worker.get("attempt", "")
            env[prefix + "RUNNER_OS"] = worker.get("runner_os", "")
            env[prefix + "RUNNER_ARCH"] = worker.get("runner_arch", "")
            env[prefix + "PLATFORM"] = worker.get("platform", "")
            env[prefix + "PYTHON_RUNTIME"] = worker.get("python_runtime", "")
            env[prefix + "MANIFEST_SHA256"] = (worker.get("outputs") or {}).get("manifest_sha256", "")
            env[prefix + "ARTIFACT_ID"] = worker.get("artifact_id", "")
            env[prefix + "ARTIFACT_NAME"] = worker.get("artifact_name", "")
            env[prefix + "ARTIFACT_DIGEST"] = worker.get("artifact_digest", "")
        return env

    def run_verify(self, evidence: Path, env: dict[str, str], between=None) -> tuple[subprocess.CompletedProcess, dict]:
        # A verification (including each resealed mutation) always uses a fresh trusted checkout.
        verify = self.workspace(Path(tempfile.mkdtemp(dir=self.root, prefix="verify-")).name, env)
        evidence_target = verify / "evidence"
        evidence_target.mkdir()
        if evidence.is_dir():
            for child in evidence.iterdir():
                destination = evidence_target / child.name
                if child.is_dir():
                    shutil.copytree(child, destination, symlinks=True)
                else:
                    shutil.copy2(child, destination)
        else:
            evidence_target.rmdir()
        if between:
            between(evidence_target)
        result, _ = run_command(verify, "verify", env)
        verdict_path = verify / "verdict.json"
        verdict = json.loads(verdict_path.read_text(encoding="utf-8")) if verdict_path.is_file() else {}
        return result, verdict

    def verify_platform(self, between=None) -> "PlatformRun":
        evidence_root = self.root / "downloaded"
        if evidence_root.exists():
            shutil.rmtree(evidence_root)
        evidence_root.mkdir()
        for role in ROLES:
            source = (self.workers.get(role) or {}).get("evidence")
            if source is not None and source.is_dir():
                shutil.copytree(source, evidence_root / role, symlinks=True)
        if between:
            between(evidence_root)
        env = self.verify_env()
        self.verify, self.verdict = self.run_verify(evidence_root, env)
        self.evidence = evidence_root
        return self

    def mutated_verify(self, mutate, *, reseal: bool = True, env_mutator=None):
        """在副本上注入反例并重新封装清单，验证内容检查而非仅哈希。"""
        copy_root = Path(tempfile.mkdtemp(dir=self.root, prefix="mutation-"))
        target = copy_root / "evidence"
        shutil.copytree(self.evidence, target, symlinks=True)
        mutate(target)
        if reseal:
            reseal_evidence(target)
        env = self.verify_env()
        if reseal:
            update_manifest_env(env, target)
        if env_mutator:
            env_mutator(env)
        return self.run_verify(target, env)


def reseal_evidence(evidence_root: Path) -> None:
    """Test helper: reseal each platform manifest after content mutation (not hash failure tests)."""
    for role in ROLES:
        directory = evidence_root / role
        if not directory.is_dir():
            continue
        manifest_path = directory / "manifest.json"
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        files = []
        for path in sorted(directory.rglob("*")):
            if path.is_file() and path != manifest_path and not path.is_symlink():
                files.append({"path": path.relative_to(directory).as_posix(), "size": path.stat().st_size,
                              "sha256": sha256_file(path)})
        manifest["files"] = files
        manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def update_manifest_env(env: dict[str, str], evidence_root: Path) -> None:
    for role in ROLES:
        manifest = evidence_root / role / "manifest.json"
        if manifest.is_file():
            env[f"O8_PLATFORM_{role.upper()}_MANIFEST_SHA256"] = sha256_file(manifest)


def approve_gate_review(sandbox: PlatformSandbox, inputs: dict[str, str]) -> dict[str, str]:
    import cloud_acceptance

    digest = cloud_acceptance.gate_changes(
        sandbox.source, sandbox.master, inputs["O8_CANDIDATE_SHA"])["digest"]
    return {**inputs, "O8_GATE_REVIEW_DIGEST": digest}
