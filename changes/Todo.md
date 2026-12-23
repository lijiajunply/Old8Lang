# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## VM 非常量默认参数（2026-12-23）

- [ ] 普通函数 `func make():int -> 5`、`func load(n:int <- make()):int -> n` 后调用 `PrintLine(load())`，解释和 IL 输出 5，VM 的 `BytecodeVisitor.EvaluateConstantExpression` 拒绝 CallExpression。无类型别名亦可复现。后续核对默认参数求值支持范围及模式矩阵。

## 语言扩展审查中确认的存量问题（2026-12-23）

以下问题未随语言扩展修复一并改动。除最后一项为偶发、未在旧提交上验证外，均在提交 `f940ba27` 上同样复现。

- [ ] **类中 `async func` 方法不可调用**：`class A { public async func hi():int {...} }` 后 `a.hi()` 三模式均报 METHOD_NOT_FOUND_ERROR。`await using` 的 `DisposeAsync()` 目前须写成返回任务的普通方法。
- [ ] **推导式内含 lambda**：`[() -> i for i in [1,2,3]]` 与 `{i: () -> i for i in [1,2,3]}` 在 IL 报 ROSLYN_COMPILE_ERROR（`__lambda_N` 不存在）；列表形式的调用在解释器中还报“不是函数”。
- [ ] **VM 的 `defer` 与 `finally` 顺序**：`defer` 后执行 `try { return } finally {...}`，解释和 IL 先执行 `finally`，VM 先执行 `defer`。
- [ ] **静态字段与属性写入校验不一致**：向 `static s:int` 写字符串，解释和 IL 接受、VM 拒绝；向带 `get; set;` 的 `int` 属性写字符串，解释和 IL 拒绝、VM 接受。带别名约束（精化、字面量、强类型）的静态字段与属性已在三模式校验，仅普通类型仍不一致。
- [ ] **IL 普通字段复合赋值不校验类型**：`h.age +<- "x"`（`age:int`）在 IL 得到 `1x`，解释和 VM 拒绝。别名约束字段已在写入处校验。
- [ ] **VM 中 int 传入 double 形参后除法结果不同**：`func wide(x:double):double -> x` 后 `wide(3) / 2`，解释和 IL 得 1.5，VM 得 1。
- [ ] **容器元素与裸泛型名判定不一致**：`b:list<int>` 字段写入 `{"x"}`，解释器接受，IL 和 VM 拒绝；`Pair<int,string>()` 的 `is Pair`，解释和 IL 为真，VM 为假。
- [ ] **同步 `using` 块内变量可见性**：块内首次声明的变量在块外读取，解释和 VM 可见，IL 报未声明；`if`、`await using`、`async scope` 三模式均不可见。
- [ ] **LSP 性能分析器用例偶发失败**：`DebugProfilerServiceTests.TestGeneratePerformanceReport_Existing` 在全量并行时出现过 “Collection was modified”（`PerformanceAnalyzer.AnalyzeMemoryUsageBottlenecks` 枚举采样列表），单独重跑三次通过。

## 文档链接检查（2026-12-22）

- [x] `python3 tools/dev_check.py` 的 R-DOCS 门禁报告三处失效链接。核对 `Docs/DEVELOPER_TOOLS.md` 的「键位预设调研」和 `Docs/README.md` 第 60、61 行两份语言演进方案的实际归档位置，修正引用后复跑。（已修正归档链接并清理已删除归档条目，R-DOCS 零断链；`check_layout.py` 同步修复围栏代码块行号偏移）

## 构建依赖审计（2026-12-22）

- [x] 评估并升级 YamlDotNet 18.1.0。NuGet 报告 [GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h)，导致默认 `python3 tools/dev_check.py` 在还原阶段因 NU1903 失败。（已升级至 `18.1.2`）
- [x] 排查架构测试 `SyntaxNodeSources_DoNotReferenceExecutionBackends` 报出的三处 AST 源码引用（Advanced/Other 与 Generators）。（原违规已清零；测试已改为扫描 `Old8Lang.Syntax/AST` 并断言文件集非空、扩展后端禁用词表，同时校验 Runtime AST 现存目录）

