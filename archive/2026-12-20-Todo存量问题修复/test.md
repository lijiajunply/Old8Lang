# 验证计划与记录

## 2026-12-20 方案阶段

基线 `efe1e643`。本次未修改产品与测试代码，未执行构建、七项目门禁、性能档或 Nightly。

| 核查 | 结果 |
|---|---|
| 逐行提取 Todo 未勾选项，对照 task.md 的编号及行号 | 38 项一一对应，排除 L168 已关闭项 |
| 工作目录执行 `python3 tests/Tools/refresh_resource_index.py --check` | 通过，1412 个文件 |
| `git ls-files '*packages/OldLib/dll/*'` | 0 项，工作目录存在所列四个 DLL |
| 将 `git archive efe1e643 tests/Tools/refresh_resource_index.py tests/TestFiles` 解到独立空目录，在其中运行相同检查 | 退出 2，PackageIntegrationTest 和 ThirdPartyLibTest 各缺 Old8Lang.NetLib.dll、Old8LangLib.dll。T18 已复现，尚未修复 |
| 静态核对 T38 | VMNightlyPerformanceBenchmarks 使用单参。SemaphoreCreateFunction 与 API_REFERENCE 均为 initialCount 在前、maxCount 在后，与 Todo 中的顺序相反 |
| 静态核对 T27、T33、T31 | WhenAny 底层已调用 .NET WhenAny，尚不能认定总是取首项。LazySequenceCatalog 两项均为 2 至 2 个参数。跳过表三个旧名与保留类两个跳过标记需用新 TRX 对账 |

## 实施时执行（2026-12-21）

### 环境与基线

- 平台：macOS Darwin 27.2.1 `darwin-arm64`；.NET Runtime `10.0.0`，SDK `11.0.100`。
- 基线 HEAD：`deec2a8b`。
- 所有命令从仓库根执行；实现文件与变更说明均在本工作树中，未提交。

### 失败样本（按规则保留首次失败）

1. **Conformance 首轮**（`artifacts/conformance-first.log`）：`1280` 项中 `5` 失败，分别为 `STAGE3-C1-CONSTRAINTS`（IL 空列共享单元为 null）、`SYN-MOD-006-N3`（解释器 `as Tick` 走 `GetAny` 未按可见作用域解析）、`SYN-FN-003-N9`（IL C 风格 for 捕获按轮绑定）、`SYN-ERR-001-N4`（VM 优化器缓存被优化阶段提前填充导致异常分派失真超时）。修复后完整 Conformance **1280/1280** 通过（`artifacts/conformance.log`）。
2. **默认档门禁首轮**（`runId 20261220T175132Z-69a84713`，`artifacts/default-gate/gate-first.log`）：`7559` 项中 `8` 失败（Conformance API-STC 耗时跨模式差、6 个 Backends 回归、Libraries 超时用例竞态）。逐项修复/更新后最终门禁 `runId 20261220T181845Z-97918271` 全绿（`artifacts/default-gate/gate.log`）。
3. 修复过程中发现并经基线 `deec2a8b` 复现的无关 VM 嵌套闭包写回问题，已登记到 `changes/Todo.md`，未在本次范围外修改。

### 构建、门禁与专项结果

