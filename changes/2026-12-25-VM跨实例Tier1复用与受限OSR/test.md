# 验证记录

基线 `6e727743b`，2026-12-25，Apple Silicon、macOS、.NET 10.0.0、Release。只做了定向测试和小探针，**没有运行正式性能长测，以下数字不能作为 G1–G7 的发布证据**。

## 1. 正确性

| 范围 | 结果 |
|---|---|
| 新增用例 `VmSharedTier1Tests`、`VmLoopEntryTests` | 36 项通过 |
| `Backends.VirtualMachine` 全部用例（含上述新增） | 802 项通过，0 失败，0 跳过 |
| `python3 tools/dev_check.py` | 布局通过；全解决方案 0 警告、0 错误；Architecture 77 项通过 |

```bash
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter 'FullyQualifiedName~Backends.VirtualMachine'
```

| 要求 | 用例 |
|---|---|
| 跨实例首次进入即采用，零构建 | `SecondVm_AdoptsOnFirstEntryWithoutBuilding` |
| 单次进入的长循环逐个实例传递 | `SingleEntryLoop_SharesHeatThenDelegate` |
| 冷短脚本零编译、不留缓存（G3） | `ColdScript_BuildsAndSharesNothing` |
| 根函数与内联依赖换版、重新加载 | `ChangedRootOrInlinedDependency_IsNotAdopted`、`ReloadedBytecode_StartsCold` |
| 全局变量与分层状态隔离 | `AdoptedDelegate_UsesOwnGlobalsAndOwnTargetTiers` |
| 策略隔离、默认关闭 | `SharingIsOptIn_AndIgnoredByInstanceBoundConfigurations` |
| 依赖外部类时不发布，构建失败不重复 | `ExternalBaseClass_IsNotShared`、`FailedBuild_IsNotRepeatedByLaterVms` |
| 并发发布、容量淘汰、回收 | `ConcurrentVms_PublishAndAdoptWithoutCrossTalk`、`Capacity_EvictsLeastRecentlyUsed`、`Cache_RetainsNeitherVmsNorBytecodeFile`、`LiveBytecodeFile_DoesNotRetainPublishingVm` |
| OSR 状态延续、无重放 | `Replacement_ContinuesFromAnyIteration`（5 种循环，各在第 1–40 次回跳处替换） |
| OSR 溢出、混合类型、异常一致 | `Replacement_KeepsMixedKinds`、`Replacement_MatchesOverflowAndRecovers`、`ErrorAfterReplacement_MatchesBytecode` |
| OSR 安全拒绝与失败回退 | `UnsafeLoop_StaysInBytecode`、`AsyncLoop_StaysInBytecode`、`FailedOrDisabledReplacement_ContinuesInBytecode` |

没有覆盖：模块 VM 与主 VM 混用时的共享、替换期间从其他线程附加调试器（与现有编译委托的限制相同）。

## 2. 小探针

3 个进程，每个 3 轮预热、7 轮测量，单位 ms，取进程中位数的中位数。

| 负载与口径 | eager | adaptive | shared | osr | shared-osr | shared-osr 对 eager |
|---|---:|---:|---:|---:|---:|---:|
| `SingleLongLoop_1M` M1 | 12.46 | 19.87 | 50.74 | 10.79 | 11.10 | −11% |
| `SingleLongLoop_1M` M3 | 2.26 | 18.31 | 2.21 | 11.35 | 2.16 | −4% |
| `ArithmeticLoop_50k` M1 | 6.51 | 2.80 | 2.79 | 4.98 | 5.19 | −20% |
| `ArithmeticLoop_50k` M3 | 0.121 | 2.709 | 0.120 | 4.978 | 0.121 | 0% |
| `ArithmeticLoop_10` M1 | 6.450 | 0.0048 | 0.0060 | 0.0047 | 0.0059 | 近似零 |
| `FunctionCall_8Args_30k` M1 | 20.79 | 26.81 | — | — | 26.79 | **+29%** |
| `FunctionCall_8Args_30k` M3 | 0.493 | 11.97（离散 196%） | — | — | 0.475 | −4% |

