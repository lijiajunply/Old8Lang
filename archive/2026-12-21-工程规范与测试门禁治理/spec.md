# Old8Lang 工程规范、AI 协作效能与测试门禁系统治理方案 — 需求与验收规约（Spec）

2026-12-21 · 状态：方案制定（基线提交 `4825c801`） · [架构设计](design.md) · [分阶段计划](plan.md) · [任务清单](task.md) · [测试与门禁验收](test.md)

---

## 1. 背景与问题定义

随着 Old8Lang 演进至包含三执行后端（解释器、IL 编译器、字节码虚拟机）、语言服务器（LSP）、Avalonia 桌面 IDE、独立守护进程（Tooling Worker）及多领域扩展库的大型语言工程，当前仓库在基线提交 `4825c801` 下已达到 **36 个项目、2,326 个 C# 文件、616,249 行代码**。

在高密度 AI 辅助开发过程中，由于**缺少编译期代码风格约束、增量测试布局门禁存在盲区、部分规则文件过期冲突、核心程序集与单文件体量过大**，导致代码库与测试体系出现了系统性劣化。经全仓静态扫描与链路核查，确认存在以下 **15 项具体问题**（含用户识别的 5 大核心痛点与深度排查出的 10 项工程隐患）：

### 1.1 基线实测问题清单（Commit `4825c801`）

