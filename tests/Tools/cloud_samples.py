"""受信任的云端性能样本与阶段 5 长稳复算；不执行候选代码。"""
from __future__ import annotations

import csv
import math
import statistics
from pathlib import Path

ORDER = "ABBABAAB"  # ABBA、BAAB；A/A 完成后才允许 A/B。
ROUNDS = 21
WARMUP = 10
SCREEN_LIMIT = 0.10
NOISE_LIMIT = 0.05
SOAK_SECONDS = 1800


def number(value, *, positive=False) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ValueError("样本必须是数值")
    if not math.isfinite(value) or value < 0 or (positive and value <= 0):
        raise ValueError("样本必须有限且非负，计时必须大于零")
    return float(value)


def percentile(values, fraction):
    ordered = sorted(values)
    return ordered[max(0, math.ceil(len(ordered) * fraction) - 1)]


def metrics(report: dict, sha: str) -> dict:
    if report["Environment"]["GitCommit"] != sha:
        raise ValueError("性能报告提交与请求不符")
    if report["Environment"].get("Configuration") != "Release":
        raise ValueError("性能报告必须是 Release 构建")
    # 既有 CrossModeBaselineRunner.RunProcessCapture 把空 stdout 正式写为 "(clean)"。
    # 同时保留空字符串格式；未知值、真实改动及混入文本均拒绝。
    if report["Environment"]["GitStatusShort"] not in ("", "(clean)"):
        raise ValueError("性能报告工作树有改动")
    if report["WarmupIterations"] != WARMUP or report["MeasureIterations"] != ROUNDS:
        raise ValueError("性能预热或轮数不符")
    if report.get("HasFailures") is not False or report.get("FailedMetricCount") != 0:
        raise ValueError("性能报告含失败或不支持项")
    result = {}
    for scenario in report["Scenarios"]:
        operations = number(scenario["OperationsCount"], positive=True)
        for metric in scenario["CompilePhases"] + scenario["ExecutePhases"]:
            key = f"{scenario['Name']}/{metric['Backend']}/{metric['Phase']}"
            if key in result or metric["Supported"] is not True or metric.get("ErrorMessage"):
                raise ValueError(f"重复、失败或不支持的性能指标: {key}")
            rows = metric["Samples"]
            if len(rows) != ROUNDS or metric["SampleCount"] != ROUNDS:
                raise ValueError(f"原始样本不足: {key}")
            times = [number(row["ElapsedMs"], positive=True) for row in rows]
            allocated = [number(row["AllocatedBytes"]) for row in rows]
            gc = {name: sum(number(row[name]) for row in rows) for name in ("Gen0", "Gen1", "Gen2")}
            median = statistics.median(times)
            result[key] = {"medianMs": median, "p95Ms": percentile(times, .95),
                           "throughput": operations * 1000 / median,
                           "allocatedBytes": statistics.median(allocated), "gc": gc,
                           "workload": {name: scenario[name] for name in
                                        ("Name", "Category", "OperationsCount", "OperationUnit", "ExpectedResult")}}
    if not result:
        raise ValueError("性能报告零指标")
    return result


def compare(reports: list[tuple[str, dict]], a_sha: str, b_sha: str, calibration=None) -> dict:
    if [side for side, _ in reports] != list(ORDER):
        raise ValueError("必须按 ABBA、BAAB 完整采样")
    parsed = [(side, metrics(report, a_sha if side == "A" else b_sha)) for side, report in reports]
    keys = set(parsed[0][1])
    if any(set(items) != keys for _, items in parsed):
        raise ValueError("A/B 指标集合不一致")
    if any(items[key]["workload"] != parsed[0][1][key]["workload"]
           for _, items in parsed for key in keys):
        raise ValueError("A/B 场景输入元数据变化，不能作同负载比较")
    if calibration is not None and (set(calibration["metrics"]) != keys or any(
        parsed[0][1][key]["workload"] != calibration["metrics"][key]["A"][0]["workload"] for key in keys
    )):
        raise ValueError("A/A 与 A/B 的场景输入元数据变化")
    results = {}
    decision = "accepted"
    for key in sorted(keys):
        a = [items[key] for side, items in parsed if side == "A"]
        b = [items[key] for side, items in parsed if side == "B"]
        measurements = {}
        metric_status = "accepted"
        for field in ("medianMs", "p95Ms", "allocatedBytes"):
            paired = [(right[field] / left[field] - 1 if left[field] else 0. if right[field] == 0 else None)
                      for left, right in zip(a, b, strict=True)]
            delta = statistics.median(paired) if all(value is not None for value in paired) else None
            noise = ((max(abs(value) for value in paired) if delta is not None else None)
                     if calibration is None else calibration["metrics"][key]["measurements"][field]["noise"])
            status = "accepted"
            if noise is None or noise >= NOISE_LIMIT:
                status = "local-review"
            elif delta is None:
                status = "rejected" if calibration is not None else "local-review"
            elif abs(delta - SCREEN_LIMIT) <= noise or math.isclose(delta, SCREEN_LIMIT, abs_tol=1e-12):
                status = "local-review"
            elif calibration is not None and delta > SCREEN_LIMIT:
                status = "rejected"
            if status == "rejected" or (status == "local-review" and metric_status == "accepted"):
                metric_status = status
            measurements[field] = {"pairedDeltas": paired, "medianDelta": delta, "noise": noise, "decision": status}
        if metric_status == "rejected" or (metric_status == "local-review" and decision == "accepted"):
            decision = metric_status
        results[key] = {**measurements["medianMs"], "measurements": measurements,
                        "A": a, "B": b, "decision": metric_status}
    return {"decision": decision, "metrics": results, "screenLimit": SCREEN_LIMIT,
            "noiseLimit": NOISE_LIMIT, "order": ORDER,
            "scope": "hosted runner 筛查；不替代原方案规定的 Mac mini 精确裁决"}


