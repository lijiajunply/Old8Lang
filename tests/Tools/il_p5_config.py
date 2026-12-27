#!/usr/bin/env python3
"""正式验收配置：由维护者显式决定，工具只校验和对账，不提供默认值，也不替任何人选择 SDK 或 P0 策略。

没有配置、配置未决定，或实际环境与配置不符时，在写入执行意图之前就阻断。SDK 版本、工具身份和 global.json
都在真正构建的目录中实际查询，不采用调用者当前目录的结果，也不接受手工填写的版本代替查询。

  check   校验一份配置；入库的 il_p5_formal_config.json 是未决定的模板，必然被拒绝
  probe   在指定目录查询并打印事实，供维护者填写配置；不写文件，也不给出建议

配置中的决定人与依据由填写者提供，工具无法核实其真伪；它只保证同一次验收自始至终使用同一份配置。
"""
from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from pathlib import Path

sys.dont_write_bytecode = True
import il_p5_build as build  # noqa: E402
import il_p5_common as common  # noqa: E402
from il_p5_common import EvidenceError  # noqa: E402

SCHEMA = "o8.il-p5.formal-config/1"
TEMPLATE = Path(__file__).resolve().with_name("il_p5_formal_config.json")
# 目前唯一实现的策略：P0 源码逐 blob 等于 P0_COMMIT，且与候选使用同一命令、零警告完整构建。
P0_STRATEGY = "exact-source-zero-warning"
# 已有实测证据表明原样 P0 无法零警告构建的 SDK。不屏蔽警告、不改 P0，因此直接阻断。
UNREACHABLE_P0 = {
    "10.0.100": "原样 P0 的 Old8Lang.Benchmarks/AstLegacyExtensions.cs 报 CA1708（既有 SDK10 矩阵实测），不能零警告构建",
}
SHAPE = {
    "": {"schema", "status", "decision", "candidate", "evidence", "lock", "sdk", "p0", "tools", "nuget", "environment"},
    "decision": {"by", "reference", "date"}, "candidate": {"sha", "tree"}, "evidence": {"runId", "directory"},
    "sdk": {"version", "sha256", "globalJson"}, "p0": {"commit", "strategy"}, "tools": {"dotnet", "python3"},
    "nuget": {"configFile", "packageRoot"},
}
ENVIRONMENT = set(common.INHERITED) - {"RestoreConfigFile"}
SDK_FILES = ("dotnet.dll", ".version", "MSBuild.dll", "Microsoft.Common.CurrentVersion.targets", "NuGet.Build.Tasks.dll",
             "Roslyn/bincore/csc.dll", "Roslyn/bincore/Microsoft.CodeAnalysis.CSharp.dll",
             "Sdks/Microsoft.NET.Sdk/analyzers/Microsoft.CodeAnalysis.NetAnalyzers.dll")
SHA256 = re.compile(r"[0-9a-f]{64}")
SDK_LINE = re.compile(r"^(\S+) \[(.+)\]$", re.M)
PACKAGE_ROOT = re.compile(r"<NuGetPackageRoot\b[^>]*>([^<]*)</NuGetPackageRoot>")


def _absolute(value: object) -> bool:
    return isinstance(value, str) and value.startswith("/") and os.path.normpath(value) == (value.rstrip("/") or "/")


def _package_root(value: object) -> bool:
    """HintPath 直接拼接该值，缺少末尾斜杠会指向不存在的文件。"""
    return _absolute(value) and str(value).endswith("/") and not str(value).endswith("//")


def _file(value: object) -> bool:
    return isinstance(value, dict) and set(value) == {"path", "sha256"} and _absolute(value["path"]) and \
        SHA256.fullmatch(str(value["sha256"])) is not None


