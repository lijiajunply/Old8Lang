# Old8Lang 第五轮阶段 0 报告（当前 HEAD 统一再验收）

- 执行日期：2026-12-06（UTC 06:45–07:11）
- 隔离工作树：`/private/tmp/old8-perf5-phase0.7dXnDZNk/tree`（detached）
- 依据：`changes/2026-12-06-第五轮性能再验收与编译生命周期/{plan,test,task}.md`
- 约束：只做阶段 0；未修改任何 tracked 文件、未提交/推送、未开始阶段 1–5、未安装任何全局依赖；所有采样串行，同一时刻只有一个计时进程。

## 0. 结论速览

| 项 | 结果 | 说明 |
|---|---|---|
| 身份/构建/哈希 | PASS | HEAD `992fef21`，工作区干净；Debug/Release 构建成功 |
| 默认测试档 | PASS | 7,644 总 / 7,641 通过 / 3 Skip / 0 失败 |
| Architecture / Benchmarks 单元 / DLL 边界 | PASS | 73 / 43 / 65，均 0 失败，均非零匹配 |
| 完整性能档 | PASS | 182 / 0 Skip / 0 失败 |
| 四套 `.old8` 脚本 | **FAIL** | Syntax 92/92、Interpreter 194/194、**IL 161 中 1 失败**；VM 按计划“前级失败停止”未执行 |
| 11 项 × 三轮独立进程矩阵 | PASS（结果有效） | 每轮 11 场景 × 21 样本，全部 Supported，0 异常 |
| 同步成本 × 三轮 | PASS（完整性） | 每轮 8 组批量 + 3 组单消息探针，消息完整性全部 PASS；探针方差大 |
| BDN 关键场景 | 有条件完成 | 闭包/对象 12 项（3 launch）、VM 并发含 Channel 6 项执行成功；集合锁无 BDN 用例；BDN 期间外部负载升高，仅作方向确认 |
| 阶段 0 总判定 | **未全绿** | IL 脚本存在 1 个语义失败；未做任何候选收益排名，阈值待该失败处理后再冻结 |

> “0 匹配不是通过”：本次所有 xUnit 过滤器均核对到非零匹配；BDN 第一次尝试执行 **0 项**，已按失败装配丢弃（见 §8.4）。

## 1. 身份与环境

| 项 | 值 |
|---|---|
| 提交 | `992fef21c04690a87c50188fd28d6292e441e3e6` |
| HEAD tree | `609ff4b57c99e1c4e1501a7606f05aeb6e8ccb4d` |
| 工作区 | `git status --porcelain` 为空（采集前/采集后均为 0 项 tracked 改动） |
| tracked diff 摘要 | 空（sha256 `e3b0c442…b855`，即空文件摘要） |
| 源码摘要 | `git ls-files -z \| xargs -0 shasum -a 256 \| shasum -a 256` → `f6591eec721092da2a2995a979b02396a086999cdac3ff1eeeadf186727d4aa3` |
| SDK | .NET SDK 11.0.100（目标 `net10.0`） |
| 运行时 | Microsoft.NETCore.App 10.0.0 / 11.0.0；基准/测试实际为 .NET 10.0.0 |
| OS / 平台 | macOS 27.2.1（26B131），Darwin 27.2.0，arm64 |
| CPU / 内存 | Apple M4，10 逻辑/物理核；16 GiB |
| 电源 | AC Power |
| 起始负载 | `2.47 2.47 3.20`（14:44 本地） |
| 结束负载 | `6.71 10.58 10.17`（15:11 本地；BDN 自身 10 核构建/运行 + 其他用户应用 Codex/qodercli/WindowServer 等） |

身份日志：`identity/identity.log`。采样为串行；本轮没有并行构建、测试或其他压力任务，但机器为共享环境，BDN 期间存在外部高负载（见 §7、§8 的警告与限制）。

## 2. 构建与 Release 二进制哈希

命令与结果：

