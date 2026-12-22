# Old8Lang 工程规范、AI 协作效能与测试门禁系统治理方案 — 可执行任务清单（Task）

[需求与验收规约](spec.md) · [架构设计](design.md) · [分阶段计划](plan.md) · [测试与门禁验收](test.md)

> **执行约定**：每完成一项，在对应复选框打勾 `[x]` 并填写提交短哈希；所有测试与门禁实测输出统一记录至 [test.md](test.md)。

---

## 阶段 P0：AI 规则源统一、止血硬门禁与秒级自检通道

- [x] **P0-01 清理过期误导规则与失效配置文件**（`5133494c`）
  - 删除根目录 `visitor-codegen-absolute.json`。
  - 重写 `.agents/rules/project_rules.md` 为指向 `AGENTS.md` 的单一入口指针，彻底清除 `Run`/`GenerateIl`/`LoadIlValue` 等已废弃方法描述。
  - 新增根目录 `.rgignore`（排除 `tests/TestFiles/resource-index.json`、`tests/Catalog/scenario-catalog.json`、`tests/Catalog/api-catalog.json`、`archive/` 等多 MB 生成文件），并清理本地未跟踪历史构建残留。
- [x] **P0-02 同步更新权威开发与测试文档**（`0f10ebbe`）
  - 更新 `AGENTS.md`：更新 36 项目架构表；新增 C# 14（引用 `.agents/skills/modern-csharp/SKILL.md`）、根 `.editorconfig` 零新增警告、新增 `.cs` 单文件 ≤ 600 行、`tools/dev_check.py` 必跑规则；修复第 183 行失效 `changes/` 链接。
  - 更新 `Docs/TESTING_GUIDE.md`、`Docs/DEVELOPMENT_WORKFLOW.md`、`.agents/skills/old8lang-dev/SKILL.md` 与 `tests/Old8Lang.Tests.Conformance/ScenarioInventoryTests.cs`：补齐 IDE/Tooling/GUI 子系统测试目录归属表，废除往 `TestFiles/Backends/` 散放孤立 `.old8` 的旧规，将字段命名规范统一为 `_camelCase`，修复全部失效文档路径。
- [x] **P0-03 落地根 `.editorconfig` 与升级根 `Directory.Build.props`**（`a8acf973`）
  - 新建根 `.editorconfig`：配置 C# 14 / Rider 代码风格规则（`file_scoped` 命名空间、`IDE0130`、集合表达式 `IDE0300`~`IDE0305`、主构造函数 `IDE0290`、空值模式匹配 `IDE0041`、`readonly` `IDE0044`、命名规范 `_camelCase`、以及 `[tests/**/*.cs]` 下 **`xUnit1004 = error`** 编译期禁 `Skip`）。
  - 更新根 `Directory.Build.props`：统一声明 `LangVersion=14`、`AnalysisLevel=10.0-recommended`、`EnforceCodeStyleInBuild=true`。
- [x] **P0-04 升级 `check_layout.py` v2 与 `file-layout.json`**（`adf2d095`、`6c001ea8`）
  - 将一次性历史迁移账本 `tests/Catalog/migration-map.json`（4.6 MB）与 `dedup-map.json` 归档至 `archive/2026-12-12-测试迁移账本/`。
  - 扩展 `tests/Catalog/file-layout.json`：登记 7 个测试项目各自的 `allowedRootFiles` 与 `allowedTopDirectories`。
  - 在 `tests/Tools/check_layout.py` 实现 R-LAYOUT-01 ~ R-LAYOUT-09（禁根目录测试、一级目录白名单、禁阶段号命名、命名空间匹配、禁 `Backends` 三模式逃逸、禁私自 `Console.SetOut`、延时必标 `Performance`、禁纯 `NotNull`/无断言方法、文件行数上限 + 文档断链检查），并生成“只减不增”存量债务基线 `tests/Catalog/legacy-layout-debt.json` 与 `legacy-large-files.json`，补充 `--self-test` 反向注入自测。
