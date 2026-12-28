# Old8Lang 工程规范、AI 协作效能与测试门禁系统治理方案 — 架构设计与技术细则（Design）

[需求与验收规约](spec.md) · [分阶段计划](plan.md) · [任务清单](task.md) · [测试与门禁验收](test.md)

本文档定义治理方案的核心架构取舍、目录契约、配置文件规则、静态检查算法与运行时解耦接口，确保每一项改动边界清晰、向后兼容且可被自动化脚本严格校验。

---

## 1. 测试体系拓扑与职责边界设计（解决 P-01 ~ P-04）

### 1.1 方案对比与选型：维持“七个测试项目 + 严格一级子目录契约”

针对新增的 `Old8Lang.Ide`、`Old8Lang.Ide.Core`、`Old8Lang.Tooling.Protocol`、`Old8Lang.Tooling.Worker`、`Old8Lang.GuiLib` 等子系统测试放哪的问题，评估两种方案：

| 维度 | 方案 A（选定）：维持 7 个可发现测试项目，正式扩展 `Integration` 与 `Libraries` 子目录契约 | 方案 B：新增第 8 个项目 `Old8Lang.Tests.Tooling`（或 `Ide`） |
|------|--------------------------------------------------------------------------------------------|---------------------------------------------------------------|
| 构建与调度复杂度 | **低**。保持 `run_tests.py`、`reconcile_results.py`、`TESTING_GUIDE.md` 与 CI 的“七项目契约”不变，零新增 `.csproj` | 中。需同步改动全部 Python 门禁脚本、CI 工件上传与解决方案构建图 |
| 依赖隔离性 | **良**。`Libraries` 承接 `GuiLib` 纯库能力；`Integration` 承接 CLI、ProjectSystem、Architecture、IDE/Worker 协同及 IDE 核心视图模型逻辑 | 优。IDE 单元测试与 CLI 集成测试进程级物理分离 |
| 后续演进性 | 若未来 IDE 测试用例超过 1,000 条导致 `Integration` 单项目耗时 > 30s，因一级目录 `Ide/` 与命名空间 `Old8Lang.Tests.Integration.Ide.*` 已完全隔离，可在 10 分钟内无痛拆分为独立项目 | 过早增加项目总数（违反控制 36 个项目膨胀的治理方向） |

**选定结论**：采用 **方案 A**，并将全部 36 个项目到 7 个测试项目及**必选一级子目录**的映射固化进 `tests/Catalog/file-layout.json`，由 `check_layout.py` 强制执行。

### 1.2 七个测试项目的精确目录与命名空间契约

> **硬性约束**：
> 1. 任一测试项目的**根目录**下仅允许保留基础设施文件（`GlobalUsings.cs`、`AssemblyInfo.cs`，以及 `Conformance` 的 `ConformanceHarness.cs`、`ScenarioInventoryTests.cs`），**严禁直接放置任何 `*Tests.cs`**。
> 2. 文件命名空间必须满足 `Old8Lang.Tests.<ProjectShortName>.<TopFolder>[.<SubFolder>]`（与物理目录 1:1 映射，完全对齐 Rider `IDE0130` 检查）。
> 3. 严禁使用任何阶段或批次编号（`Stage*`、`Phase*`、`Batch*`、`Round*`、`S1`~`S99`、`T1`~`T99`）命名目录或测试类。

