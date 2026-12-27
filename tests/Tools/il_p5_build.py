#!/usr/bin/env python3
"""构建身份：干净的完整构建、程序集的 SHA-256 与 MVID、P0 源码导出。

MVID 直接按 ECMA-335 从 PE 文件读取（II.24.2 元数据根、II.24.2.6 #~ 流、II.22.30 Module 表、II.24.2.5 #GUID 堆），
不载入程序集，也不依赖外部工具。它与运行时 Module.ModuleVersionId 是同一个值，因此能与审计记录对账。

  mvid        打印程序集的 SHA-256 与 MVID
  export-p0   从 git 对象把 P0 源码导出到全新目录，并逐文件核对
"""
from __future__ import annotations

import argparse
import json
import os
import re
import struct
import subprocess
import sys
import uuid
from pathlib import Path

sys.dont_write_bytecode = True
import il_p5_common as common  # noqa: E402
import il_p5_receipt as receipt  # noqa: E402
from il_p5_common import EvidenceError  # noqa: E402

P0_COMMIT = "e635ab28a70967dc221acef065bd5dff6b4f829b"
# 候选与 P0 使用同一条命令。--no-incremental 强制重新编译，旧警告不会因产物最新而消失。
BUILD_COMMAND = ["dotnet", "build", "Old8Lang.slnx", "-c", "Release", "--no-incremental", "-warnaserror", "-tl:off", "--nologo"]
APP_DIR = "apps/Old8Lang.App/bin/Release/net10.0"
BENCH_DIR = "Old8Lang.Benchmarks/bin/Release/net10.0"
TEST_DIRS = {project: f"tests/Old8Lang.Tests.{project}/bin/Release/net10.0" for project in common.PROJECTS}
OUTPUT_DIRS = [APP_DIR, BENCH_DIR, *TEST_DIRS.values()]
# 每个输出目录中必须存在、且实际会被该目录的宿主进程载入的程序集。
REQUIRED = [f"{directory}/{name}.dll" for directory, names in (
    (APP_DIR, ("Old8Lang.App", "Old8Lang.Compiler", "Old8Lang.Runtime")),
    (BENCH_DIR, ("Old8Lang.Benchmarks", "Old8Lang.Compiler", "Old8Lang.Runtime")),
    (TEST_DIRS["Conformance"], ("Old8Lang.Compiler", "Old8Lang.Runtime")),
    *((directory, (f"Old8Lang.Tests.{project}",)) for project, directory in TEST_DIRS.items())) for name in names]
TEST_ASSEMBLY = f"{TEST_DIRS['Conformance']}/Old8Lang.Tests.Conformance.dll"
TEST_COMPILER = f"{TEST_DIRS['Conformance']}/Old8Lang.Compiler.dll"
LOADED_SUFFIXES = (".dll", ".exe", ".so", ".dylib", ".deps.json", ".runtimeconfig.json")
WARNING_LINE = re.compile(r"\bwarning(?: [A-Za-z]+\d+)?\s*:", re.I)


def read_mvid(data: bytes, label: str) -> str:
    """返回 32 位小写十六进制 MVID（与 Guid.ToString("N") 相同）；任何结构不符都拒绝。"""
    def u16(offset: int) -> int:
        return struct.unpack_from("<H", data, offset)[0]

    def u32(offset: int) -> int:
        return struct.unpack_from("<I", data, offset)[0]
    try:
        pe = u32(0x3C)
        if data[:2] != b"MZ" or data[pe:pe + 4] != b"PE\0\0":
            raise EvidenceError(f"{label}: 不是 PE 文件")
        section_count, optional_size, optional = u16(pe + 6), u16(pe + 20), pe + 24
        directories = optional + {0x10B: 96, 0x20B: 112}[u16(optional)]
        if u32(directories - 4) <= 14:
            raise EvidenceError(f"{label}: 没有 CLI 头")
        sections = [struct.unpack_from("<IIII", data, optional + optional_size + 40 * i + 8) for i in range(section_count)]

        def file_offset(rva: int) -> int:
            for virtual_size, address, raw_size, raw in sections:
                if address <= rva < address + min(max(virtual_size, 1), raw_size):
                    return raw + rva - address
            raise EvidenceError(f"{label}: RVA 不在任何节中")
        cli = u32(directories + 14 * 8)
        if cli == 0:
            raise EvidenceError(f"{label}: 不是托管程序集")
        root = file_offset(u32(file_offset(cli) + 8))
        if u32(root) != 0x424A5342:
            raise EvidenceError(f"{label}: 元数据签名不符")
        cursor = root + 16 + u32(root + 12)
        streams: dict[bytes, tuple[int, int]] = {}
        count, cursor = u16(cursor + 2), cursor + 4
        for _ in range(count):
            end = data.index(b"\0", cursor + 8)
            name = data[cursor + 8:end]
            if name in streams or len(name) > 31:
                raise EvidenceError(f"{label}: 元数据流无效")
            streams[name] = root + u32(cursor), u32(cursor + 4)
            cursor += 8 + (len(name) + 4) // 4 * 4
        tables, (guids, guid_size) = streams[b"#~"][0], streams[b"#GUID"]
        heap_sizes, valid = data[tables + 6], struct.unpack_from("<Q", data, tables + 8)[0]
        if heap_sizes & ~0x07 or not valid & 1 or u32(tables + 24) != 1:
            raise EvidenceError(f"{label}: Module 表无效")
        row = tables + 24 + 4 * valid.bit_count()
        position = row + 2 + (4 if heap_sizes & 1 else 2)
        index = u32(position) if heap_sizes & 2 else u16(position)
        if not 1 <= index <= guid_size // 16:
            raise EvidenceError(f"{label}: MVID 索引越界")
        raw = data[guids + 16 * (index - 1):guids + 16 * index]
        if len(raw) != 16 or raw == bytes(16):
            raise EvidenceError(f"{label}: MVID 为空")
        return uuid.UUID(bytes_le=raw).hex
    except (struct.error, IndexError, KeyError, ValueError) as exc:
        raise EvidenceError(f"{label}: 无法读取 MVID: {type(exc).__name__}") from exc


