# Old8Lang 工程规范、AI 协作效能与测试门禁系统治理方案 — 分阶段实施计划（Plan）

[需求与验收规约](spec.md) · [架构设计](design.md) · [任务清单](task.md) · [测试与门禁验收](test.md)

---

## 1. 总体推进策略

遵循**“先立门禁止血 → 再锁架构边界 → 继而归位测试拓扑与解耦并行度 → 补强真实 IL 校验与五维边界用例 → 最后分批拆分上帝文件与升级存量 C# 14 代码”**的顺序，划分为 **6 个独立可交付、可回滚的阶段（P0 ~ P5）**。

```text
P0 止血硬门禁与 AI 规则源统一（0 业务行为改动，立即拦截新增劣化）
 ├──► P1 36 项目架构依赖锁死 + 中央包管理 + 既有编译警告清零
 └──► P2 测试目录归位 + .old8 僵尸语料治理 + 实例级 IO 解耦（释放并行测试）
        └──► P3 164 个逃逸跨模式测试收编 + 真实 ECMA-335 ILVerify + 五维边界/负例补强
               ├──► P4 巨型“上帝文件”职责拆分（< 800 行）+ Runtime 瘦身与语义前端收敛
               └──► P5 存量代码 C# 14 / Rider 规范分批自动化升级 + 全量 WarningsAsErrors 收口
```

**原子提交铁律**：
- 严禁跨阶段大杂烩提交；每个子任务（`task.md` 中的单条任务）独立成一个符合 Conventional Commits 的原子提交（如 `chore(gate): ...`、`test(conformance): ...`、`refactor(ide): ...`）。
- 任一批次推进中若发现既有语言运行时 Bug，不顺手混入重构提交：单点明确回归走独立 `fix(<backend>): ...` 提交，复杂问题登记 `tests/Catalog/known-defects.json` 与 `changes/Todo.md`。

---

## 2. 六阶段详细计划

### 阶段 P0：AI 规则源统一、止血硬门禁与秒级自检通道

- **目标**：不改动任何语言运行时逻辑，第一时间切断 AI 继续生成违规测试与非规范 C# 代码的路径，打通本地与 CI 门禁闭环。
- **核心工作**：
  1. 清理误导源：删除根目录 `visitor-codegen-absolute.json`；重写 `.agents/rules/project_rules.md` 为指向 `AGENTS.md` 的极简指针；更新 `AGENTS.md`、`Docs/TESTING_GUIDE.md`、`Docs/DEVELOPMENT_WORKFLOW.md`、`.agents/skills/old8lang-dev/SKILL.md`（修复失效 `changes/` 链接、补齐 36 项目表、接入 `modern-csharp` C# 14 规范、废除往 `TestFiles/Backends/` 散放孤立 `.old8` 的旧规）；新增 `.rgignore` 隔离数 MB 生成清单的搜索噪音，并清理本地历史构建垃圾目录。
  2. 落地根 `.editorconfig` 与升级根 `Directory.Build.props`：锁定 `LangVersion=14`、`AnalysisLevel=10.0-recommended`、`EnforceCodeStyleInBuild=true`、`xUnit1004=error`（编译期封死 `Skip`），对存量待格式化规则先设 `warning`、已达标规则直接设 `error`。
  3. 升级 `tests/Tools/check_layout.py` v2 与 `tests/Catalog/file-layout.json`：归档一次性历史迁移表 `migration-map.json`/`dedup-map.json` 至 `archive/`；上线 R-LAYOUT-01 ~ R-LAYOUT-09 九条静态检查规则，生成存量债务快照 `legacy-layout-debt.json` 与 `legacy-large-files.json`（严格“只减不增”，新增违例立即退出码 2）。
  4. 升级 `tests/Tools/run_tests.py` v2 与 GitHub Actions（`conformance-gate.yml`、`ci-cd.yml`）：串联前置 `check_layout.py`、拒绝 `Skipped > 0`、后置 `reconcile_results.py` + `conformance_report.py`。
  5. 新增 `tools/dev_check.py`（`< 15s` 快速门禁）与 `.githooks/{pre-commit,commit-msg}`。