## 函数规约与类型不变量审查发现（2026-12-21）

- [x] **`ContractIlEmitter` / `ContractTypeRegistry` 仍位于 `Old8Lang.Runtime`，与程序集边界约定有张力**
  - **来源**：函数规约与类型不变量实现审查；`ContractIlEmitter.cs` 直接使用 `System.Reflection.Emit`，`ContractTypeRegistry` 为 IL 编译期类型映射。
  - **现象**：当前未触犯 `BackendAssemblyBoundaryTests`，但 `DEVELOPMENT_WORKFLOW.md §4.1` 约定 IL 生成逻辑应归 `Old8Lang.Compiler`；现因 `Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/ClassInitRuntimeExtensions.cs` 仍在 Runtime 发射 IL 而暂留。
  - **解决**：R6 退役旧手写 Emit 后已删除 `ContractIlEmitter.cs`、`ContractTypeRegistry.cs` 与旧 `ClassInitRuntimeExtensions` IL 发射路径；Runtime 不再包含 `System.Reflection.Emit` / `ILGenerator` / `LocalManager`，由 `RuntimeAndCompilerSources_DoNotUseIlGeneratorOrLocalManager` 门禁固化。

## Todo 存量修复复验中发现（2026-12-21）

- [x] **VM：返回嵌套闭包写回外层共享变量时运行期按 null 处理**
  - **来源**：T23 IL 嵌套块闭包验证使用的 `make(seed)` 双返回闭包探针（`outer <- make(0); first <- outer(); first()`）。
  - **现象**：解释器输出 `122232`；基线 IL 旧快照语义为 `112112`（随 T23 共享写回修复后 IL 亦为 `122232`）；VM 运行时报 `INVALID_OPERATION_ERROR 无法对类型 Null 和 Int 执行加法`（`state <- state + 1`）。已在基线 `deec2a8b` 上复现 VM 同样失败，属既有 VM 闭包写回缺口，未在本次 T23（IL）范围内顺手修改。
  - **待办**：排查 VM 返回的嵌套闭包在第二次调用外层闭包后捕获单元初始化/共享路径，补三模式回归。（已修复 `CompileFunctionBody` 捕获变量登记顺序、`PredeclareLocalsCapturedByNestedClosures` 作用域过滤与 `AnalyzeClosureCaptures` 形参集合；新增 `ClosureWriteBackConformanceTests` 三模式+VM 往返契约全绿）
- [x] **PersistedIlCompiler / 持久化 ILVerify 既有缺口清单（54 个 Conformance IL 用例 + 77 个 Migrated 桥接精确缺口）**
  - **位置**：精确 CaseId 与失败原因见 `tests/Catalog/known-defects.json#persistedIlVerificationGaps` 与 `tests/Old8Lang.Tests.Conformance/Infrastructure/PersistedIlVerificationGaps.cs`。
  - **现状**：真实 `ILVerify` 已接入 `ConformanceHarness` 的 IL 后置校验；`IlAdapter` 仅对精确登记在 `known-defects.json#persistedIlVerificationGaps` 的 CaseId 跳过（Migrated 桥接走同一路径，没有二次重试/吞错分支），未登记的 `IL_VERIFICATION_FAILED` 直接失败；当前清单共 131 条（54 条 Conformance 静态缺口 + 77 条 Migrated 桥接缺口，原因包括 TypeBuilder 反射限制、泛型特化/DSL 模块导入映射、闭包/运算符发射、extern P/Invoke 等），`conformance_report --strict` 会单列缺口数量与 WARN。
  - **待办**：按失败类型逐项修复持久化发射（优先：TypeBuilder 创建前反射、泛型构造/方法特化、模块/DSL 导入、`super` 调用与 `extern`），每修复一项删除对应精确 CaseId 并复跑完整门禁。（历史 131 条已在 Roslyn 转译器清零并由 `CatalogParityTests` 锁死；本轮移除死属性 `SkipIlVerification`、清理过时注释，并为持久化磁盘 DLL 补充 `VerifyAssemblyBytes` 断言）
