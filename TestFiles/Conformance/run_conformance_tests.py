#!/usr/bin/env python3
"""共享文件契约套件的 CLI 运行入口。

读取 manifest.json，按入口/模式逐条执行 Old8Lang CLI，并校验与 xUnit 文件桥接
相同的期望：stdout、完成标记、错误阶段/错误码/行号与文件副作用。
辅助资源只复制、不执行。
"""

import argparse
import json
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

ANSI = re.compile(r"\x1b\[[0-9;]*m")
BANNER = re.compile(r"^-{10,}\s*$")
MARKER = re.compile(r"^\s*(?://\s*)?error\s*$", re.IGNORECASE)
ERROR_CODE = re.compile(r"\[([A-Z][A-Z0-9_]+)\]")
POSITION_PAREN = re.compile(r"(?:位置|错误位置)\s*[:：][^\r\n]*?\((\d+):(\d+)\)")
POSITION_COLON = re.compile(r"(?:位置|错误位置)\s*[:：][^\r\n]*?:(\d+):(\d+)")
ERROR_TYPE = re.compile(r"错误类型\s*[:：]\s*([A-Za-z_][A-Za-z0-9_.]*)")
MODE_FLAGS = {"Interpreter": "-f", "Il": "-il", "Vm": "-vm"}


def prepare_source(text: str, strip_marker: bool, temp_dir: str) -> str:
    lines = text.splitlines()
    if strip_marker:
        index = len(lines) - 1
        while index >= 0 and not lines[index].strip():
            index -= 1
        if index >= 0 and MARKER.match(lines[index]):
            lines[index] = ""
    prepared = "\n".join(lines) + "\n"
    return prepared.replace("{{TEMP_DIR}}", temp_dir.replace("\\", "/"))


def normalize_stdout(raw: str) -> str:
    text = ANSI.sub("", raw)
    lines = text.splitlines()
    kept = []
    for index, line in enumerate(lines):
        if line.startswith("[编译信息]"):
            continue
        if BANNER.match(line) and index + 1 < len(lines) and lines[index + 1].startswith("Parser Build Time"):
            break
        kept.append(line)
    return "\n".join(kept) + ("\n" if kept else "")


def parse_error_output(raw: str):
    text = ANSI.sub("", raw)
    code = ERROR_CODE.search(text)
    position = POSITION_PAREN.search(text) or POSITION_COLON.search(text)
    error_type = ERROR_TYPE.search(text)
    return {
        "code": code.group(1) if code else None,
        "line": int(position.group(1)) if position else None,
        "column": int(position.group(2)) if position else None,
        "type": error_type.group(1) if error_type else None,
        "text": text,
    }


def first_mismatch(actual: str, expected: str):
    actual_lines = actual.splitlines()
    expected_lines = expected.splitlines()
    for index in range(max(len(actual_lines), len(expected_lines))):
        actual_line = actual_lines[index] if index < len(actual_lines) else "<missing>"
        expected_line = expected_lines[index] if index < len(expected_lines) else "<missing>"
        if actual_line != expected_line:
            return f"第 {index + 1} 行: 预期 {expected_line!r}，实际 {actual_line!r}"
    return None


def read_observed_file(path: Path):
    if not path.exists():
        return None
    return path.read_text(encoding="utf-8-sig").replace("\r\n", "\n")


def run_entry(entry, app, conformance_dir: Path, failures):
    entry_id = entry["id"]
    entry_rel = entry["file"]
    modes = entry.get("modes", [])
    if not modes:
        failures.append(f"{entry_id}: 未声明任何模式")
        return

    source = (conformance_dir / entry_rel).read_text(encoding="utf-8")
    expectation = entry["expectation"]
    timeout_seconds = (entry.get("timeoutMs") or 60000) / 1000.0

    for mode in modes:
        flag = MODE_FLAGS.get(mode)
        if flag is None:
            failures.append(f"{entry_id} [{mode}]: 未知模式")
            continue

        with tempfile.TemporaryDirectory(prefix=f"o8conf_{entry_id}_") as temp:
            temp_path = Path(temp)
            for resource in entry.get("resources", []):
                target = temp_path / resource
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(conformance_dir / resource, target)

            prepared = prepare_source(source, entry.get("lastLineErrorMarker", False), str(temp_path))
            target_entry = temp_path / entry_rel
            target_entry.parent.mkdir(parents=True, exist_ok=True)
            target_entry.write_text(prepared, encoding="utf-8")

            try:
                result = subprocess.run(
                    ["dotnet", app, "--log-level", "error", flag, str(target_entry)],
                    cwd=temp_path,
                    capture_output=True,
                    text=True,
                    timeout=timeout_seconds,
                )
            except subprocess.TimeoutExpired:
                failures.append(f"{entry_id} [{mode}]: 执行超时（>{timeout_seconds:.0f}s）")
                continue

            stdout = normalize_stdout(result.stdout or "")
            case_failures = []

            if expectation["kind"] == "success":
                if result.returncode != 0:
                    case_failures.append(f"预期成功，但退出码为 {result.returncode}")
                expected_stdout = expectation.get("stdout", "")
                if stdout != expected_stdout:
                    detail = first_mismatch(stdout, expected_stdout) or "行结构不同"
                    case_failures.append(f"stdout 不匹配：{detail}")
                marker = expectation.get("completionMarker")
                if marker:
                    lines = stdout.rstrip("\n").splitlines()
                    if not lines or lines[-1] != marker:
                        case_failures.append(f"完成标记 {marker!r} 不在最后一行")
                    elif lines.count(marker) != 1:
                        case_failures.append(f"完成标记 {marker!r} 出现 {lines.count(marker)} 次")
                for rel, expected_content in expectation.get("expectedFiles", {}).items():
                    actual_content = read_observed_file(temp_path / rel)
                    if actual_content is None:
                        case_failures.append(f"未生成文件 {rel}")
                    elif actual_content != expected_content:
                        case_failures.append(
                            f"文件 {rel} 内容不匹配：预期 {expected_content!r}，实际 {actual_content!r}"
                        )
            else:
                if result.returncode == 0:
                    case_failures.append("预期失败，但退出码为 0")
                parsed = parse_error_output((result.stdout or "") + "\n" + (result.stderr or ""))
                if expectation.get("errorCode") and parsed["code"] != expectation["errorCode"]:
                    case_failures.append(f"错误码不匹配：预期 {expectation['errorCode']}，实际 {parsed['code']}")
                if expectation.get("exceptionType") and parsed["type"] != expectation["exceptionType"]:
                    case_failures.append(f"错误类型不匹配：预期 {expectation['exceptionType']}，实际 {parsed['type']}")
                if expectation.get("line") is not None and parsed["line"] != expectation["line"]:
                    case_failures.append(f"错误行号不匹配：预期 {expectation['line']}，实际 {parsed['line']}")

            if case_failures:
                failures.append(f"{entry_id} [{mode}]: " + "；".join(case_failures))
            else:
                print(f"PASS {entry_id} [{mode}]")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--manifest", required=True)
    parser.add_argument("--app", required=True)
    args = parser.parse_args()

    manifest_path = Path(args.manifest).resolve()
    conformance_dir = manifest_path.parent
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    failures = []
    total = 0
    for entry in manifest.get("entries", []):
        total += len(entry.get("modes", []))
        run_entry(entry, args.app, conformance_dir, failures)

    print(f"共享文件契约：{total} 次执行，{len(failures)} 个失败")
    for failure in failures:
        print(f"FAIL {failure}", file=sys.stderr)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