```bash
dotnet build Old8Lang.App -c Debug --nologo          # DBG_BUILD_EXIT=0，0 Warning / 0 Error，9.03 s
dotnet build Old8Lang.sln -c Release --nologo        # REL_BUILD_EXIT=0，6 Warning / 0 Error，16.00 s
```

Release 的 6 条警告均为既有 `VSTHRD002`（`Old8Lang.Tests/VirtualMachine/Concurrency/VMConcurrencyCyclicBarrierTests.cs` 同步等待），非本次改动。日志：`builds/build-debug-app.log`、`builds/build-release-sln.log`。

SHA-256（Release，三处输出目录中同名产品 DLL 哈希一致；完整清单见 `identity/release-hashes.log`）：

| 二进制 | SHA-256 |
|---|---|
| App | `353ca46ea2eb20ebbe42c83e0ac2aeff8fc9dc044c61ffe5fcdb7d8b6e5a503b` |
| Benchmarks | `7dc75946e3b09fb8944d751e051b4d52e9c05551fc2d4ca0aefca1fe99c3e7d1` |
| Tests | `52673ee8f0f02547636b2793b82d2923dbda6ce0d8a341a9f5f1373aeae6ffac` |
| Runtime | `7a555454f0d03ca11c77060297e1410c178cd1af3743840b88b804cf4734bd08` |
| VirtualMachine | `7b8c2dda8c91c57f3173a3eeef8a02976f0b08b656b12d56a60809252a232ff4` |
| Compiler | `5c30ad1e29426d7a05fdf257c9c7f33fd61b0efe0314a60a6b7d0b904034e8c4` |
| Interpreter | `4551e697ad75f7ceb1a3c5753829bf468d791a91d8ce38e6536a363294225dab` |
| Hosting | `778b2e6ad3790f9da0ace00ee52d442a08517d3433571a01343694da7d4d5548` |
| Syntax | `b3ed143461f8f5b52f311f1b44db99d041791804a8e7e3dcceb99700cbcbbd59` |
| Core | `3cc1cc3b5e13e0e2a7b29f64bbca600fb4d3c783d0bbf4fd49a4f149b7015d64` |
| Debug App | `d909d4fa078be444de93aa74bc68d825d8960dd222ca0253a7173a062f1a8b8b` |

## 3. 功能门禁（Release，`--no-build`，串行）

全部命令在仓库根执行；`--results-directory` 指向本证据目录：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --results-directory /tmp/old8-perf5-phase0.7dXnDZNk/evidence/trx/default \
  --logger "trx;LogFileName=default.trx"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --filter 'FullyQualifiedName~Old8Lang.Tests.Architecture' ...