- [x] **P0-05 打通 `run_tests.py` v2 一站式闭环并同步 GitHub Actions**（`32d9c0cf`、`c456629b`）
  - 更新 `tests/Tools/run_tests.py`：前置自动运行 `check_layout.py`；默认档/严格档下检测到任一项目 `skipped > 0` 判定失败（退出码 1）；全量运行后自动执行 `reconcile_results.py` 与 `conformance_report.py`。
  - 更新 `.github/workflows/conformance-gate.yml` 与 `.github/workflows/ci-cd.yml` 对齐统一门禁入口。
- [x] **P0-06 建立 `tools/dev_check.py` 秒级自检脚本与 `.githooks/`**（`aed85510`）
  - 新建 `tools/dev_check.py`（串联 `check_layout.py` + `dotnet build -v q` + `Architecture` 边界测试，可选 `--rider` 调用 `jb inspectcode` 检查变更文件）。
  - 新建 `.githooks/pre-commit` 与 `.githooks/commit-msg`（校验 Conventional Commits 格式，拦截 `123` 等无意义提交信息），并在开发文档补充 `git config core.hooksPath .githooks` 说明。

---

## 阶段 P1：36 项目架构依赖锁死、中央包管理与编译警告清零

- [x] **P1-01 清零现有编译器与分析器警告**（`a8acf973`）
  - 修复 `Old8Lang.Syntax/LangParser/Parsers/StatementParser.Main.cs` 的 `CS9107` 主构造函数参数重复捕获警告。
  - 修复 `Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs` 的 `CS0162` 不可达代码警告。
  - 修复 `tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/DocumentFormattingHandlerTests.cs` 的 `xUnit2013` 警告（改用 `Assert.Single`）。
- [x] **P1-02 引入根 `Directory.Packages.props` 中央包版本管理**（`668fc51e`）
  - 新建根 `Directory.Packages.props`（`ManagePackageVersionsCentrally=true`），统一管理全部 38 个 NuGet 包版本。
  - 清理全部 36 个 `.csproj` 与 `tests/TestPackages.props` 中分散的 `Version="..."` 及与根 `Directory.Build.props` 重复的公共属性。
- [x] **P1-03 物理隔离 `Old8Lang.Ide` 的后端传递引用**（`668fc51e`）
  - 修改 `apps/Old8Lang.Ide/Old8Lang.Ide.csproj`：对 `Old8Lang.LanguageServer` 和 `Old8Lang.Tooling.Worker` 配置 `ReferenceOutputAssembly="false"` + 边车构建输出复制 Target；清理 IDE 中任何越界引用至 `Old8Lang.Tooling.Protocol`。
- [x] **P1-04 扩展 `ArchitectureProjectDependencyTests` 覆盖 36/36 全项目**（`24c4b68f`）
  - 在 `tests/Old8Lang.Tests.Integration/Architecture/ArchitectureProjectDependencyTests.cs` 建立全解决方案 36 个项目的精确引用白名单测试、IDE 程序集零后端引用反射断言，以及 7 个测试项目的引用边界断言。

---

## 阶段 P2：测试目录归位、僵尸 `.old8` 治理与实例级 IO 解耦

- [x] **P2-01 归位根目录散落测试文件与清理阶段号命名**（`e604bbd7`）
  - 将 `Old8Lang.Tests.Integration` 根目录下的 39 个文件及 `Backends`/`LanguageServer` 根目录下的 5 个文件迁入规范一级子目录（`Ide/`、`Protocol/`、`Gui/`、`Handlers/` 等），删除各测试项目下残留的 `TestResults/` 子目录。
  - 将 36 个 `Stage2`/`Stage4`/`S3`~`S9`/`Batch*`/`Round*` 目录与测试类重命名为语法/运行时领域名；合并 `Error` 与 `Exceptions`、`ErrorHandling` 与 `Exception` 重复目录。