def evaluate_soak(path: Path) -> dict:
    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    if len(rows) < 30 or rows[0]["Phase"] != "Warmup" or rows[-1]["Phase"] != "Final":
        raise ValueError("长稳分段样本不足或缺少首尾阶段")
    previous = -1
    previous_work = None
    for row in rows:
        elapsed = number(float(row["ElapsedSec"]))
        if elapsed < previous or (elapsed == previous and row is not rows[-1]):
            raise ValueError("长稳时间倒序或重复")
        if previous >= 0 and elapsed - previous > 180:
            raise ValueError("长稳采样中断超过三个间隔")
        previous = elapsed
        work = [number(float(row[key])) for key in ("VmIterations", "IlIterations", "MpmcBatches")]
        if previous_work and (any(x < y for x, y in zip(work, previous_work, strict=True))
                              or (elapsed > 0 and work == previous_work and row is not rows[-1])):
            raise ValueError("长稳工作量未推进")
        previous_work = work
        for key in ("ManagedHeapMB", "WorkingSetMB", "TotalAllocMB", "Gen0", "Gen1", "Gen2",
                    "ActiveThreads", "ThreadPayloads", "ActiveChannels", "ActiveResources"):
            number(float(row[key]))
    if float(rows[0]["ElapsedSec"]) != 0 or previous < SOAK_SECONDS:
        raise ValueError("长稳不足原定 30 分钟")
    steady = [row for row in rows if row["Phase"] in {"Steady", "Final"}]
    live = [number(float(row["ForcedLiveMB"])) for row in steady if row["ForcedLiveMB"]]
    if len(live) < 2 or not all(value > 0 for value in previous_work):
        raise ValueError("长稳缺少强制 GC 样本或有效工作量")
    middle = len(live) // 2
    first, second = statistics.median(live[:middle]), statistics.median(live[middle:])
    growth, allowed = second - first, max(5., first * .10)
    last = rows[-1]
    resource_growth = float(last["ActiveResources"]) - float(steady[0]["ActiveResources"])
    passed = growth <= allowed and resource_growth <= 16 and all(
        float(last[name]) <= 16 for name in ("ActiveThreads", "ThreadPayloads", "ActiveChannels"))
    return {"decision": "accepted" if passed else "rejected", "durationSeconds": previous,
            "samples": len(rows), "liveGrowthMb": growth, "allowedGrowthMb": allowed,
            "resourceGrowth": resource_growth}


def evaluate_concurrency(text: str) -> dict:
    expected = {(mode, workers): (40000 if mode == "Strong_40k" else workers * 10000)
                for mode in ("Strong_40k", "Weak_10kPerWorker") for workers in (1, 2, 4, 8)}
    expected.update({("ResourceManager.Channel", workers): workers * 2000 for workers in (1, 2, 4)})
    found = {}
    for line in text.splitlines():
        cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
        if not cells or cells[0] not in {"Strong_40k", "Weak_10kPerWorker", "ResourceManager.Channel"}:
            continue
        mode = cells[0]
        columns = 8 if mode == "ResourceManager.Channel" else 10
        if len(cells) != columns:
            raise ValueError("并发表格列数不符")
        worker_values = cells[1].split("P+")
        if len(worker_values) != 2 or not worker_values[1].endswith("C"):
            raise ValueError("并发 worker 形式不符")
        workers = int(worker_values[0])
        if worker_values[1] != f"{workers}C":
            raise ValueError("并发生产/消费 worker 数不一致")
        key = (mode, workers)
        if key not in expected or key in found:
            raise ValueError("并发组未知或重复")
        total = expected[key]
        if int(cells[2].replace(",", "")) != total or cells[-1] != f"PASS ({total}/{total})":
            raise ValueError("并发消息数或完整性不符")
        values = [number(float(cell.replace(",", ""))) for cell in cells[3:-1]]
        if not values[0] <= values[1] <= values[2] or values[3] <= 0:
            raise ValueError("并发时长分位数或吞吐无效")
        found[key] = {"messages": total, "values": values}
    if set(found) != set(expected):
        raise ValueError("并发证据必须完整覆盖八组 Strong/Weak 与三组单消息延迟")
    return {f"{mode}/{workers}": result for (mode, workers), result in sorted(found.items())}