| 编号 | 维度 | 问题现象 | 基线实测数据与代表位置 |
|------|------|----------|------------------------|
| **P-01** | 测试结构 | AI 新增测试绕过七项目职责边界，将大量三模式共享行为测试塞入 `Old8Lang.Tests.Backends` | 迁移后新增 460+ 个测试文件中，**164 个** `Backends` 文件同时调用解释/IL/VM 三后端（如 `Backends/Async/AsyncForDestructuringCrossModeTests.cs`、`Backends/Stage4/Stage4UnionCrossModeTests.cs`），未走 `ConformanceHarness` 与场景清单 |
| **P-02** | 测试结构 | 测试文件直接平铺在测试项目根目录，或以临时开发阶段代号命名目录与类 | **44 个**测试文件裸放在项目根目录（其中 `Old8Lang.Tests.Integration` 根目录平铺 **39 个** `Ide*.cs`/协议测试，无视已有的 `Ide/`、`Gui/` 子目录）；**36 个**文件/目录带 `Stage2`、`Stage4`、`S3`~`S9`、`Batch10` 等阶段代号 |
| **P-03** | 测试结构 | 测试命名空间与项目/目录大规模失配，性能/延时测试漏标分类 Trait | 867 个测试文件（不含 `Shared`）中 **512 个** `namespace` 不匹配所属项目（495 个仍为旧 `Old8Lang.Tests.Compiler.*` 等）；**67 个**含 `Sleep`/`Task.Delay`/`Stopwatch` 的文件未标 `Performance` 或 `PerformanceSmoke` |
| **P-04** | 结构定义 | 新增子系统无测试归属定义，`.old8` 语料存在“双轨制”冲突与大量僵尸语料 | `Ide`、`Ide.Core`、`Tooling.Protocol`、`Tooling.Worker`、`GuiLib` 未在 `TESTING_GUIDE.md` 与 `test-projects.json` 定义测试落点；`TestFiles/Backends/` 下 **824 个 `.old8` 中有 815 个从未被 xUnit 执行**，却在每次构建时被复制到全部 7 个测试项目（7 × 1,216 ≈ 8,512 次文件复制）；`TestFiles/Parser/Syntax/` 被硬编码锁死为 140 个文件；多处文档指向已不存在的 `changes/2026-12-08-*` 路径 |
| **P-05** | 用例质量 | 弱断言泛滥、参数化边界不足、将跨模式不一致 Bug 硬编码为通过预期 | **549 个**测试方法仅含 `Assert.NotNull`/`True`/`False`（如 `ILGenerationTests` 编译后不执行委托、Parser 测试仅断言 `program.Total > 0`）；`[Fact]` 6,009 个 vs `[Theory]` 仅 233 个（3.7%）；`scenario-catalog.json` 929 项中 **130 项**缺边界场景、**29 项**缺负例，且存在单正向用例冒领多个 `ScenarioIds`；`AsyncForDestructuringCrossModeTests` 将 VM 与解释器/IL 不同的错误码直接硬编码放行 |
| **P-06** | 体系规模 | 核心程序集 `Old8Lang.Runtime` 过度膨胀，单文件“上帝类”超出 AI 读写上下文窗口 | `Old8Lang.Runtime` 单项目达 **140,747 LOC / 730 文件**（占生产代码 37%，仍滞留 83 个 AST 文件与 8,037 行 `Compiler/` 代码）；全仓 **116 个**非生成 C# 文件 ≥ 800 行（最高 `MainViewModel.cs` 6,669 行、`MainWindow.axaml.cs` 6,182 行、`DotOperatorILHelper.cs` 5,424 行）；仓库堆积大量历史构建与测试运行产物 |
| **P-07** | 代码规范 | 缺少 `.editorconfig` 与构建期代码风格分析，AI 未遵循 C# 14 与 Rider 最佳实践 | 全仓无手写 `.editorconfig`，`Old8Lang.slnx.DotSettings` 仅 4 行词条；根 `Directory.Build.props` 未开启 `LangVersion=14`、`AnalysisLevel` 与 `EnforceCodeStyleInBuild`；全仓 C# 14 `field` 仅 6 处（手写可变 `_field` 798 处）、`extension` 块仅 1 处（传统扩展方法 46 处）、旧集合初始化 1,316 处、近 7 天修改文件中 `== null`/`!= null` 达 1,003 处、全仓静默空 `catch {}` 239 处 |
| **P-08** | AI 规则源 | 存在严重过期的 AI 规则文件与废弃代码生成配置，误导 AI 生成旧架构代码 | `.agents/rules/project_rules.md` 仍指示“解释走 `Run`、IL 走 `GenerateIl`/`LoadIlValue`”（早已废弃删除）；根目录残留指向旧失效路径的 `visitor-codegen-absolute.json`；`AGENTS.md` 未接入 `modern-csharp` 技能规范，且项目表仍停留在 29 个项目 |
| **P-09** | 跨层同步 | “双处 AST + 半手写 Visitor + 四套语义分析”导致 AI 修改一处极易漏改其余链路 | AST 分裂在 `Syntax/AST`（93 文件，手写 `IVisitor.cs` 60 方法）与 `Runtime/AST`（83 文件，生成 `IVisitor.generated.cs` 54 方法）；同时并存 `TypeInferenceVisitor`、`StaticSemanticAnalyzer`、LSP `SemanticAnalyzer`/`SymbolTableBuilder`、Compiler `GlobalVariableAnalysis` 四套语义分析 |
| **P-10** | 检索效率 | 超大生成 JSON 文件混在常规源码检索路径中，污染 AI 搜索与 Token 预算 | `tests/TestFiles/resource-index.json`（4.66 MB）、`tests/Catalog/migration-map.json`（4.60 MB）、`scenario-catalog.json`（3.05 MB）、`api-catalog.json`（1.03 MB）合计逾 13 MB，全文检索极易撑爆上下文 |
| **P-11** | 状态隔离 | 编译器与运行时依赖进程级可变静态状态与 `Console.Out`，锁死测试并行度 | `Compiler` 的 `DebugOutputEnabled`/`CurrentLogLevel`（默认输出 `[编译信息]`）与 `RuntimeVisitors` 均为全局可变静态状态；**179 个**测试文件劫持 `Console.SetOut`，**507 / 867（58.5%）** 个测试文件被迫标记 `[Collection("Sequential")]` |
| **P-12** | 架构越界 | IDE 项目存在传递后端引用漏洞，且 78% 的解决方案项目未被架构测试覆盖 | `apps/Old8Lang.Ide/Old8Lang.Ide.csproj` 直接 `ProjectReference` 了 `LanguageServer` 与 `Tooling.Worker`，编译期传递暴露了三后端与 AST 类型，违背其“不引用任何执行后端或 AST”的设计声明；`ArchitectureProjectDependencyTests` 漏检 **28 / 36** 个项目；缺少中央包版本管理 `Directory.Packages.props` |
| **P-13** | 门禁脱节 | 本地运行器、布局检查、契约报告与 GitHub Actions 脱节，缺少本地快速自检与 Git Hooks | `check_layout.py` 仅校验历史迁移表、不拦截新增违规文件，且**未被 `run_tests.py` 和 CI 工作流调用**；本地 `run_tests.py` 不跑 `conformance_report.py`；`.git/hooks/` 未启用任何提交前/提交信息门禁 |
| **P-14** | Skip 漏放 | `run_tests.py` 统计了 `Skipped` 用例但返回退出码 `0` | 违背 `TESTING_GUIDE.md` §4.1“Skip 均失败”要求，非 `Conformance` 项目写 `[Fact(Skip = "...")]` 会被静默放行 |
| **P-15** | 假 IL 验证 | `Old8Lang.Compiler/Verification/ILVerifier.cs` 在 .NET 10 CoreCLR 下无法验证未执行分支的 IL 合法性 | `dynamicMethod.CreateDelegate(typeof(Action))` 在 CoreCLR 下为惰性 JIT 且不做全指令 ECMA-335 栈平衡校验，带参函数签名亦不匹配 `Action`，导致未覆盖分支的非法 IL 可潜伏至运行期崩溃 |