- [x] **P2-02 统一全部 512 个失配测试文件的命名空间并开启 `IDE0130 = error`**（`e604bbd7`；收尾见 P5）
  - 批量修正 7 个测试项目内全部 `.cs` 的 `namespace` 与目录结构 1:1 对齐，在 `.editorconfig` 将测试目录的 `IDE0130` 升级为 `error`。
- [x] **P2-03 治理 67 个未标分类的延时/计时测试**（`e604bbd7`）
  - 对真性能/吞吐测试补标 `[Trait("Category", "Performance")]` 或 `PerformanceSmoke`；对仅用 `Sleep`/`Task.Delay` 等待异步完成的功能测试改写为 `CompletionSignal` / `TaskCompletionSource` 事件同步。
- [x] **P2-04 取消 `TestFiles` 7 倍全量复制并清零 815 个僵尸 `.old8` 语料**（`e604bbd7`）
  - 改造 `tests/Directory.Build.targets` 移除 `TestFiles/**/*` 全量复制，统一经 `ResourceLocator` 工作树只读访问。
  - 审计并分流 `tests/TestFiles/Backends/` 下 824 个 `.old8` 文件（保留必要夹具至 `Fixtures/`、有跨模式多文件价值的迁入 `Conformance/manifest.json`、已被 C# 用例覆盖的重复旧脚本归档移除），运行 `refresh_resource_index.py` 更新索引。
- [x] **P2-05 实现实例级 `Output` 与 `CompilationOptions`，解除 `Console.SetOut` 与无必要串行锁**（`e604bbd7`）
  - 为 `VariateManager`、`Compiler`（新增 `CompilationOptions`，默认不往 stdout 输出 `[编译信息]`）、`VirtualMachine` 注入实例级 `TextWriter Output`。
  - 重构测试中的 179 处 `Console.SetOut` 为实例级 `StringWriter`；移除无进程级副作用测试上的 `[Collection("Sequential")]`（由 507 个压降至 `< 40` 个），同步削减 `legacy-layout-debt.json`。

---

## 阶段 P3：逃逸跨模式测试收编、真实 `ILVerify` 与五维边界/负例补强

- [x] **P3-01 实现并接入真实 ECMA-335 `EcmaIlVerificationService`**（`6513f4de`；真实 `ILVerify` 校验与 `known-defects` 精确缺口登记完成；本轮改为内存流 PE 并统一缺口清单单一源）
  - 说明：已修复字符串拼接/集合桥接/泛型实参/切片/模式匹配/全局字段可见性/ILGenerator 64 字节分块分支等潜伏 IL 发射问题；可持久化 Conformance IL 用例除 54 个按精确 CaseId 登记的持久化编译器缺口外均通过真实 `ILVerify`，178 个 Migrated 文件经桥接接入同一后置校验并另按精确 CaseId 登记 77 个迁移缺口（`tests/Catalog/known-defects.json#persistedIlVerificationGaps`，共 131 项；`strict` 报告单列缺口告警并拒绝未登记 `IL_VERIFICATION_FAILED`）。
  - 基于 `PersistedAssemblyBuilder`（内存流）+ `Microsoft.ILVerification`（官方 `ILVerify` 核心库）实现全方法（含类方法、闭包、异步状态机）ECMA-335 栈平衡与类型校验服务。
  - 改造 `Old8Lang.Tests.Backends/Compiler/Unit/ILGenerationTests.cs`（校验 IL 合法性 + 实际执行断言结果），并将 `EcmaIlVerificationService` 接入 `ConformanceHarness` 的 IL 模式后置检查；修复或精确登记暴露的潜伏 IL 缺陷。
