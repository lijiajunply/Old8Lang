# 第三轮性能与确定性验证：测试计划与记录

## 1. 初始状态（方案编写时，2026-12-05）

本节记录方案编写时的事实，不代表当前状态；实施记录见 §6。

本次仅编写方案。已阅读仓库开发流程 §4.1、测试指南 §1.1/§5、API 并发入口索引及实际 barrier/await/Channel/workflow 实现；未修改运行时、测试或基准代码，未运行新的构建、基准、压力或 CI。初始工作区包含上一轮评估文档及 AGENTS 索引修改，均保留。

历史性能/失败只作为 [评估依据](../2026-12-04-第二轮性能优化与长期稳定性/assessment.md)，不写成第三轮结果。

## 2. 现有执行入口（实施时使用，本次未执行）

从仓库根执行；先核实构建产物、测试名称及发现数量，零匹配不得算通过。

```bash
# 一些 CLI 测试依赖 Debug App，先满足该前置；正式性能仍用 Release
dotnet build Old8Lang.App -c Debug
dotnet build Old8Lang.sln -c Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~Old8Lang.Tests.Architecture'
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-build
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --settings Old8Lang.Tests/performance.runsettings

dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode-report --warmup 10 --rounds 21 --label round3-baseline-r1 --out changes/2026-12-05-第三轮性能与确定性验证/artifacts
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode --filter '*'
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --realworld --out changes/2026-12-05-第三轮性能与确定性验证/artifacts
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --soak --minutes 30 --interval-sec 60 --out changes/2026-12-05-第三轮性能与确定性验证/artifacts
```

分层报告 r2/r3 在独立进程改 label 顺序执行；不要并行采样。BDN 当前支持参数透传，正式 Job 与场景筛选在 A2 实施时按实际发现列表设置并记录；以上未假设新开关已存在。

barrier/await 当前专项入口：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~CyclicBarrier_PhaseCoordination_ExecutesCorrectly|FullyQualifiedName~AwaitInConditional'
```

新增压力/CPU/GC/耗时断言用例标 Category=Performance；只有关键粗阈值用例放 PerformanceSmoke，预算保持实测约 5～10 倍。默认档与性能档筛选相与，新测试若属于性能档必须显式指定 runsettings。

## 3. 必须覆盖的故障与边界

| 组别 | 故障/边界 | 结果与证据 |
|---|---|---|
| 基准/汇总 | 错误输出、空场景、少采样、子进程异常、超时、Skip/零匹配 | 非零或明确非通过状态；保留原始文件，不自动生成全绿 |
| barrier | 读得过早、worker 抛错、阶段乱序、共享列表写入竞态 | 有界等待和 Join、轨迹/精确结果，分离观测与运行时根因 |
| await | 同步/异步完成、注册竞争、分支合流、嵌套/实例隔离 | invocation/state/返回槽/终结次数，失败 seed 与反汇编 |
| VM/IL | 重绑定、动态参数/返回、混合类型/别名、异常与捕获写回 | 与原语义一致；内存/ALC/DLL 子进程按适用矩阵 |
| Channel | 空/满/超时/关闭/释放、单 writer 顺序、缺失/重复 | 唯一 ID 位图/记录、返回状态、清理与背压；不强加跨 writer 全局顺序 |
| 生命周期 | 缓存失效、宿主释放、闭包逃逸、线程结束 | 弱引用可回收、资源数量、最终版本完整 soak |

四套 .old8 按语法→解释→IL→VM 顺序执行，前一级失败停止；需要先构建 Debug CLI。用例按模式目录放置，// 注释、PrintLine 输出、负例末行 error。新增语法默认不在本轮范围，若变更需另补规范和四级专项。

## 4. 验收记录协议

- identity：提交+补丁+源码摘要+构建配置+DLL hash+实际运行时；记录本地/远程平台和工作区变更。
- correctness：命令、测试/场景数、PASS/FAIL/Skip、完整结果/故障注入、超时与原始失败，不只看进程 rc。
- performance：至少三独立进程/launch、A/B顺序、预热/样本、时间分布/分配/GC、原始警告、CPU/栈；先冻结阈值再改候选。
- soak：完整 1800 秒，预热窗口、至少每 60 秒样本、自然堆/强制 GC 存活量/工作集、资源与积压/完成量；拟沿用增长 ≤max(5 MB,10%)、静态资源增量≤16 的粗门禁，A2 按负载冻结并保留趋势检查。
- remote：当前提交 run URL、平台、步骤、发现数量、退出码及 artifacts；未运行不写通过。

产物拟放 artifacts/{identity,baseline,determinism,vm,il,channel,startup,final,soak}/；目录可按实际工具调整，但报告必须登记真实路径和命令。本次未建立虚构原始结果。

## 5. 本次方案检查与后续实测

本次检查五份方案文档的链接、阶段/任务一致性与差异空白。第三轮构建、功能、性能、长稳及远程 CI 均未执行；实施后在本文件按日期追加，不改写原始失败或历史报告。

## 6. 实施记录（2026-12-05）：A1 起点与 B1

### 6.1 A1 起点身份与门禁（修复前）

- 身份：提交 `b16e21ae2dd5f38edfcdff19251c3c9d36124ce5`（与 origin/master 一致），HEAD tree `515595db71304631e6292c93a7f1d4807d8efadd`；源码摘要 `08509538e66d90cfe3fe5799ce1b4ba04753edf91b6e4d768284b087a66b3471`（`.claude/skills` 为 gitlink 目录，shasum 有目录警告，按实际输出保留）。Release 二进制 SHA-256：App `cf6b7273c64840a94cf2c2d236457bf4c532c8d2c575a00205c35bc228a18ab5`、Benchmarks `4ff8fe74831dbce1dc720db23ad133e97fd8b14d93483837ea9b21f54b0e8a0f`、Tests `6e2ef285775d227c78549881c98299ceab535c0fb73e455a03ea526e263431c5`。完整清单见 [identity/manifest.md](artifacts/identity/manifest.md)。
- 环境：SDK 11.0.100（目标 `net10.0`），运行时 Microsoft.NETCore.App 10.0.0 / 11.0.0；macOS 27.2.1（26B131），arm64 Apple M4，16 GiB，AC 电源；采集负载 `load averages: 11.30 5.17 2.91`（构建刚结束）。
- 构建：`dotnet build Old8Lang.App -c Debug` 与 `dotnet build Old8Lang.sln -c Release` 均 0 警告 0 错误，日志 `artifacts/baseline/build-debug-app.log`、`build-release-sln.log`。
- 默认档：总数 7,604 = 通过 7,601 / 跳过 3 / 失败 0（50 s），日志 `artifacts/baseline/default-tests.log`、`results-default/default-tests.trx`。
- Architecture：73/73；Benchmarks 单元：43/43；DLL 边界（`FullyQualifiedName~Dll`）：59/59；日志与 trx 在 `artifacts/baseline/{architecture-tests,benchmarks-tests,dll-boundary-tests}.log`。
- 四套 `.old8` 串行（syntax→interpreter→compiler→vm，Debug CLI，`--no-build`）：92 / 192 / 159 / 82，全部通过，`SUITE_EXIT=0`、`ALL_EXIT=0`，日志 `artifacts/scripts/four-suites.log`。
- 远程 CI：`gh run list --commit b16e21ae...` 返回 `[]`，当前提交没有 workflow run；本轮不推送、不触发自动发布，记为待执行。
- 完整性能档、三端分层报告与 Phase5 realworld 放在 B1 修复后执行（版本变化见 6.4/6.5）；起点身份不包含这些结果。

### 6.2 B1 CyclicBarrier 三组对照（修复前，Release App）

测试脚本与独立进程运行器见 `artifacts/determinism/`：每个进程运行一个 `.old8` 脚本，外层 `timeout` 限时，逐轮日志保留。命令（均在仓库根执行）：

```bash
bash changes/2026-12-05-第三轮性能与确定性验证/artifacts/determinism/run-matrix.sh \
  changes/2026-12-05-第三轮性能与确定性验证/artifacts/determinism/barrier-original-observation.old8 50 60 <out>   # 组 1