| 测试项目 | 唯一职责边界 | 允许的一级子目录 | 严禁放入的内容 |
|----------|--------------|------------------|----------------|
| `Old8Lang.Tests.Parser` | `Core` 词法/预处理/关键字登记 + `Syntax` 解析器、AST 结构与 `SyntaxError` 定位 | `Lexing/`、`Preprocessor/`、`Expressions/`、`Statements/`、`Declarations/`、`Types/`、`Diagnostics/`、`Differential/`、`Infrastructure/` | 任何调用解释器、编译器、VM 或 `Runtime` 求值的测试 |
| `Old8Lang.Tests.Conformance` | **跨模式（解释 + IL + VM + VM 字节码往返）共享的语言语法与内置/标准 API 行为契约** | `Language/`、`Api/`、`Combinatorial/`、`FileBridge/`、`Environment/`、`Infrastructure/` | 单后端内部数据结构测试；脱离 `ConformanceHarness` 私自 `new LangInterpreter()` + `Console.SetOut` 的测试 |
| `Old8Lang.Tests.Runtime` | `Runtime` 值模型、类型系统、静态语义分析（`StaticSemanticAnalyzer` / `TypeInferenceVisitor`）、错误模型、`Concurrency` 原语 | `Values/`、`TypeSystem/`、`Semantic/`、`Diagnostics/`、`Concurrency/`、`Debugging/`、`Dsl/`、`Text/`、`Testing/`、`Infrastructure/` | 引用任何执行后端（`Interpreter`/`Compiler`/`VirtualMachine`）的测试 |
| `Old8Lang.Tests.Backends` | **单一后端专属内部机制与现场验证**（如 IL 指令形态/持久化 DLL/状态机结构、VM 指令集/JIT/字节码序列化/DAP、解释器专属动态互操作与调试器） | `Interpreter/`、`Compiler/`、`VirtualMachine/`、`Infrastructure/`（**废除顶层 `Async/`、`Baseline/`、`Errors/`、`Dsl/`、`Stage2/`、`Stage4/`**；内部统一用 `Exceptions/` 合并 `Error/` 与 `ErrorHandling/`） | 同时驱动三个后端对比 stdout 的 `*CrossModeTests.cs`（一律迁入 `Conformance`） |
| `Old8Lang.Tests.Libraries` | `libs/*`（`Old8LangLib`、`NetLib`、`DatabaseLib`、`SerializationLib`、`MachineLearningLib`、`GuiLib`、`SonqelraDsl`）的直接 C# API 单元测试 | `Standard/`、`Net/`、`Database/`、`Serialization/`、`MachineLearning/`、`Gui/`、`Dsl/`、`Infrastructure/` | 语言语法解析或三后端编译器测试 |
| `Old8Lang.Tests.LanguageServer` | `Old8Lang.LanguageServer` 的 LSP 协议处理器、补全、导航、重构、诊断与文档同步 | `Completion/`、`Handlers/`、`Protocol/`、`Services/`、`Performance/`、`Integration/`、`Infrastructure/` | Avalonia 桌面 IDE 视图层测试 |
| `Old8Lang.Tests.Integration` | `App` CLI、`ProjectSystem` 包管理、**全仓 36 项目架构边界**、`Tooling.Protocol`/`Worker` 进程协议、`Ide.Core`/`Ide` 桌面工作台协同、测试工具自测 | `Architecture/`、`Cli/`、`ProjectSystem/`、`Protocol/`、`Ide/`、`Gui/`、`Dsl/`、`Benchmarks/`、`Infrastructure/` | 纯语言特性三模式测试 |

---

## 2. `.old8` 测试语料治理与零拷贝加载设计（解决 P-04、P-10）

### 2.1 终结 `.old8` 双轨制

1. **废除“新增语法往 `TestFiles/Parser/Syntax/` 和 `TestFiles/Backends/{Interpreter,Compiler,VirtualMachine}/` 散放孤立 `.old8` 文件”的旧规**（同步修订 `AGENTS.md`、`.agents/skills/old8lang-dev/SKILL.md`、`Docs/DEVELOPMENT_WORKFLOW.md`、`Docs/TESTING_GUIDE.md`）：
   - **开发期临时复现**：统一写到忽略目录 `tests/artifacts/scratch/`（不入库），用 `dotnet run --project apps/Old8Lang.App -- -s/-f/-il/-vm` 快速验证。
   - **正式跨模式文件契约**（涉及多文件模块 `import`、相对路径、资源读取等无法用内联字符串表达的场景）：统一放入 `tests/TestFiles/Conformance/<领域>/` 并登记 `manifest.json`，由 `Conformance` 文件桥接自动在三模式下执行。
   - **正式单行/单模块语法与 API 用例**：直接在 C# 测试中以原始字符串字面量 `""" ... """` 编写 `ConformanceCase` 或 `Parser` AST 断言用例（可读性最高、无需跨文件跳转、IDE 重构友好）。
   - **Parser 差分金标准语料（`TestFiles/Parser/Syntax/`）**：明确定位为“历史语法回归冻结语料库”，由 `ParserCorpusCatalog` 管理；新增语法写显式 AST 单元测试（`Old8Lang.Tests.Parser`），仅在需要扩充差分基准时通过 `O8_PARSER_GOLDEN_REGEN=1` 成套更新清单，不再手改魔法常数。