- 原先不达标的两项（单次长循环 M1、跨 VM 的 M3）在探针里都回到 10% 以内。
- `shared` 单独开启时 `SingleLongLoop_1M` 的 M1 为 50.74 ms，三个进程一致。只跑这一个负载时为 20.42 ms，与 `adaptive` 的 20.22 ms 相当。推测是同一进程里先跑的负载很少走字节码循环，CLR 还没有优化该循环，未做进一步验证。正式测量必须每个负载独立进程。
- `ArithmeticLoop_10` 在共享策略下首次执行约多 0.001 ms，低于 G3 的 0.005 ms 绝对容差，来源未单独测量。
- 八参调用的 M1 仍比 `Eager` 慢 29%。它不在 G4 的 M1 条款内，两项改动都不针对它：该函数含调用，不能替换。

帧循环的分支辅助方法有改动，另用基线源码构建的程序对照 `SingleLongLoop_1M`：`off` 的 M2 为 18.07 对基线 19.19，M3 为 17.76 对 18.44；`adaptive` 的 M3 为 19.91 对 18.92，在离散度 9% 以内。`FunctionCall_8Args_30k` 的 `eager` 对基线：M1 慢 3%，M2、M3 没有变慢，但基线离散度达 21%–27%。G1 仍需正式复测。

## 3. 未完成