bash .../run-matrix.sh .../barrier-join-shared-list.old8 20 120 <out>                                              # 组 2
bash .../run-matrix.sh .../barrier-per-worker-traces.old8 20 120 <out>                                             # 组 3
bash .../run-matrix.sh .../shared-add-stress.old8 10 120 <out>                                                     # 无屏障压力
```

| 组别 | 进程数 | 实际工作量 | 场景级失败 | 结论 |
|---|---|---|---|---|
| 组 1 原样控制（Sleep 500ms 观测，控制窗口外 Join） | 50 | 50 生命周期 | 3（3 次 `observed=8 final=8`，47 次 9/9） | 存在最终丢失写入；本样本未出现 `observed<final` 的纯早读 |
| 组 2 完成同步 + 共享列表 | 20 | 2,000 生命周期 | 229（11.45%；单进程 4～26 次） | Join 后仍缺项，排除「仅观测过早」 |
| 组 3 无数据竞态（每 worker 轨迹 + 原子阶段计数） | 20 | 2,000 生命周期 | 0 | barrier 阶段语义与完成正确 |
| 无屏障共享 List 压力（3 worker × 200 Add/轮） | 10 | 1,000 生命周期 | 999 | 并发 Add 稳定丢写，与 barrier 无关 |

说明：`run-matrix.sh` 的 `SUMMARY failed=` 只统计进程退出码；场景失败由脚本内 `failed` 计数输出，上表从各日志的 `total=… failed=…` 聚合。组 1 首次运行时 `t*.IsAlive` 写成属性导致 VM 报错，修正为方法调用后重跑，原始错误日志已覆盖删除，以 `group1-rerun.log` 为准。

### 6.3 B1 根因与修复

- 根因：VM 列表字面量为原生 `List<object?>`；`Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs` 的 `OpCode.CallMethod` 快路径直接 `listObj.Add(...)`（无锁），`ListAddMethod.ExecuteInVMInternal` 的原生 `IList` 慢路径同样无锁。解释器 `ListAddMethod.ExecuteInternal` 对 `ListLangValue` 一直以 `GetSyncRoot()` 加锁；`List<T>.Add` 的 `_size` 读改写在多线程下丢失更新，Join 只能保证执行完成、不能恢复已丢失的元素。barrier 本身在组 3 的 2,000 次生命周期中零违例。
- 运行时修复（最小、只改所属层）：
  - `Old8Lang.VirtualMachine/VM/VirtualMachine.Core.cs`：快路径在 `_globalsState.IsConcurrent` 时 `lock (listObj)` 包裹 `Add`；单线程路径保持原样。
  - `Old8Lang.Runtime/InstanceMethods/Implementations/List/ListAddMethod.cs`：VM 慢路径的原生 `IList` 分支改为 `lock (list)`，与解释器及 `ListLangValue` 路径一致。
  - 未改 `Old8Lang.Concurrency` 的 barrier 实现；未在测试中用重试、延长 Sleep 或降低并发掩盖问题。
- 测试修正（`Old8Lang.Tests/VirtualMachine/Concurrency/VMConcurrencyCyclicBarrierTests.cs`）：
  - `CyclicBarrier_PhaseCoordination_ExecutesCorrectly`：改为每 worker 独立轨迹列表 + `AtomicInt` 阶段计数 + 全部 `Join`；断言三阶段轨迹顺序、每阶段放行时计数=3、`violations=0`，移除 Sleep 观测。
  - 新增 `CyclicBarrier_ConcurrentSharedListAdds_NoLostWrites`：3 worker × 200 Add × 20 轮，Join 后每轮必须 600，锁定并发 Add 回归。
  - `CyclicBarrierAwait_AllParticipantsArrive_Unblocks`、`CyclicBarrier_Reusable_ExecutesCorrectly`、`CyclicBarrier_StressTest_ExecutesCorrectly` 的固定等待改为 `Join`；直接执行与 `ExecuteVMCode` 统一经 `ExecuteWithin`（20 s 外部超时 + 异常传播）。

### 6.4 B1 修复后验证

- 定向 xUnit：`VMConcurrencyCyclicBarrierTests` 12/12 通过（`artifacts/determinism/results-xunit-postfix/barrier-postfix.trx`）。
- 独立进程矩阵（修复后 Release，同一脚本与规模）：
  - 组 1：50/50 `observed=9 final=9`；
  - 组 2：2,000 生命周期 0 失败（修复前 229）；
  - 组 3：2,000 生命周期 0 失败；
  - 无屏障压力：1,000 生命周期 0 失败（修复前 999）。
- 修复后二进制 SHA-256：Runtime `d5ead36dce08e8f3bed41ddb114e7297e0ecacbc28ac6133a637ade6d4bb73fe`、VirtualMachine `8e1535585eed74aac1a8c899630bb067a91e1fcead9a4c448fa61663d76a4fc6`；App DLL 未变（`cf6b…`，仅依赖变化）。Tests DLL `b7645f7a3a805382728e1acf78a2e80a0bc849f67cc67148fe111bd810398abb`。
- 修复补丁存档：`artifacts/identity/b1-working-tree.patch`（291 行，SHA-256 `1d2371d8b11959b6e5c97002d1d044bd60d0f017a4056c67e304fc6cee533e13`），版本身份见 [identity/manifest.md](artifacts/identity/manifest.md)。

### 6.5 A1 修复后功能门禁（2026-12-05，Release）

- 默认档：7,605 = 通过 7,602 / 跳过 3 / 失败 0（51 s）。3 项跳过均为既有 StackOverflow 用例：`ErrorHandlingTests.DeepRecursion_ThrowsStackOverflowException_WhenExecuted`、`ErrorHandlingTests.InfiniteRecursion_ThrowsStackOverflowException_WhenExecuted`、`UnexpectedInputsTests.StackOverflow_CompilesAndExecutesCorrectly`（NotExecuted，保留，不计通过）。
- Architecture：73/73；Benchmarks 单元：43/43；DLL 边界：广谱 `FullyQualifiedName~Dll` 65/65（起点报告用类名过滤为 59/59，口径差异仅筛选范围，均 0 失败）。
- 日志与 trx：`artifacts/final/functional-gates.log`、`results-default/`、`results-arch/`、`results-bench/`、`results-dll/`。
- 四套 `.old8`（syntax→interpreter→compiler→vm，修复后 Debug CLI，`--no-build`，日志 `artifacts/final/four-suites-postfix.log`）：修复前后两套日志 `Total:` 均为 92 / 192 / 159 / 82，`SUITE_EXIT=0`、`ALL_EXIT=0`，0 失败；差异仅在于普通 `✅ PASS` 行 86 / 175 / 153 / 81，其余为 `✅ PASS (expected failure)` 行（脚本按约定把末行 `error` 的用例计为通过）。

### 6.6 A1 修复后性能采集（2026-12-05）

- 完整性能档：`performance.runsettings` 筛选 `(Category=Performance)|(Category=PerformanceSmoke)`，166 = 通过 166 / 跳过 0 / 失败 0（7 s），`PERF_EXIT=0`；非零匹配，trx 见 `artifacts/final/results-perf/perf.trx`，日志 `artifacts/final/performance-suite.log`。
- 三轮 `--cross-mode-report`：`round3-baseline-r1/r2/r3` 三个独立进程串行，日志 `artifacts/crossmode/{r1.log,r2r3real.log}`，`R1_EXIT=R2_EXIT=R3_EXIT=0`。产物 `artifacts/crossmode/cross_mode_round3-baseline-r{1,2,3}_*.{json,md}`（JSON 为 UTF-8 BOM）。
- 三轮环境一致：提交 `b16e21ae2dd5` + B1 未提交补丁（`GitStatusShort` 记录），Release，.NET 10.0.0；每轮 warmup=10、measure=21、11 个场景、`FailedMetricCount=0`、全部指标 Supported。`summarize.py` 校验三份 JSON 的 SampleCount 与 MeasureIterations 一致，`SUM_EXIT=0`；完整表见 [round3-summary.md](artifacts/crossmode/round3-summary.md)。
- 三轮中位数（median of medians，ms；完整 Backend/Phase 与分配见上述表）：

| Scenario | C# Hot | IL Hot | VM Hot | VM Construct+Exec | Interpreter Hot |
|---|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | 0.028 | 0.112 | 2.657 | 2.659 | 12.095 |
| FunctionCall_8Args_30k | 0.037 | 0.154 | 6.236 | 6.380 | 47.372 |
| ClosureCall_8Captures_50k | 0.065 | 2.867 | 8.992 | 9.022 | 55.039 |
| ClosureCapturedDelegate_50k | 0.089 | 0.450 | 12.307 | 12.784 | 58.902 |
| ClosureCreateAndCall_10k | 0.110 | 1.602 | 2.667 | 2.875 | 39.635 |
| ObjectFieldAndMethod_20k | 0.021 | 0.073 | 3.494 | 3.377 | 34.492 |
| ObjectCreateAndField_10k | 0.036 | 0.072 | 3.187 | 3.546 | 33.843 |
| PolymorphicDispatch_10k | 0.028 | 0.073 | 2.632 | 2.733 | 26.591 |
| CollectionList_10k | 0.021 | 0.283 | 1.167 | 1.189 | 7.963 |
| StringConcat_2k | 0.333 | 0.330 | 0.529 | 0.555 | 2.429 |
| ExceptionTryCatch_10k | 5.608 | 5.632 | 0.757 | 0.764 | 174.069 |

- 计时与校验边界：每个预热与正式样本都经 `AssertExpected` 校验结果（不符则记为失败指标并以非零退出）；编译阶段 `Frontend.ParseAST` / `VM.CompileBytecode` / `IL.CompileIL` 独立计时。`IL.HotExecute` 用预编译 `Action`；`VM.HotExecute` 每样本在 stopwatch 外构造 VM，计时内仅执行与读结果；`VM.ConstructAndExecute` 含构造；`Interpreter.HotExecute` 每样本在计时内创建解释器与 manager（复用已解析 AST）。三个独立进程标签顺序执行，未并行采样；本轮只作当前版本参考，不作为 A2 冻结阈值或跨工具混用。
- `--phase5-suite --realworld`：warmup=3、iterations=5，真正交替执行 C#/C#Dynamic/IL/VM/Interpreter；4 个场景全部 `OK`，`REALWORLD_EXIT=0`，报告 [phase5_realworld_20261205_221437.md](artifacts/crossmode/phase5_realworld_20261205_221437.md)。`RealWorld_JsonSerialize_1k` 的 1,000 条全量 JSON 语义校验在独立非计时轮完成；该场景 `ExpectedResult=-1`（JSON 长度按后端格式不同），C# 结果为 29,890、三个语言后端均为 42,890，均通过正数聚合与 JSON 记录校验；其余场景三端结果一致（240,000 / 8,331,666 / 38,518）。

### 6.7 A1 起点版本性能门禁与采集（clean worktree b16e21ae，2026-12-05）

§6.1 已记录起点功能门禁；本节补齐起点版本的性能档、三轮跨模式与 realworld。身份见 [identity/manifest.md](artifacts/identity/manifest.md) 的「A1 起点头规范路径 worktree」。

- 环境失效轮（保留、不作结果）：首次在 `/tmp/o8lang-a1-baseline` 执行，MSBuild 将 `/tmp` 与 `/private/tmp` 视为不同项目身份，Benchmarks `deps.json` 缺少 `Old8Lang.Hosting`；缺失 Debug App 时 Python CLI 用例回退 `dotnet run` 耗时 907.6 s，随后 VM 栈溢出中止性能档（157 通过），跨模式/realworld 均 exit 134。原始日志 `artifacts/baseline/prefix-performance.log`，失败 trx 在 `results-perf-prefix/`；该轮只说明环境装配错误，不计产品门禁。
- 规范构建：canonical `/private/tmp/o8lang-a1-baseline` 清理重建后 Release/Debug 均 0 警告 0 错误（`REL_BUILD_EXIT=0`、`DBG_BUILD_EXIT=0`，`artifacts/baseline/worktree-build-canonical.log`）。worktree clean，提交 `b16e21ae2dd5`。
- 起点性能档：166 项中通过 165 / 失败 1 / 跳过 0（`PERF_EXIT=1`，7 s），失败项 `VMConcurrencyCountDownLatchTests.CountDownLatch_MultipleWaiters_ExecutesCorrectly`，期望 3 实得 2（`VMConcurrencyCountDownLatchTests.cs:333`）；trx `artifacts/baseline/results-perf-prefix-canonical/perf-prefix-canonical.trx`，日志 `artifacts/baseline/prefix-performance-canonical.log`。该用例 3 个 waiter 并发对 VM 列表字面量执行 `results.Add(id)`，与 §6.3 丢写根因同源；起点版本独立重复 10 次为 8 通过 / 2 失败，B1 修复后同项 10 次全通过（仅作佐证，不代表已概率性证明消除），证据 `artifacts/determinism/countdown-repeats.log`。失败保留，不折算为通过。
- 起点三轮跨模式：`round3-prefix-r1/r2/r3` 三个独立进程串行，`R1_EXIT=R2_EXIT=R3_EXIT=0`；三轮均为 clean、Release、.NET 10.0.0，warmup=10、measure=21、11 个场景、`FailedMetricCount=0` 且全部指标 Supported；`summarize.py` 校验 `SampleCount` 与 `MeasureIterations` 一致，`SUM_EXIT=0`。完整表 [crossmode-prefix/round3-summary.md](artifacts/crossmode-prefix/round3-summary.md)。
- 起点 realworld：4 个场景全部 `OK`，`REALWORLD_EXIT=0`，报告 [phase5_realworld_20261205_223711.md](artifacts/crossmode-prefix/phase5_realworld_20261205_223711.md)；JSON 全量语义校验同 §6.6（独立非计时轮，C# 29,890、语言后端 42,890）。
- 起点中位数（median of medians，ms）：

| Scenario | C# Hot | IL Hot | VM Hot | VM Construct+Exec | Interpreter Hot |
|---|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | 0.021 | 0.094 | 2.807 | 2.794 | 12.248 |
| FunctionCall_8Args_30k | 0.027 | 0.138 | 6.583 | 6.522 | 46.219 |
| ClosureCall_8Captures_50k | 0.053 | 2.976 | 9.161 | 9.091 | 53.209 |
| ClosureCapturedDelegate_50k | 0.078 | 0.438 | 12.307 | 12.828 | 58.562 |
| ClosureCreateAndCall_10k | 0.107 | 1.716 | 3.130 | 2.915 | 42.556 |
| ObjectFieldAndMethod_20k | 0.035 | 0.087 | 3.860 | 3.753 | 39.928 |
| ObjectCreateAndField_10k | 0.054 | 0.089 | 3.582 | 3.794 | 38.069 |
| PolymorphicDispatch_10k | 0.048 | 0.090 | 2.950 | 2.916 | 31.109 |
| CollectionList_10k | 0.043 | 0.317 | 1.233 | 1.252 | 9.466 |
| StringConcat_2k | 0.383 | 0.366 | 0.570 | 0.613 | 2.645 |
| ExceptionTryCatch_10k | 5.833 | 5.896 | 0.783 | 0.807 | 189.115 |

- 与 §6.6 修复后表只作方向性对照：差值处于独立进程间抖动范围，未做交错 A/B，不据此冻结阈值；B1 只增加并发路径锁，不改变单线程基准路径。三份起点 JSON 同为 UTF-8 BOM，未并行采样。

## 7. 实施记录（2026-12-05）：B2 await 受控交错与压力（计划先冻结，再执行）

### 7.1 B2 覆盖范围与固定输入（执行前冻结）

- 被测代码（源码即回归输入，逐字保存在测试与失败产物中）：`fastTask`/`slowTask` 两个 await 点；`choose` 内 `if/else` 两支各一个 await；`outer` 对 `choose` 的嵌套 await。固定 seed 默认 `20261205`，可用 `O8_AWAIT_SEED` 覆盖并原样写入失败 `meta.json`。
- 默认档确定性矩阵（不计时，`--filter FullyQualifiedName~AwaitInterleavingMatrixTests`）：
  - `StateMachine_StaticShape_HasUniqueStateAndAwaiterSlots`：状态字段 `<>1__state`、builder、返回槽、恰好两个 awaiter 槽；MoveNext 反汇编引用这些字段。
  - `ControlledInterleavingMatrix_PreservesBothBranches`：同步/异步 continuation × 5 种交错（完成在调用前、调用后挂起由调用线程完成、挂起后线程池完成、调用与完成由 Barrier 同时放行、嵌套 await）× 快/慢两支 × 每格 50 次 = 1,000 次调用。
  - `ControlledCompletion_FaultAndCancellation_Propagate`：挂起后由调用线程/线程池 `SetException`、`SetCanceled`，验证异常与取消按现有契约传播，且不污染后续实例。
  - `ConcurrentInstances_CompleteOutOfOrder_KeepResultsSeparate`：100 对实例，后启动的先完成，先启动的保持挂起，结果互不串写。
  - `ProbeDisabledAndEnabled_ProduceSameResults`：同一用例在宿主探针开/关下摘要必须一致，防止观察行为改变语义。
- 探针边界：不修改产品 IL；宿主侧仅写有界事件环（容量 4,096，字段含调用/实例 ID、模式、分支、invoke/complete 线程、结果、迭代、耗时）。失败时把源码、`choose` 的 MoveNext 反汇编、`meta.json`（seed/错误/运行时/OS/进程/结果计数）与 `events.jsonl` 落到 `O8_AWAIT_DIAG_DIR`（未设置时用系统临时目录）。探针默认开，`O8_AWAIT_PROBE=0` 关闭；关闭后失败仍记录事件。
- 性能档压力预算（执行前冻结，跑完按实际值回填）：`workers = max(8, ProcessorCount × 2)`，每 worker 500 次，总调用数 = workers × 500（16 核宿主预计 32 × 500 = 16,000）；seed 固定，每 worker `seed + worker × 7919`；分支、嵌套、continuation 选项、完成方式（调用线程/线程池）由该随机源决定；每次调用有 15 s 上限，整个压力用例 180 s 上限；每 64 次分配并丢弃 8 KiB 数组，每 256 次触发一次 non-blocking Gen0 GC，用于施压但不把分配/GC 计入性能数字。用例标 `Category=Performance`，只在 `performance.runsettings` 下运行。
- 判定：任一调用结果不符、异常、超时或计数不足即失败并落盘；零失败只表示「本 seed、本矩阵、本预算下未复现」，不据此关闭历史根因。若失败可稳定复现，再追溯 Compiler 异步状态机并按 B2 出口提交最小修复与回归。

### 7.1.1 执行命令（预冻结）

```bash
dotnet build Old8Lang.Tests/Old8Lang.Tests.csproj -c Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --filter "FullyQualifiedName~AwaitInterleavingMatrixTests"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --settings Old8Lang.Tests/performance.runsettings \
  --filter "FullyQualifiedName~AwaitInterleavingMatrixTests"
