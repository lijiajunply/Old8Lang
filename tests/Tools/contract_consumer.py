#!/usr/bin/env python3
"""函数规约 JSON 的示例消费者：提取边界并生成下界断言测试计划。

只依赖导出的版本化声明（禁止 eval 源码文本），不执行 Old8Lang 脚本。
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

SUPPORTED_SCHEMA_VERSION = 1


def _compare(op: str, left: int, right: int) -> bool:
    if op == "eq":
        return left == right
    if op == "ne":
        return left != right
    if op == "ge":
        return left >= right
    if op == "gt":
        return left > right
    if op == "le":
        return left <= right
    if op == "lt":
        return left < right
    raise ValueError(f"不支持的比较操作: {op}")


def _scalar(expr: dict, args: dict[str, object], param_names: list[str]) -> object:
    if "int" in expr:
        return int(expr["int"])
    if "bool" in expr:
        return bool(expr["bool"])
    if "param" in expr:
        index = int(expr["param"])
        if index < 0 or index >= len(param_names):
            raise ValueError(f"形参序号越界: {index}")
        return args[param_names[index]]
    if expr.get("result"):
        raise ValueError("谓词求值阶段尚未绑定 result")
    if "field" in expr:
        raise ValueError("示例消费者不执行字段读取")
    raise ValueError(f"不支持的标量节点: {expr}")


def _predicate_bool(expr: dict, args: dict[str, object], param_names: list[str]) -> bool:
    if "bool" in expr:
        return bool(expr["bool"])
    if "param" in expr:
        value = _scalar(expr, args, param_names)
        if not isinstance(value, bool):
            raise ValueError("非布尔形参不能直接作为谓词")
        return value
    if "op" not in expr:
        raise ValueError(f"不支持的谓词节点: {expr}")
    op = expr["op"]
    if op == "not":
        return not _predicate_bool(expr["args"][0], args, param_names)
    if op == "and":
        return (_predicate_bool(expr["args"][0], args, param_names) and
                _predicate_bool(expr["args"][1], args, param_names))
    if op == "or":
        return (_predicate_bool(expr["args"][0], args, param_names) or
                _predicate_bool(expr["args"][1], args, param_names))
    if op in {"eq", "ne"}:
        left = _scalar(expr["args"][0], args, param_names)
        right = _scalar(expr["args"][1], args, param_names)
        if left is None or right is None:
            raise ValueError("示例消费者不执行字段读取")
        if isinstance(left, bool) != isinstance(right, bool):
            raise ValueError("相等比较两侧类型不一致")
        result = left == right
        return result if op == "eq" else not result
    if op in {"ge", "gt", "le", "lt"}:
        left = _scalar(expr["args"][0], args, param_names)
        right = _scalar(expr["args"][1], args, param_names)
        if not isinstance(left, int) or not isinstance(right, int):
            raise ValueError("大小比较两侧必须为 int")
        return _compare(op, left, right)
    raise ValueError(f"不支持的谓词操作: {op}")


def extract_lower_boundaries(clause: dict, param_count: int) -> dict[int, list[int]]:
    """从第一条 requires 中的 param 与 int 比较提取 {param: [c-1, c, c+1]}。"""
    boundaries: dict[int, set[int]] = {}
    expr = clause.get("expr", {})
    pending = [expr]
    while pending:
        current = pending.pop()
        if not isinstance(current, dict) or "op" not in current:
            continue
        op = current["op"]
        if op in {"and", "or"}:
            pending.extend(current.get("args", []))
            continue
        if op == "not":
            pending.append(current.get("args", [{}])[0])
            continue
        if op not in {"eq", "ne", "ge", "gt", "le", "lt"}:
            continue
        args = current.get("args", [])
        if len(args) != 2:
            continue
        left, right = args
        if "param" in left and "int" in right:
            index, constant = int(left["param"]), int(right["int"])
        elif "int" in left and "param" in right:
            index, constant = int(right["param"]), int(left["int"])
        else:
            continue
        if 0 <= index < param_count:
            boundaries.setdefault(index, set()).update({constant - 1, constant, constant + 1})
    return {index: sorted(values) for index, values in sorted(boundaries.items())}


def _generate_arguments(parameters: list[dict], boundaries: dict[int, list[int]]) -> list[dict[str, object]]:
    cases: list[dict[str, object]] = [{}]
    for index, parameter in enumerate(parameters):
        name = parameter["name"]
        if parameter.get("type") == "bool":
            values: list[object] = [False, True]
        elif index in boundaries:
            values = list(boundaries[index])
        else:
            anchor = boundaries[0][0] if 0 in boundaries else 0
            values = [anchor - 1, anchor, anchor + 1]
        next_cases: list[dict[str, object]] = []
        for case in cases:
            for value in values:
                item = dict(case)
                item[name] = value
                next_cases.append(item)
        cases = next_cases
    return cases


def _lower_bound_assertions(clauses: list[dict], args: dict[str, object], parameters: list[dict]) -> list[dict]:
    assertions: list[dict] = []
    for clause in clauses:
        if clause.get("kind") != "ensures":
            continue
        expr = clause.get("expr", {})
        if expr.get("op") not in {"ge", "gt"}:
            continue
        left, right = expr.get("args", [{}, {}])
        if not left.get("result"):
            continue
        if "param" in right:
            index = int(right["param"])
            value = args[parameters[index]["name"]]
            if not isinstance(value, int) or isinstance(value, bool):
                continue
        elif "int" in right:
            value = int(right["int"])
        else:
            continue
        assertions.append({
            "kind": "result_lower_bound",
            "op": ">=" if expr["op"] == "ge" else ">",
            "value": value,
            "source": clause.get("text", ""),
        })
    return assertions


def build_plan(document: dict) -> dict:
    version = document.get("schemaVersion")
    if version != SUPPORTED_SCHEMA_VERSION:
        raise ValueError(f"不支持的 schemaVersion: {version!r}；仅支持 {SUPPORTED_SCHEMA_VERSION}")
    functions = document.get("functions", [])
    if not functions:
        raise ValueError("导出文件没有函数规约")
    function = next((item for item in functions if item.get("clauses")), None)
    if function is None:
        raise ValueError("导出文件没有带子句的函数")

    parameters = function.get("parameters", [])
    param_names = [parameter["name"] for parameter in parameters]
    clauses = function.get("clauses", [])
    requires = [clause for clause in clauses if clause.get("kind") == "requires"]
    ensures = [clause for clause in clauses if clause.get("kind") == "ensures"]
    boundaries = extract_lower_boundaries(requires[0], len(parameters)) if requires else {}
    cases = []
    for args in _generate_arguments(parameters, boundaries):
        precondition_ok = all(
            _predicate_bool(clause.get("expr", {}), args, param_names) for clause in requires)
        cases.append({
            "args": args,
            "preconditionSatisfied": precondition_ok,
            "expectedFailure": None if precondition_ok else "PRECONDITION_ERROR",
            "assertions": _lower_bound_assertions(ensures, args, parameters) if precondition_ok else [],
        })
    return {
        "schemaVersion": SUPPORTED_SCHEMA_VERSION,
        "functionId": function.get("id"),
        "boundaries": [
            {"parameter": parameters[index]["name"], "values": values}
            for index, values in boundaries.items()
        ],
        "cases": cases,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="从 check --emit-contracts 生成的 JSON 生成边界测试计划")
    parser.add_argument("contracts_json", type=Path)
    args = parser.parse_args(argv)
    try:
        document = json.loads(args.contracts_json.read_text(encoding="utf-8"))
        plan = build_plan(document)
    except (OSError, ValueError, KeyError, TypeError, json.JSONDecodeError) as error:
        print(f"生成测试计划失败: {error}", file=sys.stderr)
        return 1
    print(json.dumps(plan, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