dotnet test Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release --no-build ...
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --filter 'FullyQualifiedName~Dll' ...
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --settings Old8Lang.Tests/performance.runsettings ...
```

| 门禁 | 时间窗（UTC） | Total | 通过 | Skip | 失败 | 退出码 | 日志 / trx |
|---|---|---:|---:|---:|---:|---:|---|
| 默认档 | 06:45:52–06:46:41 | 7,644 | 7,641 | 3 | 0 | 0 | `tests/default.log`、`trx/default/default.trx` |
| Architecture | 06:46:44–06:46:45 | 73 | 73 | 0 | 0 | 0 | `tests/architecture.log`、`trx/arch/arch.trx` |
| Benchmarks 单元 | 06:46:47–06:46:48 | 43 | 43 | 0 | 0 | 0 | `tests/benchmarks-unit.log`、`trx/benchmarks/benchmarks-unit.trx` |
| DLL 边界（`~Dll`） | 06:46:50–06:46:55 | 65 | 65 | 0 | 0 | 0 | `tests/dll-boundary.log`、`trx/dll/dll-boundary.trx` |
| 完整性能档 | 06:46:57–06:47:08 | 182 | 182 | 0 | 0 | 0 | `tests/performance.log`、`trx/performance/performance.trx` |

- 默认档 3 项 Skip 均为既有 StackOverflow 用例（NotExecuted，不折算通过）：
  - `Compiler.EdgeCases.UnexpectedInputsTests.StackOverflow_CompilesAndExecutesCorrectly`
  - `Compiler.Basic.ErrorHandlingTests.InfiniteRecursion_ThrowsStackOverflowException_WhenExecuted`
  - `Compiler.Basic.ErrorHandlingTests.DeepRecursion_ThrowsStackOverflowException_WhenExecuted`
- 本轮计数（7,644 / 73 / 43 / 65 / 182）为本树实测，与第三轮历史值不同，未复用旧数。
- trx `<Counters>` 交叉核对一致：default total=7644/executed=7641（3 项 Skip 见控制台）、arch 73/73、benchmarks 43/43、dll 65/65、performance 182/182，failed 均为 0。

## 4. 四套 `.old8` 脚本（Debug CLI，`--no-build`，语法→解释→IL→VM）

命令（在 `TestFiles/` 下，使用已构建的 `Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll`）：

```bash
bash run_syntax_tests.sh --no-build        # -s  ./SyntaxTests
bash run_interpreter_tests.sh --no-build   # -f  ./InterpreterTests
bash run_compiler_tests.sh --no-build      # -il ./CompilerTests
bash run_vm_tests.sh --no-build            # -vm ./VirtualMachine（本次未执行）
```

| 套件 | 时间窗（UTC） | Total | 通过 | 失败 | 退出码 | 日志 |
|---|---|---:|---:|---:|---:|---|
| Syntax | 06:47:12–06:48:46 | 92 | 92 | 0 | 0 | `scripts/syntax.log` |
| Interpreter | 06:48:50–06:52:27 | 194 | 194 | 0 | 0 | `scripts/interpreter.log` |
| Compiler (IL) | 06:52:30–06:55:13 | 161 | 160 | **1** | **1** | `scripts/compiler.log` |
| Virtual Machine | — | — | — | — | — | **未执行**（计划规定“前级失败停止”） |

### 4.1 IL 失败详情（如实保留，未修复、未重跑到绿）

- 失败文件：`TestFiles/CompilerTests/25_type_annotation_restrictions_test.old8`
- 套件输出：`[RUNTIME_OR_COMPILE_ERROR] (exit=1)`，位置 `25_type_annotation_restrictions_test.old8(26:1)`
- 单独重放（同一 Debug CLI，仅诊断，不改变套件判定）：

```bash
dotnet Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -il \
  TestFiles/CompilerTests/25_type_annotation_restrictions_test.old8
# REPLAY_EXIT=1
```

- 错误：`[RUNTIME_ERROR] Unable to cast object of type 'System.Double' to type 'System.Int32'`
  触发于 `lambdaFunc <- (x:int, y:double) -> x + y` 之后的 `PrintLine(... + result)`（第 26 行）；编译阶段本身报告“编译成功”。
- 现象：IL 模式带混合数值类型注解的 lambda 结果被按 Int32 处理，属于当前树语义/类型转换问题；解释器脚本套件 194/194 通过，同脚本不在解释器目录。
- 重放日志：`scripts/compiler-fail-replay.log`（首次失败原始输出保留在 `scripts/compiler.log`）。
- 处理：本阶段不修复、不修改测试期望；建议 change 负责人在 Todo 记录并按缺陷流程单独处理。因该失败，VM 套件按计划未运行，阶段 0 功能脚本门禁判定为 FAIL。

## 5. 11 项 × 三轮独立进程矩阵（CrossModeBaselineRunner）

命令（每轮一个独立进程，串行；`--warmup 10 --rounds 21`）：

```bash
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll \
  --cross-mode-report --warmup 10 --rounds 21 --label phase0-r1 \
  --out /tmp/old8-perf5-phase0.7dXnDZNk/evidence/crossmode/r1
