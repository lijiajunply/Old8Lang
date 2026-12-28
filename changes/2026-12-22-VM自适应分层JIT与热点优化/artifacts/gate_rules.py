"""门禁的声明与统计口径：负载清单、比较项、退出码。阈值来自 test.md 第 4 节，不在此放宽。"""
from __future__ import annotations

import math
import statistics

PASS, FAIL, INSUFFICIENT, INVALID = "通过", "不通过", "证据不足", "数据无效"
EXIT_PASS, EXIT_FAIL, EXIT_INSUFFICIENT, EXIT_INVALID, EXIT_MISMATCH, EXIT_TIMEOUT = 0, 1, 2, 3, 4, 124

SCENARIOS = [
    "ArithmeticLoop_10", "ArithmeticLoop_50k", "FunctionCall_8Args_30k", "ObjectFieldAndMethod_20k",
    "PolymorphicDispatch_10k", "SmallCalls_10", "SmallCalls_40", "Polymorphic_1Types", "Polymorphic_2Types",
    "Polymorphic_4Types", "Polymorphic_5Types", "Polymorphic_8Types", "Polymorphic_16Types",
    "Monomorphic_StaticInline", "ObjectCreateAndField_10k", "CollectionList_10k", "SingleLongLoop_1M",
    "ClosureWriteBack_10k", "ExceptionDense_1k", "FunctionFanOut_12x600", "ReceiverPhases_9k",
]
COLD_SCENARIOS = ("ArithmeticLoop_10", "SmallCalls_10", "SmallCalls_40")
METRICS = {"M1": "M1FirstMs", "M2": "M2StableMs", "M3": "M3ExecuteMs", "M3c": "M3ConstructAndExecuteMs"}
M4_LOADS = ("短脚本 10 次循环", "循环 5 万次", "单次长循环 96 万次", "小函数 2 万次调用")
M4_FORMATS = (".old8", ".o8c")
GATES = ("G1", "G2", "G3", "G4", "G5", "G6", "G7")
# G4 的候选 arm 默认保持 adaptive；显式选择 shared-osr 只影响 G4/M4 及额外的 G3/G7 验证。
G4_ARMS = ("adaptive", "shared-osr")
G4_M4_ARMS = {"adaptive": "Adaptive", "shared-osr": "SharedOsr"}
# G1 的旧基线提交来自原方案（2026-12-22 test.md / G1与门禁收口.md）：335615e9，独立目录只加入测量代码。
G1_BASELINE_COMMIT = "335615e97570ccffee19c5a33b0788b32f4fd893"
# 被测 DLL 内 [assembly: AssemblyMetadata] 的默认策略允许值；旧基线提交没有该 marker。
VM_POLICY_MARKERS = ("Off", "Adaptive", "Eager", "SharedOsr")
LEGACY_BASELINE_POLICY = "Absent"
EXPECTED_VM_POLICY = {"baseline": LEGACY_BASELINE_POLICY, "candidate": "Eager",
                      **{policy: policy for policy in VM_POLICY_MARKERS}}
# 长测段实际策略标识（由 VmTieringPolicies 从实例实际策略对象读取，区分 adaptive 与 shared-osr）。
SOAK_POLICY_MARKERS = {"eager": "eager", "adaptive": "adaptive", "tier2": "tier2", "shared-osr": "shared-osr"}

# 单核为 100。采样与判定共用，超限样本不得参与判定。
EXTERNAL_CPU_LIMIT = 60.0
# 顺序统计量给出精确 95% 区间至少需要 6 对样本；G1 另按收口方案要求 10 个进程。
MINIMUM_PROCESSES = {"G1": 10}
DEFAULT_MINIMUM_PROCESSES = 6
M4_MINIMUM_RUNS = 15
ROUNDS = 21
SEQUENCE_LENGTH = 40

SOAK_MODES = ("fixed", "rotating")
SOAK_REQUIRED = ("adaptive", "tier2")
SOAK_SECONDS = 1_800
SOAK_SAMPLES = 60
SOAK_TRACKED_LIMIT = 1_024
# 每轮分配量的数值噪声实测约 0.004%；超过 0.1% 视为出现新增逐调用分配。
SOAK_ALLOCATION_NOISE = 0.001


def soak_required(g4_arm: str = "adaptive") -> tuple[str, ...]:
    """原 G7 必测策略不变；显式 shared-osr 另加固定与轮换长测。"""
    return (*SOAK_REQUIRED, "shared-osr") if g4_arm == "shared-osr" else SOAK_REQUIRED


