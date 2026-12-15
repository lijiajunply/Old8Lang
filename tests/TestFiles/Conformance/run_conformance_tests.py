#!/usr/bin/env python3
"""共享文件契约套件的 CLI 运行入口。

读取 manifest.json，按入口/模式逐条执行 Old8Lang CLI，并校验与 xUnit 文件桥接
相同的期望：stdout、完成标记、错误阶段/错误码/行号与文件副作用。
辅助资源只复制、不执行。

阶段判定与 C# 端 CliStageDetector 共用 TestFiles/Conformance/stage-vectors.json；
无法判定（Unknown）一律判失败，禁止默认当作执行期错误。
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
POSITION_SIMPLE = re.compile(r"(?:位置|错误位置)\s*[:：]\s*(\d+):(\d+)")
ERROR_TYPE = re.compile(r"错误类型\s*[:：]\s*([A-Za-z_][A-Za-z0-9_.]*)")
SYNTAX_TYPE = re.compile(r"错误类型\s*[:：]\s*SyntaxError\b")
MODE_FLAGS = {"Interpreter": "-f", "Il": "-il", "Vm": "-vm"}

# Release 版 CLI 只打印错误码而不打印 错误类型；按共享契约把错误码映射回异常类型。
ERROR_CODE_TYPES = {
    "SYNTAX_ERROR": "SyntaxError",
    "NAME_ERROR": "NameError",
    "TYPE_ERROR": "TypeError",
    "INDEX_ERROR": "IndexError",
    "KEY_ERROR": "KeyError",
    "ZERO_DIVISION_ERROR": "ZeroDivisionError",
    "VALUE_ERROR": "ValueError",
    "ATTRIBUTE_ERROR": "AttributeError",
    "ASSERTION_ERROR": "AssertionError",
    "RUNTIME_ERROR": "RuntimeError",
    "COMPILER_ERROR": "CompilerException",
    "MODE_UNSUPPORTED_ERROR": "ModeUnsupportedError",
    "ARGUMENT_ERROR": "ArgumentError",
    "INVALID_OPERATION_ERROR": "InvalidOperationError",
}

# 与 Old8Lang.Tests/TestInfrastructure/CliStageDetector.cs 保持同一套标记。
VM_COMPILE_MARKERS = ("BytecodeCompiler", "BytecodeVisitor", "字节码编译失败")
VM_RUNTIME_MARKERS = ("VmException", "VirtualMachine", "虚拟机执行错误")
STAGES = ("Parse", "Compile", "Execute")


def detect_stage(stdout: str, stderr: str, succeeded: bool) -> str:
    """返回 Parse / Compile / Execute / Unknown；Unknown 调用方必须判失败。"""
    if succeeded:
        return "Execute"
    text = ANSI.sub("", (stdout or "") + "\n" + (stderr or ""))
    if "[SYNTAX_ERROR]" in text or SYNTAX_TYPE.search(text):
        return "Parse"
    if any(marker in text for marker in VM_COMPILE_MARKERS):
        return "Compile"
    if ("[编译错误]" in text or "CompilerException" in text or "IL代码验证失败" in text):
        return "Compile"
    if any(marker in text for marker in VM_RUNTIME_MARKERS) or ERROR_CODE.search(text) or ERROR_TYPE.search(text):
        return "Execute"
    return "Unknown"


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
    position = POSITION_PAREN.search(text) or POSITION_COLON.search(text) or POSITION_SIMPLE.search(text)
    error_type = ERROR_TYPE.search(text)
    mapped_type = ERROR_CODE_TYPES.get(code.group(1)) if code else None
    return {
        "code": code.group(1) if code else None,
        "line": int(position.group(1)) if position else None,
        "column": int(position.group(2)) if position else None,
        "type": error_type.group(1) if error_type else mapped_type,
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


def run_single(app, flag, target_entry: Path, temp_path: Path, timeout_seconds: float):
    """执行一次 CLI，返回 (returncode, stdout, stderr) 或超时字符串。"""
    try:
        result = subprocess.run(
            ["dotnet", app, "--log-level", "error", flag, str(target_entry)],
            cwd=temp_path,
            capture_output=True,
            text=True,
            timeout=timeout_seconds,
        )
        return result.returncode, result.stdout or "", result.stderr or ""
    except subprocess.TimeoutExpired:
        return None, "", ""


def run_entry(entry, app, conformance_dir: Path, failures):
    entry_id = entry["id"]
    entry_rel = entry["file"]
    modes = entry.get("modes", [])
    if not modes:
        failures.append(f"{entry_id}: 未声明任何模式")
        return

    source = (conformance_dir / entry_rel).read_text(encoding="utf-8")
    expectation = entry["expectation"]
    mode_overrides = {
        mode_name.lower(): mode_expectation
        for mode_name, mode_expectation in (entry.get("modeOverrides") or {}).items()
    }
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

            returncode, raw_stdout, raw_stderr = run_single(app, flag, target_entry, temp_path, timeout_seconds)
            if returncode is None:
                failures.append(f"{entry_id} [{mode}]: 执行超时（>{timeout_seconds:.0f}s）")
                continue

            stdout = normalize_stdout(raw_stdout)
            case_failures = []
            active_expectation = mode_overrides.get(mode.lower(), expectation)
            kind = active_expectation.get("kind", "success")

            if kind == "success":
                if returncode != 0:
                    case_failures.append(f"预期成功，但退出码为 {returncode}")
                expected_stdout = active_expectation.get("stdout", "")
                if stdout != expected_stdout:
                    detail = first_mismatch(stdout, expected_stdout) or "行结构不同"
                    case_failures.append(f"stdout 不匹配：{detail}")
                marker = active_expectation.get("completionMarker")
                if marker:
                    lines = stdout.rstrip("\n").splitlines()
                    if not lines or lines[-1] != marker:
                        case_failures.append(f"完成标记 {marker!r} 不在最后一行")
                    elif lines.count(marker) != 1:
                        case_failures.append(f"完成标记 {marker!r} 出现 {lines.count(marker)} 次")
                for rel, expected_content in active_expectation.get("expectedFiles", {}).items():
                    actual_content = read_observed_file(temp_path / rel)
                    if actual_content is None:
                        case_failures.append(f"未生成文件 {rel}")
                    elif actual_content != expected_content:
                        case_failures.append(
                            f"文件 {rel} 内容不匹配：预期 {expected_content!r}，实际 {actual_content!r}"
                        )
            elif kind in ("error", "unsupported"):
                if returncode == 0:
                    case_failures.append("预期失败，但退出码为 0")
                parsed = parse_error_output(raw_stdout + "\n" + raw_stderr)
                detected_stage = detect_stage(raw_stdout, raw_stderr, returncode == 0)
                if detected_stage == "Unknown":
                    case_failures.append(f"错误阶段无法判定（Unknown），输出: {parsed['text'].strip()[:200]!r}")
                elif active_expectation.get("stage") and detected_stage != active_expectation["stage"]:
                    case_failures.append(f"错误阶段不匹配：预期 {active_expectation['stage']}，实际 {detected_stage}")
                if active_expectation.get("errorCode") and parsed["code"] != active_expectation["errorCode"]:
                    case_failures.append(
                        f"错误码不匹配：预期 {active_expectation['errorCode']}，实际 {parsed['code']}"
                    )
                if active_expectation.get("exceptionType") and parsed["type"] != active_expectation["exceptionType"]:
                    case_failures.append(
                        f"错误类型不匹配：预期 {active_expectation['exceptionType']}，实际 {parsed['type']}"
                    )
                if active_expectation.get("line") is not None and parsed["line"] != active_expectation["line"]:
                    case_failures.append(
                        f"错误行号不匹配：预期 {active_expectation['line']}，实际 {parsed['line']}"
                    )
                for needle in active_expectation.get("messageContains", []):
                    if needle.lower() not in parsed["text"].lower():
                        case_failures.append(f"错误输出未包含 {needle!r}")
            else:
                case_failures.append(f"未知 expectation.kind: {kind!r}")

            if case_failures:
                failures.append(f"{entry_id} [{mode}]: " + "；".join(case_failures))
            else:
                print(f"PASS {entry_id} [{mode}]")


def run_stage_vectors(app, vectors_path: Path, failures):
    """运行与 C# StageContractTests 共用的阶段契约向量。"""
    document = json.loads(vectors_path.read_text(encoding="utf-8"))
    vectors = document.get("vectors", [])
    if not vectors:
        failures.append(f"阶段契约向量为空: {vectors_path}")
        return 0

    ids = [vector.get("id") for vector in vectors]
    if len(ids) != len(set(ids)):
        failures.append("阶段契约向量 id 重复")
    expected_stages = {vector.get("expectedStage") for vector in vectors}
    for stage in STAGES:
        if stage not in expected_stages:
            failures.append(f"阶段契约向量缺少 {stage} 阶段的覆盖")

    for vector in vectors:
        vector_id = vector.get("id", "<missing>")
        mode = vector.get("mode", "Interpreter")
        flag = MODE_FLAGS.get(mode)
        if flag is None:
            failures.append(f"{vector_id}: 未知模式 {mode}")
            continue

        with tempfile.TemporaryDirectory(prefix=f"o8sv_{vector_id}_") as temp:
            temp_path = Path(temp)
            target_entry = temp_path / "vector.old8"
            target_entry.write_text(vector.get("source", ""), encoding="utf-8")
            returncode, raw_stdout, raw_stderr = run_single(app, flag, target_entry, temp_path, 60.0)
            if returncode is None:
                failures.append(f"{vector_id}: 执行超时")
                continue

            succeeded = returncode == 0
            if not vector.get("expectFailure"):
                if not succeeded:
                    failures.append(f"{vector_id}: 预期成功，退出码 {returncode}")
                    continue
                stage = detect_stage(raw_stdout, raw_stderr, True)
                if stage != vector.get("expectedStage"):
                    failures.append(f"{vector_id}: 阶段错位，预期 {vector.get('expectedStage')}，实际 {stage}")
                continue

            parsed = parse_error_output(raw_stdout + "\n" + raw_stderr)
            stage = detect_stage(raw_stdout, raw_stderr, succeeded)
            if succeeded:
                failures.append(f"{vector_id}: 预期失败，但退出码为 0")
            if stage == "Unknown":
                failures.append(f"{vector_id}: 阶段无法判定（Unknown）")
            elif stage != vector.get("expectedStage"):
                failures.append(f"{vector_id}: 阶段错位，预期 {vector.get('expectedStage')}，实际 {stage}")
            if vector.get("expectedErrorCode") and parsed["code"] != vector["expectedErrorCode"]:
                failures.append(f"{vector_id}: 错误码不匹配，预期 {vector['expectedErrorCode']}，实际 {parsed['code']}")
            if vector.get("expectedExceptionType") and parsed["type"] != vector["expectedExceptionType"]:
                failures.append(
                    f"{vector_id}: 错误类型不匹配，预期 {vector['expectedExceptionType']}，实际 {parsed['type']}"
                )
            if vector.get("expectedLine") is not None and parsed["line"] != vector["expectedLine"]:
                failures.append(f"{vector_id}: 行号不匹配，预期 {vector['expectedLine']}，实际 {parsed['line']}")
            if vector.get("messageContains"):
                needle = vector["messageContains"].lower()
                if needle not in parsed["text"].lower():
                    failures.append(f"{vector_id}: 输出未包含 {vector['messageContains']!r}")

    print(f"阶段契约向量：{len(vectors)} 条")
    return len(vectors)


