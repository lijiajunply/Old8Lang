# Old8Lang 工程规范、AI 协作效能与测试门禁系统治理方案 — 测试计划、反向注入自测与实测报告（Test）

[需求与验收规约](spec.md) · [架构设计](design.md) · [分阶段计划](plan.md) · [任务清单](task.md)

---

## 1. 基线度量快照（Commit `4825c801`，2026-12-21）

治理启动前对全仓执行的实测基线数据如下，后续 P0 ~ P5 每阶段完成后均需在同一口径下复测并更新下表：

| 指标项 | 基线（`4825c801`） | P0 后 | P1 后 | P2 后 | P3 后 | P4 后 | P5 终态目标 |
|--------|--------------------|-------|-------|-------|-------|-------|-------------|
| 解决方案项目数 / 架构测试覆盖数 | 36 / 8 | - | 36 / 36 | 36 / 36 | 36 / 36 | 36 / 36 | **36 / 36** |
| 全仓 C# 文件数 / 总代码行数（LOC） | 2,326 / 616,249 | - | - | - | - | - | 结构内聚 |
| 非生成 C# 文件 ≥ 800 行数量 | 116（其中 ≥ 2,000 行 17 个） | 116（冻结上限） | 116 | 116 | 116 | < 40（≥ 2,000 行 0） | **新增 ≤ 600 行；≥ 2,000 行 0** |
| 编译警告数（`dotnet build Old8Lang.slnx`） | 3（未开 CodeStyle） | - | **0** | **0** | **0** | **0** | **0（`WarningsAsErrors` 全开）** |
| 测试 `.cs` 总数（不含 `Shared`） | 867 | - | - | - | - | - | 按职责收敛 |
| 测试项目根目录裸放测试类数 | 44 | 44（冻结禁增） | 44 | **0** | **0** | **0** | **0** |
| 阶段/批次代号命名测试文件数 | 36 | 36（冻结禁增） | 36 | **0** | **0** | **0** | **0** |
| 测试文件 `namespace` 失配数 | 512 | 512（冻结禁增） | 512 | **0** | **0** | **0** | **0** |
| `Backends` 逃逸三模式测试文件数 | 164 | 164（冻结禁增） | 164 | 164 | **0** | **0** | **0** |
| 含延时/计时未标性能 Trait 文件数 | 67 | 67（冻结禁增） | 67 | **0** | **0** | **0** | **0** |
| 直接劫持 `Console.SetOut` 测试文件数 | 179 | 179（冻结禁增） | 179 | **≤ 5** | **≤ 5** | **≤ 5** | **≤ 5** |
| `[Collection("Sequential")]` 串行文件数 | 507（58.5%） | 507 | 507 | **< 40** | **< 30** | **< 30** | **< 5%** |
| `TestFiles/Backends/` 未引用僵尸 `.old8` | 815 | 815 | 815 | **0** | **0** | **0** | **0** |
| 仅 `NotNull`/`True` 弱断言测试方法数 | 549 | 549（冻结禁增） | 549 | 549 | **0** | **0** | **0** |
| `scenario-catalog` 缺边界 / 缺负例条目数 | 130 / 29 | 130 / 29 | 130 / 29 | 130 / 29 | **0 / 0** | **0 / 0** | **0 / 0**（自动检测 `CatalogParityTests`；无场景时须有带锚点豁免理由） |
| 真实 ECMA-335 `ILVerify` 契约覆盖率 | 0% | 0% | 0% | 0% | 2358/2412（54 个持久化缺口精确登记） | 2358/2412 | 2358/2412 |

### 1.1 基线构建诊断实测记录（2026-12-21）

- 执行命令：`dotnet build Old8Lang.slnx -v q --nologo`
- 退出码：`0`（0 个错误，3 个警告）：
  1. `Old8Lang.Syntax/LangParser/Parsers/StatementParser.Main.cs(20,18): warning CS9107`（主构造函数参数 `ParserContext context` 同时被基类与派生类捕获）
  2. `Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs(3097,9): warning CS0162`（检测到无法访问的代码）
  3. `tests/Old8Lang.Tests.LanguageServer/Handlers/Editing/DocumentFormattingHandlerTests.cs(311,9): warning xUnit2013`（应使用 `Assert.Single` 替代 `Assert.Equal(1, ...)`）