- [x] **P3-02 分 5 批收编 `Backends` 中的 164 个 `*CrossMode*` 测试至 `Conformance`**（结构收编 `76dcc929`/`b657d366`；2026-12-21 完成 178 个遗留文件 ConformanceCase 化：`Migrated/` 179 文件（除 `AsyncForDestructuring` 静态 Case 外）统一经 `MigratedConformanceBridge` 构造 `ConformanceCase` 走 `ConformanceHarness`/ILVerify（仅按精确 CaseId 登记的 77 个已知缺口降级跳过，其余 `IL_VERIFICATION_FAILED` 硬失败），宿主内省（持久化 DLL、反汇编、VM 全局观察、DSL 宿主、性能探针）集中至 `MigratedHostInspection`；Migrated 1,123 用例全绿）
  - 批次 A：异步流、生成器与并发跨模式测试；
  - 批次 B：类、泛型继承、接口与 Mixin 跨模式测试；
  - 批次 C：模块系统、相对导入与别名作用域跨模式测试；
  - 批次 D：异常处理、`try/catch/else/finally`、`defer`/`using` 与控制流跨模式测试；
  - 批次 E：集合、联合类型（Union）、运算符与内置函数跨模式测试。
  - 清退硬编码放行的三模式差异断言（统一修复或登记 `known-defects.json`），清零并删除 `legacy-layout-debt.json` 的 R-LAYOUT-05 豁免。
- [x] **P3-03 上线 `CatalogParityTests` 注册完整性反射对账门禁**（`b5808885`、`b657d366`；全局函数/实例方法/词法关键字反射对账通过）
  - 在 `Old8Lang.Tests.Conformance` 新增反射对账测试：校验全部注册全局函数、实例方法、词法关键字均已纳入 `api-catalog.json` / `syntax-catalog.json`。
- [ ] **P3-04 消灭 549 个弱断言方法并按“五维测试契约”补齐边界与负例**（弱断言方法已清零并经加固后的 `check_layout.py` 校验；模板化 boundary/negative 豁免已移除改为逐入口显式缺口/状态理由，但部分 API 入口（尤其 MappedUnexecuted 47 项）仍缺实质边界/负例 CaseId，需继续补测）
  - 将仅含 `Assert.NotNull`/`Assert.True` 的测试升级为精确返回值/`ObservedGlobals`/显式 AST 节点与 `SourcePosition` 断言。
  - 补齐 `scenario-catalog.json` 中缺负例的 29 项与缺边界的 130 项，拆分“单正向用例冒领多场景”条目，统一用 `ExpectError(stage, errorCode, line)` 替换笼统 `Throws<Exception>`，重生成并锁死 `scenario-catalog.json`。

---

## 阶段 P4：巨型“上帝文件”职责拆分（`< 800` 行）与 `Old8Lang.Runtime` 瘦身

