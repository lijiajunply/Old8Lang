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