- [x] **遗留跨模式回归测试中的笼统异常断言审计**
  - **来源**：P3-04 五维契约补强。
  - **现象**：测试代码中已无 `Assert.Throws<Exception>`；但 `tests/Old8Lang.Tests.Conformance/Language/Migrated/**` 与少数后端测试仍保留 80 处 `Assert.ThrowsAny<Exception>`（用于验证已知跨模式差异/崩溃修复），尚未逐项收敛到精确 `Old8Exception` 子类或 `ExpectError`。
  - **待办**：按“五维测试契约”逐文件替换为精确阶段/错误码/类型断言，并在 `scenario-catalog.json` 中同步场景维度。（全仓笼统异常断言已清零，新增 `AssertThrowsUnwrapped<T>` 与 `check_layout.py` R-LAYOUT-08 静态防回流；关键跨模式负例已升级为静态 `ConformanceCase` + `ExpectError` 并同步清单）

## Todo 存量问题治理复验发现（2026-12-23）

- [ ] **前置 IDE 提交遗留 3 处布局门禁违规（禁止通过扩容白名单/基线洗白，交由 IDE 专项整改）**
  - **来源**：`73f016e1` / `c7fbc46a` 引入，`python3 tests/Tools/check_layout.py` 仍报 `R-LAYOUT-01` `tests/Old8Lang.Tests.LanguageServer/CrossFileRefactorEngineTests.cs` 根目录放置，以及 `R-LAYOUT-09` `apps/Old8Lang.Ide/Services/DebugSessionLifecycleService.cs`（625 行）、`apps/Old8Lang.Ide/Views/MainWindow.axaml.cs`（719 行）新增文件超 600 行。
  - **待办**：由 IDE 专项按职责迁目录/拆分文件修复；在维护者明确批准前不扩大 `file-layout.json` 白名单或 `legacy-large-files.json` 基线。

- [ ] **VM 原生 CLR 异常尚未统一包装为 `Old8Exception` 子类**
  - **来源**：T-05 批量收敛 `VMTypeErrorTests` 后精确实测：泛型约束违反抛出宿主 `ArgumentException`，`GetClassInfo` 非类实例抛出宿主 `InvalidOperationException`；原生反射 `GetField` 以基元接收者调用在 VM 中同样暴露宿主 `InvalidOperationException`（Conformance 路径记为 HostException）。
  - **待办**：在 VM 类型校验/原生调用边界归一为语言级异常子类并补 Conformance 精确负例。

- [ ] **带类型注解的同名赋值遮蔽全局变量存在既有跨模式差异（非本轮引入）**
  - **来源**：T-03 语义核对复现实测 `x <- 100; func make() -> object { x:int <- 7; return () -> x }`：`-f` / `-vm` 写穿全局得到 `7,7`，`-il` 产生局部遮蔽得到 `7,100`。
  - **待办**：统一三模式对显式类型注解同名赋值的遮蔽契约，并补三模式契约用例。

- [ ] **`conformance_report.py --strict` 基线仍有 339 条 declared 场景缺口**
  - **来源**：复核严格档验收；121 个仅声明未执行条目（`MappedUnexecuted` / `MappedKnownDefect` / `MappedSpecialized` / `MappedEnvironmentGated`）的 339 个适用维度只有声明 Fact 而无行为执行。
  - **现状**：本轮拒绝批量写入 `excludedDimensions` 洗白，保留 catalog 真实状态；默认档 `--gate pr` 契约报告通过，严格档按既定策略失败并如实记录。
  - **待办**：按条目补真实三模式行为用例，或针对已知缺陷/平台环境建立正式分类与调度闭环后移出声明缺口。