def shape_problems(data: dict) -> list[str]:
    """逐字段校验；缺字段、多字段、空值和默认值都不接受。"""
    problems = []
    for section, keys in SHAPE.items():
        value = data.get(section) if section else data
        if not isinstance(value, dict) or set(value) != keys:
            problems.append(f"配置字段不符: {section or '顶层'}")
    if problems:
        return problems
    checks = {
        "schema": data["schema"] == SCHEMA,
        "decision": all(isinstance(v, str) and v.strip() for v in data["decision"].values()),
        "candidate": all(common.SHA1.fullmatch(str(v)) for v in data["candidate"].values()),
        "evidence": bool(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]{0,80}", str(data["evidence"]["runId"]))) and
        _absolute(data["evidence"]["directory"]),
        "lock": _absolute(data["lock"]),
        "sdk.version": bool(re.fullmatch(r"\d+\.\d+\.\d{3}(?:-[\w.]+)?", str(data["sdk"]["version"]))),
        "sdk.sha256": bool(SHA256.fullmatch(str(data["sdk"]["sha256"]))),
        "sdk.globalJson": data["sdk"]["globalJson"] is None or _file(data["sdk"]["globalJson"]),
        "p0.commit": data["p0"]["commit"] == build.P0_COMMIT,
        "p0.strategy": data["p0"]["strategy"] == P0_STRATEGY,
        "tools": all(_file(value) for value in data["tools"].values()),
        "nuget.configFile": _file(data["nuget"]["configFile"]),
        "nuget.packageRoot": _package_root(data["nuget"]["packageRoot"]),
    }
    problems += [f"配置无效: {name}" for name, ok in checks.items() if not ok]
    environment = data["environment"]
    if not isinstance(environment, dict) or not all(isinstance(value, str) for value in environment.values()):
        return [*problems, "配置无效: environment"]
    problems += [f"环境变量不允许: {name}" for name in sorted(environment.keys() - ENVIRONMENT)]
    problems += [f"缺少环境变量: {name}" for name in ("PATH", "HOME") if not environment.get(name)]
    if not all(_absolute(part) for part in environment.get("PATH", "").split(":")):
        problems.append("PATH 只能包含绝对路径")
    if "NUGET_PACKAGES" in environment and environment["NUGET_PACKAGES"] != data["nuget"]["packageRoot"]:
        problems.append("NUGET_PACKAGES 须不设置，或与以斜杠结尾的 nuget.packageRoot 完全相同")
    return problems


@dataclass(frozen=True)
class FormalConfig:
    sha256: str
    data: dict

    @property
    def environment(self) -> dict[str, str]:
        """子进程环境的唯一来源，不读取调用者的环境变量。RestoreConfigFile 使嵌套的 dotnet 命令也只用离线源。"""
        return self.data["environment"] | {"RestoreConfigFile": self.data["nuget"]["configFile"]["path"]}

    def environment_record(self, extra: dict[str, str] | None = None) -> dict:
        return common.child_environment(self.environment, extra)[1]

    def argv(self, command: list[str]) -> list[str]:
        """把逻辑命令中的工具名换成选定工具的绝对路径。"""
        tool = self.data["tools"].get(command[0])
        if tool is None:
            raise EvidenceError(f"命令使用了配置之外的工具: {command[0]}")
        return [tool["path"], *command[1:]]

    def run(self, label: str, command: list[str], cwd: Path, out: Path, extra: dict[str, str] | None = None) -> dict:
        return common.run_logged(label, command, cwd, out, extra, source=self.environment, argv=self.argv(command))

    def step_problems(self, step: dict, extra: dict[str, str] | None = None) -> list[str]:
        """一条已执行命令是否确实使用了选定的工具与环境。"""
        problems = [] if step.get("executed") == self.argv(step["command"]) else [f"实际执行的工具不符: {step.get('executed', [])[:1]}"]
        if step.get("effectiveEnvironment") != self.environment_record(extra):
            problems.append("实际环境变量与正式配置不符")
        return problems

    def bind(self, candidate: dict, run_id: str, out: Path, lock: Path | None = None) -> None:
        """配置只对一个候选、一个运行标识和一个证据目录有效；换目录重测须有新的决定。"""
        if self.data["candidate"] != candidate or self.data["evidence"]["runId"] != run_id:
            raise EvidenceError("正式配置属于其他候选或运行标识")
        if self.data["evidence"]["directory"] != str(out):
            raise EvidenceError("证据目录与正式配置不符，不能换目录重新执行")
        if lock is not None and self.data["lock"] != str(lock):
            raise EvidenceError("共享锁与正式配置不符")