2. **存量 824 个 `TestFiles/Backends/**/*.old8` 的分类处置**：
   - 编写一次性审计脚本扫描全部 824 个文件：
     - **已被 C# 测试显式引用的（9 个）**：迁入对应测试专属夹具目录 `tests/TestFiles/Backends/Fixtures/<Backend>/` 并保留登记。
     - **包含独特多文件模块/外部互操作场景且 `Conformance` 尚未覆盖的**：提炼迁入 `tests/TestFiles/Conformance/` + `manifest.json`。
     - **已被现有 xUnit 内联用例完全覆盖的早期手工脚本**：整体归档或清理，彻底清零“在库里却从不执行”的僵尸测试文件。

### 2.2 取消 7 倍全量文件复制（构建提速）

修改 `tests/Directory.Build.targets`：
- 删除将 `TestFiles/**/*`（1,216 个文件）无脑 `CopyToOutputDirectory="PreserveNewest"` 到全部 7 个测试项目 `bin/` 目录的规则。
- 统一通过 `Old8Lang.Tests.Shared.IO.ResourceLocator.ResolveTestFile(...)` 从仓库工作树只读定位静态语料；需要写入临时文件的测试必须先复制到 `TemporaryDirectory` 独立沙箱，既消除每次构建 8,500+ 文件的磁盘 IO，又从根源防止测试污染原始语料。

---

## 3. 解耦全局静态状态与释放并行测试设计（解决 P-11）

### 3.1 问题根因

当前 507 个测试文件挂 `[Collection("Sequential")]`、179 个文件调 `Console.SetOut` 的根源有二：
1. `Print` / `PrintLine` 默认直写 `System.Console.Out`，而 `Old8Lang.Compiler.Compiler` 默认 `CurrentLogLevel = LogLevel.Info` 也会往 `Console.Out` 打印 `[编译信息]`；
2. `Compiler.DebugOutputEnabled`、`IlVerificationEnabled`、`RuntimeVisitors` 等做成进程级可变静态字段。

### 3.2 实例级 `ExecutionIO` 与 `IlCompilationOptions` 设计

1. **在 `Old8Lang.Runtime` 引入轻量化实例级输出汇（`IOld8OutputSink` / `TextWriter`）**：
   - `VariateManager`、`VM`（`VirtualMachine`）及 IL 运行期上下文支持绑定实例级 `TextWriter Output`（默认回退到 `Console.Out`，以保持 CLI 零改动兼容；测试中传入 `StringWriter`）。
   - `Print` / `PrintLine` 在解释、IL、VM 三模式下均写入当前执行实例绑定的 `Output`，**彻底不再需要 `Console.SetOut` 全局劫持**。
2. **编译器配置实例级化且默认静默**：
   - 新增不可变记录 `public sealed record CompilationOptions(bool VerifyIl = true, bool DebugOutput = false, CompilerLogLevel LogLevel = CompilerLogLevel.Error, TextWriter? DiagnosticWriter = null)`。
   - `Compiler.Compile(ast, fileName, interpreter, options)` 按当次传入的 `options` 工作，**不再往标准输出混入 `[编译信息]`**（CLI 仅在 `-d` / `--log-level debug|info` 时显式传入 `DiagnosticWriter: Console.Error`）。
   - 旧静态属性标记 `[Obsolete("请改用实例级 CompilationOptions，禁止在测试中修改全局静态开关")]`。
3. **释放并行度**：
   - `ConformanceRunner` 默认即为每用例每模式独立实例 + 独立 `StringWriter` + 独立临时目录，天然线程安全。
   - 清理纯无状态测试（`Parser`、`Runtime` 纯函数、`Conformance` 常规组）上盲目复制粘贴的 `[Collection("Sequential")]`，仅对真正修改进程环境变量、当前工作目录（`Environment.CurrentDirectory`）或外部端口/数据库的极少数测试保留专用命名 Collection（如 `[Collection("ProcessEnvironment")]`），将测试总墙钟耗时压缩 50%~70%。