# 同命令改 label/out 为 phase0-r2 / r2、phase0-r3 / r3
```

| 轮 | 时间窗（UTC） | 退出码 | 场景数 | 每指标样本 | Supported 异常 |
|---|---|---:|---:|---:|---:|
| r1 | 06:55:42–06:56:06 | 0 | 11 | 21 | 0 |
| r2 | 06:56:14–06:56:38 | 0 | 11 | 21 | 0 |
| r3 | 06:56:41–06:57:04 | 0 | 11 | 21 | 0 |

- 每轮共 89 个指标项（10 场景 × 8 + CollectionList 额外 CSharpDynamic = 89），均 `Supported=true`、`SampleCount=21`、`len(Samples)=21`；采集器对每个后端做了期望结果校验，任何不一致会记为不支持并返回非零。
- 原始 JSON/Markdown：`crossmode/r{1,2,3}/cross_mode_phase0-r*.json|md`；机器自动元数据（提交、clean、Release、.NET 10、10 核）已写入 JSON 的 `Environment`。

### 5.1 执行阶段（三轮各自中位数 → 三轮中位数；单位 ms）

| Scenario | Ops | C# | IL hot | VM hot | VM construct | Interpreter | VM/IL | IL B/op | VM B/op |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| ArithmeticLoop_50k | 50,000 iters | 0.0408 | 0.1363 | 2.7894 | 2.8326 | 15.2780 | 20.47x | 0.05 | 0.01 |
| FunctionCall_8Args_30k | 30,000 calls | 0.0472 | 0.1596 | 6.7249 | 6.8207 | 44.8036 | 42.14x | 0.09 | 0.03 |
| ClosureCall_8Captures_50k | 50,000 calls | 0.0707 | 3.1590 | 9.4467 | 9.9203 | 63.6508 | 2.99x | 0.17 | 0.01 |
| ClosureCapturedDelegate_50k | 50,000 calls | 0.0938 | 0.3197 | 14.0455 | 12.9442 | 65.5045 | 43.93x | 0.06 | 0.01 |
| ClosureCreateAndCall_10k | 10,000 creates+calls | 0.1167 | 0.2752 | 2.9608 | 3.0655 | 45.8087 | 10.76x | 168.26 | 144.07 |
| ObjectFieldAndMethod_20k | 20,000 calls | 0.0359 | 0.0873 | 3.7841 | 3.8153 | 37.2290 | 43.35x | 0.13 | 0.19 |
| ObjectCreateAndField_10k | 10,000 allocs | 0.0539 | 0.0899 | 3.5449 | 3.5377 | 36.9641 | 39.43x | 24.26 | 144.45 |
| PolymorphicDispatch_10k | 10,000 calls | 0.0523 | 0.0946 | 2.9953 | 3.1795 | 31.3691 | 31.66x | 0.26 | 0.43 |
| CollectionList_10k | 10,000 elements | 0.0443 | 0.3703 | 1.2383 | 1.2492 | 9.7562 | 3.34x | 74.50 | 40.46 |
| StringConcat_2k | 2,000 concats | 0.4364 | 0.4083 | 0.6128 | 0.6305 | 2.8086 | 1.50x | 4029.27 | 4028.19 |
| ExceptionTryCatch_10k | 10,000 iters(2500 throws) | 5.7835 | 5.9849 | 0.8127 | 0.8496 | 191.2065 | 0.14x | 120.27 | 0.04 |

（来源：`crossmode/matrix-summary.md`；完整逐轮值见 `crossmode/matrix.csv`；B/op 为执行窗口分配/操作数。）

### 5.2 编译/构造阶段（ms，三轮中位数）

| Scenario | ParseAST | CompileIL | CompileBytecode | VM ConstructAndExecute |
|---|---:|---:|---:|---:|
| ArithmeticLoop_50k | 0.0269 | 0.1786 | 0.0240 | 2.8326 |
| FunctionCall_8Args_30k | 0.0422 | 0.2257 | 0.0415 | 6.8207 |
| ClosureCall_8Captures_50k | 0.0465 | 0.9386 | 0.0424 | 9.9203 |
| ClosureCapturedDelegate_50k | 0.0078 | 0.2006 | 0.0129 | 12.9442 |
| ClosureCreateAndCall_10k | 0.0077 | 0.2023 | 0.0138 | 3.0655 |
| ObjectFieldAndMethod_20k | 0.0125 | 0.1836 | 0.0095 | 3.8153 |
| ObjectCreateAndField_10k | 0.0117 | 0.1806 | 0.0102 | 3.5377 |
| PolymorphicDispatch_10k | 0.0140 | 0.2449 | 0.0166 | 3.1795 |
| CollectionList_10k | 0.0077 | 0.1351 | 0.0087 | 1.2492 |
| StringConcat_2k | 0.0065 | 0.1226 | 0.0060 | 0.6305 |
| ExceptionTryCatch_10k | 0.0074 | 0.2270 | 0.0112 | 0.8496 |

### 5.3 口径与限制

- HotExecute 不含解析/编译与 VM 构造；VM 是重用同一 VM/字节码实例重复执行（不重建）；VM ConstructAndExecute 含构造+执行。
- 分配为执行窗口内 `GC.GetTotalAllocatedBytes(precise)` 增量，不代表存活量、代码体积或总内存。
- 方差：`ClosureCreateAndCall_10k` 的 IL hot 每轮 CV 为 191% / 198% / 107%（绝对时间仅 0.275 ms，GC 噪声主导）；VM hot CV 6.8% / 8.6% / 18.9%。其余大多较低，逐轮 CV 在 `matrix.csv`。因此该场景另用 BDN 3 launch 确认（§7）。
- 矩阵时间窗在 BDN 之前完成；BDN 自身与外部负载使后续机器负载升高（§1）。本轮数值仅代表该窗口的当前树基线，不复用第三轮数字。

## 6. 同步成本 × 三轮（Phase5 并发执行器，Channel MPMC）

命令（每轮独立进程，串行）：

```bash
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll \
  --phase5-suite --concurrency --out /tmp/old8-perf5-phase0.7dXnDZNk/evidence/sync/r1