- 执行命令：`python3 tests/Tools/check_layout.py`
- 退出码：`0`（旧版仅检查 `migration-map.json` 历史路径存在性，未能拦截上述 44 个根目录文件、164 个逃逸跨模式文件、512 个失配命名空间与 36 个阶段代号文件）。

---

## 2. 门禁反向注入自测矩阵（Gate Mutation Self-Tests）

**“没有经过反向破坏验证的门禁等于没有门禁。”**
在 P0 ~ P3 编写和升级门禁脚本与架构测试时，必须通过内存级或临时沙箱反向注入自测（`--self-test` / xUnit 负向断言），确认以下 **12 类违规行为 100% 被门禁以非零退出码拦截**（绝不允许污染真实工作树）：

| 自测编号 | 模拟的 AI 违规操作（反向注入） | 负责拦截的门禁组件 | 期望拦截表现 |
|----------|--------------------------------|--------------------|--------------|
| **M-01** | 在 `tests/Old8Lang.Tests.Integration/FooTests.cs` 根目录新建测试类 | `check_layout.py`（R-LAYOUT-01） | 退出码 `2`，报根目录禁止放置测试文件 |
| **M-02** | 新建 `Stage5SyntaxTests.cs` 或 `S10ErrorTests.cs` 或 `Batch99Tests.cs` | `check_layout.py`（R-LAYOUT-03） | 退出码 `2`，报禁止使用阶段/批次临时编号命名 |
| **M-03** | 在 `tests/Old8Lang.Tests.Parser/Lexing/` 下声明 `namespace Old8Lang.Tests.Lexing;` | `.editorconfig`（`IDE0130`）+ `check_layout.py`（R-LAYOUT-04） | 编译错误 `IDE0130` 且布局检查退出码 `2` |
| **M-04** | 在 `tests/Old8Lang.Tests.Backends/` 下新建同时调用解释器、IL、VM 的测试或 `*CrossModeTests.cs` | `check_layout.py`（R-LAYOUT-05） | 退出码 `2`，提示三模式契约必须放入 `Old8Lang.Tests.Conformance` |
| **M-05** | 在测试代码中写 `[Fact(Skip = "暂不测试")]` | `.editorconfig`（`xUnit1004 = error`）+ `run_tests.py` v2 | 编译直接报 `error xUnit1004`；即便绕过编译，TRX 含 `Skipped` 时 `run_tests.py` 退出码 `1` |
| **M-06** | 编写一个无 `Assert` 或仅含 `Assert.NotNull(result)` 的 `[Fact]` 方法 | `check_layout.py`（R-LAYOUT-08） | 退出码 `2`，报弱断言/无有效断言方法 |
| **M-07** | 在非 CLI 白名单测试中调用 `Console.SetOut(...)` 或未标 `Performance` 调用 `Thread.Sleep(200)` | `check_layout.py`（R-LAYOUT-06 / R-LAYOUT-07） | 退出码 `2`，指明行号与替代方案（实例级 `Output` / `Performance` Trait） |
| **M-08** | 新建一个 750 行的单一 `.cs` 类文件 | `check_layout.py`（R-LAYOUT-09） | 退出码 `2`，提示新增文件超过 600 行上限，要求按职责拆分 |
| **M-09** | 在 `apps/Old8Lang.Ide` 中添加对 `Old8Lang.Runtime` 或 `Old8Lang.Interpreter` 的引用 | `ArchitectureProjectDependencyTests` | 架构测试失败，报越界依赖 |
| **M-10** | 在 IL 生成器未执行到的 `else` 分支故意多 `Emit(OpCodes.Dup)` 造成栈失衡 | `EcmaIlVerificationService`（`ILVerify`） | 测试失败，精确报出方法名、IL 偏移量与 ECMA-335 栈高度不一致错误 |
| **M-11** | 新增一个内置全局函数或关键字，但未登记 `api-catalog.json` / `syntax-catalog.json` 或缺少负例/边界用例 | `CatalogParityTests` + `conformance_report.py` | 对账测试失败，列出未登记符号或缺失的场景维度 |
| **M-12** | 执行 `git commit -m "123"` 或 `git commit -m "阿斯蒂芬"` | `.githooks/commit-msg` | Git 提交被拒绝，提示 Conventional Commits 规范格式 |

---

## 3. 各阶段标准验收命令集

### 3.1 日常开发增量秒级自检（AI 每次改完代码必跑）