def comparisons(gate: str, g4_arm: str = "adaptive") -> list[tuple[str, str, str, str, float]]:
    """返回 (负载, 指标, 新, 参照, 允许增幅)；负的增幅表示必须至少改善这么多。"""
    if g4_arm not in G4_M4_ARMS:
        raise ValueError(f"未知 G4 arm '{g4_arm}'")
    if gate == "G1":
        # eager-host 与旧版程序都经宿主公开入口创建虚拟机，构造路径相同。
        return [(s, m, "eager-host", "baseline", 0.05) for s in SCENARIOS for m in METRICS]
    if gate == "G2":
        return [(s, "M2", "observe", "off", 0.05) for s in SCENARIOS]
    if gate == "G3":
        arms = ("adaptive", "shared-osr") if g4_arm == "shared-osr" else ("adaptive",)
        return [item for arm in arms for s in COLD_SCENARIOS for item in (
            (s, "M1", arm, "off", 0.10), (s, "M1", arm, "eager", -0.50))]
    if gate == "G4":
        stable = ("ArithmeticLoop_50k", "FunctionCall_8Args_30k", "ObjectFieldAndMethod_20k")
        return [
            *((s, "M2", g4_arm, "eager", 0.10) for s in stable),
            ("SingleLongLoop_1M", "M1", g4_arm, "eager", 0.10),
            *((s, m, g4_arm, "eager", 0.10) for m in ("M3", "M3c") for s in SCENARIOS),
        ]
    if gate == "G5":
        many = [s for s in SCENARIOS if s == "PolymorphicDispatch_10k" or
                s.startswith("Polymorphic_") and s != "Polymorphic_1Types"]
        return [
            *((s, "M2", "adaptive", "off", 0.10) for s in many),
            *((s, "M2", "adaptive", "eager", 0.05) for s in ("Polymorphic_1Types", "Monomorphic_StaticInline")),
        ]
    if gate == "G6":
        return [
            ("Polymorphic_1Types", "M2", "tier2", "adaptive", -0.10),
            *((s, "M2", "tier2", "adaptive", 0.05) for s in SCENARIOS if s != "Polymorphic_1Types"),
        ]
    return []


def required_arms(gates: list[str], g4_arm: str = "adaptive") -> set[str]:
    return {arm for gate in gates for _, _, new, old, _ in comparisons(gate, g4_arm) for arm in (new, old)}


def median_interval(values: list[float]) -> tuple[float, float, float]:
    """中位数的无分布假设区间（顺序统计量），返回下界、上界与实际覆盖率；不足 6 个样本时覆盖率低于 95%。"""
    ordered = sorted(values)
    n = len(ordered)

    def coverage(k: int) -> float:
        return 1 - 2 * sum(math.comb(n, i) for i in range(k)) / 2 ** n

    k = 1
    while k < n // 2 and coverage(k + 1) >= 0.95:
        k += 1
    return ordered[k - 1], ordered[n - k], coverage(k)


def allowed_ratio(reference: float, limit: float) -> float:
    """参照低于 0.05 ms 时，允许的额外耗时取相对预算与 0.005 ms 中较大者。"""
    if limit > 0 and reference < 0.05:
        return 1 + max(limit, 0.005 / reference)
    return 1 + limit


def compare(new: dict[int, float], old: dict[int, float], limit: float) -> dict:
    """按原规则判定中位数之比，再用同序号配对比值的 95% 区间排除证据不足的“通过”。"""
    a, b = statistics.median(new.values()), statistics.median(old.values())
    allowed = allowed_ratio(b, limit)
    pairs = [new[i] / old[i] for i in sorted(new.keys() & old.keys())]
    low, high, coverage = median_interval(pairs)
    exceeded = a / b > allowed
    if exceeded:
        status = FAIL
    elif high > allowed or coverage < 0.95:
        status = INSUFFICIENT
    else:
        status = PASS
    return {
        "status": status, "exceeded": exceeded, "stable": low > allowed if exceeded else high <= allowed,
        "new": a, "reference": b, "ratio": a / b, "allowed": allowed, "interval": [low, high],
        "coverage": coverage, "pairedMedian": statistics.median(pairs), "n": len(pairs),
        "spread": [(max(v.values()) - min(v.values())) / statistics.median(v.values()) for v in (new, old)],
    }


def exit_code(statuses: list[str], mismatches: list[str]) -> int:
    """优先级 4、3、1、2、0；没有任何判定项同样算数据无效。"""
    if mismatches:
        return EXIT_MISMATCH
    if not statuses or INVALID in statuses:
        return EXIT_INVALID
    if FAIL in statuses:
        return EXIT_FAIL
    return EXIT_INSUFFICIENT if INSUFFICIENT in statuses else EXIT_PASS