def run_self_test() -> int:
    """强制反例自检：阶段判定必须区分 Parse/Compile/Execute 并拒绝 Unknown。"""
    cases = [
        ("parse-marker", "命令执行错误: [SYNTAX_ERROR] 语法错误", "", False, "Parse"),
        ("parse-type", "错误类型: SyntaxError", "", False, "Parse"),
        ("il-compile", "[编译错误] 错误类型: CompilerException", "", False, "Compile"),
        ("il-compile-stack", "at Old8Lang.Bytecode.Compiler.BytecodeCompiler.Compile()", "", False, "Compile"),
        ("vm-runtime", "虚拟机执行错误: [NAME_ERROR] 名称未定义", "", False, "Execute"),
        ("vm-runtime-stack", "at Old8Lang.Bytecode.VM.VirtualMachine.ExecuteFrameLoop()", "", False, "Execute"),
        ("error-type-only", "错误类型: NameError", "", False, "Execute"),
        ("unknown-must-fail", "something went wrong", "", False, "Unknown"),
        ("success", "", "", True, "Execute"),
    ]
    failures = []
    for name, stdout, stderr, succeeded, expected in cases:
        actual = detect_stage(stdout, stderr, succeeded)
        if actual != expected:
            failures.append(f"自检 {name}: 预期 {expected}，实际 {actual}")
    for failure in failures:
        print(f"SELFTEST FAIL {failure}", file=sys.stderr)
    if failures:
        return 1
    print(f"阶段判定自检：{len(cases)} 项通过")
    return 0


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--manifest", required=True)
    parser.add_argument("--app")
    parser.add_argument("--stage-vectors")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()

    if args.self_test and run_self_test() != 0:
        return 1
    if not args.app:
        return 0
    app = str(Path(args.app).resolve())
    if not Path(app).exists():
        print(f"App 不存在: {app}", file=sys.stderr)
        return 1
    args.app = app

    manifest_path = Path(args.manifest).resolve()
    conformance_dir = manifest_path.parent
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    failures = []
    total = 0
    for entry in manifest.get("entries", []):
        total += len(entry.get("modes", []))
        run_entry(entry, args.app, conformance_dir, failures)

    if args.stage_vectors:
        run_stage_vectors(args.app, Path(args.stage_vectors).resolve(), failures)

    print(f"共享文件契约：{total} 次执行，{len(failures)} 个失败")
    for failure in failures:
        print(f"FAIL {failure}", file=sys.stderr)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