- [ ] **P4-01 拆分桌面 IDE 超大文件**（`a470b4ce` 完成子 ViewModel/UserControl 抽壳；**进行中**：`WorkspaceExplorerViewModel`/`LspNavigationCoordinator`/`DebugSessionViewModel`/`TestExplorerViewModel`/`ExecutionOutputViewModel` 已接管文件树/脚本加载/目标选择/问题投影/断点内联快照/测试结果汇总/输出裁剪；已抽出 `BreakpointSyncPlanner`、`TestRunEventReader`、`IdeProblemListBuilder`、`DocumentFormattingService`、`TestEntryResolver`；已新增 `DebugSessionSyncService`（DAP 暂停事件/断点同步/断点行漂移/内联快照）与 `DocumentFormattingService`、`TestEntryResolver`、`IdeProblemListBuilder`；已新增 `TestDiscoveryService`、`TestRunCoordinator`、`DocumentSaveService`、`DocumentSaveAllService`（全部保存编排）、`LspDocumentSessionService` 并将测试调试结果处理/失败筛选迁入 `TestExplorerViewModel`；`MainViewModel.DocumentCommands.cs` 缩至 165 行且仅余命令转发/宿主接口实现（已新增 `DocumentFileService`、`DocumentEditService`、`WorkspaceFolderOpenService`、`RunConfigurationService`、`StartupService`、`WorkspaceFileOperationsService`、`BreakpointEditService`、`InterpreterSessionService`、`WorkspaceBuildService`、`WorkspaceIndexStatusService`、`DocumentFormatService`、`WorkspaceEditDocumentBackend`、`LanguageServiceLifecycleService`、`ProjectInspectionService`、`UnifiedSearchService`、`NavigationHistoryService`、`LspTextQueryService`、`LspNavigationQueryService`、`LspDocumentDecorationsService`、`LspHierarchySessionService`、`GlobalSettingsService`、`SourceNavigationService`、`DocumentFormsService`、`ChangeSignatureImpactService`、`RecentHistoryService`、`CommandExecutionService`、`SessionPersistenceService` 承载打开/另存/重载/强制保存/关闭/文本变更/打开文件夹/运行入口解析/启动会话与设置恢复/工作区文件增删改名/断点增删改与高级条件编辑/持久解释会话生命周期与片段执行/纯构建与字节码导出/工作区索引状态读取与刷新/保存前与主动格式化/工作区编辑文档后端/LSP 与 Worker 重启/项目配置推送与项目检查/统一搜索符号聚合与结果执行/导航历史记录与前进后退/补全悬停签名与代码操作请求/定义引用跳转与符号重命名查询/LSP 文档装饰与请求生命周期/调用层次与类型层次会话/全局设置应用与属性回写/源码位置跳转与诊断问题定位/结构化文档表单与本地诊断/签名影响预览与应用/最近文件与命令历史/命令上下文构建与快捷键执行/会话快照保存等编排）、`WorkspaceCommands.cs` 由 533 行降至 357 行、`LanguageServiceCommands.cs` 由 431 行降至 190 行、`LspNavigationCommands.cs` 由 549 行降至 236 行、`RiderNavigationAndInspection.cs` 由 529 行降至 229 行、`RiderExperience.cs` 由 489 行降至 132 行、`CommandRegistry.cs` 由 442 行降至 339 行、`LayoutAndSettings.cs` 由 540 行降至 483 行、`DocumentFormsAndContext.cs` 由 346 行降至 211 行、`DebugCommands.cs` 由 559 行降至 412 行、`InterpreterSessionCommands.cs` 由 442 行降至 274 行、`TestExplorerCommands.cs` 264 行、`DebugSessionSync.cs` 已合并入 `DebugCommands.cs`（442 行）、`SettingsViewModel` 4 个 partial 已按职责拆为 `SettingsViewModel.cs`（519 行）+ `SettingsSnapshotMapper`/`SettingsActions`/`SettingsSearchFilterHelper`/`SettingsShortcutCoordinator`/`SettingsItemModels`）
  - 将 `apps/Old8Lang.Ide/ViewModels/MainViewModel.cs`（6,669 行）拆分为工作区、文档标签、LSP 导航、DAP 调试、测试面板、运行输出子 ViewModel，并用 `ILspFeatureGateway` 接口注入替换 9 个 `internal Func<>? Override` 钩子。
  - 将 `apps/Old8Lang.Ide/Views/MainWindow.axaml.cs`（6,182 行）按功能面板拆分为独立 `UserControl` 与交互协调类。