def load(path: Path | None) -> FormalConfig:
    if path is None:
        raise EvidenceError("NEEDS_DECISION：没有提供正式配置；SDK 与 P0 策略须由维护者书面决定")
    if path.is_symlink() or not path.is_file():
        raise EvidenceError(f"正式配置不存在或是符号链接: {path}")
    data = common.load_json(path)
    if data.get("status") != "DECIDED":
        raise EvidenceError(f"NEEDS_DECISION：正式配置尚未决定: {data.get('status')}")
    if problems := shape_problems(data):
        raise EvidenceError("; ".join(problems[:8]))
    if reason := UNREACHABLE_P0.get(data["sdk"]["version"]):
        raise EvidenceError(f"BLOCKED_P0：SDK {data['sdk']['version']} 与策略 {P0_STRATEGY} 不能同时满足：{reason}")
    config = FormalConfig(common.sha256_file(path), data)
    if problems := nuget_problems(config):
        raise EvidenceError("; ".join(problems))
    return config


def nuget_problems(config: FormalConfig) -> list[str]:
    """NuGet 配置必须只含本机目录源，避免还原时访问网络。"""
    item = config.data["nuget"]["configFile"]
    if common.sha256_file(Path(item["path"])) != item["sha256"]:
        return ["NuGet 配置文件与正式配置记录的摘要不符"]
    try:
        root = ET.fromstring(Path(item["path"]).read_bytes())
    except ET.ParseError as exc:
        return [f"NuGet 配置无法解析: {exc}"]
    sources = root.findall("./packageSources/*")
    locations = [node.get("value", "") for node in sources if node.tag == "add"]
    if not sources or sources[0].tag != "clear" or not locations or not all(_absolute(v) and Path(v).is_dir() for v in locations):
        return ["NuGet 配置须先清空来源，再只列出存在的本机目录"]
    return []


def nearest_global_json(cwd: Path) -> dict | None:
    """与 dotnet 相同：从工作目录逐级向上取第一个 global.json。"""
    for directory in (cwd, *cwd.parents):
        path = directory / "global.json"
        if os.path.lexists(path):
            return {"path": str(path), "sha256": common.sha256_file(path)}
    return None


def query(dotnet: str, argument: str, cwd: Path, environment: dict[str, str]) -> str:
    completed = subprocess.run([dotnet, argument], cwd=cwd, env=environment, stdin=subprocess.DEVNULL, capture_output=True, text=True)
    if completed.returncode != 0 or not completed.stdout.strip():
        raise EvidenceError(f"dotnet {argument} 在 {cwd} 中失败: {completed.stderr.strip()[:200]}")
    return completed.stdout.strip()


def toolchain(dotnet: str, source: dict[str, str], cwd: Path) -> dict:
    """在 cwd 中实际查询 SDK 选择结果与工具身份；全部为观察到的事实，不含配置中的期望值。"""
    cwd = cwd.resolve()
    environment, _ = common.child_environment(source)
    version = query(dotnet, "--version", cwd, environment)
    located = [match[2] for match in SDK_LINE.finditer(query(dotnet, "--list-sdks", cwd, environment)) if match[1] == version]
    if len(located) != 1:
        raise EvidenceError(f"无法唯一定位 SDK {version}: {located}")
    sdk = Path(located[0]) / version
    tools = {}
    for name in ("dotnet", "python3"):
        # 嵌套脚本按 PATH 查找工具，因此记录 PATH 实际命中的文件，而不是配置写明的路径。
        found = shutil.which(name, path=source.get("PATH", ""))
        if found is None:
            raise EvidenceError(f"PATH 中没有 {name}")
        tools[name] = {"path": found, "sha256": common.sha256_file(Path(found).resolve())}
    return {
        "cwd": str(cwd), "globalJson": nearest_global_json(cwd), "sdkVersion": version, "sdkPath": str(sdk),
        "sdkSha256": common.sha256_bytes("".join(f"{name}\0{common.sha256_file(sdk / name)}\n" for name in SDK_FILES).encode()),
        "runtimesSha256": common.sha256_bytes(query(dotnet, "--list-runtimes", cwd, environment).encode()), "tools": tools,
        "pathSha256": common.sha256_bytes(source.get("PATH", "").encode())}