---

## 4. 真实 ECMA-335 IL 验证器设计（解决 P-15）

### 4.1 为什么现有 `IlVerifier` 无效

`Old8Lang.Compiler/Verification/ILVerifier.cs` 目前仅执行 `dynamicMethod.CreateDelegate(typeof(Action))`：
- CoreCLR 不会在 `CreateDelegate` 阶段对所有控制流分支执行 ECMA-335 栈高度一致性、分支汇合点类型兼容性、`ret` 栈清空、局部变量槽越界和异常块（`try/catch/finally` + `leave`）规则校验；
- 用户定义函数（带形参或返回值）编译出的子方法无法匹配 `typeof(Action)`。

### 4.2 基于 `.NET 10 PersistedAssemblyBuilder` + `ILVerify` 的真实校验流水线

1. **引入官方 `Microsoft.ILVerification`（`dotnet/runtime` 官方 ILVerify 核心库 NuGet 包，作为 `Old8Lang.Tests.Shared` 或 `Old8Lang.Compiler` 验证组件依赖）**：
   - 仓库已具备 `Old8Lang.Compiler/Persistence/PersistedIlCompiler.cs`（使用 .NET `PersistedAssemblyBuilder` 生成标准 PE 元数据流）。
   - 构建内存级 `EcmaIlVerificationService`：将 `PersistedAssemblyBuilder` 输出到 `MemoryStream`（不落磁盘），通过 `PEReader` 交给 `ILVerify.Verifier`，针对生成的入口模块及**全部生成的类方法、嵌套函数、闭包 DisplayClass 与异步状态机 `MoveNext` 方法**逐一执行 `VerifyMethods`。
2. **双层接入策略（兼顾速度与彻底性）**：
   - **在 `ConformanceHarness` 的 IL 模式中默认开启**：每条 IL 模式契约用例不仅执行输出结果对比，而且必须 `EcmaIlVerificationService.Verify` 零错误通过（即便某条 `else` 或 `catch` 分支在当次输入下未执行到，只要栈不平衡立即报错：`IL_VERIFICATION_FAILED`）。
   - **在 `Old8Lang.Tests.Backends/Compiler/Unit/ILGenerationTests.cs` 中全面启用**：替换原有的 `Assert.NotNull(compiledAction)`，改为“ECMA-335 校验通过 + 实际调用委托断言运行结果”。

---

## 5. C# 14 与 Rider 最佳实践机器兜底设计（解决 P-07）

### 5.1 根配置文件三件套

1. **根 `Directory.Build.props`（统一全部 36 个项目的编译器基线）**：
   - 统一收拢 `<TargetFramework>net10.0</TargetFramework>`、`<LangVersion>14</LangVersion>`、`<Nullable>enable</Nullable>`、`<ImplicitUsings>enable</ImplicitUsings>`、`<AnalysisLevel>10.0-recommended</AnalysisLevel>`、`<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>`。
   - 各子 `.csproj` 删除重复声明的 `TargetFramework` / `Nullable` / `ImplicitUsings`（特殊多目标或 WinExe/Avalonia 仅保留差异属性），`tests/Directory.Build.props` 保持显式 `Import` 根 `Directory.Build.props`。
2. **根 `Directory.Packages.props`（开启中央包管理 `ManagePackageVersionsCentrally=true`）**：
   - 将全部 38 个 NuGet 包版本号统一收口到根 `Directory.Packages.props`，各 `.csproj` 的 `<PackageReference Include="..." />` 不再写 `Version` 属性，防止 AI 引入版本漂移。
3. **根 `.editorconfig`（对齐 C# 14 与 Rider 核心检查规则）**：

