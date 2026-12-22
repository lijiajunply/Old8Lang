# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## 函数规约与类型不变量审查发现（2026-12-21）

- [x] **`ContractIlEmitter` / `ContractTypeRegistry` 仍位于 `Old8Lang.Runtime`，与程序集边界约定有张力**
  - **来源**：函数规约与类型不变量实现审查；`ContractIlEmitter.cs` 直接使用 `System.Reflection.Emit`，`ContractTypeRegistry` 为 IL 编译期类型映射。
  - **现象**：当前未触犯 `BackendAssemblyBoundaryTests`，但 `DEVELOPMENT_WORKFLOW.md §4.1` 约定 IL 生成逻辑应归 `Old8Lang.Compiler`；现因 `Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/ClassInitRuntimeExtensions.cs` 仍在 Runtime 发射 IL 而暂留。
  - **解决**：R6 退役旧手写 Emit 后已删除 `ContractIlEmitter.cs`、`ContractTypeRegistry.cs` 与旧 `ClassInitRuntimeExtensions` IL 发射路径；Runtime 不再包含 `System.Reflection.Emit` / `ILGenerator` / `LocalManager`，由 `RuntimeAndCompilerSources_DoNotUseIlGeneratorOrLocalManager` 门禁固化。

## Todo 存量修复复验中发现（2026-12-21）

- [ ] **VM：返回嵌套闭包写回外层共享变量时运行期按 null 处理**
  - **来源**：T23 IL 嵌套块闭包验证使用的 `make(seed)` 双返回闭包探针（`outer <- make(0); first <- outer(); first()`）。
  - **现象**：解释器输出 `122232`；基线 IL 旧快照语义为 `112112`（随 T23 共享写回修复后 IL 亦为 `122232`）；VM 运行时报 `INVALID_OPERATION_ERROR 无法对类型 Null 和 Int 执行加法`（`state <- state + 1`）。已在基线 `deec2a8b` 上复现 VM 同样失败，属既有 VM 闭包写回缺口，未在本次 T23（IL）范围内顺手修改。
  - **待办**：排查 VM 返回的嵌套闭包在第二次调用外层闭包后捕获单元初始化/共享路径，补三模式回归。
- [ ] **PersistedIlCompiler / 持久化 ILVerify 既有缺口清单（54 个 Conformance IL 用例 + 77 个 Migrated 桥接精确缺口）**
  - **位置**：精确 CaseId 与失败原因见 `tests/Catalog/known-defects.json#persistedIlVerificationGaps` 与 `tests/Old8Lang.Tests.Conformance/Infrastructure/PersistedIlVerificationGaps.cs`。
  - **现状**：真实 `ILVerify` 已接入 `ConformanceHarness` 的 IL 后置校验；`IlAdapter` 仅对精确登记在 `known-defects.json#persistedIlVerificationGaps` 的 CaseId 跳过（Migrated 桥接走同一路径，没有二次重试/吞错分支），未登记的 `IL_VERIFICATION_FAILED` 直接失败；当前清单共 131 条（54 条 Conformance 静态缺口 + 77 条 Migrated 桥接缺口，原因包括 TypeBuilder 反射限制、泛型特化/DSL 模块导入映射、闭包/运算符发射、extern P/Invoke 等），`conformance_report --strict` 会单列缺口数量与 WARN。
  - **待办**：按失败类型逐项修复持久化发射（优先：TypeBuilder 创建前反射、泛型构造/方法特化、模块/DSL 导入、`super` 调用与 `extern`），每修复一项删除对应精确 CaseId 并复跑完整门禁。
- [ ] **遗留跨模式回归测试中的笼统异常断言审计**
  - **来源**：P3-04 五维契约补强。
  - **现象**：测试代码中已无 `Assert.Throws<Exception>`；但 `tests/Old8Lang.Tests.Conformance/Language/Migrated/**` 与少数后端测试仍保留 80 处 `Assert.ThrowsAny<Exception>`（用于验证已知跨模式差异/崩溃修复），尚未逐项收敛到精确 `Old8Exception` 子类或 `ExpectError`。
  - **待办**：按“五维测试契约”逐文件替换为精确阶段/错误码/类型断言，并在 `scenario-catalog.json` 中同步场景维度。

## 职责级解耦剩余待办（2026-12-22）

- [ ] **P4-01/P4-02 职责级解耦未收口**
  - **现状**：`*.PartN.cs` 机械编号已清零，但生产代码仍有 77 个多文件 partial 类型（406 个分片文件）；IDE 已抽取 `IdeProblemListBuilder`、`DocumentFormattingService`、`TestEntryResolver`、`DebugSessionSyncService`、`BreakpointSyncPlanner`、`TestRunEventReader`、`TestDiscoveryService`、`TestRunCoordinator`、`DocumentSaveService`、`DocumentSaveAllService`、`LspDocumentSessionService`、`RunConfigurationService`、`StartupService`、`WorkspaceFileOperationsService`、`BreakpointEditService`、`InterpreterSessionService`、`WorkspaceBuildService`、`WorkspaceIndexStatusService`、`DocumentFormatService`、`WorkspaceEditDocumentBackend`、`LanguageServiceLifecycleService`、`ProjectInspectionService`、`UnifiedSearchService`、`NavigationHistoryService`、`LspTextQueryService`、`LspNavigationQueryService`、`LspDocumentDecorationsService`、`LspHierarchySessionService`、`GlobalSettingsService`、`SourceNavigationService`、`DocumentFormsService`、`ChangeSignatureImpactService`、`RecentHistoryService`、`CommandExecutionService`、`SessionPersistenceService`；`MainViewModel.DocumentCommands.cs` 已收口为命令转发/宿主接口实现（编排迁入 `WorkspaceFolderOpenService` 等服务），`DebugSessionSync.cs` 已合并入 `DebugCommands.cs`；`SettingsViewModel` 4 个 partial 已拆为快照映射/命令动作/搜索过滤/快捷键协调独立 Helper。
  - **待办**：继续把 Compiler/VM/Interpreter/LanguageServer/Runtime partial 分片抽成独立 Emitter/Helper/Service 并删除对应 partial 分片；继续将 MainViewModel 的调试同步、测试发现/运行编排等下沉到服务或子 ViewModel，完成后更新 `task.md` P4-01/P4-02。

- [ ] **并行全量门禁下 Backends 两个异步/并发用例瞬态失败**
  - **来源**：2026-12-21 职责级解耦验证复跑。
  - **现象**：`VMConcurrencySemaphoreTests.Semaphore_ZeroInitialCount_BlocksAcquire`、`AsyncGeneratorSameProcessProbeTests.ConsecutiveIlCompilations_AsyncGeneratorPipelineConsumesAllItems` 与 `VMPerformanceSmokeTests.HighArgCount_CallHotPath_StaysWithinSmokeLimits`、`VMPerformanceSmokeTests.ChannelMpmc4Workers_CompletesWithoutLosingMessages`、`VMConcurrencyMutexTests.MutexTryLock_Timeout_ReturnsFalse`、`VMPerformanceSmokeTests.ObjectFieldAndMethodCallHotPath_StaysWithinSmokeLimits` 在全量并行门禁中分别瞬态失败一次，单独重跑均通过，随后全量门禁 7,659 用例全绿；疑似时序/并行资源竞争既有抖动，与本次职责抽取无关。
  - **待办**：排查两个测试的时序假设或并行隔离，避免 CI 偶发抖动。