- [ ] **Profiler 报告生成与采样回调并发修改 MemoryHistory 偶发失败（非本轮引入）**
  - **来源**：2026-12-23 语法精简修复的 Release 默认门禁复跑。
  - **现象**：`PerformanceEvolutionTests.GenerateMarkdownReport_ShouldContainSessionAndFunctionRows` 报 `Collection was modified`，栈在 `PerformanceAnalyzer.AnalyzeMemoryUsageBottlenecks`（`session.MemoryHistory.Max`）；同一用例在 Debug/前一轮 Release 均通过。报告生成时采样回调仍在追加 `MemoryHistory`，缺少快照或同步。
  - **待办**：在 `PerformanceCollector`/`AnalyzeMemoryUsageBottlenecks` 边界对 `MemoryHistory` 做快照或锁保护，避免并行/定时采样竞态；与本次语法改造无关，未顺手修改。

- [ ] **VM 值表示分配冒烟用例在并行直跑下偶发越过 64 KB 阈值**
  - **来源**：本轮全七项目直接复跑时 `VMValueRepresentationTests.ClosureUpValueWriteBackLoop_ZeroPerIterationAllocation` 单次测得 66824 B（阈值 < 64 KB）；单测重跑与 Backends 全项目重跑 1749 用例全绿。
  - **待办**：复核该分配阈值与并行测试背景噪声敏感度，避免门禁偶发抖动。

- [ ] **IL 集合分配冒烟用例超出旧基线（2026-12-23）**
  - **来源**：第三轮审查回归全量 Conformance 复跑。
  - **现象**：`CollectionPerformanceSmokeTests.ListBuildAndIndex_StaysWithinAllocationBudget(vm: False)` 实测 5,625,680 B（预算 3,750,000 B），`ObjectAggregate_StaysWithinAllocationBudget(vm: False)` 实测 21,121,216 B（预算 20,000,000 B）；VM 两项通过。该用例仅测量运行期执行分配，与第三轮编译期泛型推断修改无关，疑似 Roslyn 后端替换后基线未同步。
  - **复查（第四轮审查）**：Debug 单独运行 6 项通过，Release 全量门禁未再失败，暂未复现。
  - **待办**：核对当前 Roslyn IL 执行路径的稳定分配基线，确认是更新预算还是优化执行期分配。

## 职责级解耦剩余待办（2026-12-22）

- [x] **并行全量门禁下 Backends 两个异步/并发用例瞬态失败**
  - **来源**：2026-12-21 职责级解耦验证复跑。
  - **现象**：`VMConcurrencySemaphoreTests.Semaphore_ZeroInitialCount_BlocksAcquire`、`AsyncGeneratorSameProcessProbeTests.ConsecutiveIlCompilations_AsyncGeneratorPipelineConsumesAllItems` 与 `VMPerformanceSmokeTests.HighArgCount_CallHotPath_StaysWithinSmokeLimits`、`VMPerformanceSmokeTests.ChannelMpmc4Workers_CompletesWithoutLosingMessages`、`VMConcurrencyMutexTests.MutexTryLock_Timeout_ReturnsFalse`、`VMPerformanceSmokeTests.ObjectFieldAndMethodCallHotPath_StaysWithinSmokeLimits` 在全量并行门禁中分别瞬态失败一次，单独重跑均通过，随后全量门禁 7,659 用例全绿；疑似时序/并行资源竞争既有抖动，与本次职责抽取无关。
  - **待办**：排查两个测试的时序假设或并行隔离，避免 CI 偶发抖动。（已补 `Join`/闩锁阻塞、MPMC 最终排空与 `[Collection("Sequential")]`、多样本最佳耗时采样，`CurrentSourceContextProvider` 改 `AsyncLocal`；6 用例 20 轮连续压测 0 失败）
