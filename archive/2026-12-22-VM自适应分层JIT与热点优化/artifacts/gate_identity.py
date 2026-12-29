#!/usr/bin/env python3
"""源码、构建产物与机器环境的身份记录。采样与判定都以这里的摘要关联，避免混用不同版本的样本。

用法：
  gate_identity.py source   --root <仓库> --out <json>                       工作树分类摘要
  gate_identity.py register --builds <json> --label <名称> --dll <dll>
                            --root <源码目录> [--commit <提交>] [--note <文字>]
                            [--default-policy Off|Adaptive|Eager|SharedOsr]  登记一份构建
  gate_identity.py verify   --builds <json> [--root <仓库>]                  复核登记（不符退出 4）
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import platform
import subprocess
import sys
from pathlib import Path

from gate_rules import EXPECTED_VM_POLICY, G1_BASELINE_COMMIT, LEGACY_BASELINE_POLICY, VM_POLICY_MARKERS
from vm_policy_marker import EXPECTED_ASSEMBLY, MetadataError, inspect_assembly

EXIT_MISMATCH = 4
IGNORED_PARTS = {"bin", "obj", ".git"}
VM_DLL_NAME = "Old8Lang.VirtualMachine.dll"
APP_DLL_NAME = "Old8Lang.App.dll"
SAMPLERS = ("isolated_recheck.py", "m4_end_to_end.py", "m5_soak.py", "gate_sampling.py", "gate_identity.py",
            "vm_policy_marker.py")
ENVIRONMENT_PREFIXES = ("DOTNET_", "COMPLUS_", "CORECLR_", "O8")
# 这些变量不影响被测进程的代码生成或调度，记录会让无关差异阻断续跑。
ENVIRONMENT_IGNORED = {
    "DOTNET_CLI_TELEMETRY_OPTOUT", "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE", "DOTNET_NOLOGO", "DOTNET_ROOT",
}


def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def digest(entries: dict[str, str]) -> str:
    return hashlib.sha256(json.dumps(entries, sort_keys=True, ensure_ascii=False).encode()).hexdigest()


def category(name: str) -> str:
    """把仓库内路径归入一类；只有 implementation 与 measurement 的变化会使性能样本失效。"""
    top = name.split("/", 1)[0]
    if name.endswith(".md"):
        return "docs"
    if top == "Old8Lang.Benchmarks" or (top == "changes" and name.rsplit("/", 1)[-1] in SAMPLERS):
        return "measurement"
    if top == "tools" or name.startswith("tests/Tools/") or (top == "changes" and name.endswith(".py")):
        return "tools"
    if top == "tests":
        return "tests"
    if top in ("libs", "apps", "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props") or \
            top.startswith("Old8Lang."):
        return "implementation"
    return "docs"


def list_files(root: Path) -> list[str]:
    """工作树用 git 列出已跟踪与未忽略文件；脱离仓库的源码副本直接遍历，跳过构建输出。"""
    if (root / ".git").exists():
        raw = subprocess.check_output(
            ["git", "-C", str(root), "ls-files", "-co", "--exclude-standard", "-z"],
            env={**os.environ, "GIT_OPTIONAL_LOCKS": "0"})
        names = {os.fsdecode(item) for item in raw.split(b"\0") if item}
    else:
        names = {p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file()}
    return sorted(n for n in names if not IGNORED_PARTS & set(n.split("/")) and (root / n).is_file())


def source_identity(root: Path) -> dict:
    groups: dict[str, dict[str, str]] = {
        "implementation": {}, "measurement": {}, "tools": {}, "tests": {}, "docs": {}}
    for name in list_files(root):
        groups[category(name)][name] = sha256(root / name)
    commit = None
    if (root / ".git").exists():
        commit = subprocess.check_output(["git", "-C", str(root), "rev-parse", "HEAD"], text=True).strip()
    return {
        "root": str(root),
        "commit": commit,
        "digests": {group: digest(files) for group, files in groups.items()},
        "counts": {group: len(files) for group, files in groups.items()},
    }


def dll_hashes(dll: Path) -> dict[str, str]:
    """被测目录里的全部产品程序集，以及决定运行时版本的 runtimeconfig。"""
    names = sorted([*dll.parent.glob("Old8Lang*.dll"), dll.with_suffix(".runtimeconfig.json")])
    return {p.name: sha256(p) for p in names if p.is_file()}


def same_build_identity(first: dict, second: dict) -> bool:
    """两份登记是否指向同一个被测产物；无法核对 VM DLL 指纹时按同一身份处理以 fail closed。"""
    if Path(first.get("dll", "")).resolve() == Path(second.get("dll", "")).resolve():
        return True
    left = first.get("dlls", {}).get(VM_DLL_NAME)
    right = second.get("dlls", {}).get(VM_DLL_NAME)
    if left is None or right is None:
        return True
    return left == right


def read_actual_policy(vm_dll: Path) -> str:
    """从实际 Old8Lang.VirtualMachine.dll 的 PE/CLI 元数据读取默认策略 marker。"""
    result = inspect_assembly(vm_dll)
    if result["assemblyName"] != EXPECTED_ASSEMBLY:
        raise MetadataError(f"程序集名称为 {result['assemblyName']}，应为 {EXPECTED_ASSEMBLY}")
    marker = result["marker"]
    if marker is None:
        return LEGACY_BASELINE_POLICY
    if marker not in VM_POLICY_MARKERS:
        raise MetadataError(f"默认策略 marker 非法：{marker!r}")
    return marker


def verify_source_commit(root: Path, commit: str | None, measurement_only: bool = True) -> list[str]:
    """核对源码目录确实位于指定提交，且只允许测量文件相对该提交有变化。"""
    if not commit:
        return ["缺少提交，无法核对源码目录"]
    if not (root / ".git").exists():
        return [f"{root} 不是 git 工作树，无法核对提交 {commit}"]
    try:
        head = subprocess.check_output(["git", "-C", str(root), "rev-parse", "HEAD"], text=True,
                                       stderr=subprocess.DEVNULL).strip()
        raw = subprocess.check_output(
            ["git", "-C", str(root), "status", "--porcelain", "-z", "--untracked-files=all"],
            env={**os.environ, "GIT_OPTIONAL_LOCKS": "0"})
    except (OSError, subprocess.CalledProcessError) as error:
        return [f"{root} 无法读取 git 状态：{error}"]
    problems = [] if head == commit else [f"{root} 的提交 {head} 与登记 {commit} 不符"]
    if not measurement_only:
        return problems
    entries = [os.fsdecode(item) for item in raw.split(b"\0") if item]
    index = 0
    while index < len(entries):
        entry = entries[index]
        status, _, name = entry[:2], entry[2:3], entry[3:]
        paths = [name]
        if status[:1] in ("R", "C") or status[1:2] in ("R", "C"):
            index += 1
            if index < len(entries):
                paths.append(entries[index])
        for path in paths:
            if path and category(path) != "measurement":
                problems.append(f"旧基线源码目录只允许测量文件与提交不同，包含 {path}")
        index += 1
    return problems


def environment() -> dict:
    def text(*command: str) -> str:
        try:
            return subprocess.run(command, capture_output=True, text=True, timeout=60).stdout.strip()
        except (OSError, subprocess.TimeoutExpired):
            return ""

    power = [line.split() for line in text("pmset", "-g").splitlines() if "lowpowermode" in line or "powermode" in line]
    source = text("pmset", "-g", "batt").splitlines()
    return {
        "cpu": text("sysctl", "-n", "machdep.cpu.brand_string") or platform.processor(),
        "model": text("sysctl", "-n", "hw.model"),
        "os": f"{platform.system()} {platform.release()} {text('sw_vers', '-buildVersion')}".strip(),
        "architecture": platform.machine(),
        "sdk": text("dotnet", "--version"),
        "runtimes": sorted(line.split(" [")[0] for line in text("dotnet", "--list-runtimes").splitlines()),
        "power": {row[0]: row[1] for row in power if len(row) > 1},
        "powerSource": source[0] if source else "",
        "variables": {k: v for k, v in sorted(os.environ.items())
                      if k.upper().startswith(ENVIRONMENT_PREFIXES) and k not in ENVIRONMENT_IGNORED},
    }


def verify_build(label: str, build: dict) -> list[str]:
    """返回登记与磁盘产物之间的差异；空列表表示一致。"""
    dll = Path(build["dll"])
    if not dll.is_file():
        return [f"{label}：找不到 {dll}"]
    actual = dll_hashes(dll)
    names = sorted(set(actual) | set(build.get("dlls", {})))
    problems = [f"{label}：{n} 与登记不符" for n in names if actual.get(n) != build.get("dlls", {}).get(n)]
    vm_dll = dll.parent / VM_DLL_NAME
    if VM_DLL_NAME not in actual or not vm_dll.is_file():
        problems.append(f"{label}：缺少 {VM_DLL_NAME}")
        return problems
    try:
        marker = read_actual_policy(vm_dll)
    except (MetadataError, OSError, ValueError) as error:
        problems.append(f"{label}：{VM_DLL_NAME} 默认策略元数据无效：{error}")
        return problems
    if "vmDefaultPolicy" not in build:
        problems.append(f"{label}：登记缺少从实际 DLL 读取的 vmDefaultPolicy")
    elif build["vmDefaultPolicy"] != marker:
        problems.append(f"{label}：登记的 vmDefaultPolicy={build['vmDefaultPolicy']} 与实际 DLL {marker} 不符")
    expected = EXPECTED_VM_POLICY.get(label)
    if expected is not None and marker != expected:
        problems.append(f"{label}：实际 DLL 默认策略 {marker} 应为 {expected}")
    if "defaultPolicy" in build and build["defaultPolicy"] != marker:
        problems.append(f"{label}：自报 defaultPolicy={build['defaultPolicy']} 与实际 DLL {marker} 不符")
    if label == "baseline":
        if build.get("commit") != G1_BASELINE_COMMIT:
            problems.append(f"{label}：基线提交 {build.get('commit')} 应为 {G1_BASELINE_COMMIT}")
        problems += verify_source_commit(Path(build.get("source", "")), build.get("commit"))
    return problems


def main() -> int:
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)
    source = commands.add_parser("source")
    source.add_argument("--root", type=Path, required=True)
    source.add_argument("--out", type=Path, required=True)
    register = commands.add_parser("register")
    register.add_argument("--builds", type=Path, required=True)
    register.add_argument("--label", required=True)
    register.add_argument("--dll", type=Path, required=True)
    register.add_argument("--root", type=Path, required=True)
    register.add_argument("--commit")
    register.add_argument("--note", default="")
    register.add_argument("--default-policy", default="",
                          help="仅端到端对照构建登记的默认策略（如 SharedOsr）；普通构建留空")
    verify = commands.add_parser("verify")
    verify.add_argument("--builds", type=Path, required=True)
    verify.add_argument("--root", type=Path, help="同时要求 candidate 的实现摘要等于该工作树")
    args = parser.parse_args()

    if args.command == "source":
        result = {**source_identity(args.root.resolve()), "environment": environment()}
        args.out.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps(result["digests"], ensure_ascii=False))
        return 0

    builds = json.loads(args.builds.read_text()) if args.builds.exists() else {}
    if args.command == "register":
        if args.label in builds:
            print(f"{args.label} 已登记，不覆盖；请使用新的登记文件或名称", file=sys.stderr)
            return EXIT_MISMATCH
        root = args.root.resolve()
        identity = source_identity(root)
        if identity["commit"] is None:
            print(f"{root} 不是 git 工作树，无法核对源码提交", file=sys.stderr)
            return EXIT_MISMATCH
        if args.commit is not None and identity["commit"] != args.commit:
            print(f"{root} 的提交 {identity['commit']} 与 --commit {args.commit} 不符", file=sys.stderr)
            return EXIT_MISMATCH
        commit = args.commit or identity["commit"]
        if args.label == "baseline":
            if commit != G1_BASELINE_COMMIT:
                print(f"baseline 必须建立在旧基线提交 {G1_BASELINE_COMMIT}，实际 {commit}", file=sys.stderr)
                return EXIT_MISMATCH
            if problems := verify_source_commit(root, commit):
                print("\n".join(problems), file=sys.stderr)
                return EXIT_MISMATCH
        if args.default_policy and args.default_policy not in VM_POLICY_MARKERS:
            print(f"--default-policy 非法：{args.default_policy}", file=sys.stderr)
            return EXIT_MISMATCH
        dll = args.dll.resolve()
        if not dll.is_file():
            print(f"找不到 {dll}", file=sys.stderr)
            return EXIT_MISMATCH
        vm_dll = dll.parent / VM_DLL_NAME
        if not vm_dll.is_file():
            print(f"缺少 {VM_DLL_NAME}：{vm_dll}", file=sys.stderr)
            return EXIT_MISMATCH
        try:
            marker = read_actual_policy(vm_dll)
        except (MetadataError, OSError, ValueError) as error:
            print(f"{VM_DLL_NAME} 默认策略元数据无效：{error}", file=sys.stderr)
            return EXIT_MISMATCH
        if args.label == "baseline":
            if marker != LEGACY_BASELINE_POLICY:
                print(f"baseline 旧提交不应含新默认策略 marker：{marker}", file=sys.stderr)
                return EXIT_MISMATCH
            if args.default_policy:
                print("baseline 旧提交没有新默认策略 marker，不能声明 --default-policy", file=sys.stderr)
                return EXIT_MISMATCH
        else:
            if marker == LEGACY_BASELINE_POLICY:
                print(f"{VM_DLL_NAME} 缺少默认策略 marker", file=sys.stderr)
                return EXIT_MISMATCH
            expected = EXPECTED_VM_POLICY.get(args.label)
            if expected is not None and marker != expected:
                print(f"{args.label} 构建的实际默认策略是 {marker}，应为 {expected}", file=sys.stderr)
                return EXIT_MISMATCH
            if args.default_policy and args.default_policy != marker:
                print(f"--default-policy {args.default_policy} 与实际 DLL 策略 {marker} 不符", file=sys.stderr)
                return EXIT_MISMATCH
        hashes = dll_hashes(dll)
        if VM_DLL_NAME not in hashes:
            print(f"构建目录缺少 {VM_DLL_NAME}", file=sys.stderr)
            return EXIT_MISMATCH
        entry = {
            "dll": str(dll), "commit": commit, "source": identity["root"],
            "digests": identity["digests"], "note": args.note,
            "dlls": hashes, "vmDefaultPolicy": marker,
        }
        if args.default_policy:
            entry["defaultPolicy"] = args.default_policy
        builds[args.label] = entry
        args.builds.write_text(json.dumps(builds, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps({args.label: {"digests": builds[args.label]["digests"], "vmDefaultPolicy": marker}},
                         ensure_ascii=False))
        return 0

    problems = [problem for label, build in builds.items() for problem in verify_build(label, build)]
    if args.root and "candidate" in builds:
        current = source_identity(args.root.resolve())
        for group in ("implementation", "measurement"):
            if builds["candidate"]["digests"][group] != current["digests"][group]:
                problems.append(f"candidate 的 {group} 摘要与工作树不符")
        if builds["candidate"].get("commit") != current.get("commit"):
            problems.append("candidate 的提交与工作树不符")
    for problem in problems:
        print(problem, file=sys.stderr)
    return EXIT_MISMATCH if problems else 0


if __name__ == "__main__":
    sys.exit(main())