| 检查 | 命令 | 结果 | 证据 |
|---|---|---|---|
| 构建 | `dotnet build Old8Lang.slnx -c Release` | 成功，0 错误（仅现有警告） | 门禁日志 |
| Conformance 全量 | `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --no-build` | 1280/1280 通过 | `artifacts/conformance.log` |
| Parser 差分/金标准 | `dotnet test tests/Old8Lang.Tests.Parser/... --filter FullyQualifiedName~ParserDifferentialTests` | 8/8 通过；金标准已重生成，`ExpectedSuccessTokenCount=20197` | `changes/.../test.md` 本行、`tests/TestFiles/Parser/Differential/manifest.json` |
| Parser 针对性（T29/T32/T35） | `NumericSeparatorLexingTests|ParserLineTerminationAndDeferScopeTests|CompoundAssignmentAndSafeIndexParserTests` | 92/92 通过 | 本轮输出 |
| Architecture | `dotnet test tests/Old8Lang.Tests.Integration/... --filter FullyQualifiedName~Old8Lang.Tests.Architecture` | 75/75 通过 | 本轮输出 |
| 资源索引 | `python3 tests/Tools/refresh_resource_index.py --check` | 通过，1405 个文件 | `artifacts/t18/resource-check*.log` |
| 资源索引脚本单测 | `python3 -m unittest tests/Tools/test_refresh_resource_index.py -v` | 5/5 通过 | 本轮输出 |
| 默认档门禁（最终） | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | exit 0；总 7559 / 通过 7557 / 失败 0 / 跳过 2（Parser 1392、Conformance 1280、Runtime 405、Backends 2837/2835/2、Libraries 170、LanguageServer 921、Integration 554） | `artifacts/default-gate/gate.log`，runId `20261220T181845Z-97918271` |
| 跳过/对账 | `python3 tests/Tools/reconcile_results.py --run-dir tests/artifacts/20261220T181845Z-97918271` | `ok=true`，dataRows 7559，failedRows 0，problems `[]`，两项 Skip 均为声明项 | `artifacts/t31/reconcile.log` |
| 性能严格档 | `python3 tests/Tools/run_tests.py --profile performance --gate strict` | exit 0；总 228 / 通过 228（Parser 4、Conformance 9、Runtime 38、Backends 166、Libraries 5、LanguageServer 4、Integration 2） | `artifacts/performance-gate/gate.log`，runId `20261220T181031Z-659149c8` |
| Nightly 基准 | `dotnet run --project Old8Lang.Benchmarks -c Release -- --vm-report-nightly` | exit 0；16/16 BenchmarkDotNet 有效结果，`SemaphoreCreate(4, 4)` 项有效，门禁通过 | `artifacts/t38/nightly.log`；`Reports/VM_Nightly_Performance_Report_20261221_021804.{md,json}` |
| 针对性回归合跑 | Backends 99 项 / Conformance 28 项 / Runtime 2 项 / Integration 22 项 / LanguageServer 7 项 | 全部通过 | `artifacts/targeted/{backends,conformance,runtime,integration,ls}.log` |
| T13 两轮工作树差异 | Integration `IdeToolingIntegrationTests|IdeLayoutPreferencesTests` 连续两轮 | 两轮各 31/31；`status-before` 与两轮后 `git status --porcelain` 完全一致 | `artifacts/t13/{round1,round2,status-*}.log/txt` |

### T01–T04 持续观察证据

- **T01**：`O8_AWAIT_SEED=20261206` 下 `AwaitInterleavingMatrixTests` 在 `O8_AWAIT_PROBE=1` 与 `O8_AWAIT_PROBE=0` 各 9/9 通过；`artifacts/t01/probe{0,1}.log`、两份 `movenext-probe*.il`（除生成类型 GUID 外一致）与 `events-probe1.jsonl`（1003 行受控交错/输出事件）已保存。新增 `OutputCapture` 用例显式验证双分支返回非空且输出 `out:fast` / `out:slow`。
- **T02**：`AsyncObservationProbeTests.T02_*` 验证全局重绑、不重绑、同步与挂起恢复三种脚本三模式均 `user!`，且 `is`/提升字段 `recv` 存在；CLI 探针输出见 `artifacts/t02/probes.log`。
- **T03**：`AsyncObservationProbeTests.T03_SyncLambdaWithAwait_CallsAndSideEffects_AllModesRepeated` 连续 3 轮三模式均 `sync:1 / final:2:2 / done`；输出见 `artifacts/t03/probe.log`。
- **T04**：`AsyncGeneratorSameProcessProbeTests` 覆盖“简单程序先编译”与“管线先编译”两种顺序各 10 轮，断言完整序列 `yield:1..10 / outer:end`、首值 `1`、数量 `10`、总和 `55`（`summary:1:10:55`）；输出见 `artifacts/t04/probe.log`。