def outputs(root: Path) -> list[str]:
    """已有的 bin/obj 目录；正式构建前必须为空，本工具从不清理。"""
    found = []
    for directory, names, _ in os.walk(root):
        found += [(Path(directory) / name).relative_to(root).as_posix() for name in names if name in {"bin", "obj"}]
        names[:] = [name for name in names if name not in {"bin", "obj", ".git", "node_modules"}]
    return sorted(found)


def require_clean_outputs(root: Path) -> None:
    if found := outputs(root):
        raise EvidenceError(f"存在既有构建产物，须改用全新检出，不清理: {found[:5]}")


def snapshot(root: Path) -> dict[str, dict]:
    """九个输出目录中全部可载入文件的长度与摘要；本仓程序集另记 MVID，同名副本必须逐字节相同。"""
    files: dict[str, dict] = {}
    copies: dict[str, tuple[str, str]] = {}
    for directory in OUTPUT_DIRS:
        base = root / directory
        if not base.is_dir() or base.resolve() != root.resolve() / directory:
            raise EvidenceError(f"缺少构建目录或目录是链接: {directory}")
        for path in sorted(base.rglob("*")):
            if path.is_symlink():
                raise EvidenceError(f"构建目录含符号链接: {path.relative_to(root)}")
            if not path.is_file() or not path.name.endswith(LOADED_SUFFIXES):
                continue
            name, data = path.relative_to(root).as_posix(), path.read_bytes()
            files[name] = {"size": len(data), "sha256": common.sha256_bytes(data)}
            if path.name.startswith("Old8Lang") and path.name.endswith(".dll"):
                files[name]["mvid"] = read_mvid(data, name)
                key = path.relative_to(base).as_posix()
                first = copies.setdefault(key, (name, files[name]["sha256"]))
                if first[1] != files[name]["sha256"]:
                    raise EvidenceError(f"同名程序集内容不同，无法确定载入哪一份: {first[0]} 与 {name}")
    if missing := [name for name in REQUIRED if name not in files]:
        raise EvidenceError(f"缺少程序集: {missing}")
    return files


def digest(files: dict[str, dict]) -> str:
    return common.sha256_bytes(json.dumps(files, sort_keys=True).encode())


def snapshot_problems(files: object) -> list[str]:
    """核对记录下来的产物清单本身是否完整。"""
    if not isinstance(files, dict):
        return ["没有产物清单"]
    problems = [f"产物清单缺少 {name}" for name in REQUIRED if name not in files]
    problems += [f"产物没有可靠的摘要或 MVID: {name}" for name, item in files.items()
                 if not re.fullmatch(r"[0-9a-f]{64}", str(item.get("sha256"))) or
                 (Path(name).name.startswith("Old8Lang") and name.endswith(".dll") and
                  not re.fullmatch(r"(?!0{32})[0-9a-f]{32}", str(item.get("mvid"))))]
    return problems


def log_problems(command: list[str], text: str) -> list[str]:
    """完整构建的日志必须恰好有一次零警告、零错误汇总，且没有任何警告行。"""
    problems = [] if command == BUILD_COMMAND else [f"构建命令不符，不能证明零警告: {command}"]
    for label in ("Warning", "Error"):
        found = re.findall(rf"^\s*(\d+) {label}\(s\)\s*$", text, re.M)
        if found != ["0"]:
            problems.append(f"{label} 汇总为 {found}，应恰好为 0")
    if WARNING_LINE.search(text.split("\n", 1)[-1]):
        problems.append("构建日志含警告")
    return problems


