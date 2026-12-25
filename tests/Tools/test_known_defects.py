#!/usr/bin/env python3
"""known_defects.py 的单元测试：只登记声明过归属的失败，片段不含随运行变化的内容。"""
from __future__ import annotations

import unittest

import known_defects


def row(outcome: str = "KnownFailure", detail: str = "stdout 不匹配。预期: 1，实际: 2", case_id: str = "A", **extra) -> dict:
    return {"caseId": case_id, "mode": "Il", "modeOutcome": outcome, "actualStage": "Observe", "knownDefectLink": "CMD-900",
            "failureReasons": [detail], "assertions": [{"assertionId": "stdout", "status": "Failed", "detail": detail}]} | extra


class KnownDefectsTests(unittest.TestCase):
    def test_registers_only_declared_failures(self):
        added, changed, stale = known_defects.plan([row(), row("Failed", case_id="B"), row("AwaitingBaseline", case_id="C")], [])
        self.assertEqual((["A"], [], []), ([e["caseId"] for e in added], changed, stale))
        self.assertEqual(("CMD-900", "Il", "Observe", "stdout"), tuple(added[0][k] for k in ("defectId", "mode", "stage", "assertionId")))

    def test_reports_changed_and_recovered(self):
        entry = known_defects.to_entry(row())
        self.assertEqual(([], [], []), known_defects.plan([row()], [entry]))
        added, changed, stale = known_defects.plan([row(detail="stdout 不匹配。预期: 1，实际: 3")], [entry])
        self.assertEqual((0, 1, 0), (len(added), len(changed), len(stale)))
        self.assertEqual([entry], known_defects.plan([row("KnownDefectRecovered")], [entry])[2])
        self.assertEqual(([], [], []), known_defects.plan([row("Passed", case_id="B")], [entry]))

    def test_fragment_stops_before_volatile_text(self):
        for tail in ("__lambda_4 missing", "2026-12-24 23:00", "/private/var/x", "\x1b[31m", "\nsecond line", "Id: 29)", "(Code=EXIT_139)"):
            self.assertEqual("ROSLYN_COMPILE_ERROR:", known_defects.fragment("ROSLYN_COMPILE_ERROR: " + tail))
        with self.assertRaises(ValueError):
            known_defects.to_entry(row(detail="/tmp/only"))


if __name__ == "__main__":
    unittest.main()