# 同命令改 out 为 r2、r3
```

| 轮 | 时间窗（UTC） | 退出码 | 批量配置 | 探针配置 | 完整性 |
|---|---|---:|---:|---:|---|
| r1 | 06:57:11–06:57:13 | 0 | 8 | 3 | 11/11 PASS |
| r2 | 06:57:17–06:57:19 | 0 | 8 | 3 | 11/11 PASS |
| r3 | 06:57:21–06:57:23 | 0 | 8 | 3 | 11/11 PASS |

聚合（三轮中位数；批量 P50/P95 为整批 7 轮分位数的中位数；单消息探针 P50 单位 µs）：

| 类型 | 配置 | Workers | P50 med | P95 med | 吞吐 med (msg/s) | B/msg med | 三轮完整性 |
|---|---|---|---:|---:|---:|---:|---|
| 批量 Strong_40k | 1P+1C | 40,000 msg | 36.68 ms | 60.03 ms | 1,090,623 | 194.7 | PASS |
| 批量 Strong_40k | 2P+2C | 40,000 msg | 29.76 ms | 33.56 ms | 1,344,023 | 184.9 | PASS |
| 批量 Strong_40k | 4P+4C | 40,000 msg | 23.50 ms | 24.98 ms | 1,702,273 | 166.3 | PASS |
| 批量 Strong_40k | 8P+8C | 40,000 msg | 23.88 ms | 25.50 ms | 1,675,322 | 163.4 | PASS |
| 批量 Weak_10k/worker | 1P+1C | 10,000 msg | 3.45 ms | 4.41 ms | 2,899,475 | 162.9 | PASS |
| 批量 Weak_10k/worker | 2P+2C | 20,000 msg | 9.76 ms | 11.76 ms | 2,049,033 | 168.0 | PASS |
| 批量 Weak_10k/worker | 4P+4C | 40,000 msg | 22.20 ms | 24.39 ms | 1,801,672 | 167.0 | PASS |
| 批量 Weak_10k/worker | 8P+8C | 80,000 msg | 45.24 ms | 47.68 ms | 1,768,397 | 165.0 | PASS |
| 探针 Channel | 1P+1C | 2,000 msg | 188.96 µs | 192.92 µs | 5,016,303 | — | PASS |
| 探针 Channel | 2P+2C | 4,000 msg | 265.67 µs | 454.17 µs | 2,897,081 | — | PASS |
| 探针 Channel | 4P+4C | 8,000 msg | 280.62 µs | 816.79 µs | 1,321,790 | — | PASS |

逐轮原始值（P50）：

- Strong 1P：57.05 / 35.77 / 36.68 ms；Strong 2P：29.10 / 29.76 / 38.14；Strong 4P：23.50 / 26.92 / 22.47；Strong 8P：23.88 / 24.27 / 22.17。
- Weak 1P：3.36 / 3.83 / 3.45；2P：9.76 / 7.59 / 10.83；4P：23.23 / 22.20 / 21.60；8P：43.36 / 46.87 / 45.24。
- 探针 1P P50：188.96 / 198.88 / 45.69 µs；2P：364.71 / 252.33 / 265.67；4P：280.62 / 701.75 / 83.92。探针吞吐 2P 逐轮 2,897,081 / 197,905 / 4,183,663 msg/s，方差显著。

限制：

- 单消息探针带 `Stopwatch.GetTimestamp()` 开销且样本仅 2k–8k，方差大；只作方向参考，不与批量吞吐直接比较。
- 全进程分配口径（覆盖生产者/消费者工作线程），不等于单操作分配或存活量。
- 当前仓库**没有**“集合锁单独成本”的专用 harness（设计表中的独立/共享集合 × 1/2/4/8 worker 对照尚不存在）。集合写锁的正确性由默认/性能档中的并发测试覆盖，但锁成本未在本阶段隔离测量；列为未测项。
- 写锁只保证单次写操作；复合读改写/并发枚举安全性未在本矩阵扩展。

## 7. BDN 确认（关键场景，`如可用`）

### 7.1 闭包/对象任务（CrossModeComparisonBenchmarks）

```bash
OLD8_BENCH_SCENARIOS=ClosureCreateAndCall_10k,ObjectCreateAndField_10k \
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll \
  --cross-mode --filter '*' --artifacts <evidence>/bdn/artifacts --launchCount 3