def toolchain_problems(config: FormalConfig, record: object, cwd: Path) -> list[str]:
    """把一次实际查询与正式配置逐项对账。"""
    if not isinstance(record, dict):
        return ["没有实际工具链记录"]
    sdk = config.data["sdk"]
    expected = {"cwd": str(cwd.resolve()), "globalJson": sdk["globalJson"], "sdkVersion": sdk["version"], "sdkSha256": sdk["sha256"],
                "tools": config.data["tools"], "pathSha256": common.sha256_bytes(config.environment["PATH"].encode())}
    return [f"工具链 {key} 为 {record.get(key)!r}，正式配置要求 {value!r}" for key, value in expected.items() if record.get(key) != value]


def same_toolchain(left: dict, right: dict) -> bool:
    """除工作目录外完全相同；候选与 P0 必须满足。"""
    return {k: v for k, v in left.items() if k != "cwd"} == {k: v for k, v in right.items() if k != "cwd"}


def observe(config: FormalConfig, cwd: Path) -> dict:
    return toolchain(config.data["tools"]["dotnet"]["path"], config.environment, cwd)


def require_toolchain(config: FormalConfig, cwd: Path) -> dict:
    record = observe(config, cwd)
    if problems := toolchain_problems(config, record, cwd):
        raise EvidenceError(f"BLOCKED_TOOLCHAIN：{'; '.join(problems[:4])}")
    return record


def restore_identity(root: Path) -> dict:
    """从构建实际生成的 props 与 assets 读取 NuGet 根目录、配置文件和来源。"""
    record: dict[str, set] = {key: set() for key in ("packageRoots", "packageFolders", "configFiles", "sources")}
    props = assets = 0
    for directory in build.outputs(root):
        if Path(directory).name != "obj":
            continue
        for path in sorted((root / directory).glob("*.nuget.g.props")):
            props += 1
            record["packageRoots"] |= set(PACKAGE_ROOT.findall(path.read_text(encoding="utf-8-sig"))) or {""}
        path = root / directory / "project.assets.json"
        if path.is_file():
            assets += 1
            value = json.loads(path.read_text(encoding="utf-8-sig"))
            restore = value["project"]["restore"]
            record["packageFolders"] |= set(value["packageFolders"])
            record["configFiles"] |= set(restore["configFilePaths"])
            record["sources"] |= set(restore["sources"])
    return {"props": props, "assets": assets} | {key: sorted(value) for key, value in record.items()}


def restore_problems(config: FormalConfig, record: object) -> list[str]:
    if not isinstance(record, dict) or not record.get("props") or record.get("props") != record.get("assets"):
        return ["没有完整的 NuGet 还原记录"]
    root, file = config.data["nuget"]["packageRoot"], config.data["nuget"]["configFile"]["path"]
    expected = {"packageRoots": [root], "packageFolders": [root], "configFiles": [file]}
    problems = [f"NuGet {key} 为 {record.get(key)}，应为 {value}" for key, value in expected.items() if record.get(key) != value]
    return problems + [f"NuGet 使用了非本机来源: {item}" for item in record.get("sources", []) if not _absolute(item)]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="action", required=True)
    commands.add_parser("check").add_argument("config", type=Path)
    command = commands.add_parser("probe")
    command.add_argument("--dotnet", required=True, help="要查询的 dotnet 绝对路径")
    command.add_argument("--path", required=True, help="拟使用的 PATH")
    command.add_argument("--home", required=True)
    command.add_argument("--root", type=Path, required=True, help="实际构建目录")
    args = parser.parse_args()
    try:
        result = {"configSha256": load(args.config).sha256} if args.action == "check" else \
            toolchain(args.dotnet, {"PATH": args.path, "HOME": args.home}, args.root)
    except (EvidenceError, OSError) as exc:
        print(f"阻断: {exc}", file=sys.stderr)
        return 2
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