- [ ] **P4-02 拆分编译器、虚拟机与解释器 ≥ 2,000 行超大文件**（`14bf4ea8`、`a470b4ce` 将 ≥2,000 行文件清零；**进行中**：193 个 `*.PartN.cs` 已按职责语义命名并清零编号切片，但 Compiler/VM/Interpreter/LanguageServer/Runtime 仍有 77 个多文件 partial 类型（406 个分片文件）；已抽出 `LocalOverloadCandidatePicker`、`NumericModuloPowerEmitter`、`RuntimeTypeCheckIlEmitter`、`CodeActionTextHelpers`、`FormattingLineHelpers`/`FormattingAnalysis`、`StructuralRenameAstTraversal`、`ChangeSignatureScopeHelpers`、`CallHierarchyItemFactory`、`ValueTupleIlHelper`、`SemanticModelBuilderHelpers`、`SemanticImportLocationHelpers`、`PendingClassMethodTypeInference`、`ChangeSignaturePreviewBuilder`、`GeneratorForLoopRunner`、`CompletionRecoveryHeuristics`、`MemberChainTypeResolver`、`IlDynamicMethodReader`、`NewCommandHelpers`、`TypeResolverMemberAccess`、`TypeResolverMemberResolution`、`AsyncFunctionDecoratorApplier`、`FunctionDecoratorApplier`、`FuncInitValidationExtensions`、`NativeStaticAnyDotAccess`、`ErrorLangValueDotAccess`、`NestedIndexAccessIlHelper`、`AsyncGeneratorMethodEmitter`、`CompletionItemFactory`、`CodeActionContentBuilder`、`ChangeSignatureTokenHelpers`、`ChangeSignatureFunctionAnalyzer`、`ChangeSignatureRenamePlanner`、`StructuralRenameLocationHelpers`、`GlobalVariableAnalysisHelpers`、`BytecodeOptimizationPasses`、`FuncLangValueCaptureCellEmitter`、`CompilerCompilationPipeline`、`GenericMethodSpecializationEmitter`、`GenericClassMethodEmitter`、`VMDebuggerBreakpointStore`、`ProjectFormReloader`、`ProjectJsonEditHelpers`、`ProjectFormRows`、`WorkspaceIndexFileFactory`、`WorkspaceDiskIndex`、`ClassConstructorAndInterfaceEmitter`、`ClassMethodBodyIlEmitter`、`SidecarMemberBindingHelpers`/`SidecarState`、`AsyncExpressionAwaitLoweringPatternHelpers`、`AsyncExpressionAwaitLoweringExpressionHelpers`，并拆出对应 partial 分片逻辑（遗留 `*.Split.cs` 基线 6→3），已新增 `BindingResolverSymbolHelper`、`FuncGenericTypeSyntaxHelper`、`FuncReturnTypeInferenceHelper`，并将 `FuncLangValue` 6 个 partial 合并为 `FuncLangValue.cs`（591 行）+ 执行分片后继续按职责抽取独立 Emitter/Helper/Service）
  - 按接收者与语法子域拆分 `DotOperatorILHelper.cs`（5,424 行）、`CompilerVisitor.Statements*.cs`（8,458 行）、`CompilerVisitor.ExpressionsAndValues.cs`（4,348 行）、`BytecodeCompiler.cs`（4,058 行）、`CompiledFunctionCompiler.cs`（3,685 行）、`VirtualMachine.Core.cs`（2,429 行）、`InterpreterVisitor.Statements.cs`（2,135 行）等，同步更新削减 `legacy-large-files.json`。
- [x] **P4-03 `Old8Lang.Runtime` 编译实现剥离与剩余纯语法 AST 下沉**（`82e6fd00`、`a470b4ce`；`Runtime/Compiler` 由 7,973 行降至 2,771 行，泛型特化/标准库解析迁入 `Old8Lang.Compiler` 并由 `ICompilerIlSpecializationProvider` 桥接，运行时支持类归位 `Runtime/IlSupport` 与 `Runtime/Semantic`，`FileHeaderDirective` AST 节点下沉 `Old8Lang.Syntax` 并经 CodeGen 重新生成；Runtime/Compiler 仅保留 LocalManager/CapturedLocal/GlobalVariableScope/ILGenerationCache 局部槽位状态契约）
  - 将 `Old8Lang.Runtime/Compiler/` 下的具体编译实现（如 `LocalManager.cs`）迁回 `Old8Lang.Compiler`，`Runtime` 仅保留最小接口契约。
  - 将 `Old8Lang.Runtime/AST` 中不依赖运行时状态的语法节点继续迁入 `Old8Lang.Syntax/AST`，收敛 `IVisitor` 生成链路。