# BDN_EXIT=0；12 benchmarks；Run time 552.06 s；总 593.81 s；LaunchCount=3, WarmupCount=3, IterationCount=10
```

| Scenario | 方法 | Mean | 误差 (99.9% CI 半宽) | 分配 |
|---|---|---:|---:|---:|
| ClosureCreateAndCall_10k | CSharp_Native | 107.17 µs | 16.386 µs | 859.38 KB |
| ClosureCreateAndCall_10k | Il_HotExecute | 254.54 µs | 8.436 µs | 1,642.34 KB |
| ClosureCreateAndCall_10k | Vm_HotExecute | 2,834.06 µs | 191.458 µs | 1,407.02 KB |
| ClosureCreateAndCall_10k | Vm_ConstructAndExecute | 3,048.05 µs | 260.746 µs | 1,411.20 KB |
| ClosureCreateAndCall_10k | Interpreter_HotExecute | 440,867.73 µs | 418,082.5 µs | 62,054.37 KB |
| ObjectCreateAndField_10k | CSharp_Native | 330.73 µs | 534.410 µs | 234.38 KB |
| ObjectCreateAndField_10k | Il_HotExecute | 70.02 µs | 1.379 µs | 235.91 KB |
| ObjectCreateAndField_10k | Vm_HotExecute | 3,478.43 µs | 102.115 µs | 1,407.02 KB |
| ObjectCreateAndField_10k | Vm_ConstructAndExecute | 4,240.55 µs | 965.117 µs | 1,415.16 KB |
| ObjectCreateAndField_10k | Interpreter_HotExecute | 73,235.70 µs | 31,951.4 µs | 115,335.96 KB |

- 告警：`MultimodalDistribution`（CSharp_Native closure，mValue=3.27）；若干 outlier 被移除（原始日志保留）。
- 限制：解释器/C# 读数误差极大（外部负载 + 多峰），只用于确认 IL/VM 的方向与量级；IL closure 的 0.275 ms 高 CV 由 BDN 的 254.54 µs ± 8.4 µs 得到更紧的确认。BDN 不替代矩阵，正式比较仍以三轮矩阵为准。
- 产物：`bdn/artifacts/results/*-report-github.md`（另有 csv/html）、完整日志 `bdn/run2.log`。

### 7.2 Channel 等待（VMConcurrencyPerformanceBenchmarks）

```bash
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --vm-concurrency
# VMCONC_BDN_EXIT=0；6 benchmarks；Run time 58.09 s；Warmup 3 / Iteration 8
```

| 方法 | Mean | 误差 | 分配 |
|---|---:|---:|---:|
| VMXC_Latency_SpawnJoin_ColdStart | 32.858 ms | 1.986 ms | 5.3 MB |
| VMXC_Throughput_SpawnJoin_HotLoop | 403.419 ms | 188.198 ms | 53.52 MB |
| VMXC_Latency_Task_NewTask_Await | 1.055 ms | 0.200 ms | 2.38 MB |
| VMXC_Throughput_Async_FanOutFanIn | 1.398 ms | 0.077 ms | 4.8 MB |
| VMXC_Allocation_Channel_SPSC_NoTimeout | 36.879 ms | 5.835 ms | 19.96 MB |
| VMXC_Throughput_Channel_MPMC_WithTimeout | 61.342 ms | 5.061 ms | 18.82 MB |

- Channel 两项每项执行 120,000 消息并断言 `result=120000`；分配折算约 166–174 B/msg（19.96 MB/120k、18.82 MB/120k），属全进程分配。
- `SpawnJoin_HotLoop` 误差约 47%（外部负载/线程调度），只作方向参考。
- 产物：`bdn/vm-concurrency-artifacts/results/*`、日志 `bdn/vm-concurrency.log`。

### 7.3 集合锁 BDN

- 现有 BDN 套件中没有“集合锁成本”用例；`VMConcurrencyPerformanceBenchmarks` 只覆盖 spawn/task/async/Channel，`CrossModeComparisonBenchmarks` 不包含共享集合并发写。集合锁成本列为**未测**（无工具，不临时编造计划用例）。

### 7.4 0 执行的第一轮 BDN（失败装配，已丢弃）

- 首次从 `evidence/bdn` 作为 CWD 运行，BDN 找不到 `Old8Lang.Benchmarks.csproj`，抛 `NotSupportedException: Unable to find Old8Lang.Benchmarks ...`，**executed benchmarks: 0**，退出码却为 0。
- 该次不计为结果；日志 `bdn/run.log`、`bdn/run.exit`、`bdn/BenchmarkDotNet.Artifacts/` 保留，作为“0 匹配不是通过”的证据。第二次改从仓库根运行并指定 `--artifacts` 才得到 §7.1 的结果。

## 8. 失败与未测项清单

**失败（1）**

1. IL 脚本 `25_type_annotation_restrictions_test.old8`：`[RUNTIME_ERROR] Unable to cast 'System.Double' to 'System.Int32'`（exit 1）。未修复、未重跑改判；导致四套脚本门禁与阶段 0 全绿判定失败，VM 脚本套件按计划未运行。

**未测 / 未执行**

| 项 | 原因 |
|---|---|
| VM `.old8` 脚本套件（82 项历史规模） | 计划规定“前级失败停止”；IL 已失败 |
| Phase5 realworld / startup / soak（30 分钟） | 阶段 0 范围外（阶段 5），本轮未跑 |
| 重复编译 churn、宿主/弱引用/元数据曲线 | 阶段 1 |
| 应用级 IL 闭包任务、VM 热点候选实验 | 阶段 3 |
| await 故障注入、seed 重放、跨模式契约 | 阶段 4 |
| 远程 CI run 与失败上传验证 | 阶段 5；本轮不推送、不派发 |
| 集合锁成本矩阵（独立/共享集合 × 1/2/4/8 worker） | 仓库无专用 harness；未临时新增计划用例 |
| 集合锁 BDN | 无对应 BDN 用例 |
| 其余 9 个核心场景的 BDN | 只对闭包/对象关键场景与 Channel 做了 BDN 确认 |
| 启动/发布方式、预编译启动 | 阶段 5 |
| 长时间 soak / 稳定性 | 阶段 5 |

**采样限制**

- 机器为共享环境；矩阵在 BDN 之前完成，随后 BDN 期间外部应用（Codex/qodercli/WindowServer 等）与本机 10 核构建/运行叠加，结束负载 6.71/10.58/10.17（1/5/15 分钟）。BDN 的 C#/解释器与 SpawnJoin 读数误差大，已标注；不据此计算候选排名。
- 单消息 Channel 探针方差大；以批量完整性 + 批量 P50 为主，探针只作参考。
- 分配数据是执行窗口新增分配，不是存活/工作集/代码体积。

## 9. 阶段 0 判定与后续

- **功能脚本门禁：FAIL**（IL 1 项）。这是本阶段唯一阻断全绿的问题；其余 xUnit 门禁与三轮矩阵、Channel 同步成本、两项 BDN 均完成且校验通过。
- **未计算任何候选收益排名**；设计文档的候选门槛（时间降低 ≥15% 或可归因分配降低 ≥30%，至少一个应用任务稳定受益，≥2/3 独立配对同向，相关场景无稳定 >5% 退化）作为后续冻结依据原样保留，不在本报告改写。
- 建议（阶段 0 剩余工作，尚未执行）：
  1. 由负责人在 `changes/Todo.md` 记录 IL 类型注解 lambda 的 Double→Int32 失败，按缺陷流程单独修复；修复后重跑 IL 与 VM 两套脚本，阶段 0 才算全绿。
  2. 在机器空闲窗口复跑 BDN（闭包/对象 + Channel），以降低外部负载导致的误差；本轮 BDN 仅作方向确认。
  3. 待上述完成后再冻结正式收益/退化阈值；当前矩阵数值可作为同版本基线，但不应与 BDN 受污染读数混用。
- 本轮未修改 `changes/`、源码或测试；所有产物仅写入 `/tmp/old8-perf5-phase0.7dXnDZNk/evidence`（构建产生的 `bin/obj` 为仓库忽略目录）。

## 10. 证据索引

| 路径 | 内容 |
|---|---|
| `identity/identity.log` | 提交/tree/status/源码摘要/SDK/OS/硬件/电源/负载 |
| `identity/release-hashes.log` | 三处 Release 输出目录的产品 DLL SHA-256、Debug App 哈希 |
| `builds/` | Debug App、Release sln 构建日志 |
| `tests/` + `trx/` | 五类 xUnit 门禁日志、退出码与 trx |
| `scripts/` | 四套脚本日志/退出码；IL 失败重放日志 |
| `crossmode/r{1,2,3}/` | 三轮原始 JSON+Markdown |
| `crossmode/matrix.csv` | 89 个指标 × 三轮中位数/分配/CV |
| `crossmode/matrix-summary.md` | 执行阶段与编译阶段汇总表 |
| `sync/r{1,2,3}/` | 三轮 Channel 并发报告 |
| `sync/sync-matrix.{csv,md}` | 三轮聚合矩阵与逐轮值 |
| `bdn/run.log`、`bdn/run.exit` | 第一次 BDN 0 执行（失败装配，丢弃） |
| `bdn/run2.log`、`bdn/artifacts/` | 闭包/对象 BDN（12 项，3 launch） |
| `bdn/vm-concurrency.log`、`bdn/vm-concurrency-artifacts/` | VM 并发含 Channel BDN（6 项） |
| `final-state.log` | 结束时 HEAD/status/负载/证据清单 |

报告生成：2026-12-06T07:11Z 之后，基于上述实测产物；无历史数值复用。