| 规则类别 | Roslyn / EditorConfig 规则项 | 策略与目标级别 |
|----------|------------------------------|----------------|
| 命名空间对齐目录 | `dotnet_diagnostic.IDE0130.severity` | 新代码 `error`；存量分项目修完即升 `error` |
| 文件级命名空间 | `csharp_style_namespace_declarations = file_scoped:error` | 全仓直接 `error`（存量已 99.6% 达标） |
| C# 12/14 集合表达式 `[]` | `dotnet_style_prefer_collection_expression = when_types_loosely_match:warning`（`IDE0300`~`IDE0305`） | 自动修复存量后升 `error` |
| 主构造函数 | `csharp_style_prefer_primary_constructors = true:suggestion`（`IDE0290`，注意排除会触发 `CS9107` 基类重复捕获的派生类） | `suggestion`（Rider 高亮提示，避免强迫引发 `CS9107`） |
| 空值模式匹配 | `csharp_style_prefer_is_null_check_over_reference_equality_method = true:warning`（`IDE0041`） | 自动修复存量后升 `error` |
| 模式匹配（switch/is） | `IDE0019`、`IDE0020`、`IDE0038`、`IDE0078`、`IDE0260` | `warning` → `error` |
| C# 14 `field` 与属性简化 | 禁止无意义手写透传 `_backingField`（配合自定义检查 / Rider `ConvertToAutoPropertyWithFieldKeyword` 规范指引） | 规范文档 + PR/门禁抽检 |
| 不可变与密封性 | `IDE0044`（readonly 字段）、`CA1852`（密封内部类型） | `warning` → `error` |
| 命名规范 | 私有实例字段 `_camelCase`，常量/公开成员 `PascalCase`，接口 `IPascalCase` | `warning` → `error`（修订 `DEVELOPMENT_WORKFLOW.md` 中模糊的 `camelCase 或 _camelCase`） |
| 禁用静默吞异常 | `CA1031` / 自定义静态规则：禁止无注释说明且无日志/重抛的空 `catch {}` | 测试项目直接 `error`；生产代码按白名单审计清理 |
| xUnit 分析器 | `xUnit1004`（禁止 `Skip` 属性）设为 `error`；`xUnit2000`~`xUnit2029` 断言最佳实践设为 `error` | **全测试项目直接 `error`**（编译期直接封死 `[Fact(Skip=...)]`！） |

> **亮点技巧**：将 **`dotnet_diagnostic.xUnit1004.severity = error`** 写入 `.editorconfig` 的 `[tests/**/*.cs]` 段后，AI 只要在任何测试项目写出 `[Fact(Skip = "...")]`，**`dotnet build` 当场编译报错**，连运行测试都不用等！

### 5.2 存量平滑升级机制（不阻塞日常开发）

为避免开启 `EnforceCodeStyleInBuild` 当天全仓爆出数千条历史警告导致无法构建：
- 第一步在 `.editorconfig` 将已清零规则（如 `file_scoped` namespace、`xUnit1004`、`CS9107`、`CS0162`、`xUnit2013`、`nullable`）立即设为 **`error`**；
- 待批量格式化的风格规则（`IDE0130`、`IDE0300`~`IDE0305`、`IDE0041`、`IDE0044`）先设为 `warning`，在 P5 阶段按程序集逐个跑 `dotnet format style` 修复，每修完一个程序集就在该程序集或根配置将其焊死进 `WarningsAsErrors`；
- 本地工具链集成 `.config/dotnet-tools.json`（锁定 `jb` — `JetBrains.ReSharper.GlobalTools`），提供 `python3 tools/dev_check.py --rider` 对本次 `git diff` 涉及的文件跑 Rider 静态检查并要求零新增告警。

---

## 6. 测试门禁硬化与“五维测试契约”设计（解决 P-05、P-13、P-14）

### 6.1 `check_layout.py` v2：从“历史迁移校验”升级为“全量静态测试门禁”

重构 `tests/Tools/check_layout.py`（将一次性 `migration-map.json` / `dedup-map.json` 对账移出日常热路径并归档至 `archive/2026-12-12-测试迁移账本/`），新增对**全仓所有现存与新增测试文件**的 9 条静态规则校验：