```

结果与实测工作量在下一节回填；若默认档筛选为零匹配，视为命令无效而不是通过。

### 7.2 B2 实测结果（2026-12-05）

- 版本：HEAD `6108751a`（含 B1 修复）+ 未提交的 B2 测试文件 `Old8Lang.Tests/Compiler/Async/AwaitInterleavingMatrixTests.cs`（SHA-256 `56b2dd00cf636a1f06dea40befad2ebd6c1e0b033cfd6f652f5c8b60a009f400`）；产品代码未改动。Release 测试程序集 SHA-256 `b578a2cc0b85be5f873206b87a3721c2b845f91752a9d415e997c1d88e347027`。
- 默认档定向矩阵：7/7 通过（170–262 ms，三次执行），日志 `artifacts/b2/await-matrix-default.log`、trx `artifacts/b2/await-matrix-default.trx`。含静态状态机形状与 IL 断言：`<>1__state` 的挂起点 0/1、恢复 -1、完成 -2；两个 awaiter 槽各一次保存与恢复读取；两支 `result` 写入后合流到同一读取；返回槽写入/读取；MoveNext 内 `SetResult` 与 `SetException` 各一次。`choose` 的 MoveNext 反汇编留存 `artifacts/b2/choose-movenext.il`（SHA-256 `2738ce218ed488c09feabc4611d75f495b313715ac5226aebcfd11eacae17a04`）。
- 既有 await 回归：`AwaitTests|CliDllCompilationTests.Await` 共 53/53 通过（2 s），日志 `artifacts/b2/await-existing.log`、trx `artifacts/b2/await-existing.trx`，覆盖既有 delay 0/1/10 双分支重复与持久化 DLL 受控完成用例。
- 单进程压力：`workers=20`（`ProcessorCount=10`）、`perWorker=500`、总 10,000 次、seed `20261205`，7 s 通过；实际耗时低于冻结的 180 s 上限。日志 `artifacts/b2/await-matrix-perf.log`、trx `artifacts/b2/await-matrix-perf.trx`，预算输出见日志 `B2 stress workers=...` 行。
- 20 个独立进程压力：每进程固定 seed（`20261206`–`20261225`）各 10,000 次，总计 200,000 次调用，0 失败、进程退出码全 0；逐进程日志 `artifacts/b2/multiprocess/stress-p01…p20.log`，汇总 `artifacts/b2/multiprocess/summary.log`（`MULTI_FAIL=0`）。
- 历史偶发用例复现尝试：`AwaitInConditional_CompilesAndExecutesCorrectly`（delay 10/100ms 双分支）50 个独立进程全部通过；日志 `artifacts/b2/await-conditional/run-p01…p50.log`，汇总 `await-conditional/summary.log`（`AWAIT_COND_FAIL=0`）。
- 完整默认档三次（Release，含新增矩阵）：每次 7,609 通过 / 3 既有 Skip / 0 失败，总计 7,612（较 A1 的 7,605 增加 7 项新测试）；日志与 trx `artifacts/b2/default-full/run-r{1,2,3}.log`、`default-r{1,2,3}.trx`，`DEFAULT_FAIL=0`。未复现历史空串。
- 探针一致性：`ProbeDisabledAndEnabled_ProduceSameResults` 通过；探针仅宿主侧有界事件环记录，不修改产品 IL，关闭后结果摘要与开启一致。失败落盘逻辑（源码、MoveNext IL、meta、事件 JSONL）未触发，因而本轮没有失败产物；seed 与预算可原样重放。
- 失败产物补强（测试侧增量，2026-12-05，产品代码与 A2 二进制不变）：`meta.json` 新增 `ilShape` 结构计数（state 写入 0/1、恢复 -1、完成 -2，两个 awaiter 槽的保存/读取，返回槽写入/读取，`SetResult`/`SetException` 调用次数），使失败轨迹同时带有宿主事件环与状态机静态形状。测试源码 SHA-256 更新为 `a191b34e72b72a1712e5f999d2bf53f709179fc3ad8637d4fe06ac01e8ae4326`；改动后定向默认档 7/7 通过（195 ms）。Release 采集目录中的 Runtime `f9aebc00…`、VirtualMachine `d8ee2a30…`、Compiler `9fa02b58…` 哈希与 §8.1 一致，确认仅测试程序集变化，A2 基线不受影响。

### 7.3 B2 结论与残余边界

- 结论：在上述受控交错、历史用例重复、完整默认档与多进程 CPU/GC 压力下均**未复现**历史 await 空串或结果串写；没有可确认的根因，因此本轮**不修改 async 状态机/产品代码**，也不宣称历史问题已修复。Todo 中的 await 项保持未关闭。
- 覆盖边界：矩阵固定使用 `TaskCompletionSource` 的 IL 后端与两种 continuation 策略，不等价于所有调度器/线程池配置；静态 IL 形状检查不能证明运行时字段在所有恢复点都正确；未对每条指令注入断点，也不控制系统级调度与 GC 时机；未覆盖 VM/解释器（await 当前由 IL 异步状态机路径承担）。20 进程压力虽达 200,000 次，但零失败只说明本 seed、本预算、本平台下未触发，不构成概率证明。
- 后续若再次出现失败，优先用 `O8_AWAIT_SEED`、`O8_AWAIT_DIAG_DIR` 重放并在失败产物中保留 seed、源码、MoveNext IL、线程与结果计数；若需更强的确定性，再考虑仅测试生成路径的一次性 IL 插桩（默认关闭），而不是默认修改产品生成代码。

## 8. 实施记录（2026-12-05）：A2 同版本基线（协议先冻结）

### 8.1 冻结的身份、平台与判定（执行前）

- 身份：HEAD `6108751ae83c4c5a424c1f9b257fa5e662748e5d`（含 B1 并发修复）；B2 仅新增测试文件，未改产品代码。A2 采集前重建 Release Benchmarks/Tests，当前 `Old8Lang.Benchmarks/bin/Release/net10.0`：Benchmarks `f8f857983f74a443e88022e9261801762ad93e6bf2eb72f0ab9a4690931d3b2c`、Runtime `f9aebc0075dcdee7820de1e7ba8f356c719a3bc3bf4e293d3a347f4b11534b33`、VirtualMachine `d8ee2a305542bc24078d575c9fb84084841b7ea4c997834db609887f202b3916`、Compiler `9fa02b584fbba15fee5d2620a969e888ea9654aac4644f08adc2bccb18f7e189`。旧 §6.4 记录的哈希来自另一构建输出且未随提交复现，A2 只使用本节重新构建并验收的二进制，不据旧哈希宣称同一二进制。
- 平台：macOS 27.2.1（26B131），Apple M4 arm64，10 个逻辑 CPU，16 GiB，AC 电源；.NET SDK 11.0.100，运行时 Microsoft.NETCore.App 10.0.0；Release；无并发构建/测试/压力任务。采集开始前记录 `uptime` 与 `pmset -g batt`；负载过高或电池供电则本轮作废并重采。
- 场景（固定五个，覆盖计划要求）：`FunctionCall_8Args_30k`、`ClosureCall_8Captures_50k`、`ClosureCreateAndCall_10k`、`ObjectFieldAndMethod_20k`、`ObjectCreateAndField_10k`。
- 分层采集：`--cross-mode-report --warmup 10 --rounds 21 --label a2-frozen-r{1,2,3} --out changes/.../artifacts/a2/crossmode`，三个独立进程串行；每个指标保留中位数、Mean、StdDev、样本数与分配字节；不丢离群值，不跨工具合并统计。`summarize.py` 校验三份 JSON 的 `SampleCount`/`MeasureIterations` 一致且无失败指标。
- BDN：`--cross-mode --filter <五个场景>`，三个独立 launch（三个独立进程），每次输出到 `artifacts/a2-bdn/launch{1,2,3}`，导出 JSON、CSV、Markdown 与完整日志；每个 scenario 同时覆盖 `CSharp_Native`、`CSharp_Dynamic`、`Il_HotExecute`、`Vm_HotExecute`、`Vm_ConstructAndExecute`、`Interpreter_HotExecute`。BDN 与分层采集的绝对值不互相换算，只分别比较同名工具的同版本前后分布。
- BDN 参数更正（正式采集前）：本轮不传 `--warmupCount/--iterationCount/--iterationTime`。Dry 冒烟显示命令行 job 会**追加**到特性上的 `SimpleJob(warmupCount:3, iterationCount:10)`（12 个而非 6 个 benchmark），两套 job 混在同一报告会污染比较；因此固定使用代码中标注的单一 job（warmup 3 / iteration 10 / 默认 500 ms），靠三个独立 launch 提供分布。该冒烟只验证过滤与 JSON 导出（`artifacts/a2-bdn/smoke`），不作基线。
- 冻结阈值（候选实施前不得放宽）：在归属明确的目标场景上，候选相对 A2 基线需满足 **时间中位数/Mean 改善 ≥15%** 或 **可归属分配字节减少 ≥30%**；方向需在 3 个独立进程/launch 中一致（至少 2/3 同向且合成方向相同），且任一冻结场景不得出现 **稳定 >5% 退化**（至少 2/3 次同向变差且幅度 >5%）。未达到时增加样本或保留「未证明」，不得改阈值结案。编译阶段、启动阶段、代码体积与相关场景代价一并记录；无稳定收益或出现稳定退化则回退候选。
- B 残余风险：B2 的历史 await 空串未复现，未改产品代码；五个 A2 场景均不包含 async/await，B2 风险不直接改变这些场景的结果校验，但仍作为未解决项保留。B1 只在并发路径加锁，单线程 A2 路径不涉及；若基线出现异常分配/结果错误，先暂停对应场景性能结论。

### 8.2 执行命令

```bash
# 分层采集（串行三轮）
for r in 1 2 3; do
  dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll \
    --cross-mode-report --warmup 10 --rounds 21 --label a2-frozen-r$r \
    --out changes/2026-12-05-第三轮性能与确定性验证/artifacts/a2/crossmode
done
python3 changes/2026-12-05-第三轮性能与确定性验证/artifacts/crossmode/summarize.py \
  changes/2026-12-05-第三轮性能与确定性验证/artifacts/a2/crossmode/<三个 JSON>

# BDN（三个独立 launch，串行）
for r in 1 2 3; do
  dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode \
    --filter '*FunctionCall_8Args_30k*' '*ClosureCall_8Captures_50k*' \
             '*ClosureCreateAndCall_10k*' '*ObjectFieldAndMethod_20k*' '*ObjectCreateAndField_10k*' \
    --exporters JSON \
    --artifacts changes/2026-12-05-第三轮性能与确定性验证/artifacts/a2-bdn/launch$r
