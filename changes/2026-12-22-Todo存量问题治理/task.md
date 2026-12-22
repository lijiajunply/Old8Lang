# Old8Lang `changes/Todo.md` 存量问题系统治理 — 执行任务清单（Task）

状态：已执行完成并完成审核复审修复（2026-12-23）· 基线 `5464df4b`

> 执行 Agent 每完成一项请勾选 `[x]`，并将实测证据回填至 [test.md](test.md)。

## 方案准备
- [x] 核查 [Todo.md](../Todo.md) 全部 6 项未勾选待办并与最新源码、门禁输出逐一对照。
- [x] 完成 `spec.md`、`design.md`、`plan.md`、`task.md`、`test.md` 建档。

## P0：工作区与基线核对
- [x] 确认在干净基线/隔离分支执行（排除主工作区 IDE `AVLIC0001` 未提交改动干扰，绝不触碰无关 IDE 改动）。
- [x] 记录基线数据：R-DOCS 3 处报错、T-03 三模式实测基线、84 处 `Assert.ThrowsAny<Exception>` 计数。

## P1：门禁解阻塞与收口（T-01 + T-02 + T-04）
- [x] **T-01**：修正 [Docs/DEVELOPER_TOOLS.md:L438](../../Docs/DEVELOPER_TOOLS.md#L438) 链接指向 `../archive/2026-12-19-统一键位预设为VSCode与VS/research.md`。
- [x] **T-01**：清理 [Docs/README.md:L60-L61](../../Docs/README.md#L60-L61) 两处已删除归档的失效链接，改指有效文档入口。
- [x] **T-01**：修复 [tests/Tools/check_layout.py:L456](../../tests/Tools/check_layout.py#L456) 剥离围栏代码块时丢失换行导致行号偏移的 Bug，并补充工具回归测试。
- [x] **T-02**：升级 [SyntaxBackendBoundaryTests.cs](../../tests/Old8Lang.Tests.Integration/Architecture/SyntaxBackendBoundaryTests.cs)，纳入 `Old8Lang.Syntax/AST` 全量源码扫描、扩展后端禁用标识并断言扫描文件集非空；删除已不存在的 `Runtime/AST/Expression/{Core,Generics,Async}` 路径。
- [x] **T-02**：清理 [LinqExpressionStreamingAnalysis.cs:L8](../../Old8Lang.Runtime/AST/Expression/Linq/LinqExpressionStreamingAnalysis.cs#L8) 过时注释；评估 `AsyncGeneratorLangValue.cs:L3` 命名空间依赖。
- [x] **T-04**：删除 [ConformanceModels.cs:L474-L475](../../tests/Old8Lang.Tests.Conformance/Infrastructure/ConformanceModels.cs#L474-L475) 死属性 `SkipIlVerification`，清理 `BackendAdapters.cs` 与 `MigratedConformanceBridge.cs` 过时注释。
- [x] **T-04**：在持久化 IL 测试中新增 `EcmaIlVerificationService.VerifyAssemblyBytes(File.ReadAllBytes(dllPath))` 回归断言，覆盖持久化 DLL 包装层。
- [x] **P1 验证**：运行 `python3 tools/dev_check.py` 退出码 `0`。

## P2：VM 嵌套闭包写回修复（T-03）
- [x] 核对带类型注解同名赋值的跨模式遮蔽语义（解释器 vs IL）。
- [x] 修改 [BytecodeCompiler.FunctionAndExtensionDefinitions.cs:L408-L424](../../Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.FunctionAndExtensionDefinitions.cs#L408-L424)，将 `func.CapturedVariables`（及注解/只读快照）赋值提前到 `PredeclareLocalsCapturedByNestedClosures` 之前。
- [x] 修改 [BytecodeCompiler.FunctionAndExtensionDefinitions.cs:L291-L303](../../Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.FunctionAndExtensionDefinitions.cs#L291-L303)，过滤已存在的局部变量、捕获变量、全局变量、类字段与导入符号，避免未初始化局部槽遮蔽外层绑定。
- [x] 修改 [BytecodeVisitor.Values.FunctionsAndClosures.cs:L127](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Values.FunctionsAndClosures.cs#L127)，将 `paramNames` 并入 `ownLocals`，避免形参遮蔽引发多余捕获装箱。
- [x] **T-03 回归测试**：按四级顺序（语法→解释→IL→VM+`VmRoundTrip`）新增三模式契约回归用例：
  - [x] T23 双返回嵌套闭包共享写回探针（`make(0)` → `122232`）
  - [x] 三层嵌套闭包共享写回
  - [x] 外层全局变量 / 类字段在函数内被写回且被嵌套闭包写回
  - [x] 中间层形参遮蔽外层同名变量（不污染外层）
  - [x] 负例（`ExpectError`）：嵌套闭包写回外层 `const` 变量被三模式一致拒绝
- [x] 同步刷新 `TestResults/conformance-inventory.json` 与 [scenario-catalog.json](../../tests/Catalog/scenario-catalog.json)。

## P3：并发稳定性与静态竞态治理（T-06）
- [x] 将 [ErrorException.cs:L57](../../Old8Lang.Core/Error/ErrorException.cs#L57) 的 `CurrentSourceContextProvider` 改为基于 `AsyncLocal<ISourceContextProvider?>` 实现；核查 [IlDebugMap.cs:L44](../../Old8Lang.Compiler/IlDebugMap.cs#L44) `_current` 的线程隔离性。
- [x] 修复 [VMConcurrencySemaphoreTests.cs:L226-L249](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Concurrency/VMConcurrencySemaphoreTests.cs#L226-L249)：移除 `Sleep(200)`，改为 `t.Join()` 后再 `SemaphoreDispose(sem)`。
- [x] 修复 [VMConcurrencyMutexTests.cs:L102-L149](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Concurrency/VMConcurrencyMutexTests.cs#L102-L149)：改为确定性 `CountDownLatchWait(holderReady)`（或校验超时返回值）并断言 `timeoutOccurred == 1`。
- [x] 修复 [VMPerformanceSmokeTests.cs:L256-L271](../../tests/Old8Lang.Tests.Backends/VirtualMachine/Performance/VMPerformanceSmokeTests.cs#L256-L271) MPMC 消费者漏排空竞态（关闭/生产者完成后执行最终排空）；评估 `ResourceManager.TryReceiveChannel` 自旋退避。
- [x] 为 `VMPerformanceSmokeTests` 与 `AsyncGeneratorSameProcessProbeTests` 添加 `[Collection("Sequential")]`，并将 `ExecuteMeasured` 调整为预热后多样本取优。
- [x] **T-06 回归测试**：新增 `CurrentSourceContextProvider` 多线程并发编译隔离单测，并对 6 个用例连续压测 ≥ 20 轮零失败。

## P4：84 处笼统异常断言清零（T-05）
- [x] **批 1（42 处：A/C/D/E 类）**：在 `MigratedConformanceBridge` 增加精准拆包断言辅助；修复 `VMTypeErrorTests.cs:L24` 吞异常 `catch` 与 `VMBytecodeSerializationTests.cs:L1546` 零断言；完成全部 17 个文件 42 处收敛。
- [x] **批 2（42 处：B1/B2 类）**：优先补强 11 处零消息盲测；将跨模式负例升级为静态 `ConformanceCase` + `ExpectError`（含 `ModeOverrides[Il]` + `differenceDocAnchor`）；运行 `ScenarioInventoryTests` + `update_scenario_catalog.py` 同步 `scenario-catalog.json`。
- [x] **批 3（清理 + 防回流）**：收敛 [DiscardAndDeleteTests.cs:L428-L515](../../tests/Old8Lang.Tests.Conformance/Language/ControlFlow/DiscardAndDeleteTests.cs#L428-L515) 17 处 `Record.Exception` 弱断言；在 `check_layout.py` `R-LAYOUT-08` 中新增 `ThrowsAny<Exception>` / `Throws<Exception>` / 无类型 `Record.Exception` 静态拦截并补充工具自测。
- [x] 验证全仓 `rg "Assert\.Throws(Any)?(Async)?<Exception>" tests/` 命中数为 `0`。

## P5：安全审查、全量自测与收口
- [x] 运行 `dotnet list Old8Lang.slnx package --vulnerable --include-transitive`，确认零高/中危依赖漏洞。
- [x] 逐条完成 [test.md §3](test.md#3-安全审查清单) 全部 5 类安全审查并填写审查结论。
- [ ] 运行 `python3 tools/dev_check.py`（零断链、零警告、`Architecture` 全绿）—— 受前置 IDE 提交 3 处既有布局违规阻断（已登记 `changes/Todo.md`），本轮改动自身 `check_layout.py --self-test` 28 项、编译 0 警告、Architecture 77/77 均通过。
- [ ] 运行全量七项目默认档门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 与 `python3 tests/Tools/conformance_report.py --strict` 全绿 —— 七项目按同一 `default.runsettings` 实跑 8032/8032 全绿，`conformance_report.py` 默认档通过；`run_tests.py` 因前置 IDE 布局违规在第 0 步布局门禁被阻断，`--strict` 因基线既有 339 条 declared 场景按策略失败，均如实记录且未篡改 catalog 基线。
- [x] 将完整测试记录、命令与结论回填至 [test.md](test.md)，勾销 [Todo.md](../Todo.md) 全部 6 项待办。
