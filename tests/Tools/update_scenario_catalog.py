#!/usr/bin/env python3
"""由语法/API 清单与本轮 inventory 生成 scenario-catalog.json。

输入：
  tests/Catalog/{syntax,api}-catalog.json
  TestResults/conformance-inventory.json（由 ScenarioInventoryTests 落盘）
用法（仓库根目录）：
  dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj \
    --filter "FullyQualifiedName~ScenarioInventoryTests"
  python3 tests/Tools/update_scenario_catalog.py
"""
from __future__ import annotations

import collections
import json
from pathlib import Path
import sys

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

TESTS = Path(__file__).resolve().parents[1]
REPO = TESTS.parent
CATALOG_DIR = TESTS / "Catalog"
INVENTORY = REPO / "TestResults" / "conformance-inventory.json"
OUTPUT = CATALOG_DIR / "scenario-catalog.json"

MODE_KEYS = {"interpreter": "Interpreter", "il": "Il", "vm": "Vm"}


def load(path: Path) -> dict:
    with path.open(encoding="utf-8") as handle:
        return json.load(handle)


def main() -> None:
    syntax = load(CATALOG_DIR / "syntax-catalog.json")
    api = load(CATALOG_DIR / "api-catalog.json")
    if not INVENTORY.exists():
        raise SystemExit(f"缺少 {INVENTORY}；先运行 ScenarioInventoryTests。")
    inventory = load(INVENTORY)
    cases = {case["caseId"]: case for case in inventory["cases"]}

    entries = []
    totals = collections.Counter()
    case_index: dict[str, dict] = {}

    for kind, catalog in (("syntax", syntax), ("api", api)):
        for raw in catalog["entries"]:
            entry_id = raw["id"]
            applicable = list(raw.get("applicableDimensions", []))
            excluded = raw.get("excludedDimensions", {}) or {}
            mapped_cases = [c for c in cases.values() if entry_id in c["featureIds"] or entry_id in c["apiIds"]]
            mapped_cases.sort(key=lambda c: c["caseId"])

            scenarios = []
            covered_dims = set()
            declared = not mapped_cases

            for dimension in applicable:
                scenario_id = f"{entry_id}:{dimension}"
                scenario_cases = sorted(
                    c["caseId"] for c in mapped_cases if scenario_id in c["scenarioIds"])
                if dimension in excluded:
                    status = "excluded"
                    reason = excluded[dimension]
                    totals["excluded"] += 1
                elif scenario_cases:
                    status = "covered"
                    reason = None
                    covered_dims.add(dimension)
                    totals["covered"] += 1
                elif declared:
                    status = "declared"
                    reason = raw.get("statusNote") or f"入口状态 {raw.get('status')}，无可用执行用例（声明 Fact 不计覆盖）。"
                    totals["declared"] += 1
                else:
                    status = "uncovered"
                    reason = "适用维度没有映射用例。"
                    totals["uncovered"] += 1

                if status != "excluded":
                    totals["applicable"] += 1

                scenarios.append({
                    "id": scenario_id,
                    "dimension": dimension,
                    "status": status,
                    "reason": reason,
                    "caseIds": scenario_cases,
                })

            extra_scenarios = []
            extra_ids = sorted({
                scenario_id
                for case in mapped_cases
                for scenario_id in case["scenarioIds"]
                if scenario_id.startswith(f"{entry_id}:") and
                scenario_id.split(":", 1)[1] not in applicable
            })
            for scenario_id in extra_ids:
                scenario_cases = sorted(
                    c["caseId"] for c in mapped_cases if scenario_id in c["scenarioIds"])
                extra_scenarios.append({
                    "id": scenario_id,
                    "dimension": scenario_id.split(":", 1)[1],
                    "status": "covered",
                    "reason": "用例显式声明的附加场景（既定差异/环境依赖等），不计入适用维度分母。",
                    "caseIds": scenario_cases,
                })
                totals["extra"] += 1

            mode_support = raw.get("modeExpectation", {}) or {}
            supported_modes = [MODE_KEYS[k] for k, v in MODE_KEYS.items()
                               if mode_support.get(k, "supported") != "unsupported"]
            unsupported_modes = [MODE_KEYS[k] for k, v in MODE_KEYS.items()
                                 if mode_support.get(k) == "unsupported"]

            case_records = []
            for case in mapped_cases:
                case_records.append({
                    "caseId": case["caseId"],
                    "scenarioIds": [s for s in case["scenarioIds"] if s.startswith(f"{entry_id}:")],
                    "modes": case["modes"],
                    "knownDefectLink": case["knownDefectLink"],
                    "policy": case["policy"],
                })
                if case["caseId"] not in case_index:
                    case_index[case["caseId"]] = {
                        "caseId": case["caseId"],
                        "suite": case["suite"],
                        "entryIds": [],
                        "scenarioIds": case["scenarioIds"],
                        "modes": case["modes"],
                        "knownDefectLink": case["knownDefectLink"],
                        "policy": case["policy"],
                        "environmentDependencies": case["environmentDependencies"],
                    }
                if entry_id not in case_index[case["caseId"]]["entryIds"]:
                    case_index[case["caseId"]]["entryIds"].append(entry_id)

            totals["entries"] += 1
            totals["executableCases"] += len(mapped_cases)
            if not mapped_cases:
                totals["declarationEntries"] += 1

            entries.append({
                "id": entry_id,
                "kind": kind,
                "family": raw.get("family") or raw.get("callForm") or raw.get("receiverOrModule"),
                "name": raw.get("name"),
                "status": raw.get("status"),
                "statusNote": raw.get("statusNote"),
                "declarationOnly": not mapped_cases,
                "supportedModes": supported_modes,
                "unsupportedModes": unsupported_modes,
                "applicableDimensions": applicable,
                "excludedDimensions": excluded,
                "scenarios": scenarios,
                "extraScenarios": extra_scenarios,
                "cases": case_records,
            })

    summary = {
        "entries": totals["entries"],
        "declarationEntries": totals["declarationEntries"],
        "executableCases": len(case_index),
        "applicableScenarios": totals["applicable"],
        "coveredScenarios": totals["covered"],
        "declaredScenarios": totals["declared"],
        "excludedDimensions": totals["excluded"],
        "uncoveredScenarios": totals["uncovered"],
        "extraScenarios": totals["extra"],
        "mappingRate": round(totals["covered"] / totals["applicable"], 4) if totals["applicable"] else 0.0,
    }

    document = {
        "schemaVersion": 1,
        "generatedFrom": {
            "syntaxCatalog": "syntax-catalog.json",
            "apiCatalog": "api-catalog.json",
            "inventory": str(INVENTORY.relative_to(REPO)),
            "inventoryRunId": inventory.get("runId"),
            "catalogVersion": inventory.get("catalogVersion"),
        },
        "summary": summary,
        "caseIndex": dict(sorted(case_index.items())),
        "entries": entries,
    }

    OUTPUT.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"写入 {OUTPUT}: {summary}")


if __name__ == "__main__":
    main()