1. **R-LAYOUT-01（根目录禁放）**：`tests/Old8Lang.Tests.<Proj>/*.cs` 只允许登记的基础设施文件名，其余一律拒绝。
2. **R-LAYOUT-02（一级子目录白名单）**：每个测试项目下的一级目录必须属于 `file-layout.json` 为该项目定义的 `allowedTopDirectories`，且不得残留项目内 `TestResults/` 目录。
3. **R-LAYOUT-03（禁阶段/批次命名）**：目录名、文件名、类名匹配 `(Stage\d|Phase\d|Batch\d|Round\d|\bS\d+Tests|\bT\d+Tests)` 一律拒绝。
4. **R-LAYOUT-04（命名空间严格对齐）**：每个 `.cs` 的 `namespace` 必须精确等于或前缀匹配其相对项目路径推导出的命名空间。
5. **R-LAYOUT-05（禁止跨模式逃逸到 Backends）**：`Old8Lang.Tests.Backends` 下的文件不得命名为 `*CrossMode*`，也不得在同一文件内同时引用 `Interpreter` + `Compiler` + `Bytecode/VM` 三个后端。
6. **R-LAYOUT-06（禁止私自劫持全局 `Console.SetOut`）**：除 `file-layout.json` 显式登记的 CLI 入口测试文件外，禁止出现 `Console.SetOut` / `Console.SetError`。
7. **R-LAYOUT-07（延时/计时必标分类）**：出现 `Thread.Sleep`、`Task.Delay`、`Stopwatch`、`GC.GetTotalMemory`、`GC.GetAllocatedBytesForCurrentThread` 的测试类或方法，必须显式带 `[Trait("Category", "Performance" | "PerformanceSmoke")]`（或异步取消/超时契约白名单）。
8. **R-LAYOUT-08（禁止无断言与纯 `NotNull` 假测试）**：每个 `[Fact]`/`[Theory]` 方法体（或其调用的本类 `Assert*`/`Verify*` 辅助方法）必须包含有效语义断言；若仅出现 `Assert.NotNull` 或仅检查 `program.Total > 0` 而无其他断言，静态扫描直接报警。
9. **R-LAYOUT-09（源码文件行数红线）**：全仓新增 `.cs` 文件不得超过 **600 行**；存量 ≥ 800 行文件登记在 `legacy-large-files.json`（只允许行数下降或删除，严禁新增或继续膨胀超过基线行数 +5%）。

> **平滑落地机制**：P0 上线 `check_layout.py` v2 时，将当前存量违例文件快照生成 `tests/Catalog/legacy-layout-debt.json`（**只减不增模式**：新增文件 0 容忍；存量债务文件一旦在 P2/P3 迁走修复，脚本如果检测到债务表未同步删减或新增任何一条，立即返回退出码 2）。

### 6.2 `run_tests.py` v2：本地 = CI 的一站式闭环

升级 `tests/Tools/run_tests.py`：
1. **前置门禁**：开跑构建前自动执行 `check_layout.py`（失败直接退出码 `2`，省去无效编译时间）。
2. **严拒 `Skip`**：在默认档（`default`）与严格档（`strict`）下，任何项目的 TRX 中若 `skipped > 0`，计入 `summary["skippedFailures"]` 并返回退出码 `1`。
3. **后置对账闭环**：全量七项目默认档跑完后，自动串联调用 `reconcile_results.py` 与 `conformance_report.py`（可通过 `--skip-conformance-report` 仅在单项目 `--project Parser` 快速定位时跳过，但打印醒目提示“单项目诊断不算完整门禁通过”）。
4. **CI 统一**：`.github/workflows/conformance-gate.yml` 与 `ci-cd.yml` 统一走 `run_tests.py`，确保“本地跑通 `run_tests.py` === CI 100% 跑通”。

### 6.3 “五维测试契约”与注册完整性对账测试（Parity Gate）

在 `Old8Lang.Tests.Conformance` 新增 `CatalogParityTests.cs` 与扩展 `conformance_report.py` 检查：
1. **反射 vs 清单双向对账**：
   - 通过反射扫描 `Old8Lang.Runtime` 注册的全部全局函数（`GlobalFunctions`）、实例方法（`InstanceMethods`）、`Old8Lang.Core` 的保留关键字与上下文关键字（`ContextualKeywordRegistry`），以及 `Old8Lang.Syntax` 的具体 AST 语句/表达式节点类；
   - 断言每一项均在 `api-catalog.json` 或 `syntax-catalog.json` 中存在有效映射（防止 AI 加了新函数/新关键字却不写清单与契约测试）。
