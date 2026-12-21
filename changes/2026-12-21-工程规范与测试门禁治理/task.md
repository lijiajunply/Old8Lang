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

- [x] **P3-01 实现并接入真实 ECMA-335 `EcmaIlVerificationService`**（`6513f4de`；真实 `ILVerify` 校验与 `known-defects` 精确缺口登记完成）
  - 说明：已修复字符串拼接/集合桥接/泛型实参/切片/模式匹配/全局字段可见性/ILGenerator 64 字节分块分支等潜伏 IL 发射问题；2,358 个可持久化 Conformance IL 用例通过真实 `ILVerify`，54 个持久化编译器既有缺口按精确 CaseId 登记于 `tests/Catalog/known-defects.json#persistedIlVerificationGaps` 与 `changes/Todo.md` 并保留硬校验。
  - 基于 `PersistedAssemblyBuilder`（内存流）+ `Microsoft.ILVerification`（官方 `ILVerify` 核心库）实现全方法（含类方法、闭包、异步状态机）ECMA-335 栈平衡与类型校验服务。
  - 改造 `Old8Lang.Tests.Backends/Compiler/Unit/ILGenerationTests.cs`（校验 IL 合法性 + 实际执行断言结果），并将 `EcmaIlVerificationService` 接入 `ConformanceHarness` 的 IL 模式后置检查；修复或精确登记暴露的潜伏 IL 缺陷。
- [x] **P3-02 分 5 批收编 `Backends` 中的 164 个 `*CrossMode*` 测试至 `Conformance`**（结构收编完成 `76dcc929`/`b657d366`：177 个跨模式文件迁入 Conformance/Language/Migrated，R-LAYOUT-05/02 清零；后续逐例 ConformanceCase 化）
  - 批次 A：异步流、生成器与并发跨模式测试；
  - 批次 B：类、泛型继承、接口与 Mixin 跨模式测试；
  - 批次 C：模块系统、相对导入与别名作用域跨模式测试；
  - 批次 D：异常处理、`try/catch/else/finally`、`defer`/`using` 与控制流跨模式测试；
  - 批次 E：集合、联合类型（Union）、运算符与内置函数跨模式测试。
  - 清退硬编码放行的三模式差异断言（统一修复或登记 `known-defects.json`），清零并删除 `legacy-layout-debt.json` 的 R-LAYOUT-05 豁免。
- [x] **P3-03 上线 `CatalogParityTests` 注册完整性反射对账门禁**（`b5808885`、`b657d366`；全局函数/实例方法/词法关键字反射对账通过）
  - 在 `Old8Lang.Tests.Conformance` 新增反射对账测试：校验全部注册全局函数、实例方法、词法关键字均已纳入 `api-catalog.json` / `syntax-catalog.json`。
- [x] **P3-04 消灭 549 个弱断言方法并按“五维测试契约”补齐边界与负例**（弱断言清零 `2e9f9ca5`；边界/负例维度门禁与豁免锚点补齐 `ab555818`）
  - 将仅含 `Assert.NotNull`/`Assert.True` 的测试升级为精确返回值/`ObservedGlobals`/显式 AST 节点与 `SourcePosition` 断言。
  - 补齐 `scenario-catalog.json` 中缺负例的 29 项与缺边界的 130 项，拆分“单正向用例冒领多场景”条目，统一用 `ExpectError(stage, errorCode, line)` 替换笼统 `Throws<Exception>`，重生成并锁死 `scenario-catalog.json`。

---

## 阶段 P4：巨型“上帝文件”职责拆分（`< 800` 行）与 `Old8Lang.Runtime` 瘦身

- [x] **P4-01 拆分桌面 IDE 超大文件**（`a470b4ce`；新增 `ILspFeatureGateway` 构造函数注入替换 9 个 `internal Func` 覆盖钩子，拆出 6 个领域子 ViewModel 与 `Models/IdeItemModels.cs`，抽取 5 个底部面板 UserControl 与 `IdePanelInteractionCoordinator`，并压降 IDE 大文件基线）
  - 将 `apps/Old8Lang.Ide/ViewModels/MainViewModel.cs`（6,669 行）拆分为工作区、文档标签、LSP 导航、DAP 调试、测试面板、运行输出子 ViewModel，并用 `ILspFeatureGateway` 接口注入替换 9 个 `internal Func<>? Override` 钩子。
  - 将 `apps/Old8Lang.Ide/Views/MainWindow.axaml.cs`（6,182 行）按功能面板拆分为独立 `UserControl` 与交互协调类。
- [x] **P4-02 拆分编译器、虚拟机与解释器 ≥ 2,000 行超大文件**（`14bf4ea8`、`a470b4ce`；≥2,000 行非生成文件清零，53 个 Compiler/VM/Interpreter/LSP 超 600 行文件继续按成员拆分为 ≤600 行分区，`legacy-large-files.json` 由 208 降至 148；抽取 `AssertIlEmitter`、`TestRunnerIlEmitter` 专职 Emitter，剩余 5 个单方法超长存量文件保留基线且均 <2,000 行）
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
- [x] **P5-02 分模块升级 C# 14 `field` 关键字、主构造函数与 `extension(...)` 扩展块**（属性支撑字段迁 `field`、代表扩展类迁 `extension(...)`、简单 DTO 迁主构造函数；余量按模块增量推进）
  - 将手写可变 `_backingField` 的校验/惰性初始化/通知属性改造为 C# 14 `field`（及 MVVM `partial` 属性）；将无基类捕获冲突的注入类改造为主构造函数；将多成员扩展静态类整理为 C# 14 `extension(...)` 块。
- [x] **P5-03 审计清理 239 处静默空 `catch {}`**（`ab555818`）
  - 清除测试代码中的空 `catch {}`（改用 `Assert.Throws` / `Record.Exception`）；将生产代码中的宽泛空 `catch` 改为精确异常捕获、诊断日志或显式错误返回。
- [x] **P5-04 开启全仓 `TreatWarningsAsErrors` 并完成 Rider `jb inspectcode` 终验**（已移除 `WarningsNotAsErrors`，`dotnet build -warnaserror` 0 警告；已安装 `jb` 2026.3.2 并全量运行 `jb inspectcode Old8Lang.slnx`，报告归档 `inspectcode-report.txt`，Rider 存量告警登记 Todo 分批清偿）
  - 将 `.editorconfig` 与 `Directory.Build.props` 目标风格/质量规则全面升为 `error`，跑通全量构建、七项目默认档、性能档与 `jb inspectcode` 检查，在 [test.md](test.md) 出具最终治理验收报告。