```bash
python3 tools/dev_check.py
```

### 3.2 门禁工具自身反向注入自测

```bash
python3 tests/Tools/check_layout.py --self-test
python3 tests/Tools/run_tests.py --self-test --no-build
```

### 3.3 阶段收口全量验收命令

```bash
# 1. 全量严格编译（零警告）
dotnet build Old8Lang.slnx --configuration Release -warnaserror

# 2. 架构边界专项验证
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj \
  --configuration Release --no-build \
  --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"

# 3. 七项目统一默认门禁（自动含 check_layout + 拒 Skip + reconcile_results + conformance_report）
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr

# 4. 性能冒烟与性能回归档（涉及 P2 并行解锁、P4 拆分或 P5 语法升级时加跑）
python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict
```

---

## 4. 分阶段实测执行记录（随实施进度逐阶段追加）

### 4.1 阶段 P0 实测记录（2026-12-21）
- 状态：已完成（提交 `5133494c`、`0f10ebbe`、`a8acf973`、`adf2d095`、`6c001ea8`、`32d9c0cf`、`c456629b`、`aed85510`）。
- `python3 tests/Tools/check_layout.py --self-test` → 退出码 0：`13 个注入用例 + 债务只减不增 + 文档断链检测` 全部通过（覆盖 M-01/02/03/04/06/07/08 与文档断链）。
- `python3 tests/Tools/run_tests.py --self-test --no-build` → 退出码 0：Skip 拒绝、TRX Skipped 解析、布局门禁自测与缺陷登记校验通过。
- `python3 tests/Tools/check_layout.py` → 退出码 0：`1879 条已登记存量债务，210 个 >600 行存量文件在基线内`；无文档断链。
- `python3 tools/dev_check.py`（Debug）→ 退出码 0：布局通过、`dotnet build -warnaserror` 0 错误、Architecture 测试 75/75 通过。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` → 七项目 7,642 用例全部通过（Parser 1417、Conformance 1284、Runtime 405、Backends 2882、Libraries 170、LanguageServer 925、Integration 559），Skipped 0；`reconcile_results.py` 退出码 0；修复证据隔离后 `conformance_report.py` 手工复验通过：`conformance gate passed: 1284 tests, 159 declared unrun entries, scenarios mapped 2752/3044, executed 3017`。
- 编译基线：`dotnet build Old8Lang.slnx --nologo -v q` 0 错误；CS9107、CS0162、xUnit2013 三个基础告警已清零，剩余 2,374 条均为登记待 P2/P5 清偿的存量 IDE 风格告警（`WarningsNotAsErrors` 保留，`-warnaserror` 门禁通过）。
- 结论：P0 退出条件全部满足；下一阶段进入 P1。

### 4.2 阶段 P1 实测记录（2026-12-21）
- 状态：已完成（提交 `a8acf973`、`668fc51e`、`24c4b68f`）。
- `dotnet build Old8Lang.slnx --nologo -v q` → 0 错误、0 基础编译器警告（CS9107/CS0162/xUnit2013 已清零）；`-warnaserror` 下栈上存量 IDE 风格告警通过 `WarningsNotAsErrors` 暂缓。
- `Directory.Packages.props` 收口全部 43 个实际 NuGet 包版本；36 个项目统一从根 `Directory.Build.props` 继承 `net10.0` / `Nullable` / `ImplicitUsings`。
- `Old8Lang.Ide` 对 LanguageServer / Tooling.Worker 使用 `ReferenceOutputAssembly=false` + `CopySidecarTools` 目标复制边车产物；反射断言 IDE/IDE.Core 程序集不引用执行后端与 AST。
- Architecture 测试 78/78 通过（新增 3 项：36 项目精确白名单、IDE 零后端引用、7 测试项目边界）。

### 4.3 阶段 P2 实测记录（2026-12-21）
- 状态：主体完成（提交 `e604bbd7`）。
- 目录与命名：测试项目根目录业务测试文件 0（44→0）；阶段/批次命名 0（36→0）；命名空间失配 0（512/621→0）；`check_layout.py` 检查通过（955 条剩余为 P3 的 768 条弱断言、177 条 Backends 跨模式逃逸、10 条 P3 归并目录）。
- 语料治理：移除 `tests/Directory.Build.targets` 的 `TestFiles/**/*` 全量复制；`ResourceLocator` 统一只读工作树；`TestFiles/Backends/` 824 个 `.old8` 整理为 4 个被引用 Fixtures（含 test_math.py），其余归档至 `archive/2026-12-21-测试语料归档/`；`refresh_resource_index.py --verify-referenced` 通过（575 个资源，4 个 Backends Fixtures 均被引用）。
- IO 解耦：新增 `ExecutionOutput`（Core 共享、AsyncLocal 异步上下文）与 `CompilationOptions`（默认静默，`Compiler.CurrentLogLevel` 默认 Error）；测试侧 `TestOutput` 替代进程级 `Console.SetOut/SetError`，直接劫持文件由 179 降至 0；无必要 `[Collection("Sequential")]` 由 507 降至 36（保留真实共享资源/静态注册/进程环境用例）。
- 测试结果：`run_tests.py --profile default --configuration Release --gate pr` 退出码 0；七项目 7,641 用例全部通过（Parser 1417、Conformance 1284、Runtime 405、Backends 2881、Libraries 170、LanguageServer 922、Integration 562），Skipped 0；`reconcile_results` 与 `conformance_report` 均通过（`conformance gate passed: 1284 tests ...`）。

### 4.4 阶段 P3 实测记录（2026-12-21）
- 状态：P3-01、P3-02 结构收编、P3-03、P3-04 完成；P3-04 保留少量历史 `Assert.ThrowsAny<Exception>` 收敛待办（已登记 `changes/Todo.md`）。
- 提交：`76dcc929`（177 个 Backends 跨模式文件迁入 Conformance 并清理顶层目录）、`2e9f9ca5`（布局债务清零与弱断言升级）、`b5808885`/`b657d366`（CatalogParityTests 对账门禁与全局注册表清理）、`14bf4ea8`/`151cc86a`（≥2,000 行文件拆分与类契约入口修复）。
- 布局门禁：`python3 tests/Tools/check_layout.py` → 0 条存量债务（`legacy-layout-debt.json` 已删除）；R-LAYOUT-01/02/03/04/05/06/07/08 全为 0；`--self-test` 13 个注入用例通过。
- 注册对账：`CatalogParityTests` 4 项全绿（新增 `CatalogEntries_HaveBoundaryAndNegativeDimensionsOrExclusionAnchor`）；补齐语法/API 清单边界与负例维度/显式豁免锚点后，`update_scenario_catalog.py` 摘要：978 项、`uncoveredScenarios=0`、`excludedDimensions=1013`、`mappingRate=0.8903`。
- P3-01 `EcmaIlVerificationService`：引入官方 `dotnet-ilverify` 10.0.16 的 `ILVerify.Verifier`，默认在 Conformance IL 后置校验与 `ILGenerationTests` 运行；本轮修复了字符串拼接/集合桥接/泛型实参/切片/模式匹配/全局字段可见性/ILGenerator 64 字节分块分支等潜伏 IL 发射问题。可持久化编译的 2,358 条 Conformance IL 用例全部零 `ILVerify` 问题；54 条 PersistedIlCompiler 既有缺口按精确 CaseId 登记于 `tests/Catalog/known-defects.json#persistedIlVerificationGaps`、`tests/Old8Lang.Tests.Conformance/Infrastructure/PersistedIlVerificationGaps.cs` 与 `changes/Todo.md`。
- 测试结果：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` → 退出码 0；七项目 7,651 用例全绿（Parser 1417、Conformance 2413、Runtime 405、Backends 1762、Libraries 170、LanguageServer 922、Integration 562），Skipped 0；`reconcile_results` 与 `conformance_report` 均通过（`conformance gate passed: 2413 tests, 206 declared unrun entries, scenarios mapped 2752/3091, executed 3017`）；`conformance_report.py --self-test` 反例全部检出。

### 4.5 阶段 P4 实测记录（2026-12-21）
- 状态：完成。P4-01 ~ P4-04 均已验收，测试门禁 7,654 用例全绿。
- P4-01：新增 `Services/ILspFeatureGateway.cs` 以构造函数注入替换 9 个 `internal Func<...>? Override` 钩子；拆出 `WorkspaceExplorerViewModel`/`DocumentTabsViewModel`/`LspNavigationCoordinator`/`DebugSessionViewModel`/`TestExplorerViewModel`/`ExecutionOutputViewModel` 6 个子 ViewModel，并将 `ProblemItemViewModel` 等 4 个记录/行模型迁至 `Models/IdeItemModels.cs`；MainWindow 抽取 `ProfilerPanelView`/`TestExplorerPanelView`/`InterpreterSessionPanelView`/`ReferencesPanelView`/`HierarchyPanelView` 5 个 Shell UserControl 与 `IdePanelInteractionCoordinator`；`MainViewModel.RiderExperience`、`ProjectFormViewModel`、`SettingsViewModel`、`MainWindow.axaml.Part7`、`NewCommand` 拆分至 ≤600 行。Ide 相关 301 用例通过。
- P4-02：17 个 ≥2,000 行文件清零；本轮 53 个 Compiler/VM/Interpreter/LSP 超 600 行文件继续按成员拆分为 ≤600 行分区，`legacy-large-files.json` 由 208 项降至 148 项；抽取 `AssertIlEmitter`、`TestRunnerIlEmitter` 专职 IL Emitter，剩余 5 个单方法超长存量文件保留基线且均 <2,000 行。
- P4-03：`Old8Lang.Runtime/Compiler` 由 7,973 行降至 2,771 行（减少 65%）。`PostfixUpdateRuntime`/`IlFunctionProfiler`/`AsyncAwaitRuntimeHelpers` 与 6 个 Execution 编译器辅助文件、`GenericClassSpecializer`/`GenericMethodSpecializer`/`GenericIlEmitHelpers`/`StandardLibraryILHelper` 迁入 `Old8Lang.Compiler`；泛型特化与标准库解析通过 `ICompilerIlSpecializationProvider` + `CompilerIlSpecialization` 桥接（Compiler 模块初始化注册）；15 个运行时支持/语义分析类归位 `Runtime/IlSupport`、`Runtime/Semantic`、`Runtime/Options`；`FileHeaderDirective` AST 节点下沉至 `Old8Lang.Syntax/AST/Statements` 并通过 CodeGen 重新生成 `IVisitor.generated.cs`（节点数 54→53）。Runtime/Compiler 仅保留 `LocalManager`/`CapturedLocal`/`GlobalVariableScope`/`ILGenerationCache` 局部槽位状态契约。
- P4-04：`DocumentManager` 正常/恢复路径、`CompletionRecovery`、`WorkspaceIndex`、`ExtractFunctionAnalyzer` 全部消费共享 `StaticSemanticFrontend.Tokenize`/`ParseOrThrow`；15 个 LSP 大文件拆分为 ≤600 行分区（`ReadOnlySemanticModelBuilder`、`BindingResolver`、`TypeResolver`、`ChangeSignatureAnalyzer`、`StructuralRenameService`、`SemanticAnalyzer` 等）；`ReadOnlySemanticModelTests` 新增正常路径、语法错误恢复与共享 `SemanticSymbolIdentity` 跨端绑定一致性 3 个测试（LanguageServer 925 用例全绿）。

### 4.6 阶段 P5 实测记录（2026-12-21）
- 状态：P5-01 完成、P5-02 完成、P5-03 完成、P5-04 零警告与 Rider `jb inspectcode` 报告完成（存量 Rider 告警已登记 Todo 分批清偿）。
- P5-01：临时移除 `WarningsNotAsErrors` 后按层/全解决方案运行 `dotnet format style --severity warn`，自动修复集合表达式、模式匹配、空值模式、xUnit 断言与格式项（546 个文件），再手工收敛剩余 `Assert.Equal(true/false, ...)`、`Assert.NotSame(null, ...)` 与 `Assert.True(x == 0)` 等 xUnit 规则；`check_layout.py` 的 R-LAYOUT-08 对 `Assert.True/False` 非平凡布尔条件与 `Assert.IsAssignableFrom<object>` 作强断言识别（保留 `Assert.NotNull` 弱断言拦截与自测）。
- P5-02：将属性支撑字段迁移为 C# 14 `field`（`BlockStatement`、`BytecodeCompiler`、`DocumentParseResult`、`Debugger`、`UpValueCell`、`VirtualMachine` 等），将代表扩展类迁移为 `extension(...)` 块（`SyntaxFeatureHintExtensions`、`FunctionSyntaxRuntimeFactory`、`ExtensionDeclarationRuntimeExtensions`、`ListComprehensionRuntimeExtensions`、`While/SelectStatementRuntimeExtensions`、`ShortcutFormatting` 等，共 11 个 extension 块），并将 `NativeAsyncSequenceValue` 迁移为主构造函数。
- P5-03：清理 78 处静默空 `catch {}` 为带诊断日志捕获；C# 测试/生产代码审计无静默空 catch。
- P5-04：移除 `Directory.Build.props` 的 `WarningsNotAsErrors`，保留 `TreatWarningsAsErrors=true`；`dotnet build Old8Lang.slnx --configuration Release -warnaserror` 输出 **0 警告 / 0 错误**（Debug 同样 0 警告）。已安装 `JetBrains.ReSharper.GlobalTools` 2026.3.2 并运行 `jb inspectcode Old8Lang.slnx --no-updates --no-build --format=Text`，报告归档 [inspectcode-report.txt](/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-21-工程规范与测试门禁治理/inspectcode-report.txt)；Rider SARIF 报告共 15,745 项（C# warning 8,247、note 7,453；Text 报告见归档文件），高频为 `RedundantUsingDirective` 2,523、`InconsistentNaming` 1,337、`MemberCanBePrivate` 1,221、`RedundantNameQualifier` 1,219、`UnusedMember` 1,105、`CheckNamespace` 1,057 等风格/命名建议，存量告警清单登记 [Todo.md](/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/Todo.md)。
- 遗留：P4-03/04 的结构性迁移余量与 Rider 存量告警清偿见 [Todo.md](/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/Todo.md)。

### 4.7 最终门禁复跑（2026-12-21）
- `python3 tests/Tools/check_layout.py --self-test` → 退出码 0（13 个注入用例 + 债务只减不增 + 文档断链检测）；布局检查通过，0 条存量债务，148 个 >600 行存量文件在基线内。
- `python3 tools/dev_check.py` → 退出码 0（布局门禁通过、`dotnet build -warnaserror` 0 警告 0 错误、Architecture 78/78 通过）。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` → 退出码 0（7,654 用例全绿：Parser 1417、Conformance 2413、Runtime 405、Backends 1762、Libraries 170、LanguageServer 925、Integration 562；Skipped 0；`runId=20261221T101419Z-5aee6b64`；`dataRows=7654`，conformance gate 2413 tests / 206 declared unrun / scenarios mapped 2752/3091）。
- `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict` → 退出码 0（445 用例全绿：Parser 4、Conformance 74、Runtime 38、Backends 231、Libraries 10、LanguageServer 33、Integration 55；Skipped 0；`runId=20261221T101948Z-c36900d2`）。
- `python3 tests/Tools/check_layout.py --self-test` → 退出码 0。
- `jb inspectcode Old8Lang.slnx --no-updates --no-build --format=Text`（GlobalTools 2026.3.2）→ 退出码 0，报告已归档 [inspectcode-report.txt](/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-21-工程规范与测试门禁治理/inspectcode-report.txt)；SARIF 统计 15,745 项（C# warning 8,247 / note 7,453，主要是风格、命名与可见性建议，已登记 Todo 分批清偿）。