- **前置依赖**：无（可直接基于基线 `4825c801` 启动）。
- **退出门禁（Exit Gate）**：
  - `python3 tools/dev_check.py` 退出码 0；
  - `test.md` 中定义的门禁反向注入自测（`--self-test`）全部拦截成功；
  - `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 退出码 0。
- **回滚点**：纯配置、文档与脚本变更，可按提交完整回退，零运行时风险。

---

### 阶段 P1：全仓 36 项目架构边界锁死、中央包管理与编译警告清零

- **目标**：消除当前编译警告，统一 NuGet 包版本管理，物理切断 `Old8Lang.Ide` 对后端与 AST 的编译期传递引用，将全部 36 个项目纳入架构单测保护。
- **核心工作**：
  1. 修复现有 3 处编译警告：`StatementParser.Main.cs`（`CS9107` 主构造函数重复捕获）、`CompilerVisitor.ExpressionsAndValues.cs`（`CS0162` 不可达代码）、`DocumentFormattingHandlerTests.cs`（`xUnit2013`）。
  2. 引入根 `Directory.Packages.props`（Central Package Management），收口全部 38 个 NuGet 包版本，清理 36 个 `.csproj` 中重复的 `TargetFramework`/`Nullable`/`Version` 属性。
  3. 改造 `apps/Old8Lang.Ide/Old8Lang.Ide.csproj`：对 `Old8Lang.LanguageServer` 与 `Old8Lang.Tooling.Worker` 设置 `ReferenceOutputAssembly="false"` 并通过构建目标复制伴随进程可执行文件，彻底物理隔离后端程序集（若 IDE 内确有少量越界类型引用，同步迁至 `Old8Lang.Tooling.Protocol` 纯 DTO）。
  4. 扩展 `tests/Old8Lang.Tests.Integration/Architecture/ArchitectureProjectDependencyTests.cs`：建立 36/36 全项目依赖白名单矩阵断言 + IDE 运行时程序集零后端引用断言 + 7 个测试项目自身依赖边界断言。
- **前置依赖**：P0。
- **退出门禁（Exit Gate）**：
  - `dotnet build Old8Lang.slnx` 0 错误 0 基础编译器警告；
  - `Architecture` 测试套件 36/36 项目校验全绿；
  - `Old8Lang.Ide` 启动与集成测试（`Old8Lang.Tests.Integration`）全绿。
- **回滚点**：`Directory.Packages.props`、`Old8Lang.Ide.csproj` 与 `Architecture` 单测分三次独立提交，任一步异常可单点回退。

---

### 阶段 P2：测试目录归位、僵尸 `.old8` 语料清理与实例级 IO 解耦（释放并行测试）

- **目标**：让测试目录与命名空间 100% 清晰规范，砍掉 8,500+ 无效语料文件复制，消除 `Console.SetOut` 全局劫持，恢复多核并行测试执行。
- **核心工作**：
  1. 测试目录与命名空间归位：
     - 将 `Old8Lang.Tests.Integration` 根目录平铺的 39 个测试类分别迁入 `Ide/`、`Protocol/`、`Gui/`，同时归位 `Backends`、`LanguageServer` 根目录散落的 5 个测试类（清零 44 个根目录测试文件）；
     - 重命名 36 个 `Stage2`/`Stage4`/`S3`~`S9`/`Batch*` 文件与目录为对应的语法/语义领域名称，合并 `Error`/`Exceptions`、`ErrorHandling`/`Exception` 重复目录；
     - 批量修正 512 个测试文件的 `namespace` 以精确匹配 `Old8Lang.Tests.<Project>.<SubDir>`，同步将 `.editorconfig` 中 `[tests/**/*.cs]` 的 `IDE0130` 升级为 **`error`**；
     - 为 67 个含 `Sleep`/`Delay`/`Stopwatch` 的测试补齐 `Performance`/`PerformanceSmoke` Trait（或改写为无 `Sleep` 的 `TaskCompletionSource`/`CompletionSignal` 确定性同步）。
  2. `.old8` 语料与复制规则瘦身：
     - 移除 `tests/Directory.Build.targets` 中对 `TestFiles/**/*` 的全量 `CopyToOutputDirectory`，统一走 `ResourceLocator` 工作树只读直连（需写操作的测试复制到 `TemporaryDirectory`）；
     - 审计 `TestFiles/Backends/` 下的 824 个 `.old8` 文件：9 个被引用的保留在 `Backends/Fixtures/`，具备独立多文件价值的迁入 `TestFiles/Conformance/manifest.json`，其余已被 xUnit 覆盖的历史重复脚本归档清理，刷新 `resource-index.json`。
  3. 实例级输出流与编译选项解耦：
     - 在 `Old8Lang.Runtime` / `Interpreter` / `Compiler` / `VirtualMachine` 支持实例级 `TextWriter Output` 与不可变 `CompilationOptions`（默认不向 stdout 混入 `[编译信息]`）；
     - 替换测试中的 `Console.SetOut` 劫持为实例级 `StringWriter`，剥离无共享进程状态测试上的 `[Collection("Sequential")]`（从 507 个降至 `< 40` 个），同步从 `legacy-layout-debt.json` 删减对应债务项。
- **前置依赖**：P0、P1。
- **退出门禁（Exit Gate）**：
  - `IDE0130` 在 `tests/` 下全量 `error` 且构建 0 报错；
  - `root_level_tests == 0`、`stage_named == 0`、`sleep_no_perf == 0`、`TestFiles/Backends` 僵尸未引用文件 `== 0`；
  - 七项目默认档并行执行无竞态抖动（连续跑 2 轮 `run_tests.py --profile default --gate pr` 100% 一致通过）。
- **回滚点**：目录迁移、Build.targets 零拷贝改造、实例级 `Output` 解耦分独立子批次提交；若某个测试类去 `[Collection("Sequential")]` 后暴露隐藏静态共享状态，可先单独归入专用命名 `[Collection("...")]` 并登记修复。

---

### 阶段 P3：164 个逃逸跨模式测试收编、真实 `ILVerify` 接入与“五维边界/负例”补强

- **目标**：彻底理顺 `Conformance` 与 `Backends` 职责，消灭弱断言和硬编码放行的跨模式不一致，上线真实 ECMA-335 IL 验证与注册完整性对账门禁。
- **核心工作**：
  1. 接入真实 `EcmaIlVerificationService`（`PersistedAssemblyBuilder` + `Microsoft.DotNet.ILVerify`）：
     - 先在 `Old8Lang.Tests.Backends/Compiler/Unit/ILGenerationTests.cs` 上线验证并替换原有的 `Assert.NotNull(compiledAction)`；
     - 再接入 `ConformanceHarness` 的 IL 模式后置检查；对暴露出的潜伏未覆盖分支 IL 栈缺陷，逐个修复或登记至 `known-defects.json`（配精确指纹与 Todo 追踪）。
  2. 分批收编 `Old8Lang.Tests.Backends` 中的 164 个三模式测试文件：
     - 按领域分 5 小批（异步与生成器 → 类/接口/继承/Mixin → 模块与导入 → 异常/资源/控制流 → 集合/联合类型/表达式）迁入 `Old8Lang.Tests.Conformance/Language/` 或 `Api/`，改用 `ConformanceCase` + `ConformanceHarness.Verify`；
     - 清理被测试私自写死的三模式差异（如 `AsyncForDestructuringCrossModeTests` 中 VM 错误码不一致），统一行为或纳入 `known-defects.json`；
     - 全部收编完毕后，删除 `legacy-layout-debt.json` 中 R-LAYOUT-05 豁免，彻底锁死 `Backends` 禁止跨模式测试。
  3. 上线 `CatalogParityTests`（反射对账）与“五维测试契约”补强：
     - 反射校验全部全局函数、实例方法、词法关键字均已登记 `api-catalog.json` / `syntax-catalog.json`；
     - 改造 549 个弱断言方法（补齐精确输出值、`ObservedGlobals`、显式 AST 节点属性/`SourcePosition` 断言）；
     - 针对 `scenario-catalog.json` 中缺负例的 29 项、缺边界的 130 项，以及“单用例挂多 `ScenarioIds`”的条目，用 `[Theory]` / 独立 `ConformanceCase` 补齐空值、极值、越界、中途退出清理及精确 `ExpectError(stage, errorCode, line)` 负例，刷新 `scenario-catalog.json`。
- **前置依赖**：P2（依赖实例级 IO 解耦与清晰目录结构）。
- **退出门禁（Exit Gate）**：
  - `legacy-layout-debt.json` 清零并删除（`check_layout.py` 零豁免全绿）；
  - `CatalogParityTests`、真实 `ILVerify`、`conformance_report.py --self-test` 全绿；
  - `run_tests.py --profile default --configuration Release --gate pr` 全绿。
- **回滚点**：5 个跨模式收编子批次及 `ILVerify` 开关各自独立提交，互不阻塞。

---

### 阶段 P4：巨型“上帝文件”职责拆分（`< 800` 行）与 `Old8Lang.Runtime` 瘦身收敛

- **目标**：消除超过 AI 单次阅读窗口的数千行大文件，减轻 `Old8Lang.Runtime` 耦合体积，收敛重复的语义分析流水线。
- **核心工作**：
  1. 拆分 IDE 超大文件：
     - 将 `MainViewModel.cs`（6,669 行）拆分为 6 个领域子 ViewModel + `ILspFeatureGateway` 接口注入（移除 9 个 `internal Func<>? Override`），独立视图数据模型至 `Models/`；
     - 将 `MainWindow.axaml.cs`（6,182 行）按功能区拆分为独立 `UserControl` 与快捷键/编辑器交互协调器。
  2. 拆分编译器、VM 与解释器超大文件（清零全部 ≥ 2,000 行文件，持续压降 ≥ 800 行文件）：
     - 拆分 `DotOperatorILHelper.cs`（5,424 行）、`CompilerVisitor.Statements*.cs`（8,458 行）、`CompilerVisitor.ExpressionsAndValues.cs`（4,348 行）、`BytecodeCompiler.cs`（4,058 行）、`CompiledFunctionCompiler.cs`（3,685 行）、`VirtualMachine.Core.cs`（2,429 行）等为高内聚专职 Emitter / Handler 类。
  3. `Old8Lang.Runtime` 减负与语义前端收敛：
     - 将 `Old8Lang.Runtime/Compiler/`（如 2,293 行的 `LocalManager.cs`）具体实现上移回 `Old8Lang.Compiler`（`Runtime` 仅留最小接口）；
     - 推进剩余纯语法 AST 节点从 `Old8Lang.Runtime/AST` 下沉至 `Old8Lang.Syntax/AST`，统一 `IVisitor` 生成；
     - 让 `Old8Lang.LanguageServer` 逐步复用 `Old8Lang.Runtime/Semantic/StaticSemanticFrontend` 的统一符号/作用域绑定结果，减少多套语义分析维护面。
- **前置依赖**：P1（架构边界保护）、P3（高强度测试与真实 `ILVerify` 安全网就绪后再拆编译器核心大文件，风险最低）。
- **退出门禁（Exit Gate）**：
  - 全仓 ≥ 2,000 行的非生成 `.cs` 文件数量 `== 0`；`legacy-large-files.json` 基线大幅缩减；
  - `Old8Lang.Runtime` 代码量显著下降且 `Architecture` 测试 + 全量七项目测试 100% 通过。
- **回滚点**：每拆分一个大文件或迁移一组 `Runtime` 类型即独立跑过门禁并独立提交，零跨模块缠绕。

---

### 阶段 P5：存量代码 C# 14 与 Rider 最佳实践分批升级及 `WarningsAsErrors` 全量收口

- **目标**：消化存量代码技术债，实现全仓 C# 14 现代化与 Rider 检查高标准对齐，最终将全部代码风格与质量规则焊死为编译错误（`WarningsAsErrors`）。
- **核心工作**：
  1. **自动化无损批处理（按分层逐批提交：`Core/Syntax` → `Runtime` → `Backends` → `Hosting/Modules/Libs` → `LanguageServer/Ide/Apps` → `Tests`）**：
     - 使用 `dotnet format style` / Rider Cleanup 自动升级集合表达式 `[]`（`IDE0300`~`IDE0305`）、空值模式匹配 `is null` / `is not null`（`IDE0041`）、只读字段 `readonly`（`IDE0044`）、模式匹配简化与冗余 `using` 清理。
  2. **C# 14 专属语法结构化升级**：
     - 将手写可变 `_backingField` 的校验/惰性加载/通知属性升级为 **C# 14 `field` 关键字**（Avalonia IDE ViewModel 同步升级为 CommunityToolkit.Mvvm C# 14 `partial` 属性）；
     - 将纯依赖注入且无 `CS9107` 基类重复捕获风险的服务/处理器升级为**主构造函数**；
     - 将面向同一接收者类型的多成员静态扩展类整理为 **C# 14 `extension(...)` 扩展块**。
  3. **异常吞没审计与全量门禁封顶**：
     - 逐一审计并清理全仓 239 处静默空 `catch {}`（改为捕获精确异常类型、记录诊断或显式返回 `Result`/错误模型）；
     - 在根 `Directory.Build.props` 与 `.editorconfig` 将全部目标代码风格与分析器规则升级为 `error`（开启全局 `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`，仅对第三方生成代码保留精确抑制）；
     - 运行 `jb inspectcode Old8Lang.slnx` 完成全解决方案 Rider 静态检查验收。
- **前置依赖**：P0 ~ P4（在大文件拆分与测试重构完成后再做全仓格式化，避免无谓的合并冲突）。
- **退出门禁（Exit Gate）**：
  - `dotnet build Old8Lang.slnx -warnaserror` 0 错误 0 警告；
  - `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 与 `--profile performance` 全绿；
  - `spec.md` 第 4 节全部 17 项量化验收指标 100% 达成。
- **回滚点**：按程序集分层逐个提交，任一程序集出现分析器边界问题可独立回滚调整。