def load_build(out: Path, candidate: dict, run_id: str, config) -> dict:
    """读取唯一的正式构建收据；没有成功的零警告完整构建就不能执行任何 --no-build 步骤。config 为 FormalConfig。"""
    built = receipt.load(out, "build")
    if built is None:
        raise EvidenceError("尚未执行 build 步骤，不能使用来历不明的产物")
    if (built.get("candidate"), built.get("runId"), built.get("command")) != (candidate, run_id, BUILD_COMMAND):
        raise EvidenceError("构建收据的候选、运行标识或命令不符")
    if built.get("outputsBefore") != [] or built.get("postProblems") != []:
        raise EvidenceError(f"构建不是从干净目录完成的: {built.get('outputsBefore')} {built.get('postProblems')}")
    text = common.read_log(out, built)
    if problems := log_problems(built["command"], text) + snapshot_problems(built.get("binaries")):
        raise EvidenceError(f"构建结果不可用: {problems[:5]}")
    if built.get("formalConfigSha256") != config.sha256:
        raise EvidenceError("构建使用的正式配置与当前配置不同")
    if problems := config.step_problems(built):
        raise EvidenceError(f"构建环境不符: {problems}")
    if built.get("toolchainBefore") != built.get("toolchainAfter") or not built.get("toolchainBefore") or not built.get("restore"):
        raise EvidenceError("构建前后的实际工具链不同，或缺少工具链与还原记录")
    return built


def audit_problems(records: list[dict], files: dict[str, dict], root: Path) -> list[str]:
    """A8 记录中的模块标识与载入路径必须就是本次构建的产物。"""
    problems = set()
    for kind, name in (("test", TEST_ASSEMBLY), ("compiler", TEST_COMPILER)):
        for record in records:
            if record.get(f"{kind}Module") != files[name]["mvid"]:
                problems.add(f"审计记录的 {kind}Module 与构建产物 {name} 不符: {record.get(f'{kind}Module')}")
            path = record.get(f"{kind}Assembly")
            if not isinstance(path, str) or not path or Path(path).resolve() != (root / name).resolve():
                problems.add(f"审计记录载入的程序集不是 {name}: {path}")
    return sorted(problems)


def export_source(repository: Path, commit: str, out: Path) -> dict:
    """直接写出 git 对象，不经过 archive 或检出过滤器；目标必须是仓库外的全新目录。"""
    if out.exists() or out.is_symlink():
        raise EvidenceError(f"导出目录已存在: {out}")
    if any((parent / ".git").exists() for parent in out.resolve().parents):
        raise EvidenceError("导出目录不能位于 git 仓库内，否则构建会读到其他提交的信息")
    entries = common.tree_entries(repository, commit)
    completed = subprocess.run(["git", "-C", str(repository), "cat-file", "--batch"], capture_output=True,
                               input="".join(f"{blob}\n" for _, blob in entries.values()).encode())
    if completed.returncode != 0:
        raise EvidenceError("无法读取 git 对象")
    data, cursor = completed.stdout, 0
    out.mkdir(parents=True)
    for name, (mode, blob) in entries.items():
        end = data.index(b"\n", cursor)
        identity, kind, size = data[cursor:end].decode().split()
        content = data[end + 1:end + 1 + int(size)]
        cursor = end + 2 + int(size)
        if (identity, kind) != (blob, "blob"):
            raise EvidenceError(f"git 对象不符: {name}")
        path = out / name
        path.parent.mkdir(parents=True, exist_ok=True)
        if mode == "120000":
            if not common.link_stays_inside(name, os.fsdecode(content)):
                raise EvidenceError(f"符号链接越界: {name}")
            path.symlink_to(os.fsdecode(content))
        else:
            path.write_bytes(content)
            path.chmod(0o755 if mode == "100755" else 0o644)
    if problems := common.source_mismatches(out, repository, commit, ignore_outputs=False):
        raise EvidenceError(f"导出后核对失败: {problems[:5]}")
    return {"commit": commit, "files": len(entries), "out": str(out)}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="action", required=True)
    commands.add_parser("mvid").add_argument("path", type=Path, nargs="+")
    command = commands.add_parser("export-p0")
    command.add_argument("--repository", type=Path, required=True)
    command.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    try:
        result = export_source(args.repository, P0_COMMIT, args.out) if args.action == "export-p0" else {
            str(path): {"sha256": common.sha256_file(path), "mvid": read_mvid(path.read_bytes(), path.name)} for path in args.path}
    except (EvidenceError, OSError) as exc:
        print(f"阻断: {exc}", file=sys.stderr)
        return 2
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
