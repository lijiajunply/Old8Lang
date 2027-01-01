# 验证计划与记录

[验收目标](spec.md) · [实现设计](design.md)

## 设计阶段 · 2026-12-24

已在 `f812cf122` 核对 check 的参数解析、逐文件静态分析与契约导出路径。构建 `dotnet build apps/Old8Lang.App/Old8Lang.App.csproj -c Debug -v q -m:2 --nologo` 成功，0 警告、0 错误。新选项尚未实现。未进行用户代码性能测量。

实施期用例与复现方法见[计划](plan.md#实施验证)。

## 设计工作树自检 · 2026-12-24

`python3 tools/dev_check.py` 通过。布局检查通过，解决方案构建 0 警告、0 错误，Architecture 测试 77 通过、0 失败、0 跳过。仅验证设计基线，未执行尚未实现的功能验收。

## 主线复核

2026-12-28 核对默认档 `20261228T112024Z-790def19` 的 TRX。Runtime 中 `PerformanceDiagnosticsCollectorTests` 13/13、`PerformanceDiagnosticsIlRuleContractTests` 4/4，Backends 中 `IlPerformanceHintRuleTests` 18/18。VM 规则、CLI 端到端输出与解释器性能基线仍待验证。

## 实施记录 · 2027-01-01

环境：macOS 27.3.1 / Arm64 / 10 核，`dotnet` SDK 11.0.100，运行时 `.NET 10.0.0`，基线提交 `ae5a3970f`（本轮改动均在未提交工作区）。新增和修改后的验证结果见文末「自检与分档测试」。

### P0 静态证据基线（dynamic / checked / strict）

固定源码含未知接收者 `item.describe()`、歧义重载 `pick(item)`、确定返回类型冲突 `bad():int { return "text" }`。`PerformanceDiagnosticsEvidenceSnapshotTests` 逐项锁定实际结果：

| 检查级别 | Evidence | Calls | 诊断 | HasErrors | 收集器行为 |
|---|---|---|---|---|---|
| dynamic | 与 checked/strict 逐项相同（同一规范化字符串） | 与 checked/strict 相同（`pick` 两个候选均 `Ambiguous`、`Selected=false`） | 0 条（不报告证明类诊断） | false | 规则执行，2 条提示（IL01、U01） |
| checked | 同上 | 同上 | `O8-TYPE-001`、`O8-TYPE-002` 各 1 条 warning | false | 规则执行，2 条提示（IL01、U01），完整覆盖 |
| strict | 同上 | 同上 | 同一组代码升级为 error | true | 跳过规则，空提示，`not-analyzed`（仅保留原诊断） |

结论：当前实现三个级别都启用类型推断，级别差异只体现在诊断策略，不会偷偷切到 strict，也不会关闭 Evidence/Calls 收集；strict 有源码错误时该文件不产生性能提示。函数结构事实（`FunctionFacts`）记录普通函数、`async func`、生成器、异步生成器、类方法与嵌套函数的声明位置/身份/`IsAsync`/`IsGenerator`；旧摘要字段为 `null` 与“已分析但无函数”的空列表可区分。

### P0/P1/P2/P3 对照用例与实现

- Runtime：`PerformanceDiagnosticsEvidenceSnapshotTests` 4 项覆盖证据基线、级别差异、函数事实（含 `try/catch` 内 `yield`、类方法、嵌套函数）与旧摘要 `null`；既有 `PerformanceDiagnosticsCollectorTests` 13 项、`PerformanceDiagnosticsIlRuleContractTests` 4 项继续通过，共 21 项。
- Backends：`IlPerformanceHintRuleTests` 18 项加 `IlPerformanceHintRuleOverloadTests` 1 项（唯一重载不报、两处未定调用各报 U01 且后端正向/反向走重载解析器）；`VmPerformanceHintRuleTests` 5 项覆盖异步/生成器/异步生成器合并提示、与真实字节码元数据 `IsAsync`/`IsGenerator` 对照、Off/Eager/Adaptive 三种策略只有普通可编译函数产生委托且受限结构不会晋级、带异常表普通函数不发提示、逆序/重复/缓存重用/中文与 CRLF 稳定、缺少函数事实或快照降级 U01、源码错误跳过规则。
- 收集器补充：规则产出的文件级 U01（如缺少函数事实）会同时把覆盖范围标为 `limited`，`PerformanceDiagnosticsComposition` 位于 Hosting 作为 IL/VM 规则组合根。
- Integration：`PerformanceExplanationCliTests` 16 项覆盖：无目标、`f`、未知目标、重复 `--explain-performance`、带值、重复 `--target`、缺目标值均返回 1、打印用法且不导出、不改文件；三种检查级别下有效源码的输出（去掉性能块后）与退出码不变、契约 JSON 逐字节相同；语义错误/解析错误下原诊断、退出码不变且旧导出文件保留；IL/VM 输出快照（提示在诊断之后、覆盖范围行、零提示 `complete` 与 `limited`/`U01` 可区分、异步生成器合并为一条并含 VM01/VM02 两个原因、`strict` 不升级为错误）；目录含破损文件时跳过该文件并继续后续文件；逆序/重复输入/中文目录/CRLF 输出完全一致；外部模块产生局部提示 + U01 与 `limited`；顶层 `PrintLine`/`File.FileWrite`、类静态字段写入与缺失 DSL 插件包的哨兵工程运行后无脚本输出、无哨兵文件、无编译产物或缓存写入。
- 文档与帮助：`CheckCommand.Help`、`BasicInfo.Help` 增加 `check --explain-performance`；`Docs/CLI_GUIDE.md` §3.1、`Docs/PERFORMANCE_GUIDE.md` 与 `Docs/CHANGELOG.md` 的 API 项已更新。

### 未覆盖场景与边界

- 编辑器/LSP 悬停与运行期证据（调用次数、JIT 晋级历史、分配测量、自动加注解、性能门禁）按设计不在首版；未接入 LSP。
- 静态函数事实只登记当前文件语法可证明的声明（含嵌套函数与类方法），不跨模块合并已分析模块的函数事实；外部模块以 `U01` 说明限制。匿名 Lambda 的异步/生成器结构未登记为函数事实。
- VM 规则只报告设计首批的两种结构限制（异步、生成器）；闭包环境、异常表、装饰器、重绑定、合约、泛型映射、默认参数、局部变量/指令预算等其他 `CanCompileFunction` 拒绝条件不产生提示，且 `complete` 只表示规则已执行，不代表这些函数一定会被编译。
- IL02 原因常量保留，但真实 IL 规则对未定重载与缺失证据统一降级为 U01；唯一重载/已选定重载不承诺直接调用（后端仍可能使用解析器或直接调用，由后端最终决策决定）。
- 解析失败的缓存旧摘要不持久化；首版没有新增永久缓存。

## 解释器性能基线记录 · 2027-01-01

### P0 已有报告与场景可用性

命令：

```bash
dotnet run --project Old8Lang.Benchmarks -c Release --no-build -- --cross-mode-report --filter ArithmeticLoop_50k --warmup 5 --rounds 15 --out changes/2026-12-24-性能诊断与优化建议/artifacts/control
```

结果：生成 `artifacts/control/cross_mode_baseline_20270101_112146.{md,json}`，全部指标 `OK`（无失败/不支持项）。`ArithmeticLoop_50k` 解释器 `HotExecute` 中位数 76.787 ms、中位分配 295,244,768 B，IL 0.035 ms、VM 0.141 ms、C# 对照 0.048 ms；环境为 macOS 27.3.1 Arm64 / 10 核 / .NET 10.0.0。原有报告与六个核心场景、扩展场景、S0–S5 目录均可运行。

### P1/P2 正确性、隔离、故障注入与采样入口

`InterpreterVerificationFoundationTests`、`InterpreterSamplingFoundationTests`、`InterpreterSamplingBoundaryTests` 与 `BenchmarkArgumentParserTests` 覆盖：S0 子进程真实 App CLI 输出校验与超时/非零/错输出拒绝、S1–S5 独立解释器与 A→B→A 绑定探针、会话重复调用/异常恢复、同步当前线程分配（S0 写 `null` 不写 0）、批量标定与空计时开销、子进程采样与隐藏子命令参数校验、汇总拒绝缺进程/缺轮次/重复/失败/零发现/结果不符/批量不一致、原始样本重算中位数/MAD（1,2,3,4,100 → 3/1）、报告比较器环境/源码/批量/噪声阈值判定、JSON 中 `null` 分配往返。相关测试计入 Integration 基准测试组（见文末）。

### P3 两轮同代码对照

两轮独立命令（Release 构建后，当前无其他性能任务运行）：

```bash
dotnet run --project Old8Lang.Benchmarks -c Release --no-build -- --interpreter-report --warmup 5 --rounds 15 --label baseline-a --out changes/2026-12-24-性能诊断与优化建议/artifacts/baseline-a
dotnet run --project Old8Lang.Benchmarks -c Release --no-build -- --interpreter-report --warmup 5 --rounds 15 --label baseline-b --out changes/2026-12-24-性能诊断与优化建议/artifacts/baseline-b
```

产物：`artifacts/baseline-a/interpreter_report_baseline-a_20270101_112150.{md,json}` 与 `artifacts/baseline-b/interpreter_report_baseline-b_20270101_113153.{md,json}`，各含 38 个场景汇总、2790 个样本、200 个原始文件，全部为有效报告（无失败/缺失/不符样本）。两轮环境字段一致：同提交 `ae5a3970f`、macOS 27.3.1 Arm64、10 核、.NET 10.0.0、Release、`--warmup 5 --rounds 15`。核心稳定场景示例（中位数 ms）：S1 CreateInterpreter 0.00643 vs 0.00650；S3 ArithmeticLoop_50k 75.93 vs 75.43；S4 FunctionCall_8Args_30k 263.80 vs 263.95；S5 SessionAccumulator_100 0.669 vs 0.653。

按初拟阈值（中位数差 >10% 或 MAD/中位数 >5%，并检查批量/源码标识）复核出 7 个不稳定项，其余 31 项稳定：

| 场景 | 现象 | 复核结论 |
|---|---|---|
| S2 ClosureCreateAndCall_10k | 批量 4 vs 2；0.214 vs 0.358 ms（差 67.1%） | 自适应批量不同导致不可比；短阶段批量校准差异，不据此下结论 |
| S2 ObjectFieldAndMethod_20k | 批量 2 vs 1；0.168 vs 0.286 ms（差 70.2%） | 同上，需固定 `--batch` 复测 |
| S2 FunctionCall_8Args_30k | MAD/中位数 10.6% / 12.3%（差 2.8%） | 进程中位数双峰（约 0.20–0.22 与 0.49–0.65 ms），调度/预热噪声，优先级低 |
| S2 PolymorphicDispatch_10k | MAD/中位数 4.6% / 7.1%（差 2.3%） | 噪声略超 5%，中位数稳定 |
| S3 StringConcat_2k | MAD/中位数 8.1% / 0.8%（差 5.4%） | 第一轮单个进程 19.98 ms 偏离其余约 13.5–15.8 ms；噪声 |
| S4 CollectionList_10k | MAD/中位数 6.5% / 2.4%（差 5.6%） | 第一轮进程 29.3–57.1 ms 波动大，第二轮 40.4–45.0 ms 更稳 |
| S5 SessionExceptionRecovery | 0.0420 vs 0.0554 ms（差 31.8%，绝对差 13 µs，批量 16） | 进程聚成 0.041/0.056 ms 两簇，计时分辨率/调度噪声，不改结论 |

长阶段（S3/S4 的主要场景）和 S0/S1/S5 多数场景方向一致且噪声低，可用于基线与后续对比；不稳定项均属短阶段/批量自适应或进程级波动，不改变优化顺序判断，后续对比应固定批量、轮换顺序并在安静时段复测。

### P4 配对实验与热点采样

两组配对实验均使用同一解释器宿主、每次样本新建解释器与 AST、只在计时内执行 `ExecutionModeDispatcher.Execute`、计时外核对 `result`；warmup=5、rounds=15，两组顺序轮换（`paired-a` 正序、`paired-b` 逆序，两次独立进程）。产物在 `artifacts/paired/`（`paired_paired-a.{json,md}`、`paired_paired-b.{json,md}`，含原始样本、源码与 SHA-256 标识）；运行器源码与复现说明见同目录 `paired_runner_program.cs.txt`、`paired_runner.csproj.txt`。

| 实验 | 变体 | paired-a 中位数 ms（MAD） | paired-b 中位数 ms（MAD） | 差值（第二/第一相对） | 分配（中位 B） | 结果 |
|---|---|---|---:|---:|---:|---:|---:|
| ScalarLocalVsGlobal（50k 循环） | Local | 75.290（0.725） | 74.241（0.718） | +0.76% / +1.58% | 295,222,280 | 1,249,975,000 |
| ScalarLocalVsGlobal（50k 循环） | Global | 75.862（0.406） | 75.416（0.816） | | 296,822,392 | 1,249,975,000 |
| InlineArithVsCall8（30k 循环） | Inline | 50.888（0.288） | 50.931（0.392） | +434.88% / +428.02% | 192,262,400 | 450,825,000 |
| InlineArithVsCall8（30k 循环） | Call8 | 272.190（2.616） | 268.926（1.687） | | 1,163,784,296 | 450,825,000 |

- 标量局部/全局：方向一致但差值约 1%，绝对约 0.6–1.2 ms，低于可行动优先级；Global 分配略高约 1.6 MB/run（约 32 B/迭代），备注为可跟踪假设。
- 内联算式/八参调用：Call8 稳定慢约 4.3 倍，方向在两轮和正/逆序中一致，分配增加约 971 MB/30k 调用（约 32 KB/调用），是明确值得验证的热点。

热点栈核对：用 macOS `sample` 对 `-f` 运行 `artifacts/paired/call8_hot.old8`（20×30k 次 `fold8` 调用，约 5 s）采样 1 s/1 ms，并设置 `DOTNET_PerfMapEnabled=1` 获取 JIT 符号映射后还原栈（`call8_sample.txt`、`call8_sample_map.txt`、`call8_sample_symbolized.txt`，共 696 个主线程样本）：

- `InterpreterVisitor::VisitCallExpression` 539/696（77.4%，含 `VisitInstance`），`FuncLangValue::RunCore` 374/696（53.7%）。
- `FuncLangValue::ProcessAndValidateParameters` 360/696（51.7%），其中 `TypeChecker::ValidateParameterTypes` 128/696（18.4%）→ `IsAssignmentCompatible` 117 → `IsTypeCompatible` 109 → `Interop+Globalization::EndsWith` 107 → `GlobalizationNative_EndsWith` 106（约 15.2% 的总样本消耗在参数类型字符串后缀比较及 ICU 调用）。
- 结论：先做一个独立小实验，在 `TypeChecker.IsTypeCompatible` 的已知类型名比较上改用序号比较/预计算类型标记并减少每次调用的参数类型校验分配；固定同一 Call8 场景与结果校验，只在超过同代码噪声且重复方向一致时推进。不在本 change 内改解释器、不调阈值。采样只用于归因，未混入基线数字。

**A5 归因汇总表**

| 场景 | 时间（两轮配对中位数） | 分配（中位 B） | 噪声（MAD/中位数） | 栈证据 | 待验证改动 | 回滚条件 |
|---|---|---|---|---|---|---|
| ScalarLocalVsGlobal（50k 循环，Local vs Global） | Local 75.290 / 74.241 ms；Global 75.862 / 75.416 ms（相对差 +0.76% / +1.58%） | Local 295,222,280；Global 296,822,392（Global 约 +1.6 MB/run） | Local 0.96% / 0.97%；Global 0.54% / 1.08% | 未单独采样（差值接近同代码噪声，低于首批优先级；仅保留假设） | 若后续复测方向一致，再查全局绑定/查找缓存与额外分配的来源 | 方向不一致、收益落在同代码噪声内，或引入语义/类型检查/分配回归时放弃 |
| InlineArithVsCall8（30k 循环，Inline vs Call8） | Inline 50.888 / 50.931 ms；Call8 272.190 / 268.926 ms（相对差 +434.88% / +428.02%） | Inline 192,262,400；Call8 1,163,784,296（约 +971 MB/30k 调用） | Inline 0.57% / 0.77%；Call8 0.96% / 0.63% | macOS `sample` 696 个主线程样本：`VisitCallExpression` 539/696，`FuncLangValue::RunCore` 374/696，`ProcessAndValidateParameters` 360/696，`ValidateParameterTypes` 128/696，`IsTypeCompatible` 109/696，`EndsWith`→`GlobalizationNative_EndsWith` 106/696（约 15.2%） | 在 `TypeChecker.IsTypeCompatible` / `ValidateParameterTypes` 上做独立实验：已知类型名改序号比较或预计算类型标记，减少每次调用的字符串后缀比较与分配 | 任一语义、类型检查或三模式一致性测试失败；或固定 Call8 场景收益未超过同代码噪声、重复方向不一致时回滚，不调性能门禁阈值 |

### 下一步与遗留

1. 参数校验/`IsTypeCompatible` 热点优化实验（另立任务，先确认语义等价与类型检查测试）。
2. 短阶段（S2/S5）对比固定 `--batch` 并轮换顺序复测；当前不稳定项不纳入回归阈值。
3. 编辑器悬停、运行期证据与 JIT 晋级历史按 spec 另立任务。

## 自检与分档测试 · 2027-01-01

- `python3 tools/dev_check.py --tier fast`：布局与规范门禁通过（0 条存量债务，133 个 >600 行存量文件在基线内）。
- `python3 tools/dev_check.py --tier full`：**通过**（runId `20270101T074959Z-0e071bf4`，Release / gate=pr）。零警告构建、CodeGen `--check` 55 个文件无漂移；七项目默认档全部 0 失败 0 跳过：Parser 1517/1517、Conformance 6409/6409、Runtime 474/474、Backends 2269/2269、Libraries 298/298、LanguageServer 1012/1012、Integration 1231/1231（合计 13210 项）；`Docs/examples` 三模式汇总通过 30、已标注不兼容 3、失败 0；conformance gate 6409 tests、3891/3893 scenarios（缺口 0、仅缺陷 0、deferred 2）。
- Architecture 单独核对（Release `--no-build`，`FullyQualifiedName~Architecture`）：163 passed / 0 failed / 0 skipped；新增 Hosting 组合根未引入边界违规。
- 性能专项档 `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict --no-build`：**通过**，七项目共 516 passed / 0 failed / 0 skipped（Parser 4、Conformance 75、Runtime 49、Backends 264、Libraries 11、LanguageServer 34、Integration 79）。
- 新增用例定向复核：Runtime 性能诊断 22 passed；Backends IL 规则 + 重载边界 + VM 规则 25 passed；Integration CLI 18 passed（均已包含在全量档中并通过）。

## 第 1 轮代码审核修复 · 2027-01-01

按 Reviewer 第 1 轮意见集中修复 3 项：

1. `ResultPrelude` 泄漏 `FunctionFacts`：`StaticSemanticAnalyzer.FunctionFacts.RecordFunctionFact` 现在跳过 `ResultPrelude.FileName` 来源的语法节点（同时检查 `syntax.Position` 与 `syntax.Id?.Position`）以及解析器合成的 `syntax.Body.IsSynthesized` 方法；`CaptureAsync` 与 `Result<T, E>` 脚本只保留用户函数事实，不再产生虚假行号的 VM01。新增 Runtime `FunctionFacts_ExcludesResultPreludeInjectedHelpers`、Backends `Rule_ResultPreludeHelpers_DoNotLeakHintsOrFacts`、Integration `ExplainPerformance_Vm_PreludeHelpers_DoNotLeakFalseVm01` 三组回归。
2. `CheckCommand` 等价路径重复：`--explain-performance` 分支现在先对目标做 `Path.GetFullPath` 规范化再 `Distinct` 与排序；目录、`./`、`..`、相对路径和重复参数只分析并输出一次。新增 Integration `ExplainPerformance_NormalizedDuplicateInputs_PrintOnce` 回归（断言完整输出与单次输入逐字相同，提示/覆盖/类型检查各仅 1 次）。
3. 解释器基线 A5 归因表：已在 P4 小节补充“场景 / 时间 / 分配 / 噪声 / 栈证据 / 待验证改动 / 回滚条件”汇总表。

修复后全部专项测试与 `dev_check.py --tier full` 均通过；没有遗留失败项。
