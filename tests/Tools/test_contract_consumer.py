#!/usr/bin/env python3
"""contract_consumer.py 的边界提取与下界断言示例回归测试。"""
from __future__ import annotations

import importlib.util
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parent / "contract_consumer.py"


def load_module():
    spec = importlib.util.spec_from_file_location("contract_consumer_under_test", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


SAMPLE = {
    "schemaVersion": 1,
    "functions": [{
        "id": "sample.old8::floorAt(int,int)",
        "parameters": [{"name": "x", "type": "int"}, {"name": "lower", "type": "int"}],
        "returns": "int",
        "clauses": [
            {"kind": "requires", "line": 2, "text": "lower >= 0",
             "expr": {"op": "ge", "args": [{"param": 1}, {"int": 0}]}},
            {"kind": "ensures", "line": 3, "text": "result >= lower",
             "expr": {"op": "ge", "args": [{"result": True}, {"param": 1}]}},
            {"kind": "ensures", "line": 4, "text": "result >= x",
             "expr": {"op": "ge", "args": [{"result": True}, {"param": 0}]}},
        ],
    }],
    "types": [],
}


class ContractConsumerTests(unittest.TestCase):
    def setUp(self):
        self.module = load_module()

    def test_extracts_lower_boundaries_from_first_requires(self):
        boundaries = self.module.extract_lower_boundaries(SAMPLE["functions"][0]["clauses"][0], 2)
        self.assertEqual({1: [-1, 0, 1]}, boundaries)

    def test_generates_boundary_cases_and_marks_precondition_failure(self):
        plan = self.module.build_plan(SAMPLE)
        self.assertEqual("sample.old8::floorAt(int,int)", plan["functionId"])
        self.assertEqual([{"parameter": "lower", "values": [-1, 0, 1]}], plan["boundaries"])
        failed = [case for case in plan["cases"] if not case["preconditionSatisfied"]]
        self.assertTrue(failed)
        self.assertTrue(all(case["expectedFailure"] == "PRECONDITION_ERROR" for case in failed))
        self.assertTrue(all(case["assertions"] == [] for case in failed))

    def test_asserts_only_declared_lower_bounds(self):
        plan = self.module.build_plan(SAMPLE)
        case = next(case for case in plan["cases"]
                    if case["args"] == {"x": 1, "lower": 0} and case["preconditionSatisfied"])
        self.assertEqual(
            [
                {"kind": "result_lower_bound", "op": ">=", "value": 0, "source": "result >= lower"},
                {"kind": "result_lower_bound", "op": ">=", "value": 1, "source": "result >= x"},
            ],
            case["assertions"],
        )
        self.assertFalse(any(assertion["op"] == "==" for assertion in case["assertions"]))

    def test_rejects_unknown_schema_version(self):
        with self.assertRaises(ValueError):
            self.module.build_plan({"schemaVersion": 2, "functions": SAMPLE["functions"], "types": []})


if __name__ == "__main__":
    unittest.main()