1. 按[验收协议](design.md#4-验收协议)用最终代码重跑 G1–G7，包括 M4 与 30 分钟长时测试；具体命令、负载闸与待跑条件见[第 4 节](#4-正式测量工具与待跑条件未开始)。**正式测量、M4 与长测均尚未开始。**
2. 默认档七个项目与性能档没有运行。

## 4. 正式测量工具与待跑条件（未开始）

### 4.1 2026-12-25 限定修复记录

基线 `541b0c7edecf3e3107595f2f156dca9e7b4cdd72`，原冻结候选 tree `b9ab32233a9f4320678a32237babb5b82a0ebc64`，Apple Silicon、macOS、.NET 10.0.0、Release。只做了定向正确性测试、工具合成自测和布局自检，**没有启动正式性能、M4 或 30 分钟 soak**。

#### 原失败根因与证据

原 `VmLoopEntryTests.Replacement_KeepsOverflowAndMixedKinds` 在 Off 参考调用处即失败：旧测试让 `value <- value * 2` 运行 40 轮，依赖旧行为把 int 溢出提升为 long；当前 CMD025 三端规定 int 溢出抛 `OVERFLOW_ERROR`，Off 参考在第 31 次乘法（`i == 30`）溢出，位置 `7:38`、信息 `数值溢出: 整数乘法`。这不是 OSR 缺陷，未修改产品整数溢出语义或既有 OSR 入口实现。

以下证据日志/TRX 只记录可移植 basename，文件存放于执行者指定的外部 evidence 目录，不把私有位置写入仓库：

- 第一轮修复前失败日志：`before-fail.log`、TRX `before-fail.trx`（1 项失败，退出码 1）
- 第一轮修复后定向日志：`after-loopentry.log`、TRX `after-loopentry.trx`（19 项通过，退出码 0）
- 第一轮全量 VM 定向日志/TRX：`after-vm-backends.log`、`after-vm-backends.trx`（859 项通过，退出码 0）
- 第一轮门禁工具合成自测日志：`gate-tools.log`（59 项通过，退出码 0）
- 第一轮 SharedOsr 专用构建日志：`build-sharedosr.log`（退出码 0）
- 第一轮默认 Eager / 环境变量隔离日志/TRX：`default-eager-env-isolation.log`、`default-eager-env-isolation.trx`（1 项通过，退出码 0）
- 第一轮布局与自检日志：`dev-check.log`（退出码 0）
- 本轮停止前全量 VM 日志：`after-marker-vm-backends.log`（859 项通过，退出码 0）
- 本轮停止前默认 Eager / 环境隔离日志/TRX：`after-marker-default-eager-env-isolation.log`、`after-marker-default-eager-env-isolation.trx`（1 项通过，退出码 0）
- 本轮门禁工具合成自测（65/65 通过，退出码 0；basename 以该轮实际产物为准）；四个真实 VM DLL 的 Eager/Off/Adaptive/SharedOsr metadata 标记与 SHA 各不相同，Off 冒充 SharedOsr 的 `register` 反例退出码 4；普通 Benchmark 构建完成。`VmJitBuildPolicy` 由同一常量同时控制 metadata 与 Default，本轮 Python metadata parser 实查了所构建 DLL。

以上仅为定向、合成与构建证据：正式 G1–G7、M4 采样、30 分钟 soak 仍未运行，第三项技术身份独立审核尚未完成，不能声称通过。原阈值、样本量（G4 旧阈值与原三项 M2、M3/M3c 全部 21、M4 8 项；G1 至少 10 进程；G7 固定/轮换各 1800 秒）及 Eager 默认均未改变。

修复把用例拆成两项：

| 用例 | 覆盖 |
|---|---|
| `Replacement_KeepsMixedKinds` | 非溢出混合类型（int 值、double 数值、bool 标志）；阈值 `1,29,30,31,32,33,45,50,51`，结果与 Off 一致，实际 `LoopEntries` 为阈值不超过循环回跳数时 1、否则 0 |
| `Replacement_MatchesOverflowAndRecovers` | 溢出场景阈值 `1,15,29,30,31,32,45`：阈值 ≤30 时在溢出前替换（实际 `LoopEntries=1`），阈值 ≥31 时溢出发生在达到阈值前（实际 `LoopEntries=0`，不强制不可能发生的 OSR）；Off 与 OSR 的异常类型 `OverflowError`、`ErrorCode=OVERFLOW_ERROR`、`Position`、`OriginalMessage` 完全一致（含 `整数乘法`），复用同一 VM 执行 `grow(5)` 恢复正常且与 Off 一致 |

#### 本次定向结果

| 检查 | 结果 |
|---|---|
| `VmLoopEntryTests`（含新增两项） | 19 项通过，0 失败，0 跳过（退出码 0） |
| `Backends.VirtualMachine` 全部用例 | 859 项通过，0 失败，0 跳过（退出码 0；修复前 858 项 857 通过 / 1 失败） |
| `test_gate_tools.py` 合成自测 | 59 项通过，0 失败（退出码 0；原 48 项 + G4 shared-osr 相关 11 项） |
| `-p:O8VmJitDefault=SharedOsr` 专用构建编译 | 0 警告、0 错误（退出码 0） |
| 普通构建在 `O8VmJitDefault=SharedOsr` 环境变量下默认仍为 Eager | `VmJitPolicyTests.DefaultConstructor_KeepsEagerPolicy` 1 项通过（退出码 0） |
| `python3 tools/dev_check.py` | 通过（退出码 0）：布局通过；全解决方案 Debug 增量编译 0 警告 0 错误；Architecture 77 项通过；契约用例 3376 项通过（含受影响 2 项） |

门禁测量选择只新增显式、默认关闭的 `gates.py --g4-arm shared-osr`：默认仍判 `adaptive`；显式时 G4/M4 改用 `shared-osr` 真实 arm 与 `SharedOsr` 专用构建，G3 另按原零编译/原阈值验证 `shared-osr`（保留原 `adaptive` 规则），G7 另增 `shared-osr` 固定与轮换各 30 分钟（保留原 `adaptive`/`tier2` 必测项）。原场景、配对样本要求、时长、严格身份与数值均未减少；`shared-osr` 样本必须带 `Mode=Adaptive`、`Diagnostics` 中 `adopted=`/`osr=` 且 `SingleLongLoop_1M` 的 `osr>0`，M4 必须登记真实 `SharedOsr` 默认策略并与 `Eager`/`Adaptive` 保持不同 `Old8Lang.VirtualMachine.dll` 摘要；错误 arm、缺数据、伪装或超阈值在合成自测中均返回非 0（3/4/1）。

### 4.2 真实可执行命令（待低负载串行阶段执行）

以下命令仅为正式阶段记录，本次未执行。先由执行者选择并核验四个外部路径变量；请在执行前设置四个路径变量，不嵌入个人路径，也不使用 shell 尖括号占位符。`SAMPLES` 为待创建的样本根目录（建议 `changes/2026-12-25-VM跨实例Tier1复用与受限OSR/artifacts/formal-阶段-UTC时间/`）；构建输出按 arm 分目录互不覆盖。

```bash
# 正式低负载串行阶段执行；本次只记录不执行。
set -euo pipefail
: "${ROOT:?请设置候选源码绝对根目录}"
: "${SAMPLES:?请设置新的证据和构建输出目录}"
: "${BASELINE_ROOT:?请设置独立的旧基线 worktree 目录}"
: "${HARNESS_ROOT:?请设置已核验的旧测量工具存档目录}"
export ROOT SAMPLES BASELINE_ROOT HARNESS_ROOT

# 0. 核对路径和旧测量文件身份，只有已核验的九个文件允许覆盖。
# HARNESS_ROOT 是旧 A1 的 measurement-only 存档参考；不得把旧存档直接登记为 Git 工作树。
python3 -I - <<'PY_HARNESS'
import hashlib, json, os
from pathlib import Path

root, samples, baseline, harness = (Path(os.environ[name]).resolve()
    for name in ("ROOT", "SAMPLES", "BASELINE_ROOT", "HARNESS_ROOT"))
if len({root, samples, baseline, harness}) != 4 or baseline.exists():
    raise SystemExit("四个目录必须互不相同，BASELINE_ROOT 不应存在")
if not root.is_dir() or not harness.is_dir():
    raise SystemExit("候选根目录或测量存档不存在")
expected = {
  "Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs": "02fa55f0d8e7342e20162aaf808df9c7bdf1ae68109147da9e2a68f389680f04",
  "Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs": "db052de2e8045c861874caa9a5e33d1ae9be895d916e7b954694c5e27fb92f08",
  "Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs": "05c4a2c093209f00e047856d3bc0d5e8861ef9a2c045cbf002f402be5bfd9a32",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringBenchmarkRunner.cs": "f7666804c280b7d58a63d252b54b35fba713aa09a69263fd5dea0a036703871c",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringMeasurement.cs": "ebc1e322dbf86cb519cb0e117d0a036544ca7c3d48ba09c69b9c02156f03db7d",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringPolicies.cs": "db9050d32b2a10cdb20e285911a468e1fb085d70efc22ee1f27afca81a210497",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringScenarioCatalog.cs": "b86a07dcd1b3c3ea55bde9f6127fe8a74688fbe3c4e17e9a739a0c14519e2445",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringSoakRunner.cs": "2a719169a6bbe14ee09ec7f44ae4492dc838c70cc720735ce612172b3529f079",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringStatistics.cs": "795e09cd368688bfa4225ce989921401789c4c27f8624cd3fbe5960b0a182c40"
}
for rel, digest in expected.items():
    p = harness / rel
    if not p.is_file() or hashlib.sha256(p.read_bytes()).hexdigest() != digest:
        raise SystemExit(f"旧测量文件缺失或哈希不符: {rel}")
PY_HARNESS

# 独立 detached worktree，精确核对原始G1提交；只复制上面核验过的九个测量文件。
git -C "$ROOT" worktree add --detach "$BASELINE_ROOT" 335615e97570ccffee19c5a33b0788b32f4fd893
test "$(git -C "$BASELINE_ROOT" rev-parse HEAD)" = "335615e97570ccffee19c5a33b0788b32f4fd893"
python3 -I - <<'PY_OVERLAY'
import hashlib, os, shutil, subprocess
from pathlib import Path
baseline, harness = (Path(os.environ[name]).resolve()
    for name in ("BASELINE_ROOT", "HARNESS_ROOT"))
expected = {
  "Old8Lang.Benchmarks/Entry/BenchmarkArgumentParser.cs": "02fa55f0d8e7342e20162aaf808df9c7bdf1ae68109147da9e2a68f389680f04",
  "Old8Lang.Benchmarks/Entry/BenchmarkCommand.cs": "db052de2e8045c861874caa9a5e33d1ae9be895d916e7b954694c5e27fb92f08",
  "Old8Lang.Benchmarks/Entry/BenchmarkProgram.cs": "05c4a2c093209f00e047856d3bc0d5e8861ef9a2c045cbf002f402be5bfd9a32",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringBenchmarkRunner.cs": "f7666804c280b7d58a63d252b54b35fba713aa09a69263fd5dea0a036703871c",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringMeasurement.cs": "ebc1e322dbf86cb519cb0e117d0a036544ca7c3d48ba09c69b9c02156f03db7d",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringPolicies.cs": "db9050d32b2a10cdb20e285911a468e1fb085d70efc22ee1f27afca81a210497",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringScenarioCatalog.cs": "b86a07dcd1b3c3ea55bde9f6127fe8a74688fbe3c4e17e9a739a0c14519e2445",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringSoakRunner.cs": "2a719169a6bbe14ee09ec7f44ae4492dc838c70cc720735ce612172b3529f079",
  "Old8Lang.Benchmarks/Benchmarks/VM/Tiering/VmTieringStatistics.cs": "795e09cd368688bfa4225ce989921401789c4c27f8624cd3fbe5960b0a182c40"
}
for rel, digest in expected.items():
    source, target = harness / rel, baseline / rel
    if hashlib.sha256(source.read_bytes()).hexdigest() != digest:
        raise SystemExit(f"测量文件哈希发生变化: {rel}")
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)
    if hashlib.sha256(target.read_bytes()).hexdigest() != digest:
        raise SystemExit(f"测量文件复制校验失败: {rel}")
def paths(*args):
    output = subprocess.check_output(["git", "-C", str(baseline), *args])
    return {os.fsdecode(p) for p in output.split(bytes([0])) if p}
actual = paths("diff", "--name-only", "-z", "HEAD") | paths("ls-files", "--others", "--exclude-standard", "-z")
if actual != set(expected):
    raise SystemExit(f"旧基线变化路径不符，停止: {actual ^ set(expected)}")
PY_OVERLAY
git -C "$BASELINE_ROOT" status --porcelain
# 任一身份核验失败立即停止；禁止用候选构建冒充旧基线。

# 1. G1 baseline（旧提交独立源码根）与 candidate（当前工作树，普通构建默认 Eager）；各自独立输出
(cd "$BASELINE_ROOT" && dotnet build Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-incremental -o "$SAMPLES/build/baseline")
(cd "$ROOT" && dotnet build Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-incremental -o "$SAMPLES/build/candidate")

# 2. M4 专用构建：同一工作树，来自 Old8Lang.App 真实 CLI；依次低负载构建，独立输出
# Eager 不传属性；Off/Adaptive/SharedOsr 各用 -p:O8VmJitDefault=...；Eager 与 SharedOsr 必须是两种 DLL 身份
dotnet build "$ROOT/apps/Old8Lang.App/Old8Lang.App.csproj" -c Release --no-incremental -o "$SAMPLES/build/m4/Off" -p:O8VmJitDefault=Off
dotnet build "$ROOT/apps/Old8Lang.App/Old8Lang.App.csproj" -c Release --no-incremental -o "$SAMPLES/build/m4/Adaptive" -p:O8VmJitDefault=Adaptive
dotnet build "$ROOT/apps/Old8Lang.App/Old8Lang.App.csproj" -c Release --no-incremental -o "$SAMPLES/build/m4/Eager"
dotnet build "$ROOT/apps/Old8Lang.App/Old8Lang.App.csproj" -c Release --no-incremental -o "$SAMPLES/build/m4/SharedOsr" -p:O8VmJitDefault=SharedOsr

# 3. 登记身份：baseline/candidate 用各自目录的 Old8Lang.Benchmarks.dll；M4 用各自 App 目录的 Old8Lang.App.dll
python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/gate_identity.py" register \
  --builds "$SAMPLES/builds.json" --label baseline \
  --dll "$SAMPLES/build/baseline/Old8Lang.Benchmarks.dll" \
  --root "$BASELINE_ROOT" --commit 335615e97570ccffee19c5a33b0788b32f4fd893
python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/gate_identity.py" register \
  --builds "$SAMPLES/builds.json" --label candidate \
  --dll "$SAMPLES/build/candidate/Old8Lang.Benchmarks.dll" --root "$ROOT"
python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/gate_identity.py" register \
  --builds "$SAMPLES/builds.json" --label Eager \
  --dll "$SAMPLES/build/m4/Eager/Old8Lang.App.dll" --root "$ROOT" --default-policy Eager
python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/gate_identity.py" register \
  --builds "$SAMPLES/builds.json" --label Adaptive \
  --dll "$SAMPLES/build/m4/Adaptive/Old8Lang.App.dll" --root "$ROOT" --default-policy Adaptive
python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/gate_identity.py" register \
  --builds "$SAMPLES/builds.json" --label SharedOsr \
  --dll "$SAMPLES/build/m4/SharedOsr/Old8Lang.App.dll" --root "$ROOT" --default-policy SharedOsr
python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/gate_identity.py" register \
  --builds "$SAMPLES/builds.json" --label Off \
  --dll "$SAMPLES/build/m4/Off/Old8Lang.App.dll" --root "$ROOT" --default-policy Off

# 4. M1–M3：每负载/策略独立进程，G1 至少 10 个进程，5 预热/21 轮；显式 shared-osr 由门禁核对实际标记
python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/isolated_recheck.py" \
  --builds "$SAMPLES/builds.json" --out "$SAMPLES/m1-m3" --processes 10 \
  --arms baseline,eager-host,eager,off,observe,adaptive,shared-osr,tier2 --limit 60 --max-wait 7200

# 5. M4：显式 SharedOsr 与 Eager 对照，4 负载 × 2 格式，15 个独立进程
python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/m4_end_to_end.py" \
  --builds "$SAMPLES/builds.json" --out "$SAMPLES/m4" --arms Off,Adaptive,Eager,SharedOsr --runs 15 --limit 60 --max-wait 7200

# 6. M5：原 adaptive、tier2 与显式新增 shared-osr 各固定/轮换 30 分钟；另需 eager 对照固定/轮换
for policy in adaptive tier2 shared-osr eager; do
  for mode in fixed rotating; do
    python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/m5_soak.py" \
      --builds "$SAMPLES/builds.json" --out "$SAMPLES/soak-$policy-$mode" --policy "$policy" --mode "$mode" --seconds 1800
  done
done

# 7. 判定：显式 G4 arm；缺任一 soak 目录、错误 arm、超阈值均非 0
python3 "$ROOT/changes/2026-12-22-VM自适应分层JIT与热点优化/artifacts/gates.py" \
  --gates G1,G2,G3,G4,G5,G6,G7 --g4-arm shared-osr --root "$ROOT" --out "$SAMPLES/verdict.json" \
  --run "$SAMPLES/m1-m3" --m4 "$SAMPLES/m4" \
  --soak "$SAMPLES/soak-adaptive-fixed" --soak "$SAMPLES/soak-adaptive-rotating" \
  --soak "$SAMPLES/soak-tier2-fixed" --soak "$SAMPLES/soak-tier2-rotating" \
  --soak "$SAMPLES/soak-shared-osr-fixed" --soak "$SAMPLES/soak-shared-osr-rotating" \
  --soak "$SAMPLES/soak-eager-fixed" --soak "$SAMPLES/soak-eager-rotating"
```

### 4.3 严格负载闸、DLL 身份与低负载待跑条件

- **严格负载闸**：`isolated_recheck.py`、`m4_end_to_end.py` 默认 `--limit 60`（单核为 100），`LoadGate` 在外部 CPU 高于上限时等待（默认 `--max-wait 7200` 秒，超时退出 3 并保留不完整证据）；采样期间 `Monitor` 记录每秒外部 CPU，样本均值超过 60 则作废重测并写入 `discarded.json`；`gates.py` 拒绝 `ExternalCpu > 60` 的样本。`m5_soak.py` 只记录外部负载，长测同样需在低负载串行阶段运行。
- **样本目录**：本次限定修复与停止前的日志/TRX 只以 basename 列于 §4.1，存放在执行者指定的外部 evidence 目录，不写私有位置到仓库；正式样本待写入 `$SAMPLES`（建议 `changes/2026-12-25-VM跨实例Tier1复用与受限OSR/artifacts/formal-阶段-UTC时间/`），本次未创建任何正式样本。
- **DLL 身份**：G1 对照为 `baseline`（旧提交独立源码根构建，登记 `Old8Lang.Benchmarks.dll`）与 `candidate`（当前工作树普通构建，登记 `Old8Lang.Benchmarks.dll`）；M4 对照为来自 `Old8Lang.App.csproj` 真实 CLI 的 `Off`/`Adaptive`/`Eager`/`SharedOsr`，各登记各自输出目录的 `Old8Lang.App.dll`。身份以构建产物中的实际 metadata 为准，而非命令行自报的 `defaultPolicy`：必须实测 Off/Adaptive/Eager/SharedOsr 四个真实默认策略标记，且 `Old8Lang.VirtualMachine.dll` 摘要互不相同；`VmJitBuildPolicy` 由同一常量同时控制 metadata 与 Default，本轮 Python metadata parser 实查了所构建 DLL，四个真实 VM DLL 标记与 SHA 均不同（仅报告已有实测，不新增测量）；`Adaptive` 与 Tier 2 不会因该属性默认启用。`gate_identity.py register` 记录源码分类摘要、提交、构建 DLL 摘要，`verify_build` 在采样前与判定时复核磁盘产物；旧 A1 `baseline-tool` 仅作身份参考，不是 Git worktree，不能复用或替代精确旧提交 checkout。
- **低负载待跑条件**：同机、同架构、同 SDK/运行时、同电源模式与 Release 配置；无其他构建、测试、代理或后台任务，外部 CPU 均值持续 ≤60（单核 100）；各负载、各策略独立进程并轮换顺序；G1 10 进程、每进程 5 预热/21 轮；M4 15 个独立进程；M5 固定/轮换各 30 分钟、60 个采样点。全部经共享串行锁运行，正式测量、M4 与 30 分钟 soak **尚未开始**，留待后续低负载串行阶段。