2. **场景维度完备性校验（五维要求）**：
   - 每个 `syntax-catalog` / `api-catalog` 条目（除显式标记 `exemptDimensions` 并附理由外）在 `scenario-catalog.json` 中必须至少绑定**独立的**（禁止同一 `CaseId` 同时充当正向与边界/负例！）：
     1. `Normal`（正向精确值/状态/AST 断言）；
     2. `Boundary`（空值/空集合/极值/单元素/Unicode/深层嵌套/可选参数边界，鼓励 `[Theory]` 参数化）；
     3. `Error`（负例，必须使用 `ExpectError(stage, errorCode, line)` 精确断言阶段、错误码与行号，禁止笼统捕获 `Exception`）；
     4. 涉及控制流/资源/异步的特性须含 `Interaction`（`try-finally`/`using`/`defer`/`break`/`return`/`await` 组合）；
     5. 默认跑满三模式 + `VmRoundTrip`（字节码序列化反序列化后执行一致）。

---

## 7. 项目体系瘦身、架构边界锁死与 AI 开发提效设计（解决 P-06、P-08 ~ P-10、P-12）

### 7.1 36 项目全覆盖架构依赖矩阵（`ArchitectureProjectDependencyTests`）

扩展 `tests/Old8Lang.Tests.Integration/Architecture/ArchitectureProjectDependencyTests.cs`：
- 读取 `Old8Lang.slnx` 中全部项目列表，与测试内维护的 `AllowedProjectReferences` 字典精确比对（**新增未登记 `.csproj` 或多出任何一条越界 `<ProjectReference>` 均直接失败**）。
- **重点修复 `apps/Old8Lang.Ide/Old8Lang.Ide.csproj`**：
  - 将对 `Old8Lang.LanguageServer` 和 `Old8Lang.Tooling.Worker` 的项目引用改为**仅构建伴随进程产物、不引用编译程序集**：
    ```xml
    <ProjectReference Include="..\..\Old8Lang.LanguageServer\Old8Lang.LanguageServer.csproj"
                      ReferenceOutputAssembly="false"
                      SkipGetTargetFrameworkProperties="true" />
    <ProjectReference Include="..\Old8Lang.Tooling.Worker\Old8Lang.Tooling.Worker.csproj"
                      ReferenceOutputAssembly="false"
                      SkipGetTargetFrameworkProperties="true" />
    ```
    配合 MSBuild Target 将生成的边车可执行文件复制到 IDE 输出目录；并在 `ArchitectureProjectDependencyTests` 断言 `typeof(MainViewModel).Assembly.GetReferencedAssemblies()` **绝对不包含** `Old8Lang.Runtime`、`Old8Lang.Syntax`、`Old8Lang.Interpreter`、`Old8Lang.Compiler`、`Old8Lang.VirtualMachine`、`Old8Lang.LanguageServer`。
- **锁死测试项目自身的依赖边界**：
  - `Old8Lang.Tests.Parser` 只能引用 `Core`、`Syntax`、`Tests.Shared`；
  - `Old8Lang.Tests.Runtime` 绝不能引用三个执行后端、`Hosting`、`Modules.Official`；
  - `Old8Lang.Tests.Libraries` 绝不能引用三个执行后端。

### 7.2 `Old8Lang.Runtime` 瘦身与语义分析收敛路线

分阶段将 14.07 万行的 `Old8Lang.Runtime` 收敛至纯粹的“运行时值 + 类型系统 + 共享最小契约”：
1. **编译专属代码上移回 `Old8Lang.Compiler`**：审计 `Old8Lang.Runtime/Compiler/`（8,037 LOC，含 2,293 行的 `LocalManager.cs`）；仅在 `Runtime` 保留最小接口契约（如 `ILocalCompilationContext`），将具体 IL 局部变量槽管理、闭包捕获发射实现迁回 `Old8Lang.Compiler`。
2. **完成剩余纯语法 AST 节点下沉至 `Old8Lang.Syntax`**：将 `Old8Lang.Runtime/AST` 中不携带活跃运行时对象状态的语法表示迁完，统一 `IVisitor` 生成流水线，消除“半手写 + 半生成”的割裂。
3. **语义前端统一**：以 `Old8Lang.Runtime/Semantic/StaticSemanticFrontend` 作为唯一静态语义与符号绑定内核，让 `Old8Lang.LanguageServer` 逐步淘汰私有的重复符号表/作用域推导逻辑，改为消费统一只读语义模型（消除“加一个语法要改四套分析器”的痛点）。