---

## 2. 治理目标

围绕**“让 AI 便于开发、让 AI 写代码规范化、增强测试门禁”**三大核心诉求，建立一套**由编译器、静态分析器、架构单测与统一门禁脚本自动兜底**的工程体系（用确定性机器门禁替代“靠提示词祈祷”）：

1. **AI 开发友好（AI Ergonomics）**：
   - 规则入口唯一且无冲突：清理所有过期规则与失效配置，所有 AI 客户端（Claude / Antigravity / Rider AI / Cursor / Qoder）共享同一套最新架构与测试入口。
   - 快速本地反馈：提供 `< 15 秒` 完成的增量开发自检命令（布局检查 + 增量编译风格检查 + 架构边界测试 + 注册清单对账），让 AI 在单次对话轮次内低成本自我纠偏。
   - 上下文清爽可读：热路径核心源码与新增代码单文件控制在可完整读取的窗口（≤ 800 行，推荐 ≤ 600 行），大体积历史迁移账本归档并从搜索索引隔离；消除全局 `Console.SetOut` 耦合，释放 xUnit 多核并行测试速度。
2. **代码高度规范化（Normalized C# 14 & Rider Best Practices）**：
   - 全仓统一 `.NET 10 + C# 14` 语言基线、中央 NuGet 包版本管理（`Directory.Packages.props`）与根 `.editorconfig`。
   - Roslyn 构建期代码风格检查（`EnforceCodeStyleInBuild`）与 Rider 静态检查（`jb inspectcode`）对齐：新增与修改代码必须符合 C# 14 习惯（`field` 关键字、集合表达式 `[]`、主构造函数、`record`、`is null`/`is not null`、`extension` 块、文件级命名空间与目录严格一致、禁止静默空 `catch`），违例在编译或门禁阶段直接阻断。
   - 36 个项目全量纳入架构引用白名单测试，从 MSBuild 层面物理切断 `Old8Lang.Ide` 对执行后端的传递编译引用。
3. **测试架构清晰与强门禁（Clear Test Topology & Hardened Gates）**：
   - 明确全部 36 个被测模块（含 IDE / Tooling / GUI）在测试项目与一级子目录中的唯一落点，终结 `.old8` 僵尸语料双轨制与 7 倍文件复制。
   - 收编 `Backends` 中逃逸的 164 个跨模式测试至 `Conformance`，清零私自硬编码放行的跨模式不一致断言。
   - 落地**“五维测试契约”**（正向精确断言、参数化边界矩阵、精确阶段+错误码+行号负例、生命周期/控制流交互、三模式+VM 字节码往返一致性）与**“注册完整性反射对账门禁”**。
   - 打通 `run_tests.py` = 本地门禁 = CI 门禁的一站式闭环（前置 `check_layout`、拒绝 `Skip`、后置 `reconcile_results` + `conformance_report`），并用基于 `PersistedAssemblyBuilder` + `ILVerify` 的真实 ECMA-335 校验器替换假 `IlVerifier`。

---

## 3. 范围界定（Scope & Non-Goals）

### 3.1 本方案包含范围（In Scope）

1. **AI 规则、文档与配置治理**：`AGENTS.md`、`CLAUDE.md`、`.agents/rules/`、`.agents/skills/`、`Docs/TESTING_GUIDE.md`、`Docs/DEVELOPMENT_WORKFLOW.md`、`Old8Lang.CodeGen` 配置及 `.rgignore`/`.gitignore`、`.githooks/`。
2. **MSBuild 与静态代码规范体系**：根 `.editorconfig`、`Directory.Build.props`、`Directory.Packages.props`、`Old8Lang.slnx.DotSettings`、`jb inspectcode` 检查脚本，以及分批次的 C# 14 / Rider 代码现代化迁移。
3. **架构边界加固与核心层瘦身**：36 项目依赖图白名单单测、`Old8Lang.Ide.csproj` 进程级解耦、Top 巨型文件（≥ 800 行，重点 ≥ 2,000 行）按职责拆分、`Old8Lang.Runtime` 滞留的编译器/纯语法节点归位与语义分析前端收敛。
4. **测试体系重构与门禁升级**：`check_layout.py` v2、`run_tests.py` v2、GitHub Actions 工作流闭环、`TestFiles/` 僵尸语料清理与按需加载、输出流与编译选项实例级解耦（解除无必要的 `[Collection("Sequential")]`）、164 个逃逸跨模式测试归并、真实 `ILVerify` 接入、弱断言改造与边界/负例补齐。