### 逐项验收记录

| 编号 | 修前/风险 | 修后命令与结果 | 回归与证据 |
|---|---|---|---|
| T24 | VM 优化器折叠跳转绕过 finally 清理 | 新增尾部 break/continue/嵌套 finally/return 回归；默认档通过；优化器直接扫描异常表不再触发早填缓存 | `TryElseS5CrossModeTests`；`artifacts/targeted/backends.log` |
| T18 | 干净检出缺 4 个 OldLib DLL 索引条目 | 脚本忽略生成 DLL；单测 5/5；无 DLL 干净状态 `--check` 1405 通过；两个适配包均成功 `import "OldLib"` | `artifacts/t18/*`；`refresh_resource_index.py` 仍使用 `prepare-dlls.sh` 重建 |
| T31 | 跳过清单引用旧类名，对账失败 | `known-defects.json` 指向 `ErrorHandlingRetainedTests` 两项；新 TRX 对账 `ok=true`，无未声明/缺失声明 | `artifacts/t31/reconcile.log` |
| T38 | Nightly 信号量为单参 | 改为 `SemaphoreCreate(4, 4)`；Nightly exit 0，16 项有效结果 | `artifacts/t38/nightly.log`；报告 `Reports/VM_Nightly_Performance_Report_20261221_021804.*` |
| T26 | `Task.WaitAll` 赋值生成无效 IL | 覆盖空/单/多及故障传播与 void 赋值；三模式通过 | `TaskWaitAllAssignmentCrossModeTests`；针对性 99 项通过 |
| T25 | 解释器 async-for 多目标第二变量未定义 | 列表/元组嵌套、长度不匹配、单变量/弃元回归三模式通过 | `AsyncForDestructuringCrossModeTests` |
| T35 | 元组解构后紧跟 `(` 被续接吞掉 | 语句边界解析修复；位置与变量值断言通过 | `TupleAssignmentLineBoundaryCrossModeTests`、parser 92/92 |
| T29 | 复合赋值临时名进程级碰撞/金标准缺失 | 临时名按解析上下文唯一；golden 恢复六种复合赋值与 `??<-` 并重生成 | parser 92/92、差分 8/8、`ExpectedSuccessTokenCount=20197` |
| T23 | IL 嵌套块闭包按快照捕获、写回不可见 | 新增强制 if/for/catch 共享写回与遮蔽/独立调用场景；IL 与解释器/VM 输出一致；C 风格 for 每轮单元修复 | `NestedBlockCaptureCrossModeTests`；默认档通过；IL `WritableCapture` 更新为共享写回值 `122232` |
| T09 | 解释器嵌套相对导入落在进程目录 | 声明文件目录解析且模块作用域恢复路径；跨工作目录/嵌套 `lib` 回归通过 | `ImportedSuperCrossModeTests`（默认档 20/20） |
| T19 | VM 子目录 `./base.old8` 缓存键串用 | 规范路径作为模块注册/缓存身份，保留原始显示名；双目录、逆序、相对别名只初始化一次均通过 | `ImportedSuperCrossModeTests`、`ModuleRegistry`、默认档 |
| T06 | 解释器两个模块同名类重复定义 | 选择性导入类按可见名隔离；`A-child / C-child` 三模式通过，同模块真重复仍报错 | `SameNameBaseAndChildClassesInTwoModules_AllModes` |
| T05 | IL 别名调用与本地同名函数互覆盖 | 声明先在/导入先在两顺序均 `A / LOCAL`；普通导入冲突规则覆盖 | `ModuleAliasSameNameFunctionCrossModeTests` |
| T07 | IL 同名基类 super 串模块 | 两种导入顺序与 `Base as BaseA` 均正确 | `SameNameBaseAliasesInMain_SuperStaysWithDeclaringModule_AllModes` |
| T08 | IL 冒号继承导入父类未知类型 | 冒号导入父类、接口、mixin、未知类型对照通过 | `ImportedParent_Colon_AllModes`、`ImportedMixinWithParentMethod_...AllModes` |
| T20 | 解释器冒号混入别名 mixin 方法未找到 | 别名 mixin 与非别名/方法冲突对照三模式通过 | `ImportedAliasMixin_ColonInheritance_InvokesMixinMethod_AllModes` |
| T21 | 解释器选择性同名业务异常冲突/原名泄漏 | 业务异常按声明身份与别名可见性隔离；跨 catch/模块内 catch 回归通过 | `ErrorFoundationCrossModeTests.Business.cs` |
| T10 | IL 跨模块父方法调用自有函数报未定义 | 声明模块函数表随类编译封存，且不遮蔽同类/父类方法；父方法调用 `tagA` 与本地同名对照通过 | `ImportedParentMethod_CallsFunctionInOwnModule_AllModes`、`ImplicitThisMethodCallCrossModeTests` |
| T11 | VM 模块方法读模块全局变量报未定义 | 方法帧挂接声明模块 `ModuleGlobals`；读 43、更新 44、调用方同名 999 不变 | `ModuleClassMethod_ReadsAndUpdatesDeclaringModuleVariable_Vm` |
| T16 | 解释器 `Assembly.LoadFile` 破坏宿主类型身份 | `NativeAssemblyLoader` 按规范路径复用默认上下文；`is WebApiServer`、`As<WebApiServer>()`、原路由、同身份副本复用、不同版本冲突均通过 | `NativeAssemblyLoaderTests` 2/2；针对性 99 项通过 |
| T13 | 跟踪的 3 个 `.old8ide/session.json` 被测试改写 | 删除跟踪文件，测试只写临时目录；两轮 31/31 且工作树状态前后无差异；不忽略 `.old8ide` | `artifacts/t13/*`；`resource-index.json` 移除 3 条目 |
| T15 | 3 条 HTTP 用例依赖公网 | 改为动态端口回环服务器并记录请求头/方法/路径；超时用例改用本地服务器；Libraries 5/5、默认 170/170、性能 5/5 | `HttpWebClientTests`；`artifacts/targeted`、门禁日志 |
| T37 | Python ABI 与架构不匹配导致性能档失败 | 动态匹配 `TypeOffset` ABI/架构并向 CLI 传 `PYTHONNET_PYDLL`；简单脚本及 `PythonExternCli_ExitsAfterExecution` 通过；严格性能档 exit 0 | `PythonProcessExitTests`；`artifacts/performance-gate/gate.log` |
| T12 | 性能采样线程在 stop 后仍写/内存断言窗口为空 | 定时回调加锁并跳过停止后采样；受控分配与计数断言，归 `Performance`；性能档通过 | `PerformanceEvolutionTests`；性能档 Runtime 38/38 |
| T14 | 原子计数用例固定 `Sleep(500)` 偶发不足 | 改为有界进度等待，超时报告各线程进度，标 `Performance`；四线程精确 400；性能档通过 | `VMConcurrencyAtomicIntTests`；性能档 Backends 166/166 |
| T17 | `API-STC-TR002-N1` 并行控制台串流/旧诊断时序 | `ConsoleCaptureScope` 按异步上下文路由输出并隔离并行 writer；API-STC 自定义归一化 stdout 不再被跨模式原文误判；自测与 28 项 Conformance 通过 | `artifacts/targeted/conformance.log`、`ConsoleCaptureScope_IgnoresParallelWritersOutsideScope...` |
| T28 | `CompileChurnAcceptanceTests` 受宿主 GC/动态程序集干扰致偶发失败 | 端到端改独立进程运行 `Old8Lang.Benchmarks.dll --compile-churn`，记录 stopReason/live 数；针对性 22 项与默认门禁通过 | `artifacts/targeted/integration.log` |
| T30 | LSP E2E 旧诊断覆盖新版本/Wait 竞态 | 按 URI + 文档版本关联通知；新增重叠分析顺序测试；7 项 LSP 针对性及默认 921 项通过 | `artifacts/targeted/ls.log` |
| T34 | `Exec` 文档误写系统命令、IL/VM 发射非法空值 | 文档改为动态 Old8Lang 代码字符串入口；解释器执行、非字符串 TypeError；IL/VM 合法无操作；`B5b`/T34 断言通过 | `Stage2SemanticsTests`；`Docs/API_REFERENCE.md`、`Docs/CHANGELOG.md` |
| T22 | 普通类选择性导入别名/身份捕获不一致 | 选择性别名只暴露别名；普通类按声明身份匹配含继承链；保留 T21 业务异常；Baseline 同名用户类 IL 同步由用户类遮蔽内置错误 | `ErrorFoundationCrossModeTests.OrdinaryClassAlias.cs`、`ExceptionBaselineCrossModeTests`；默认档通过 |
| T27 | `Task.WhenAny` 返回首实参而非首完成项 | 共享 `ComposeWhenAny`/IL `RuntimeWhenAny`：反序完成取 fast、多完成按输入顺序、空集/失败/取消映射语言错误、其余任务保持未完成；文档补充 3.9.3 | `TaskFactoryValueCrossModeTests`；`Docs/API_REFERENCE.md` |
| T32 | 文档称支持下划线但词法报错 | 词法仅允许数字间 `_`，整数/小数/指数一致；非法位置定位下划线；Grammar/EBNF/示例/CHANGELOG 已对齐；lexer/cross-mode/parser 通过 | `NumericSeparatorLexingTests`、`NumericSeparatorCrossModeTests`、parser 92/92 |
| T33 | 惰性 `ToDictionary`/`ToLookup` 文档与双必填参数不符 | 文档统一双必填并说明重复键/分组差异；单参错误码保持模式差异 | `Stage2SemanticsTests.B5b_...`；`Docs/API_REFERENCE.md` |
| T36 | 枚举原始 int 隐式传参/`as`/构造三模式不一致 | IL 移除 int↔enum 隐式转换，`99 as Color` 三模式 null，`Color(...)` 抛 `InvalidOperationError`，无 IL001/NRE | `EnumArgumentConversionCrossModeTests`；针对性 99 项通过 |
| T01 | await 条件分支偶发空串未复现 | 固定 seed 探针 0/1 各 9/9；输出捕获双分支非空；IL/事件留存 | `artifacts/t01/*` |
| T02 | IL 局部类实例跨 await 全局重绑 NRE 未复现 | 重绑/不重绑/挂起恢复三模式 `user!` 且全局按预期 null/保留；提升字段 `recv` 检查通过 | `AsyncObservationProbeTests.T02_*`；`artifacts/t02/probes.log` |
| T03 | IL 同步 lambda 内 await 静默跳过未复现 | 3 轮三模式均 `sync:1 / final:2:2 / done`，调用次数与副作用严格断言 | `AsyncObservationProbeTests.T03_*`；`artifacts/t03/probe.log` |
| T04 | IL 异步生成器同进程提前结束未复现 | 两种前置编译顺序各 10 轮，完整 `yield:1..10 / outer:end / summary:1:10:55`（区分首值1与计数10） | `AsyncGeneratorSameProcessProbeTests`；`artifacts/t04/probe.log` |

### 当前结论

- T01–T38 共 38 项均有修复/决策、专项回归与门禁证据；`task.md` 已全部勾选，`changes/Todo.md` 已同步勾选并登记本次复验新发现的无关 VM 问题。
- 最终默认档、严格性能档、Nightly、Architecture、Conformance、Parser 差分、资源索引与对账均通过；没有未登记失败或跳过。
- 剩余风险：VM 嵌套闭包写回既有缺口已记录 `changes/Todo.md`；Node/Windows 平台未在本次本机验证范围重复跑（按仓库门禁由 CI 覆盖）。