done
```

若某次结果为失败/不支持、样本数不一致或环境校验不通过，该次作废并重采；结果与原始产物路径回填 §8.3。

### 8.3 A2 实测结果与基线冻结（2026-12-05）

环境记录：开始前 `uptime` 为 `load averages: 3.57 4.35 3.92`（10 逻辑 CPU），`pmset -g batt` 显示 AC Power；全部采集结束后 `load averages: 3.80 3.88 4.01`。无并发构建、测试或压力任务；本机仍有编辑器/终端等常驻进程，未人为终止用户进程。A2 只使用 §8.1 重新构建的二进制。

**分层采集（三轮独立进程）**

- `a2-frozen-r1/r2/r3` 均 exit 0，`failedMetrics=0`，全部指标 `Supported`，`SampleCount=21`、`warmup=10`、`measure=21`；`summarize.py` 校验通过（`SUM_EXIT=0`）。产物：`artifacts/a2/crossmode/cross_mode_a2-frozen-r{1,2,3}_*.{json,md}`、日志 `round-r{1,2,3}.log`、表 `summary.log`。
- 同一场景三轮的分配字节完全一致（例如 FunctionCall VM Hot 992 B、ClosureCall IL Hot 8,680 B、ObjectCreateAndField IL Hot 242,576 B），说明集合器分配计量在轮间稳定。
- 关键指标（三份 JSON 的 median-of-medians；Alloc 为三轮共同值）：

| Scenario | IL Hot ms | IL Alloc B | VM Hot ms | VM Alloc B | VM Construct ms | VM Construct Alloc B |
|---|---:|---:|---:|---:|---:|---:|
| FunctionCall_8Args_30k | 0.156 | 2,576 | 6.381 | 992 | 6.449 | 4,920 |
| ClosureCall_8Captures_50k | 2.957 | 8,680 | 9.148 | 296 | 8.992 | 5,368 |
| ClosureCreateAndCall_10k | 1.718 | 1,442,576 | 2.742 | 1,440,736 | 2.861 | 1,444,912 |
| ObjectFieldAndMethod_20k | 0.086 | 2,576 | 3.600 | 3,880 | 3.575 | 8,048 |
| ObjectCreateAndField_10k | 0.084 | 242,576 | 3.302 | 1,444,544 | 3.711 | 1,448,960 |

**BDN（三个独立 launch）**

- 命令为 §8.2 的 BDN 命令（未传命令行 job 参数，保持单一 `SimpleJob(IterationCount=10, WarmupCount=3)`）；每轮 30 个 benchmark，exit 0，实际运行 393.68 / 392.17 / 386.44 s，global 410.77 / 409.49 / 403.76 s。目录 `artifacts/a2-bdn/launch{1,2,3}/`，日志 `launch{1,2,3}.log`；每轮含 GitHub Markdown、HTML、CSV、完整压缩 JSON（`Benchmarks[].Measurements` 保留逐次原始样本）。汇总 `summary.md` / `summary.json`。
- 五个场景覆盖：VM 调用（FunctionCall、ClosureCall 的 `Vm_HotExecute`/`Vm_ConstructAndExecute`）、对象任务（ObjectFieldAndMethod、ObjectCreateAndField）、IL 闭包工厂与对象聚合（ClosureCreateAndCall、ObjectCreateAndField 的 `Il_HotExecute` 分配）。Benchmark 的 `GlobalSetup`/每次调用均校验期望结果，任何不符会抛异常并使进程非零退出；三轮均未出现。
- 关键指标（三轮 Mean 的 median-of-means；Alloc 为三轮 BDN `BytesAllocatedPerOperation` 的中位值）：

| Scenario | IL Hot ms | IL Alloc B | VM Hot ms | VM Alloc B | VM Construct ms | VM Construct Alloc B |
|---|---:|---:|---:|---:|---:|---:|
| FunctionCall_8Args_30k | 0.1411 | 1,544 | 6.8152 | 792 | 6.5540 | 5,112 |
| ClosureCall_8Captures_50k | 3.7795 | 7,652 | 9.0229 | 792* | 9.2128 | 5,560 |
| ClosureCreateAndCall_10k | 1.5953 | 1,441,723 | 2.9696 | 1,440,792 | 3.0460 | 1,445,104 |
| ObjectFieldAndMethod_20k | 0.0658 | 1,544 | 3.6808 | 912 | 3.3307 | 8,176 |
| ObjectCreateAndField_10k | 0.0712 | 241,574 | 3.4193 | 1,440,792 | 3.3032 | 1,449,152 |

`*` ClosureCall/VM Hot 的 BDN 分配为 r1 792 B、r2 792 B、r3 24 B；同场景集合器三轮恒为 296 B。该异常只出现在 BDN 分配计量，结果校验与时间均正常；因此该格子的分配基线不用于单独的 ≥30% 结论，候选在该场景的分配收益必须由集合器稳定值与 BDN 时间共同确认，或增加样本后再判定。其余冻结格子的 BDN 分配三轮一致。
- 轮间噪声：目标 IL/VM 时间的 Mean 跨轮极差多在 1.1%–7.7%，ClosureCreateAndCall 的 Interpreter 达 19.24%（非目标层，仅记录）；FunctionCall/Object 场景 VM 在 2%–6%。冻结的 ≥15% 时间门槛高于这些目标层噪声带；<5% 退化仍按 2/3 同向规则判断，不把单轮抖动当退化。BDN 默认 `RemoveUpper` 只影响统计量，原始 `Measurements` 未删除。
- 结论：A2 基线已冻结，身份、命令、原始产物与统计口径见本节；后续候选只能与本节同工具同版本比较，不引用 §6.6/§6.7 的旧版本百分比。B2 的 await 未解决项不影响五个场景（均不含 async/await）；B1 只在并发路径加锁，单线程 A2 路径未触发。未开始 C/D 候选。

## 9. 实施记录（2026-12-06）：C1 VM 赋值守卫融合候选（否决并回退）

### 9.1 候选、身份与判定门槛

- 基线：`3b941dc6` + C2（C2 只改 `Old8Lang.Compiler`，VM 场景不经过 Compiler；本节所有对比两侧均含 C2，故对 VM 效果而言基线即 HEAD 等价）。
- 候选：新增 `StoreLocalChecked=0xEF`、`AddLocalConstStoreChecked=0xF2` 两个融合指令，优化器识别赋值时类型守卫的 6/9 条定式指令（`Dup; IsType; JumpIfTrue; LoadConst; Throw; StoreLocal` 与 `LoadLocal; LoadConst; Add; …` 的 9 条形式），并在局部槽压缩、反汇编器中支持。
- 候选补丁：`artifacts/c1/c1-candidate.patch`，364 行、SHA-256 `326c01b17ed8cec2f026585c5e368d6aca66fbe469a6189c6cdf1c668496d9b8`（282 行新增/差异行）。
- 基线二进制 `/tmp/o8-c1-base-bin`（HEAD+C2）、候选二进制 `/tmp/o8-c1-curr-bin`（HEAD+C2+C1）。两套均用同一 `.tmp-profile-harness`（`o8prof`）Release 构建。
- 判定沿用 §8.1 冻结门槛：真实任务时间 ≥15% 或可归因分配 ≥30%，≥2/3 独立进程/启动方向一致，且冻结场景无稳定 >5% 回退。未通过即回退；证据保留不删除。

### 9.2 静态变化（反汇编）

优化器融合后，`BytecodeVisitor` 为赋值注解生成的守卫指令被折叠，函数指令数（含常驻的逐条守卫）变化如下；融合命中数按“逐条守卫 → 1 条”计：

| 场景 | 融合命中 | 函数指令数（base → candidate） |
|---|---:|---:|
| FunctionCall_8Args_30k | 4 | 72 → 51（循环体 28 → 17） |
| ClosureCall_8Captures_50k | 0 | 112 → 112 |
| ClosureCreateAndCall_10k | 4 | 62 → 41 |
| ObjectFieldAndMethod_20k | 3 | 53 → 37 |
| ObjectCreateAndField_10k | 5 | 73 → 47 |

FunctionCall 的 base/candidate 反汇编存档在 `artifacts/c1/disasm-vm-FunctionCall-{base,candidate}.txt`；其余计数由同命令（`o8prof disasm-vm <scenario>`）在候选树上取得，候选已回退，可用 9.1 的补丁复现。

### 9.3 紧邻交错 A/B（可控制对照）

同一脚本内对两套二进制交替执行 2.00 s 采样（两套均为独立进程，启动间隔数秒），每场景 3 轮，`iterations` 越高越快；`allocPerIteration` 由集合器读取。原始日志 `artifacts/c1/interleaved-ab.log`。

| 场景 | base iterations（3 轮） | candidate iterations（3 轮） | 变化（candidate vs base） | alloc/iter |
|---|---|---|---:|---|
| FunctionCall_8Args_30k | 314 / 319 / 313 | 314 / 321 / 314 | +0.3% | 73.7 → 73.7 B |
| ClosureCall_8Captures_50k | 211 / 210 / 213 | 213 / 220 / 217 | +2.5%（+0.9/+4.8/+1.9） | 51.3 → 49.9 B |
| ClosureCreateAndCall_10k | 726 / 720 / 714 | 715 / 706 / 698 | −1.9%（−1.5/−1.9/−2.2） | 1,440,066 → 1,440,068 B |
| ObjectFieldAndMethod_20k | 535 / 543 / 518 | 558 / 555 / 556 | +4.6%（+4.3/+2.2/+7.3） | 209.2 → 205.5 B |
| ObjectCreateAndField_10k | 611 / 606 / 611 | 585 / 599 / 594 | −2.7%（−4.3/−1.2/−2.8） | 1,440,078 → 1,440,080 B |

紧密交替（间隔数秒）把环境漂移压到最小：五个场景都远低于 15%，分配无 ≥30% 变化；ClosureCreate/ObjectCreate 的小幅“更快”与指令删减方向一致但幅度 ~2%，不足以过门槛。

### 9.4 BDN（`Vm_HotExecute`，串行 3 + 3 次独立启动）

命令（两侧各自树内执行，候选侧当时仍在树上；BDN 每次启动都会从源码重建）：

```bash
export OLD8_BENCH_SCENARIOS=FunctionCall_8Args_30k,ObjectCreateAndField_10k,ClosureCreateAndCall_10k
for r in 1 2 3; do
  dotnet run --project .tmp-profile-harness -c Release -- \
    bdn --filter "*Vm_HotExecute*" --artifacts /tmp/o8-c1-bdn/{base,curr}$r