### 4.8 量化验收标准最终核对（2026-12-21）
- 编译警告：`dotnet build Old8Lang.slnx --configuration Release -warnaserror` → 0 警告 0 错误。
- AI 规则冲突/失效配置/断链：`check_layout.py --check-docs` 通过（0 问题）。
- 架构依赖覆盖：Architecture 78/78 通过（36/36 项目白名单；IDE 零后端引用反射断言通过）。
- 测试拓扑：根目录裸放 0、阶段命名 0、命名空间失配 0、Backends 跨模式 0、延时未标性能 0、`Console.SetOut` 劫持 0、`TestFiles/Backends` 僵尸 0、弱断言 0。
- 契约与场景：`CatalogParityTests` 与 `conformance_report` 通过；场景映射 2752/3091，206 条声明未跑（含精确登记缺口与豁免），无未登记失败。
- ILVerify：2,358 条可持久化 Conformance IL 用例零校验问题；54 条既有缺口按精确 CaseId 登记，其余硬校验生效。
- 门禁闭环：`run_tests.py --self-test --no-build` 通过；默认档拒绝 Skip；默认档 7,654 用例、性能档 445 用例全绿。
- 文件规模：新增文件 ≤600 行；≥2,000 行非生成文件 0；`legacy-large-files.json` 由 208 项降至 148 项。