### 3.2 明确不做（Out of Scope）

1. **不改变 Old8Lang 语言本身的既定语法与运行时语义设计**：若在收编跨模式测试或开启真实 `ILVerify` 过程中暴露了既有后端 Bug，遵循规则：小而明确的回归按单后端修复流程独立提交，或精确登记至 `tests/Catalog/known-defects.json` + `changes/Todo.md` 专项跟踪，绝不在规范重构提交中夹带未声明的语言行为变更。
2. **不做“一次性全仓 61 万行大爆炸式重写”**：C# 14 现代化与巨型文件拆分严格按模块/批次独立提交，每批必须保持默认测试门禁 100% 绿灯，确保任意批次可独立 `git revert`。
3. **不新增不必要的 `.csproj` 项目**：除经架构评审确需独立的模块外，冻结当前 36 个项目规模，优先在既有项目内通过清晰的目录与命名空间组织代码。

---

## 4. 量化验收标准（Acceptance Criteria）

全部阶段完成后，仓库必须满足以下**可由脚本或 CI 自动化判定的硬指标**：

| 验收项 | 基线（`4825c801`） | 目标值（最终态） | 自动化验证手段 |
|--------|--------------------|------------------|----------------|
| 全量编译警告数（开启 C# 14 + CodeStyle 分析） | 3（未开风格分析） | **0**（`WarningsAsErrors` 全开） | `dotnet build Old8Lang.slnx -warnaserror` |
| AI 规则冲突 / 失效生成配置文件 | 2 处严重误导 + 3 处断链 | **0** | `python3 tests/Tools/check_layout.py --check-docs` |
| 架构依赖测试覆盖项目比例 | 8 / 36（22.2%） | **36 / 36（100%）** | `dotnet test ... --filter Architecture` |
| `Old8Lang.Ide` 编译期传递引用后端/AST | 是（存在漏洞） | **否（物理隔离）** | `ArchitectureProjectDependencyTests` |
| 测试项目根目录裸放业务测试类 | 44 个 | **0 个** | `python3 tests/Tools/check_layout.py` |
| 阶段代号命名（`Stage*`/`Batch*`/`S3..S9`）测试文件 | 36 个 | **0 个** | `python3 tests/Tools/check_layout.py` |
| 测试文件 `namespace` 与项目目录失配数 | 512 个 | **0 个** | `IDE0130` error + `check_layout.py` |
| `Backends` 中逃逸的三模式 `*CrossMode*` 文件 | 164 个 | **0 个**（全迁入 `Conformance`） | `python3 tests/Tools/check_layout.py` |
| 含 `Sleep`/`Delay`/`Stopwatch` 未标性能/白名单的测试 | 67 个 | **0 个** | `python3 tests/Tools/check_layout.py` |
| 直接劫持 `Console.SetOut` 的测试文件 | 179 个 | **≤ 5 个**（仅限真 CLI 宿主入口测试） | `python3 tests/Tools/check_layout.py` |
| 被迫串行 `[Collection("Sequential")]` 测试文件占比 | 507 / 867（58.5%） | **< 5%**（仅保留真进程级环境用例） | 门禁统计指标 |
| `TestFiles/Backends/` 未接入执行的僵尸 `.old8` | 815 个 | **0 个**（全部接入、迁出或归档） | `refresh_resource_index.py --verify-referenced` |
| 仅含 `NotNull`/`True` 或无断言的弱测试方法 | 549 个 | **0 个**（均具备精确值/AST/错误断言） | 测试静态质量扫描器 |
| `scenario-catalog.json` 缺边界 / 缺负例特性数 | 130 / 29 | **0 / 0**（豁免项须有显式理由锚点） | `conformance_report.py` 扩展契约门禁 |
| IL 模式真实 ECMA-335 `ILVerify` 校验覆盖 | 0%（假 `CreateDelegate`） | **100% Conformance IL 用例通过校验** | `ConformanceHarness` IL 后置校验 |
| `run_tests.py` 本地与 CI 完整门禁闭环（含拒 `Skip`） | 脱节 / 放行 `Skip` | **100% 闭环，`Skipped > 0` 退出码非 0** | `python3 tests/Tools/run_tests.py --self-test` |
| 新增代码文件单文件行数上限 | 无限制（存量 116 个 ≥ 800 行） | **新增文件 ≤ 600 行；存量 ≥ 2,000 行清零** | `check_layout.py --check-file-size` |