done
```

未传命令行 job 参数，保持 `SimpleJob(IterationCount=10, WarmupCount=3)`；每场景每侧 3 次启动。产物：`artifacts/c1/bdn/curr{1,2,3}/`（GitHub MD/CSV/完整 JSON 与日志）；base 侧结果见本节表（日志在 `/tmp/o8-c1-bdn/base{1,2,3}.log`）。

| 场景 | base Mean ms（3 启动） | candidate Mean ms（3 启动） | 中位数变化 | Alloc B（两侧一致） |
|---|---|---|---:|---:|
| FunctionCall_8Args_30k | 6.675 / 6.757 / 6.753 | 6.215 / 6.061 / 6.264 | −8.0% | 792 |
| ClosureCreateAndCall_10k | 2.764 / 2.757 / 2.806 | 2.484 / 2.513 / 2.409 | −10.1% | 1,440,792 |
| ObjectCreateAndField_10k | 3.304 / 3.296 / 3.292 | 2.945 / 2.956 / 2.920 | −10.6% | 1,440,792 |

**口径冲突的判定**：BDN 看似全场景 ~8%–11% 变快，但两侧启动序列在时间上分开，环境状态不同；三个场景融合命中数不同（4/4/5）、循环形态不同，却出现几乎一致的比例偏移，更像整机漂移而非指令效应。紧邻交替（§9.3）是更强对照：FunctionCall 为 0、其余 −2.7%~+4.6%。即使直接采信 BDN 表，最大 10.6% 仍低于 15% 门槛，且分配零变化，不满足“真实任务稳定提升”。

### 9.5 语义验证（候选树上）

用例存档 `artifacts/c1/semantics/`：

| 用例 | 覆盖 | 结果（候选树） |
|---|---|---|
| `c1-guard-ok.old8` | 循环内守卫通过、算术与写回 | 输出 4950、100、2、no-error、0、2、1、8 |
| `c1-mismatch2.old8` | 函数内类型不匹配 | VM 在融合处理路径抛出 `VmException` |
| `c1-mismatch-caught2.old8` | 不匹配被 try/catch 捕获 | 输出 1，异常分派与基线一致 |
| `c1-addstore-fail.old8` | 增量写回路径失败 | VM 输出 1；解释器输出 should-not-reach/0（既有模式差异，见 Todo） |
| `c1-overflow.old8` | `2147483647 + 1` 的 int→long 升级 | 三模式均 no-error/0 |

另外确认两点使“去掉守卫”不可行：整数溢出后值类型升级为 long，若省略检查会产生类型漂移；函数名重绑定可让静态推断失效。因此融合只能缩短分派，不能省掉检查语义。

### 9.6 结论

**否决并回退。** 理由：紧邻交错对照下无可归因的 ≥15% 时间收益，分配零收益；BDN 的有利读数仍低于门槛且受启动时段漂移污染；语义正确但只能减少分派、无法消除调用/检查本身的主成本。五个文件已恢复到 HEAD（`git status` 中不再出现 VM/Runtime 改动），候选证据、补丁与语义用例全部保留在 `artifacts/c1/`。该候选只改 VM 指令生成与既有优化器的定式融合，不改变解析、IL 编译或 CLI 启动入口；代码体积变化已由 §9.2 的指令数记录，未单独测量 `CompileBytecode`/启动耗时，不宣称编译或启动收益。

## 10. 实施记录（2026-12-06）：C2 IL 闭包显示类工厂候选（保留）

### 10.1 候选、身份与判定门槛

- 基线：干净 HEAD `3b941dc6` 副本 `/tmp/o8-c2-base`（除临时 harness 外无改动；C1 已回退，不含 C2）。
- 候选：HEAD + C2，只改 `Old8Lang.Compiler`。跟踪文件 3 个（`CompiledDelegateRegistry.cs`、`Compilers/FuncLangValueIlCompilerExtensions.cs`、`Visitors/CompilerVisitor.Values.cs`），合计 118 insertions / 20 deletions，最终 `git diff HEAD -- Old8Lang.Compiler` 的 SHA-256 为 `325145a70ee118bfd17b67e9c99c9c09268fdf884fbd3c6d111175888a731664`（220 行，与存档 `artifacts/c2/c2-candidate.patch` 一致）；修复异步可见性前的补丁哈希为 `4810ac1828ecd503a29e71bcbda04d92c7f1c9c09d67fa1af1c1386bdbc87c70`，变化见 §10.7。新增文件 `ClosureDisplayClassFactory.cs`（SHA-256 `464651ed…`）与 `ClosureInvoker.cs`（`57a8e622…`），副本见 `artifacts/c2/new-files/`。Runtime/VM/Interpreter/Syntax 未改。
- 机制：`ClosureDisplayClassFactory.TryBuild` 为每个 lambda 在 `Old8Lang.Compiler.ClosureDisplayClasses` 动态程序集里生成一个 sealed 显示类型（`object[] __environment` 字段 + `Invoke` 方法；零捕获为静态 `Invoke`），创建闭包时 `newobj + newarr + 委托`；TryBuild 失败或返回类型不受支持时回退 `EmitClosureCreation`（开放委托 + ≤4 参数强类型转发器）与既有 `CreateClosure`；持久化 DLL 模式在工厂之前走 `IsPersistedAssemblyMode` 专用路径，不经过显示类。
- 判定沿用 §8.1 冻结门槛（时间 ≥15% 或可归因分配 ≥30%，≥2/3 独立进程/launch 同向，冻结场景无稳定 >5% 退化）。

### 10.2 静态、代码体积与编译代价

- `closuresizes`：一个 lambda 生成一个显示类型，`__Closure_1_adder` 为 `methods=1 ilBytes=145`，`__Closure_1_lambda` 为 `methods=1 ilBytes=32`；类型在编译期创建一次，不随执行次数增长。动态程序集以 `AssemblyBuilderAccess.Run` 创建，仅编译期使用、进程级生命周期；持久化 DLL 路径完全绕过工厂。
- IL `CompileIL` 中位耗时（旧 `c2d` 分层，warmup 5 / rounds 11，base/curr 各 3 轮）：

| 场景 | base 中位 ms | curr 中位 ms | 变化 |
|---|---:|---:|---:|
| ClosureCall_8Captures_50k | 0.8878 | 0.9030 | +1.7% |
| ClosureCapturedDelegate_50k | 0.2045 | 0.2603 | +27.3% |
| ClosureCreateAndCall_10k | 0.1871 | 0.2115 | +13.0% |

  绝对增量 <0.06 ms/次编译，只在含 lambda 的编译期发生；不含 lambda 的脚本无显示类活动。未单独做 CLI 冷启动 A/B，因为该候选只在编译依赖中注册一次工厂，启动影响上界即上表 CompileIL 增量，远小于进程启动噪声。

### 10.3 三轮证据（同工具、同版本前后对比）

**(a) 紧邻交错原始 IL A/B**（同一脚本、两套二进制交替、2.00 s 采样，各场景 6 个配对；原始日志 `artifacts/c2/recheck/raw/il-ab.log`）：

| 场景 | base iterations（正向/反向） | curr iterations（正向/反向） | 迭代中位变化 | alloc/iter |
|---|---|---|---|---:|
| ClosureCall_8Captures_50k | 580/579/576 · 571/577/548 | 601/602/534 · 578/596/577 | +3.5%（curr 更快，范围 −7.3%~+5.3%） | 7,576 → 7,552 B（−24 B） |
| ClosureCreateAndCall_10k | 1,285/1,287/1,286 · 1,278/1,293/1,281 | 8,166/8,208/8,169 · 8,172/8,238/8,143 | 6.36× iterations → 时间 −84.3% | 1,441,650 → 1,681,679 B（+240,029 B，+16.65%） |

**(b) 分层报告**（`--cross-mode-report --warmup 10 --rounds 21`，3 个独立进程，base→curr 紧邻交替，产物 `artifacts/c2/recheck/layered/`）：

| 场景 | base 中位 ms（r1/r2/r3） | curr 中位 ms（r1/r2/r3） | 中位变化 | alloc B |
|---|---|---|---:|---:|
| ClosureCall_8Captures_50k | 4.3465 / 4.3581 / 4.2100 | 3.9425 / 4.3264 / 4.2570 | −0.7%（−9.3/−0.7/+1.1） | 8,720 → 8,696 |
| ClosureCreateAndCall_10k | 1.6612 / 1.6268 / 1.6494 | 0.2801 / 0.2732 / 0.3089 | −83.1%（−83.1/−83.2/−81.3） | 1,442,576 → 1,682,576（+16.6%） |

  每轮 21 个样本，`failedMetrics=0`。

**(c) BDN `Il_HotExecute`**（`SimpleJob(warmup 3 / iteration 10)`，3 个独立 launch，base/curr 每轮间隔 36–47 s 交替；产物 `artifacts/c2/recheck/bdn/`）：

| 场景 | base Mean ms（3 launch） | curr Mean ms（3 launch） | 配对变化 | Alloc B/op |
|---|---|---|---:|---:|
| ClosureCall_8Captures_50k | 3.5120 / 3.9490 / 3.5690 | 3.3636 / 3.4178 / 3.4004 | −4.7%（−4.2/−13.5/−4.7） | 7.47→7.45 KB |
| ClosureCreateAndCall_10k | 1.5310 / 1.5300 / 1.5330 | 0.2397 / 0.2321 / 0.2426 | −84.3%（−84.3/−84.8/−84.2） | 1,407.93→1,642.34 KB（+16.6%） |

**(d) 冻结五场景的其余相关项**（同一 `warmup 10 / rounds 21` 分层协议，`artifacts/c2/recheck/frozen/`；C2 不改这些路径，用于确认无稳定退化）：

| 场景 | IL Hot base 中位 ms | curr 中位 ms | 配对中位变化 | alloc B |
|---|---|---:|---:|---:|
| FunctionCall_8Args_30k | 0.1710 | 0.1599 | −6.5%（−14.0/−6.5/−0.1） | 2,616 不变 |
| ObjectFieldAndMethod_20k | 0.0935 | 0.0864 | −1.6%（−9.6/+0.0/−1.6） | 2,616 不变 |
| ObjectCreateAndField_10k | 0.0797 | 0.0789 | −2.3%（−2.3/+1.5/−8.4） | 242,576 不变 |
| PolymorphicDispatch_10k（非冻结，随 Object 过滤附带） | 0.1627 | 0.1539 | −5.4%（−5.4/−1.1/−6.3） | 2,624 不变 |

  这些场景不经过闭包显示类，却整体呈 −1.6%~−6.5%（curr 更快），说明同一协议下 base→curr 的时段顺序存在约数个百分点漂移；因此只有 ClosureCreate 的 −84% 具有量级上的可归因性，其余“改善”不作为收益宣称。没有任何场景出现稳定 >5% 退化。

### 10.4 旧集合口径冲突与判定

- 旧 `c2d` 分层（warmup 5/11）：ClosureCall +0.3/−3.1/−4.8%；ClosureCreate −74.5/−81.9/−74.6%；ClosureCapturedDelegate −31.6/−30.8/−29.7%（非冻结相关场景，分配 +48 B/iter）。
- 旧 BDN 集合（launch 间隔约 2.5 min）：ClosureCall +2.4/+6.3/+7.0%（中位 +6.3%），ClosureCreate −83.6%（alloc +22.2%）。
- 旧 BDN 的 ClosureCall +6.3% 未在更紧的复测中复现：新 BDN 中位 −4.7%、分层中位 −0.7%、原始 A/B +3.5%（curr 更快）。旧集合中同一对启动的差值随轮次增大（+2.4→+6.3→+7.0），且 base/curr 间隔分钟级；新集合 launch 间隔 36–47 s。判定为时段漂移而非稳定退化，不触发回退条件。
- 分配口径：ClosureCreate 的 +16.65%~+22.2% 来自显示类 `object[]` 环境数组（约 +24 B/闭包）；该代价低于“分配降低 ≥30%”门槛的方向相反，但时间收益已单独满足 ≥15%，按 §8.1 属记录的代价而非否决条件。ClosureCall 的分配略降（−24 B/iter）。

### 10.5 语义与三类运行边界

- 新增 IL 回归 `TestFiles/CompilerTests/closure_display_factory_test.old8`：零捕获 `21`、this 捕获 `7`、可写捕获两次调用 `11/12`，输出与断言均通过。
- xUnit：`TypedClosureOptimizationTests` 30/30 通过（含持久化 DLL、独立进程边界）；`WritableCapture_AllExecutionBoundaries` 5/5 通过。证据 `artifacts/c2/recheck/semantics/{typed-closure-tests,writable-tests}.log`。
- 运行边界：内存（执行期仅分配闭包实例与环境数组，分配量逐轮恒定 1,681,679 B，无逐次类型生成）；ALC（显示类类型在编译期一次性生成于 Run-only 动态程序集，无 collectible ALC 参与）；子进程（独立进程与持久化 DLL 用例通过，持久化路径绕过工厂）。
- 语义对照（`artifacts/c2/recheck/semantics/`）：

| 用例 | curr（IL） | 干净 HEAD（IL） | 解释器 |
|---|---|---|---|
| `c2-writeback.old8` | 11、21、1、33 | 11、21、1、33 | 53、1110、21、7 |
| `o8-c2-nested.old8` | NRE（`VMValueFormatter`） | NRE | 1110 |
| `o8-c2-this.old8` | 7 | 7 | 7（另：VM 报 ATTRIBUTE_ERROR，干净 HEAD 相同） |
| `o8-c2-zero.old8` | 21 | 21 | 21 |

  C2 与基线逐项一致：写回后的外层直接读取仍为旧值、嵌套闭包以 `-> object` 返回 int 触发 NRE、VM 的 `this` 捕获报错，均在干净 HEAD 上复现（`base-pre-existing.log`、`base-pre-existing-vm.log`），属既有缺口，已登记 `changes/Todo.md`；显示类路径自身的零捕获、this 捕获与可写捕获行为正确。

### 10.6 结论

**保留 C2。** 理由：`ClosureCreateAndCall_10k` 的时间收益在三种仪器上一致且远超门槛（分层中位 −83.1%、BDN 中位 −84.3%、原始交错 −84.3%），3/3 独立进程/launch 同向；冻结五场景在补测的分层协议下无稳定 >5% 退化（其余四项 −1.6%~−6.5% 为顺序漂移方向）；ClosureCall 在更紧的仪器下无复现退化，旧 BDN +6.3% 判定为漂移。代价为闭包创建分配 +16.65%（约 +24 B/次）与含 lambda 场景 CompileIL +1.7%~+27.3%（绝对值 <0.06 ms），已记录；显示类仅编译期存在、持久化 DLL 路径绕过、回退链保留。证据与新旧集合全部保留在 `artifacts/c2/`，未删除旧 BDN 的相反读数。C 线目标（至少一个真实任务稳定改善）由本候选达成；C1 的否决记录见 §9。

### 10.7 最终门禁与异步可见性回归修复（2026-12-06）

最终树首次跑四套脚本时 Compiler 套件 160 项中 1 项失败：`TestFiles/CompilerTests/async_lambda_test.old8` 在“嵌套 await”处报 `RUNTIME_ERROR`，消息为 `Attempt by method 'AsyncStateMachine_Anonymous_...MoveNext()' to access method 'Old8Lang.Compiler.CompiledDelegateRegistry.GetOpenBody(Int32)' failed.`；同一文件干净 HEAD 通过（输出 123/43/30/300/600，`gates/async-lambda-clean-head.log`），A1 记录的 Compiler 套件 159/159 也全部通过，确认是 C2 引入的回归。

- 根因：C2 的回退发射路径调用 `GetOpenBody`，修复前该方法为 `internal`；顶层 lambda 创建位于可跳过可见性检查的动态方法中，而异步状态机的 `MoveNext` 生成在 Compiler 之外的动态程序集，访问非公开成员被 CLR 拒绝。只有“在异步状态机内部再创建闭包”的组合触发，故默认 xUnit 与先前门禁未覆盖。
- 修复：`GetOpenBody` 改为 `public`（与同为发射入口的 `CreateClosure` 一致，并在注释中说明原因），发射端反射查找去掉 `NonPublic`；行为与性能路径不变。修复前失败日志保留在 `gates/compiler-suite-pre-fix.log`，未删除。
- 修复后复验：`async_lambda_test.old8` 退出 0（嵌套 await 得 600）；四套脚本 92 / 192 / 160 / 82 全部通过（`gates/*-suite-post-fix.log`）；默认档 7,609 通过 / 3 Skip / 0 失败；Architecture 73/73；`TypedClosureOptimizationTests` 30/30。补丁与身份已更新为 §10.1 的最终哈希 `325145a7…`。

### 10.8 对象聚合分支的取舍

C2 设计把 IL 对象聚合与闭包工厂拆开评估。对象聚合在本轮未实施独立发射候选，依据如下：A2 与本次冻结复测中，`ObjectFieldAndMethod_20k` 的 IL 热执行中位 0.0935→0.0864 ms、`ObjectCreateAndField_10k` 0.0797→0.0789 ms、`PolymorphicDispatch_10k` 0.1627→0.1539 ms，分配分别为固定 2,616 B、242,576 B（约 24 B/对象）与 2,624 B，C2 前后完全一致。IL 已直接发射 `newobj` 与字段读写，剩余成本是对象实例本身与动态分派；在没有可靠类型贯通/别名证据、且不改变对象布局与语义的前提下，没有可提出 ≥15% 的候选假设。按设计“剖析缺乏证据时交付否决记录、不强加新 IR/逃逸分析管线”处理，不以未实施的优化计入收益；IL 后端“至少一项证据充分的候选实验”由闭包工厂满足。

## 11. 实施记录（2026-12-06）：D1 共享 Channel 三层等价与归因

### 11.1 环境、探针与命令

- 主机：macOS 27.2.1 arm64（Apple M4，10 逻辑 CPU），.NET runtime 10.0.0；Release 构建。
- 探针：`diagnostics/ChannelWork.cs`（矩阵、唯一 ID 校验、延迟、边界、持续负载）、`diagnostics/TraceWork.cs`（EventPipe 采样/争用、ETLX 栈解析）。
- 命令（均在仓库根执行，`D=changes/2026-12-05-第三轮性能与确定性验证`）：
  - `dotnet $D/diagnostics/bin/Release/net10.0/Diagnostics.dll channel-validation $D/artifacts/d1/channel-validation.json`
  - `... channel-matrix $D/artifacts/d1/channel-matrix.json`
  - `... channel-latency $D/artifacts/d1/channel-latency.json`
  - `... channel-edge $D/artifacts/d1/channel-edge.json`
  - `... channel-trace $D/artifacts/d1/traces native 4 5 0`；`rm 4 5 0`；`rm 4 5 -1`；`vm 4 4 0`
  - `... trace-summary <nettrace> <out>.json`；`... trace-stacks <nettrace> <out>.stacks.json`
  - `... channel-load <native|rm|vm> 4 <seconds> <wait>`，外层 `/usr/bin/time -p`，输出保存为 `artifacts/d1/throughput-*.txt`
  - macOS 外部采样：`/usr/bin/sample <pid> 15 1 -file artifacts/d1/sample-<layer>-load.txt`
- 三层：native = `System.Threading.Channels.Channel<object>`；rm = `ResourceManager` 有界通道；vm = Old8Lang VM 中的 `Channel*` 全局函数。
- 有界通道容量统一 2048，`FullMode=Wait`、`SingleReader/SingleWriter=false`、`AllowSynchronousContinuations=true`（与 `ResourceManager.CreateBoundedChannel` 一致）。
- trace 工具链：`Microsoft.Diagnostics.NETCore.Client 0.2.510501` + `Microsoft.Diagnostics.Tracing.TraceEvent 3.2.0`；EventPipe 配置 `Microsoft-Windows-DotNETRuntime:0x40000018:5,Microsoft-DotNETCore-SampleProfiler:0x0:5`（Jit|Loader|Contention|Threading|Stack）。EventPipe 丢弃事件计数不可得，完整性以 contention start/stop 数量相等、ETLX 栈解析 100% 与原始 trace 大小作为旁证，未把“无丢弃”写成保证。

### 11.2 等价与正确性（唯一消息 ID）

10 个校验单元全部通过；另补 VM 4×50,000=200,000 的大规模单元。消息带唯一自增 ID，逐条记录重复/缺失，单 writer 场景校验先进先出顺序，多 writer 不断言跨 writer 全局顺序：

| 层 | workers | 消息数 | timeoutMs | 收到 | 重复 | 缺失 | 单 writer 顺序 | 结果 |
|---|---|---|---|---|---|---|---|---|
| native | 1 | 1,000 | 0 | 1,000 | 0 | 0 | preserved | 通过 |
| native | 4 | 1,000 | 0 | 1,000 | 0 | 0 | not-applicable（不断言全局顺序） | 通过 |
| native | 1 | 40,000 | 0 | 40,000 | 0 | 0 | preserved | 通过 |
| rm | 1 | 1,000 | 0 | 1,000 | 0 | 0 | preserved | 通过 |
| rm | 4 | 1,000 | 0 | 1,000 | 0 | 0 | not-applicable | 通过 |
| rm | 1 | 40,000 | 0 | 40,000 | 0 | 0 | preserved | 通过 |
| vm | 1 | 1,000 | 0 | 1,000 | 0 | 0 | preserved | 通过 |
| vm | 4 | 1,000 | 0 | 1,000 | 0 | 0 | preserved（按 writer 校验） | 通过 |
| vm | 1 | 40,000 | 0 | 40,000 | 0 | 0 | preserved | 通过 |
| vm | 4 | 1,000 | 10 | 1,000 | 0 | 0 | preserved | 通过 |
| vm | 4 | 200,000 | 0 | 200,000 | 0 | 0 | preserved（按 writer 校验） | 通过（mod-1000 校验和 99,900,000） |

校验和全部匹配（1k=499,500；40k=799,980,000；VM 200k 见下）。证据：`artifacts/d1/channel-validation.json`。VM 200k 单独在 `artifacts/d1/channel-vm-large.json`：脚本的 int32 原子累加在 200k 会溢出，故校验和改为 `sum(v % 1000)`（期望 99,900,000），唯一性/缺失/顺序仍由完整 ID 列表逐条校验；结果 200,000 条、0 重复、0 缺失、0 顺序违规，3 个样本均 `Ok`。

### 11.3 开销：单线程、并发、超时与延迟

`channel-matrix.json` 每格 5 个样本取中位（200k 各格与 VM 200k 为 3 个样本；同进程内重复，不含进程启动）：

| 层 | workers | 消息数 | timeoutMs | 墙钟中位 (ms) | CPU 中位 (ms) | 分配中位 (KB) |
|---|---|---|---|---|---|---|
| native | 1 | 40,000 | 0 | 2.677 | 7.305 | 1,062.6 |
| native | 2 | 40,000 | 0 | 7.153 | 40.627 | 1,243.0 |
| native | 4 | 40,000 | 0 | 13.139 | 94.731 | 1,276.3 |
| native | 8 | 40,000 | 0 | 11.176 | 71.330 | 1,114.0 |
| native | 4 | 200,000 | 0 | 42.193 | 214.907 | 5,112.9 |
| native | 4 | 40,000 | 10 | 7.991 | 44.878 | 1,107.1 |
| native | 4 | 40,000 | -1 | 7.721 | 50.994 | 1,148.7 |
| rm | 1 | 40,000 | 0 | 5.680 | 14.512 | 1,043.9 |
| rm | 2 | 40,000 | 0 | 9.543 | 40.036 | 989.8 |
| rm | 4 | 40,000 | 0 | 16.008 | 92.609 | 1,017.4 |
| rm | 8 | 40,000 | 0 | 20.246 | 114.220 | 998.5 |
| rm | 4 | 200,000 | 0 | 87.444 | 539.971 | 4,975.0 |
| rm | 4 | 40,000 | 10 | 17.039 | 91.207 | 1,016.0 |
| rm | 4 | 40,000 | -1 | 16.987 | 100.722 | 1,138.7 |
| vm | 1 | 40,000 | 0 | 20.717 | 57.823 | 4,982.5 |
| vm | 2 | 40,000 | 0 | 14.493 | 62.853 | 4,132.6 |
| vm | 4 | 40,000 | 0 | 23.661 | 197.368 | 4,402.9 |
| vm | 8 | 40,000 | 0 | 23.350 | 193.634 | 4,242.1 |
| vm | 4 | 40,000 | 10 | 23.208 | 170.165 | 4,238.9 |
| vm | 4 | 40,000 | -1 | 23.301 | 182.946 | 4,314.0 |
| vm | 4 | 200,000 | 0 | 118.772 | 997.228 | 22,111.1 |

- 单线程 40k：RM 比 native 多约 3.0 ms（75 ns/条）；200k 时差距扩大到 45.3 ms（226 ns/条）。2/4/8 workers 时 RM 分别慢约 33%/22%/81%，并发越高差距越大；VM 单层约 0.5–0.6 µs/条（含字节码分派与装箱；200k/4 workers 的 3 个样本为 115.6/118.8/136.6 ms），不与 native/RM 直接横比。
- 持续 5 s、4 生产者 × 4 消费者（`throughput-*.txt`，轮换间隔为机器负载条件下的实测）：native 轮询 22,942,548 条 / 5.04 s = 4.55M/s；RM 轮询 12,149,473 / 5.03 s = 2.42M/s（native/RM ≈ 1.88×）；RM 阻塞等待（timeout=-1）三次为 13,648,543 / 12,857,514 / 12,633,719（2.71/2.56/2.51M/s，中位 2.56M/s）。15 s 采样日志：native 64,566,642 / 15 s，RM 31,548,008 / 15 s，均零丢弃。
- 延迟分布（40k 消息、无界通道、单消费者，7 个样本去掉第 0 个热身，取中位）：native p50 0.7 µs、p90 38.1 µs、p99 53.9 µs；RM p50 2.9 µs、p90 29.3 µs、p99 48.3 µs。p50 差异与每次调用的句柄校验/包装一致，p90/p99 由调度噪声主导。VM 未单独做逐条延迟百分位：VM 脚本无高精度时钟，矩阵与空轮询已覆盖每调用开销（空轮询 200,000 次 / 144.7 ms = 0.72 µs/次）。
- 空队列 timeout=0 紧轮询 500 ms：native 25,785,719 次（19.4 ns/次），RM 12,529,648 次（39.9 ns/次），两者 CPU 均接近 500 ms（紧循环）。
- 空队列 timeout=10 ms 重复调用：native 49 次 / 504.5 ms、CPU 7.97 ms（1.6%）；RM 49 次 / 504.2 ms、CPU 6.67 ms（1.3%）。即短超时 SpinWait 的 CPU 占用很低，这一点不能反推“应整体改成阻塞等待”。
- 满队列 `TrySend` timeout=0：native 100k 次全 false / 19.4 ms，RM 100k 次全 false / 11.4 ms；timeout=10 ms：两者各 50 次全 false，单次约 10.21–10.36 ms，wall 510.8/518.3 ms。

弱扩展（每 worker 固定 40,000 条，总量随 workers 增长；3 个样本取中位，`channel-scaling.json`，VM 校验和用 `sum(v%1000)`）：

| 层 | workers | 总量 | µs/条 | CPU 中位 (ms) | 分配中位 (KB) |
|---|---|---|---|---|---|
| native | 1 | 40,000 | 0.071 | 8.271 | 1,091.0 |
| native | 2 | 80,000 | 0.192 | 87.147 | 2,513.5 |
| native | 4 | 160,000 | 0.361 | 453.755 | 5,638.8 |
| native | 8 | 320,000 | 0.287 | 734.892 | 10,517.8 |
| rm | 1 | 40,000 | 0.179 | 18.348 | 1,061.8 |
| rm | 2 | 80,000 | 0.250 | 90.460 | 1,998.6 |
| rm | 4 | 160,000 | 0.418 | 412.304 | 4,054.9 |
| rm | 8 | 320,000 | 0.424 | 860.494 | 8,399.2 |
| vm | 1 | 40,000 | 0.500 | 57.131 | 5,148.5 |
| vm | 2 | 80,000 | 0.367 | 141.116 | 8,654.3 |
| vm | 4 | 160,000 | 0.607 | 656.178 | 16,984.3 |
| vm | 8 | 320,000 | 0.505 | 1,044.064 | 34,383.5 |

弱扩展与固定总量的强扩展结论一致：每消息成本随并发上升（native 0.07→0.36 µs、RM 0.18→0.42 µs，8 workers 时受调度波动略回落），RM 与 native 的差距不是固定包装成本，而是随争用放大；VM 在 ≥2 workers 时每消息 0.37–0.61 µs，主要仍由字节码分派与自身同步构成。12 格全部 `Ok`。

边界语义（`channel-edge.json`）：

| 场景 | native | rm | vm |
|---|---|---|---|
| 空队列 timeout=0 | 立即 false，不阻塞 | 立即 false，不阻塞 | 立即 null/失败，200k 次 144.7 ms |
| close 唤醒阻塞接收者 | 14.77 ms 内返回 closed | 1.27 ms 内返回 closed | 未单独测（同路径） |
| close 唤醒阻塞发送者 | 0.46 ms，ChannelClosedException | 0.28 ms，ChannelClosedException | 未单独测（同路径） |
| 第二次 close | ChannelClosedException | ChannelClosedException | — |
| Dispose 后再操作 | —（native 不暴露 ID 语义） | `ArgumentException: Channel ID 8 不存在`（收发均抛） | 新操作按已删除 ID 处理 |
| Dispose 时已有阻塞接收者 | 1500 ms 内不返回，仍阻塞 | 1500 ms 内不返回，仍阻塞 | 消费者在 Dispose 后仍存活 |
| 满队列 timeout=10 ms 的 50 次 TrySend | 全部 false，约 10.21 ms/次 | 全部 false，约 10.36 ms/次 | 矩阵 t=10 无超时失败 |

Dispose/Close 生命周期事实：资源 ID 由 `Interlocked.Increment` 生成、不复用；`CloseChannel` 完成 writer 并唤醒阻塞读写；`DisposeChannel` 仅从 `Channels`/`ResourceTypes` 移除条目，不完成底层通道，因此已阻塞的接收者不会被释放。该行为属于“Dispose ≠ Close”的现状语义，但对“消费者阻塞期间被 Dispose”的脚本会造成永久等待，风险已登记 `changes/Todo.md`，D1 未改产品代码。

阻塞等待补充证据：native 基线使用与 `ResourceManager` 相同的 `AllowSynchronousContinuations=true` 有界通道，`WriteAsync(...).AsTask().GetAwaiter().GetResult()` 在 5 s 持续负载下 3/3 次在 0.95–2.49 s 内以 `ArgumentOutOfRangeException`（`ValueTaskSourceAsTask` 状态异常，栈顶 `BoundedChannelWriter.TryWrite`）崩溃（`throughput-native-w4-t-1*.txt`，未删除）；同一时段 RM 阻塞路径 3/3 通过（12.6–13.6M 条）。这说明“整体改用阻塞等待”既没有稳定收益证据，还引入未定位的异步基础设施风险；阻塞写入的共享通道风险已登记 Todo，未在本轮修复。

### 11.4 采样与争用栈归因

EventPipe 5 s（VM 4 s）持续负载，`Microsoft-Windows-DotNETRuntime`（Jit/Loader/Contention/Threading/Stack）+ `SampleProfiler`；原始栈由 ETLX 转换解析：

| 层 | 持续负载 | 争用事件数 | 争用累计时长 (ms) | CPU 样本 | 栈解析 | 主要叶帧与路径 |
|---|---|---|---|---|---|---|
| native | 4×4，5 s | 61,068 | 13,479 | 46,993 | 100% | `Monitor.Enter_Slowpath` 58,381；34,414 在 harness 读循环的 `TryRead` 内联路径，23,967 在 `NativeTryWriteWithPolicy` |
| rm | 4×4，5 s | 39,671 | 8,948 | 52,890 | 100% | `Monitor.Enter_Slowpath` 37,740；19,325 直接位于 `ResourceManager.TryReceiveChannel`，18,411 位于 `TrySendChannel` |
| rm | 4×4，5 s，timeout=-1 | 34,993 | 9,446 | 59,885 | 未转 ETLX | 阻塞等待并未减少争用事件量级 |
| vm | 4×4，4 s | 37,870 | 7,675 | 55,422 | 100% | 19,953 在 `TryReceiveChannel` ← `ChannelTryReceiveFunction` ← `ExecuteCallInstruction`；13,571 在发送路径 ← `ExecuteControlFlowOperation` |

- RM 的争用可直接归因到 `ResourceManager.TrySendChannel`/`TryReceiveChannel` 自身的通道操作（叶帧中约 51% 来自接收、49% 来自发送）；native 的争用同样来自通道内部锁，但调用点由 harness 内联，不是产品包一层。VM 的接收争用栈明确经过 `ChannelTryReceiveFunction`，说明 VM 开销中通道争用与字节码分派叠加。
- macOS `sample` 15 s 叶帧（托管帧显示为 `???`，属平台符号限制）：native `__psynch_cvwait` 29,665、`EnterObjMonitorHelperSpin` 7,212、`mach_absolute_time` 978；rm `__psynch_cvwait` 25,618、`EnterObjMonitorHelperSpin` 9,314、`mach_absolute_time` 2,537、`clock_gettime` 191；vm `__psynch_cvwait` 42,077、`EnterObjMonitorHelperSpin` 5,637、`mach_absolute_time` 828。`mach_absolute_time`/`clock_gettime` 的 RM 增量与 SpinWait 截止时间检查一致；`EnterObjMonitorHelperSpin` 增量与 RM 的 Monitor 竞争一致。托管 CPU 叶帧无法在此平台解析，CPU 侧归因标注为部分完成；争用/等待侧归因完整。
- 4 workers、5 s 时 RM 争用累计 8.9 s 分布在多个线程，不能与 5 s 墙钟直接相除；每消息成本以 §11.3 的矩阵与吞吐表为准，争用事件数只用于路径归因。

### 11.5 D1 结论与边界

- 三层在 1k/40k/200k、1/2/4/8 workers、timeout 0/10/-1、关闭/重复关闭/Dispose 后操作等场景下行为等价或差异已明确；唯一消息 ID 无重复/缺失，单 writer 顺序保持。
- 性能差异可归因：RM 的空/满队列操作叠加了句柄查找与包装，持续并发下主要是 `ResourceManager` 自身的 Monitor 竞争；强/弱扩展均显示差距随并发放大而非固定包装成本，VM 成本以字节码分派与装箱为主。短超时 SpinWait 的 CPU 占用约 1.3%–1.6%，不作为整体改阻塞/改轮询的理由。
- 归因完整度：争用与等待栈完整（ETLX 解析 100%）；CPU 采样在 macOS 上缺少托管符号，标注为部分完成。测量仅覆盖单一 arm64 macOS 主机；跨平台栈不可得时保留延期说明，不写成已确定根因。

## 12. 实施记录（2026-12-06）：D2 启动边界、JIT/加载与初始化

### 12.1 进程级轮换（进程创建→退出）

`diagnostics/startup_rotate.py` 对 7 个入口做 7 轮确定性乱序（第 0 轮为热身，不计中位），另有 4 个环境变量诊断变体各 3 轮；`--version`/`-s`/`-f`/`-il`/`-vm`/`-execute` 均校验期望标记，minimal 为无 Old8Lang 依赖的对照程序。证据：`artifacts/d2/startup-rotation.json`。

| 入口 | 首个样本 (ms) | 后续 6 轮中位 (ms) | 最小/最大 (ms) | 相对 minimal |
|---|---|---|---|---|
| minimal（对照） | 25.498 | 25.286 | 24.201 / 26.066 | — |
| `--version` | 32.613 | 32.941 | 32.670 / 34.098 | +7.7 |
| `-s` | 74.514 | 73.623 | 73.420 / 74.960 | +48.3 |
| `-f` | 143.193 | 139.109 | 136.901 / 139.957 | +113.8 |
| `-il` | 130.612 | 127.540 | 125.624 / 128.993 | +102.3 |
| `-vm` | 123.474 | 119.668 | 118.721 / 120.383 | +94.4 |
| `-execute`（预编译 .o8c） | 83.362 | 81.160 | 80.582 / 83.158 | +55.9 |

- 首个样本与后续中位的差异在 −0.3~+4.1 ms（`--version` 的首个样本反而低 0.3 ms），属于页缓存/工作集已热的条件下的小幅首跑差异；无 root 权限，未执行缓存清空，因此“冷页缓存启动”未测，不把首跑差值当作冷启动结论。
- 预编译 `-execute`（81.2 ms）比 `-vm`（119.7 ms）少约 38.5 ms，主要是省去解析/字节码编译；但仍高于 `-s`，因为要加载运行时并执行程序。`-compile` 生成本次 `tiny.o8c` 的独立进程为 102.8 ms。
- 环境变量诊断（只作归因，不计产品收益）：`DOTNET_TieredCompilation=0` 使 `-s` 中位 73.6→123.6 ms、`-f` 139.1→194.7 ms；`DOTNET_ReadyToRun=0` 使 `-s` 73.6→186.1 ms、`-f` 139.1→317.7 ms。R2R 与分层编译对当前启动是实质性有利条件，不能作为产品优化手段，也不以关闭它们换取测量结论。

### 12.2 模块加载、JIT 与方法归因

EventPipe 启动 trace 的绝对墙钟高于普通轮换（syntax 128.9 ms、interpret 231.7 ms），只用于段内排序。证据：`artifacts/d2/{syntax,interpret}-trace.nettrace`、`*.summary.json`。

- 加载：CoreLib 9.8 ms；`Old8Lang.App.dll` 26.9 ms，随后 Hosting/Modules/Compiler/Runtime/Syntax/Interpreter/VM/Core 在 27.0–28.9 ms 间加载；`System.Reflection.Emit.ILGeneration` 29.2 ms；五个官方模块程序集 `Old8LangLib`/`NetLib`/`MachineLearningLib`/`SerializationLib`/`DatabaseLib` 在 29.61–30.17 ms 间加载（自身窗口约 0.56 ms，含 ILGeneration 的前置窗口约 1.0 ms）。本次 trace 共 31（syntax）/33（interpret）个模块加载事件。
- JIT（syntax）：477 个方法、43,554 IL 字节，首个 13.5 ms、最后 95.3 ms；10 ms 分桶在 40–70 ms 最密集（12.4/8.8/12.2 KB）。tokenizer `TokenizeWithDirectivesAndDocs` 45.7 ms（4,702 IL），`StatementParser.ParseStatement` 58.6 ms（3,522 IL），`ExpressionParser` 58.0 ms，`PrimaryParser.ParsePrimary` 62.7 ms（2,202 IL），`FunctionParser` 57.9 ms。即 `-s` 的主要可归因段是解析器首次 JIT + 解析，而不是模块注册。
- JIT（interpret）：1,765 个方法、89,719 IL 字节，15.2–161.7 ms；80–90 ms 与 140–160 ms 两个密集段，后者（284+621 个方法）对应解释执行第一次进入 `InterpreterVisitor.VisitInstance`（3,622 IL，86.2 ms）、`VisitOperation`（3,405 IL，84.3 ms）与 `InstanceMethodInitializer.Initialize`（3,341 IL，143.3 ms）。`-f` 相对 `-s` 增加的约 65 ms 主要是 visitor/实例方法的首次 JIT 与执行。
- 采样：syntax 57 个、interpret 109 个 CPU 样本；样本级托管叶帧在 macOS 上不可解析，JIT 事件本身不带托管栈，故方法排序以 JIT 事件（方法名 + IL 大小 + 时间）为准，不声称“JIT 栈”已获得。

### 12.3 进程内阶段拆分、热解析与多宿主隔离

`Diagnostics.dll startup-inproc` 在同一进程内跑 3 遍完整链路（`artifacts/d2/startup-inproc.json`，runtime 10.0.0，非 Server GC）。JSON 记录的是每遍自 `Stopwatch` 起的累计毫秒，下表换算为阶段增量：

| 迭代 | builder 创建 | 模块注册 | host 构建 | install | 解释器创建 | parse | 字节码编译 | VM 执行 | IL 编译 | IL 执行 | 总时长 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 0 | 1.749 ms | 6.025 ms | 0.019 ms | 0.154 ms | 5.691 ms | 20.680 ms | 14.317 ms | 43.605 ms | 39.435 ms | 3.086 ms | 134.902 ms |
| 1 | 0.040 ms | 0.017 ms | 0.000 ms | 0.001 ms | 0.017 ms | 0.127 ms | 0.105 ms | 5.624 ms | 1.289 ms | 0.244 ms | 7.465 ms |
| 2 | 0.040 ms | 0.008 ms | 0.000 ms | 0.000 ms | 0.015 ms | 0.093 ms | 0.060 ms | 5.592 ms | 0.639 ms | 0.224 ms | 6.671 ms |

- 第 0 遍的模块注册阶段 6.03 ms（另有 builder 创建 1.75 ms）包含 `OfficialModules.RegisterAll` 路径的首次 JIT/静态初始化；第 2–3 遍仅 0.008–0.017 ms。模块程序集加载窗口（见 §12.2）约 0.56–1.0 ms，说明“惰性汇编”可节省的上限很小，不能覆盖注册路径的一次性 JIT。
- 热解析：同一进程第 2–3 遍 `parse` 0.093–0.127 ms，说明解析器热路径本身很轻；重复 `-s` 的 73.6 ms 主要不是解析算法，而是进程启动、程序集加载与首次 JIT。由此不提出“解析结果缓存”候选（语义与失效风险不对等）。
- 与先前约 1.8 ms 的模块注册估计相比，本次首遍注册为 6.03 ms（含首次 JIT/静态初始化）、热态 0.008–0.017 ms；按本次实测记录，不据此预设惰性汇编的收益。
- 进程内分解只用于相对定位，不复用为 CLI 总时长的加法模型：`startup-inproc` 的总时长包含 Diagnostics 自身的加载/首次 JIT，与 §12.1 的进程墙钟入口不可相加或相互替代。
- 多宿主隔离：`Old8Lang.Tests/Architecture/HostModuleIsolationTests` 11/11 通过（2026-12-06 复跑，263 ms）。覆盖三种后端只看到自己宿主的模块目录、两个非空宿主互不可见、自定义模块不泄漏到其他宿主或进程默认、宿主实例不绑定进程默认目录、闭包与生成器体保留宿主目录。未发现跨宿主重复初始化或共享状态污染。

### 12.4 D2 结论与边界

- 启动成本分段明确：host 启动与程序集加载约 25–30 ms（对照 minimal 25.3 ms，`--version` 仅多 7.7 ms），`-s` 的主要增量是解析器首次 JIT（约 30–70 ms 段），`-f/-il/-vm` 的增量是各自后端与 visitor/实例方法的首次 JIT。预编译执行省去约 38.5 ms。
- 候选判定：没有达到“对总时长有实质影响”的惰性/去重初始化片段。五套官方模块 DLL 的加载窗口约 0.56 ms（含 ILGeneration 约 1.0 ms），模块注册热态 0.008–0.017 ms，均不足以支撑产品改动；解析器 JIT 与后端 JIT 不能在不改变部署/R2R 策略的前提下局部省略。因此 D2 不实施产品代码变更；环境变量实验只作诊断证据。
- 限制：仅一台 arm64 macOS、单版本运行时；无法清空 OS 页缓存；CPU 样本的托管帧未解析；EventPipe 抬高绝对墙钟。上述限制已在此写明，不把部分归因写成完整根因。

## 13. D 线决策汇总

| 候选 | 证据 | 决策 |
|---|---|---|
| D1-1 按执行缓存已验证的 Channel 句柄 | 空轮询 native 19.4 ns vs RM 39.9 ns；单线程 40k 差约 75 ns/条；4/8 workers 的差距主要来自 `TrySend/TryReceive` 的 Monitor 争用（§11.4），强/弱扩展下每消息成本随并发上升（§11.3）；`ResourceManager` 目前是进程级静态字典，执行级缓存需要生命周期/清理钩子；ID 不复用，`Close` 完成 writer，`Dispose` 只移除条目 | 延期。收益上限受争用主导，未证明能跨层缩小差距；实施前需先设计执行域所有权，确保已 Dispose 句柄不可用、无永久强引用、LastAccess 仍更新，并覆盖空/满/超时/关闭/取消回归（当前公共 Channel API 无取消参数） |
| D1-2 减少重复类型包装/装箱 | VM 与 RM 在 trace 条件下仅约 8% 差距，VM 成本以字节码分派为主；无 ≥15% 的稳定证据 | 否决。不满足冻结收益门槛，且会触及动态值语义 |
| D1-3 整体改为等价阻塞等待 | RM 阻塞 2.51–2.71M/s vs 轮询 2.42M/s（约 +6%，未达门槛）；timeout>0 仍需定时/超时语义；native 阻塞写入 3/3 次崩溃于 `ValueTaskSourceAsTask`（§11.3） | 否决。保留现有 timeout=0 非阻塞、timeout<0 阻塞、timeout>0 SpinWait 的语义；共享通道阻塞写入风险另案排查 |
| D2-1 模块惰性加载/避免重复初始化 | 五套官方模块 DLL 加载窗口约 0.56 ms（含 ILGeneration 约 1.0 ms）；注册热态 0.008–0.017 ms；多宿主隔离 11/11 通过；热解析 0.093–0.127 ms | 否决（无实质收益）。不引入惰性描述符或宿主级缓存 |
| D2-2 解析结果缓存 | 热解析 0.093–0.127 ms；`-s` 主要由进程启动与首次 JIT 构成 | 否决。语义/失效风险与收益不对等 |

D 线出口：D1、D2 均完成归因，候选逐项给出实施/延期/否决结论；本轮不产生产品代码与公开 API 变更，因此不更新 CHANGELOG。未解决项（Dispose 不唤醒阻塞接收者、共享通道阻塞写入的 `ValueTaskSourceAsTask` 异常、跨平台托管 CPU 栈不可得）登记 `changes/Todo.md` 并在 §11.3/§11.4/§12.4 写明风险边界。A3 已在 §14 完成最终功能/性能门禁、四套脚本、同版本横向与 30 分钟 soak；远程 CI 已按用户后续指示提交、推送并手动触发，run `47599558630` 全绿（§14.5）。

## 14. 实施记录（2026-12-06）：A3 最终验收

### 14.1 冻结的身份、门禁与 soak 判定（执行前，2026-12-06T01:52Z）

- 身份：HEAD `2bfc72fc7998866a085727e14b2c947dc1e0be11`（`Add diagnostics project and minimal example for performance validation`），tree `fbeb7df229c23a81c202346ea127f59e9a6d1ddd`，`git status --porcelain` 为空；与 `origin/master` 双向 0/0（`git ls-remote origin master` 同哈希）。D 线未改产品代码，因此本提交即最终产品树。
- 构建：`dotnet build Old8Lang.sln -c Release` 成功（0 错误，6 条既有 VSTHRD002 分析器警告）；`dotnet build Old8Lang.App -c Debug` 成功（0 警告 0 错误），供四套 `.old8` 脚本使用。
- Release SHA-256：App `8c7f8f4c1cca8cde…`、Benchmarks `e7e6a0adc5a07ab3…`、Tests `da8ac3ba756d510c…`、Runtime `47b6fd56513898dd…`、VirtualMachine `5bcefca22a94e15c…`、Compiler `a26b271618136552…`、Interpreter `a0320498251b9328…`；Debug App `7e1a0702cbab8254…`。
- 平台：macOS 27.2.1 arm64（Apple M4，10 逻辑 CPU，16 GiB），AC 电源；SDK 11.0.100，运行时 10.0.0；开始前 `load averages: 1.85 1.81 2.45`。全部门禁与性能采集串行执行，期间不并行构建/测试；soak 窗口内不运行其他任务。
- 功能门禁（Release，`--no-build`）：默认档；Architecture（`FullyQualifiedName~Old8Lang.Tests.Architecture`）；Benchmarks 单元；DLL 边界（`FullyQualifiedName~Dll`）；四套脚本（Syntax/Interpreter/Compiler/VM，`--no-build`，Debug App）。起点参考计数：7,609 通过/3 Skip、73、43、65、92/192/160/82（§6.4、§10.7）；本轮以实际输出为准，失败不重跑到绿。
- 性能门禁：完整性能档 `--settings Old8Lang.Tests/performance.runsettings`（起点 166/166）。性能计时期间不并行其他任务。
- 最终横向：`--cross-mode-report --warmup 10 --rounds 21 --label a3-final-r{1,2,3}` 三个独立进程，产物 `artifacts/a3/crossmode`；与 A2 §8.3 同工具同版本比较；不把分层绝对值与 BDN 互换。
- 30 分钟 soak：`--phase5-suite --soak --minutes 30 --interval-sec 60 --out artifacts/a3/soak`；预热窗口 120 s（执行器内置），之后为 Steady；每 60 s 采样，每 5 个样本强制 Full GC 一次，末尾 Final 强制 GC。判定沿用执行器内置标准并预先冻结：**Steady 段强制 GC 存活量后段中位数相对前段增长 ≤ max(5 MB, 10%)，且静态并发资源数（Threads/Payloads/Channels/总资源）无持续增长**；此外要求全程结果校验失败为 0（VM 20,500、IL 20,500、MPMC 1,000，任何不符执行器抛异常并非零退出）、Final 资源数与 Steady 起点一致、工作集有记录且不呈无界增长。已知残余风险：未显式 Dispose 的 spawn 线程资源回收（Todo 既有项），soak 必须如实报告其是否复现。
- 远程 CI：只核实真实 run，不触发推送或手动派发；记录最终提交 `2bfc72fc` 是否有 run、最近一次 `Runtime performance regression` 的结论/用例数/artifact 可读性；最终提交若无 run 标为「远程未验证」，不用旧提交 run 冒充。（此为执行前约束；用户后续明确要求提交、推送并派发，实际执行与结果见 §14.5。）
- 失败处理：任何门禁/soak 失败保留原始日志与 trx，不以其他通过项抵消，不重试到绿；无法复现或环境受限项写明边界。

### 14.2 功能与性能门禁实测（2026-12-06T01:53–02:03Z）

- 全程串行：性能档 01:53:55Z 结束，四套脚本 01:53:59Z 开始、02:03:15Z 结束，横向 02:03:21Z 开始（间隔 6 s），soak 02:05:10Z 开始；期间未并行构建、测试或其他压力任务。
- 构建与身份同 §14.1：Release 全解决方案 + Debug App；各门禁均使用 `--no-build`，直接验证上述二进制。

| 门禁 | 通过 / 跳过 / 失败 | 用时 | 证据（`artifacts/a3/` 下） |
|---|---:|---:|---|
| 默认档（Release） | 7,609 / 3 / 0 | 46 s | `results-default/default.trx`、`functional-gates.log` |
| Architecture | 73 / 0 / 0 | 198 ms | `results-arch/arch.trx` |
| Benchmarks 单元 | 43 / 0 / 0 | 70 ms | `results-bench/bench.trx` |
| DLL 边界 | 65 / 0 / 0 | 3 s | `results-dll/dll.trx` |
| PerformanceSmoke 定向（PR 级） | 18 / 0 / 0 | 1 s | `results-smoke/smoke.trx`、`smoke-gate.log` |
| 完整性能档 | 167 / 0 / 0 | 16 s | `results-perf/perf.trx`、`performance-suite.log` |
| 语法脚本 92 项 | 92 / — / 0 | 94 s | `results-scripts/four-suites.log`（`SYNTAX_EXIT=0`） |
| 解释脚本 192 项 | 192 / — / 0 | 214 s | 同上（`INTERPRETER_EXIT=0`） |
| IL 脚本 160 项 | 160 / — / 0 | 164 s | 同上（`COMPILER_EXIT=0`） |
| VM 脚本 82 项 | 82 / — / 0 | 84 s | 同上（`VM_EXIT=0`） |

- 所有门禁进程 exit 0，无失败、无重试；默认档 3 项 Skip 为既有 `Skip=` 用例，与 A1 起点一致，不折算为通过。四套脚本合计 526 项全部通过。PerformanceSmoke 定向 18/18 通过，与远程 smoke job 的 18 项一致。
- 性能档 167 项比 A1 起点 166 多 1 项，来自 B2 新增的 `AwaitInterleavingMatrixTests` 压力用例（`Old8Lang.Tests/Compiler/Async/AwaitInterleavingMatrixTests.cs:414`，`Category=Performance`）；既有用例数量未减。
- 与 A1 起点相比，功能计数一致（7,609/73/43/65/92/192/160/82），未出现“通过数下降+跳过数上升”的抵消。

### 14.3 最终同版本 VM/IL 横向与 C2 同端确认

- 协议：`--cross-mode-report --warmup 10 --rounds 21`，三个独立进程（`a3-final-r1/r2/r3`，02:03:21–02:04:23Z）；三轮均 exit 0、`failedMetrics=0`、五场景全部 `Supported`、`SampleCount=21`；采集时 `load averages: 2.92–3.18`。产物：`artifacts/a3/crossmode/cross_mode_a3-final-r{1,2,3}_*.{json,md}`、`summary.log`、`round-r*.log`、`load.log`。
- 最终值（三份 JSON 的 median-of-medians；Alloc 为三轮共同值；括号内为相对 A2 §8.3 的变化）：

| Scenario | IL Hot ms | IL Alloc B | VM Hot ms | VM Alloc B | VM Construct ms | VM Construct Alloc B |
|---|---:|---:|---:|---:|---:|---:|
| FunctionCall_8Args_30k | 0.149（−4.5%） | 2,576（0） | 6.306（−1.2%） | 992（0） | 6.352（−1.5%） | 4,920（0） |
| ClosureCall_8Captures_50k | 2.887（−2.4%） | 8,656（−24） | 9.130（−0.2%） | 296（0） | 8.867（−1.4%） | 5,368（0） |
| ClosureCreateAndCall_10k | **0.260（−84.9%）** | **1,682,576（+240,000，+16.6%）** | 2.811（+2.5%） | 1,440,736（0） | 2.939（+2.7%） | 1,444,912（0） |
| ObjectFieldAndMethod_20k | 0.084（−2.3%） | 2,576（0） | 3.538（−1.7%） | 3,880（0） | 3.521（−1.5%） | 8,048（0） |
| ObjectCreateAndField_10k | 0.084（0） | 242,576（0） | 3.329（+0.8%） | 1,444,544（0） | 3.488（−6.0%） | 1,448,960（0） |

- **C2 同端确认**：`ClosureCreateAndCall_10k` 的 IL 热执行从 A2 的 1.718 ms 降到最终 0.260 ms（−84.9%），本轮三轮分别为 0.265 / 0.258 / 0.260 ms，3/3 同向；与 §10 的分层 −83.1%、BDN −84.3%、原始交错 −84.3% 一致，量级远超噪声。代价与 §10 相同：分配 +240,000 B/轮（10,000 次闭包调用，约 +24 B/次，+16.6%），含 lambda 场景 CompileIL +1.7%~+27.3%（绝对值 <0.06 ms，仅编译期）；未观测到其他四项出现稳定 >5% 的时间退化。
- **退化门槛核对**：以“同一场景 ≥2/3 轮同向 >5%”判定，VM Hot / VM Construct / IL Hot 三列均无满足条件的退化。最大中位升幅为 VM Construct 的 ClosureCreate +2.7%（轮值 2.939/2.982/2.885，相对 A2 2.861 为 +2.7%/+4.2%/+0.8%）与 VM Hot 的 ClosureCreate +2.5%；ObjectCreate 的 VM Construct −6.0% 与 C2 的 IL −84.9% 为改善方向。VM Hot 的 ObjectCreate 第 2 轮 3.600 ms（+9.0%）为单轮波动，三轮中位 3.329 ms（+0.8%），不构成稳定退化。
- 限制：A3 采集时 load 2.92–3.18，A2 为 3.57–3.80，跨轮绝对值有环境漂移；C2 效应远大于漂移，但 ±5% 内的单项差异只作方向性参考，不当作精确收益。分层口径与 BDN 不可互换。

### 14.4 30 分钟 soak 与生命周期验收

- 命令：`--phase5-suite --soak --minutes 30 --interval-sec 60 --out artifacts/a3/soak`；窗口 `2026-12-06T02:05:10Z`–`02:35:10Z`（elapsed 0–1800 s，预热 0–120 s 为 `Warmup`，180–1740 s 为 `Steady`，1800 s 为 `Final`）；每 60 s 采样，t=0 与约每 5 个 Steady 样本（300/600/900/1200/1500/1740 s）及 Final 强制 Full GC。
- 负载：每批次 20 次 VM 对象/方法脚本 + 20 次 IL 脚本 + 1 次 VM 2P2C 1,000 消息 Channel MPMC，全部校验返回值；任何不符由执行器抛异常并非零退出。
- 判定：**PASS**（`phase5_soak_30min_20261206_100510.md`，exit 0）。强制 GC 存活量前段中位 1.21 MB → 后段中位 1.22 MB，增量 +0.01 MB（允许上限 5.00 MB）；静态并发资源全程 `0/0/0/0`，Final 与 Steady 起点一致。
- 计量：VM / IL 迭代各 17,966,380 次，MPMC 898,319 批次，结果校验失败 0；Final 托管堆 1.42 MB、强制存活 1.22 MB、工作集 35.95 MB；Steady 工作集 31.14–47.98 MB（起点 Warmup 77.33/60.89 MB），无无界增长；总分配 987,250 MB（与批次线性增长相符）；GC 次数 128,051/3,715/686。
- 生命周期：所有采样点的活动线程/负载/通道/资源计数均为 0，未观察到资源滞留；既有“`spawn` 线程不显式 Dispose 导致资源字典增长”已在 2026-12-04 修复，本轮 2P2C 负载 30 分钟未复现增长（该 Todo 项的 4-spawn 形状是否完全覆盖仍以原修复记录为准）。限制：存活根未做对象根枚举，以强制 GC 存活量为代理；未采样 OS 句柄/原生线程数；负载为同步批处理，无独立队列深度指标，但每批 1,000 消息均校验完成且活动通道为 0，未见积压；仅 macOS arm64、单运行时版本；窗口内 load 约 2.7–3.1（非空闲机），判定基于前后段中位数增长，对恒定负载不敏感。
- 证据：`artifacts/a3/soak/phase5_soak_30min_20261206_100510.{md,csv}`、`run.log`。

### 14.5 远程 CI 与实际产物

- 本轮已提交并推送 `5b5d6987700ca5181439c695b5ff0068047873e3`（父提交 `2bfc72fc`）；`git diff 2bfc72fc..5b5d6987` 的非 `changes/` 文件数为 0，即产品代码与构建配置差异为零，远程 run 覆盖与本地 A3 相同的产品树。§14.1 冻结时约定“只核实、不推送/派发”，此次按用户后续明确指示执行提交、推送与手动派发。
- 手动派发（`workflow_dispatch`）`Runtime performance regression`：run [47599558630](https://github.com/lijiajunply/Old8Lang/actions/runs/47599558630)，2026-12-06T02:42:00Z 创建、03:14:26Z 结束，整体 success。smoke job 02:42:03–02:44:01Z；nightly job 02:42:03–03:14:26Z（约 32.4 分钟，55 分钟超时内）。
- smoke job：`PerformanceSmoke` 18/18（4 s）、Benchmarks 单元 43/43（288 ms），均 0 失败；artifact `performance-smoke` 4,375 B。
- nightly job（ubuntu-latest：Ubuntu 26.04.1 x64、4 核、.NET 10.0.15）：生命周期/并发资源回归 14/14；跨模式 11 个场景全部 `OK`、`failedMetrics=0`（warmup 10 / measure 21，提交 `5b5d6987`）；并发诊断 8 个强/弱扩展单元 + 3 个延迟单元共 11 项 `Integrity PASS`；30 分钟 soak **PASS**（强制存活 0.58→0.59 MB，资源 0→0，VM/IL 各 9,544,300 次、MPMC 477,215 批次，结果校验失败 0；Final 强制存活 0.54 MB、工作集 99.06 MB）。artifact `performance-nightly` 32,856 B，trx/md/csv 已下载并可读。
- 平台边界：远程为 4 核 Linux，绝对耗时显著高于本地 10 核 macOS（例如 FunctionCall VM Hot 12.18 ms vs 本地 6.31 ms），两端绝对数字不互作阈值；C2 收益与本地 soak 结论仍以本地同版本采集为准，远程 run 用于跨平台功能/稳定性佐证。
- 产物与失败上传：两个 artifact 均可下载解压；本次 run 全绿，失败上传仍未实测，近 50 次 `performance-regression.yml` 也无失败样本；工作流中 smoke/nightly 两处 `actions/upload-artifact` 均为 `if: always()`，仅有静态证据。此前定时 run `47589712434`（旧提交 `b16e21ae`）同样全绿，作为流水线历史参考。
- 状态更新：提交 `5b5d6987` 的远程 CI 由“未验证”改为**已验证（手动 workflow_dispatch，全绿）**；该 run 不是 PR 或定时触发。

### 14.6 A3 结论与剩余边界

- 功能/性能门禁：默认 7,609（3 Skip）、Architecture 73、Benchmarks 43、DLL 65、PerformanceSmoke 18、性能档 167、四套脚本 92/192/160/82，全部通过且 exit 0；无失败、无重试、无 Skip 抵消。
- 最终横向：五场景 × 三轮全部 Supported、`failedMetrics=0`；C2 的 `ClosureCreateAndCall_10k` IL 收益在最终二进制上复现（−84.9%），分配 +16.6% 代价与 §10 一致；无稳定 >5% 退化。
- 生命周期：最终二进制 30 分钟 soak PASS，存活量 +0.01 MB、资源 0→0、结果校验失败 0；已知 spawn 线程泄漏风险在本负载下未复现，Todo 中 Dispose/阻塞写入与 await 未复现项保持未关闭。
- 远程：最终产品树已通过手动 run `47599558630`（提交 `5b5d6987`，相对 `2bfc72fc` 产品差异为 0）：smoke 18+43、nightly 14、跨模式 11 场景 OK、并发 11 项 Integrity PASS、30 分钟 soak PASS。远程为 4 核 Linux，绝对性能不与本地 macOS 互换；失败上传未做失败注入验证。
- 本轮 A3 未修改产品代码与公开 API/格式，故不更新 CHANGELOG；工作区只含本 change 的文档与 `artifacts/a3/` 产物。