### 7.3 超大“上帝文件”（≥ 2,000 行）职责拆分规范

优先按**内聚子域职责类（提取独立 Service / Emitter / Sub-ViewModel，而非仅靠 `partial class` 切行数）**拆分 Top 巨型文件：
- **`apps/Old8Lang.Ide/ViewModels/MainViewModel.cs`（6,669 行）**：拆分为 `WorkspaceExplorerViewModel`、`DocumentTabsViewModel`、`LspNavigationCoordinator`、`DebugSessionViewModel`、`TestExplorerViewModel`、`ExecutionOutputViewModel`，并用 `ILspFeatureGateway` 接口构造函数注入替代现有的 9 个 `internal Func<...>? Override` 测试钩子；同文件内的 `ProblemItemViewModel` 等独立 record 拆至 `Models/` 独立文件。
- **`apps/Old8Lang.Ide/Views/MainWindow.axaml.cs`（6,182 行）**：按面板提取为独立 Avalonia `UserControl`（编辑器区、底部工具栏、侧边树、调试面板、快捷键路由控制器）。
- **`Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`（5,424 行）**：按接收者类型族拆分为 `StringMemberIlEmitter`、`CollectionMemberIlEmitter`、`ClassInstanceMemberIlEmitter`、`ModuleAliasMemberIlEmitter`、`DynamicReflectionMemberIlEmitter`。
- **`CompilerVisitor.Statements*.cs`（8,458 行）与 `BytecodeCompiler.cs`（4,058 行）**：按控制流、类/接口声明、异常/资源管理、函数/闭包拆分为专职 Emitter 组件。

### 7.4 AI 极速开发工具箱（单一规则源 + `tools/dev_check.py` + `.githooks`）

1. **单一真相规则源**：
   - 删除根目录废弃的 `visitor-codegen-absolute.json`。
   - 将 `.agents/rules/project_rules.md` 精简为 10 行以内的入口指针（指向 `AGENTS.md`，彻底删除过期的 `Run`/`GenerateIl`/`LoadIlValue` 与旧 `.old8` 目录指令）。
   - 更新 `AGENTS.md`：更新 36 项目分层表、接入 `.agents/skills/modern-csharp/SKILL.md` 与 `.editorconfig` 硬规则、更新单文件 ≤ 600 行红线与 `tools/dev_check.py` 快速自检命令。
   - 新增 `.rgignore`：默认忽略 `tests/TestFiles/resource-index.json`、`tests/Catalog/scenario-catalog.json`、`tests/Catalog/api-catalog.json`、`archive/`，防止 AI 搜索代码时被数 MB JSON 淹没（需查清单时仍可按精确路径读取）。
2. **新增 `tools/dev_check.py`（AI 每次改完代码必跑的 `< 15 秒` 快速门禁）**：
   - 步骤 1：`python3 tests/Tools/check_layout.py`（校验测试结构、命名空间、行数上限、文档断链、无弱断言/无 `Console.SetOut`）；
   - 步骤 2：`dotnet build Old8Lang.slnx -warnaserror -v q`（增量编译 + C# 14 / `.editorconfig` / `xUnit1004` 零警告校验）；
   - 步骤 3：`dotnet test tests/Old8Lang.Tests.Integration/... --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`（36 项目依赖边界校验）；
   - 支持 `--rider` 可选参数：对 `git diff --name-only` 变更的 `.cs` 文件调用 `jb inspectcode` 输出零新增 Rider 警告确认。
3. **版本化 `.githooks/`**：
   - `.githooks/pre-commit`：调用 `python3 tools/dev_check.py --fast`；
   - `.githooks/commit-msg`：校验提交信息符合 `<type>(<scope>): <subject>` 或 `<type>: <subject>`（`feat|fix|docs|style|refactor|perf|test|chore|build|ci|revert`），直接拦截 `123`、`阿斯蒂芬` 等无效提交记录。