- [x] **P4-04 收敛 `LanguageServer` 与 `Runtime/Semantic` 静态语义前端**（`82e6fd00`、`a470b4ce`；`DocumentManager`/恢复路径/`CompletionRecovery`/`WorkspaceIndex`/`ExtractFunctionAnalyzer` 全部消费共享 `StaticSemanticFrontend`，15 个 LSP 大文件拆分为 ≤600 行分区，新增正常路径、语法错误恢复与共享 `SemanticSymbolIdentity` 跨端绑定一致性测试）
  - 拆分 LSP 超过 2,000 行的 `SemanticAnalyzer.cs` / `SymbolTableBuilder.cs`，逐步统一到 `Old8Lang.Runtime/Semantic/StaticSemanticFrontend` 只读语义模型，补齐跨端语义绑定一致性测试。

---

## 阶段 P5：存量代码 C# 14 与 Rider 规范分批升级及全量 `WarningsAsErrors`

- [x] **P5-01 分层自动化升级集合表达式 `[]`、空值模式匹配与 `readonly`/修饰符规范**（`dotnet format style` 全解决方案批处理 + 手工收敛 xUnit/IDE 剩余项）
  - 按 `Core/Syntax` → `Runtime` → `Backends` → `Hosting/Libs` → `LanguageServer/Ide/Apps` → `Tests` 六批运行 `dotnet format style` 并验证门禁通过。
- [x] **P5-02 分模块升级 C# 14 `field` 关键字、主构造函数与 `extension(...)` 扩展块**（全部扩展方法已迁 `extension(...)`，244 个 MVVM 字段升级为 C# 14 `partial` 属性，剩余边缘字段核对完成）
  - 将手写可变 `_backingField` 的校验/惰性初始化/通知属性改造为 C# 14 `field`（及 MVVM `partial` 属性）；将无基类捕获冲突的注入类改造为主构造函数；将多成员扩展静态类整理为 C# 14 `extension(...)` 块。
  - 本轮余量收口：剩余 21 个文件中的 51 个 `internal/private` 扩展方法全部迁入 `extension(Receiver)` 块；IDE 16 个文件的 244 个 `[ObservableProperty]` 字段升级为 `public partial T Prop { get; set; }`（构造期回调用初始化标记保持原语义）；`VariateManager.Output`、`VMContext.CurrentVM`（`[field: ThreadStatic]`）、`ExceptionWrapper.Capture`、`VmException.Message`、`LocalManager.ILCache`、`ParserContext.SourceLines`、`IlSpreadCallRuntime.Candidate.Target`、`TypeChecker.ConstVariables` 等边缘支撑字段迁 `field`。不可迁移的性能/跨方法状态字段（如 `VmStack._count`、`BaseGlobalFunction._returnsVoid` 的 `bool?` 三态缓存、`CallFrame` 直接复用字段）核对后保留并记录理由。
- [x] **P5-03 审计清理 239 处静默空 `catch {}`**（`ab555818`）
  - 清除测试代码中的空 `catch {}`（改用 `Assert.Throws` / `Record.Exception`）；将生产代码中的宽泛空 `catch` 改为精确异常捕获、诊断日志或显式错误返回。
- [x] **P5-04 开启全仓 `TreatWarningsAsErrors` 并完成 Rider `jb inspectcode` 终验**（已移除 `WarningsNotAsErrors`，`dotnet build -warnaserror` 0 警告；`jb inspectcode Old8Lang.slnx` SARIF `--severity=WARNING` 存量告警清偿至 **0**，回归修复与降级规则清单见 `test.md §4.6.2`）
  - 将 `.editorconfig` 与 `Directory.Build.props` 目标风格/质量规则全面升为 `error`，跑通全量构建、七项目默认档、性能档与 `jb inspectcode` 检查，在 [test.md](test.md) 出具最终治理验收报告。
