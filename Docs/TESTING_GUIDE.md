# Old8Lang 测试指南

本文是 Old8Lang 测试相关约定的**唯一权威说明**：测试怎么跑、测试代码与资源放哪、失败怎么判定，都以此为准。
代理（AI）在动手写测试前先读本文件，并按 `AGENTS.md` 末尾索引定位到需要的章节。

相关文档：语法定义 [Old8Lang.ebnf](./Old8Lang.ebnf) / [Old8Lang_Grammar.md](./Old8Lang_Grammar.md)，
开发流程 [DEVELOPMENT_WORKFLOW.md](./DEVELOPMENT_WORKFLOW.md)，模式支持 [MODE_SUPPORT.md](./MODE_SUPPORT.md)。

---

## 1. 七个测试项目

`tests/` 下是七个可发现的 xUnit 项目和一个非测试工具库：

### 1.1 七个测试项目与目录归属

| 项目 | 唯一职责 | 允许的一级子目录 | 禁止内容 |
|------|----------|------------------|----------|
| `Old8Lang.Tests.Parser` | Core 词法/预处理/关键字登记 + Syntax 解析器、AST 与 `SyntaxError` 定位 | `Lexing/`、`Preprocessor/`、`Expressions/`、`Statements/`、`Declarations/`、`Types/`、`Diagnostics/`、`Differential/`、`Infrastructure/` | 调用任何执行后端或运行时求值 |
| `Old8Lang.Tests.Conformance` | 解释 + IL + VM + VM 字节码往返共享的语言语法与内置/标准 API 契约 | `Language/`、`Api/`、`Combinatorial/`、`FileBridge/`、`Environment/`、`Infrastructure/` | 单后端内部实现测试；脱离 `ConformanceHarness` 私自截获输出的测试 |
| `Old8Lang.Tests.Runtime` | Runtime 值模型、类型系统、静态语义分析、错误模型、Concurrency 原语 | `Values/`、`TypeSystem/`、`Semantic/`、`Diagnostics/`、`Concurrency/`、`Debugging/`、`Dsl/`、`Text/`、`Testing/`、`Infrastructure/` | 引用任何执行后端 |
| `Old8Lang.Tests.Backends` | 单一后端专属机制与现场验证（IL 形态/状态机、VM 指令/字节码/DAP、解释器互操作/调试器） | `Interpreter/`、`Compiler/`、`VirtualMachine/`、`Infrastructure/` | 同时驱动三后端对比输出的 `*CrossMode*`（必须迁入 Conformance） |
| `Old8Lang.Tests.Libraries` | `libs/*`（含 `GuiLib`/`GuiLib.Avalonia`/`SonqelraDsl`）直接 C# API 测试 | `Standard/`、`Net/`、`Database/`、`Serialization/`、`MachineLearning/`、`Gui/`、`Dsl/`、`Infrastructure/` | 语法解析或三后端编译测试 |
| `Old8Lang.Tests.LanguageServer` | `Old8Lang.LanguageServer` 的 LSP 协议、补全、导航、重构与诊断 | `Completion/`、`Handlers/`、`Protocol/`、`Services/`、`Performance/`、`Integration/`、`Infrastructure/` | Avalonia 桌面 IDE 视图层测试 |
| `Old8Lang.Tests.Integration` | App CLI、ProjectSystem、36 项目架构边界、Tooling Protocol/Worker、Ide.Core/Ide 协同与工具自测 | `Architecture/`、`Cli/`、`ProjectSystem/`、`Protocol/`、`Ide/`、`Gui/`、`Dsl/`、`Benchmarks/`、`Infrastructure/` | 纯语言三模式契约 |
| `Old8Lang.Tests.Shared` | 非测试工具库（IO、进程、配置、产物），禁止导入测试 SDK | - | 任何测试框架引用 |

子系统到测试落点：`Old8Lang.Ide` / `Ide.Core` → `Integration/{Ide,Gui}/`；`Tooling.Protocol` / `Tooling.Worker` → `Integration/Protocol/`；
`GuiLib` / `GuiLib.Avalonia` → `Libraries/Gui/` 或 `Integration/Gui/`（跨进程交互）。全部映射固化在
`tests/Catalog/file-layout.json`，布局、命名空间、断言质量、行数与文档断链由 `tests/Tools/check_layout.py` 强制校验；
违反项须按 `tests/Catalog/legacy-layout-debt.json` 只减不增清偿。

**统一入口**（推荐；自动构建、逐项目独立进程、收集 TRX、按已知缺陷基线判定）：

```bash
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile default --project Parser --gate pr   # 单项目诊断，不算完整验收
python3 tests/Tools/run_tests.py --profile performance --gate strict
python3 tests/Tools/run_tests.py --profile environment --environment mqtt,mysql,postgres --gate strict
```

- `--profile`：`default` / `environment` / `performance` / `extended`，分别使用 `tests/RunSettings/` 下同名 runsettings。
  默认档要求七项目全部非零发现；过滤档允许没有该类用例的项目为空（记入 `summary.json` 的 `emptyProjects`），
  但整轮全空或用 `--project` 显式指定的项目为空仍按基础设施错误退出 2。
- `--gate`：`pr` 接受精确登记的历史缺陷；`strict` 要求全部正确预期通过。
- 返回码：0 门禁接受；1 未登记失败 / 缺陷表现变化 / strict 失败 / 存在 Skipped；2 计划、发现、布局门禁或基础设施错误；3 必需环境缺失。
- 开跑前自动执行 `check_layout.py`；默认档/严格档结束自动后置 `reconcile_results.py` 与 `conformance_report.py`。
- 本地分级自检：`python3 tools/dev_check.py --tier <fast|small|standard|full>`（L1 小功能 `--tier small` 仅跑相关测试 + `Docs/examples` 全文本三模式运行；默认 `standard` 跑布局 + 增量编译 + Architecture + 受影响契约 + `Docs/examples`；`--tier full` 跑七项目默认档 + `Docs/examples`；可选 `--rider`）。
- 全文本官方示例运行：`python3 tools/run_examples.py`（对 `Docs/examples/*.old8` 执行 `-f` / `-vm` / `-il` 三模式端到端冒烟，核对退出码、末尾 `*-ok` 标记及已标注不兼容项）。
- 运行产物在 `tests/artifacts/<runId>/`：`run-plan.json`、各项目 TRX、`console.log`、`summary.json`。

直接跑单个项目用于定位（`--filter` 与 runsettings 的 `TestCaseFilter` 是 AND 关系）：

```bash
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~TestName"
```

### 1.1 性能/并发用例分档

断言墙钟耗时、GC/内存占用，或用 `Sleep` 同步线程的用例必须标：

```csharp
[Trait("Category", "Performance")]
```

关键场景的「粗阈值」用例（阈值放到实测值 5~10 倍）标 `Category=PerformanceSmoke`，随默认档运行；
示例见 `tests/Old8Lang.Tests.Backends/VirtualMachine/Performance/VMPerformanceSmokeTests.cs`。

| 档位 | runsettings | 过滤条件 |
|------|-------------|----------|
| 默认档 | `tests/RunSettings/default.runsettings` | 排除 Performance、EnvironmentRequired 与 Nightly，包含 PerformanceSmoke |
| 性能档 | `tests/RunSettings/performance.runsettings` | Performance + PerformanceSmoke |
| 环境档 | `tests/RunSettings/environment.runsettings` | EnvironmentRequired |
| 扩展档 | `tests/RunSettings/extended.runsettings` | 排除 EnvironmentRequired 的其余用例，包含 Nightly（矩阵全部组合与随机对比，见 [§4.6](#46-矩阵与随机对比)） |

性能档必须显式替换默认 runsettings；不能把多个 TestCaseFilter 叠加成零匹配。
内存测试分开验证结果、分配和可回收性：全进程 `GC.GetTotalMemory` 前后差可能为负，
不能用净增量证明分配；同步负载可用 `GC.GetAllocatedBytesForCurrentThread`，并先校验完整结果。

---

## 2. 测试资源（`tests/TestFiles/`）

测试资源统一经 `Old8Lang.Tests.Shared.IO.ResourceLocator` 直接读取仓库工作树（不再把 `tests/TestFiles/**`
全量复制到每个测试项目输出目录）；需要写操作的测试必须先复制到临时沙箱。入口和依赖由 manifest /
`resource-index.json` 显式登记，**不按扩展名扫描执行**。

### 2.1 `.old8` 文件规范

- 扩展名 `.old8`，注释用 `//`，用 `PrintLine` 打印结果。
- **期望失败**的用例在文件最后一行写 `error`（大小写不敏感）。
- 共享文件契约（`tests/TestFiles/Conformance/`）必须在同目录 `manifest.json` 登记入口、期望 stdout /
  错误阶段与行号、依赖资源；未登记为入口的文件只作资源。

### 2.2 目录归属

| 用途 | 目录 |
|------|------|
| Parser 差分金标准冻结语料 | `tests/TestFiles/Parser/Syntax/`（由 `ParserCorpusCatalog` 管理，扩充须成套更新） |
| 三模式共享文件契约（多文件/资源场景） | `tests/TestFiles/Conformance/` + 同目录 `manifest.json` |
| 单行/单模块语法与 API 用例 | 直接以 C# 原始字符串字面量写入 Conformance / Parser 测试 |
| 开发期临时复现 | `tests/artifacts/scratch/`（不入库） |
| 后端专属夹具 | `tests/TestFiles/Backends/Fixtures/<Backend>/`（仅被 C# 引用的必要夹具） |
| 库资源 | `tests/TestFiles/Libraries/` |
| 项目/CLI 集成资源 | `tests/TestFiles/Integration/Projects/` |
| 人工场景 | `tests/TestFiles/Manual/` |
| 性能输入 | `tests/TestFiles/Performance/` |
| 工具脚本 | `tests/TestFiles/Scripts/` |

**废除**往 `tests/TestFiles/Backends/{Interpreter,Compiler,VirtualMachine}/` 散放孤立 `.old8` 的旧规；
未被执行引用的僵尸语料必须接入、迁入 Conformance 或归档清理。旧的四个模式 runner 已退役；单个 `.old8` 用 CLI 验证：

```bash
dotnet run --project apps/Old8Lang.App -- -s  <file.old8>   # 语法
dotnet run --project apps/Old8Lang.App -- -f  <file.old8>   # 解释
dotnet run --project apps/Old8Lang.App -- -il <file.old8>   # IL
dotnet run --project apps/Old8Lang.App -- -vm <file.old8>   # VM
```

### 2.3 共享文件契约

`tests/TestFiles/Conformance/manifest.json` 是唯一期望来源；xUnit 文件桥接把 manifest 转成
`ConformanceCase` 走三模式运行时，两边不另写期望值。错误入口用「阶段 + 错误码 + 行号」声明，
末行 `error` 表示应以非零退出码结束。组合覆盖分三层：高风险定向（`HighRiskInteractionConformanceTests`）、
受限成对（`PairwiseGenerationTests`，固定种子与最小化复现）、有界性质（`PropertyBasedConformanceTests`，
`tests/Catalog/properties-plan.json` 登记种子、维度、前提与坐标二分缩小策略）。

---

## 3. 清单、已知缺陷与门禁

- 项目清单：`tests/Catalog/test-projects.json`
- 布局约束：`tests/Catalog/file-layout.json`（由 `check_layout.py` 校验）
- 历史迁移账本：已归档至 `archive/2026-12-12-测试迁移账本/`（`migration-map.json`、`dedup-map.json`），
  不再进入日常门禁热路径
- 布局门禁规则：`check_layout.py` 执行 R-LAYOUT-01~11（根目录禁放、一级目录白名单、禁阶段命名、命名空间对齐、
  Backends 禁跨模式、禁 `Console.SetOut`、延时必标性能、禁弱断言/无断言、文件行数红线、契约入口与负例要求，后两项见 [§4.1](#41-contract契约用例的统一入口)）与文档断链检查
- 场景覆盖：`conformance_report.py` 按“特性清单 × 本轮证据”计算，结果写入 `conformance-artifacts/scenarios.json`，不入库。
  清单只写该测什么，不写测没测：出现 `status`、`mappedCases` 等手写状态会使门禁失败。
- 豁免：`excludedDimensions` 只用于**语义上不存在**的维度，如零参函数没有非法实参。“由别的套件覆盖”“三模式不一致”
  不是豁免理由，应关联用例、计为缺口或登记缺陷。豁免只减不增：新条目不要声明不存在的维度，也不要新增豁免。
- 覆盖缺口：`tests/Catalog/coverage-gaps.json` 只减不增。新增语法、API 或维度而没有用例时，PR 门禁失败；
  补上用例后也须移除对应条目。用正式门禁的产物收缩基线（只移除、不新增；有新缺口或其他门禁错误时不写入）：
  `python3 tests/Tools/conformance_report.py --trx <run>/Conformance/results.trx --inventory <run>/inventory.json --evidence <run>/evidence --run-id <runId> --write-gaps`，
  其中 `<run>` 为 `tests/artifacts/<runId>`。
- 维度台账：`tests/Catalog/scenario-dimensions.json` 记录登记过的维度，只增不减。新增语法、API 或维度后运行
  `python3 tests/Tools/scenario_coverage.py --register-dimensions` 补登。删除维度须在 `retired` 登记可核验的依据，纯文字理由无效：
  `{"kind": "replaced", "by": ["入口:新维度"], "reason": "..."}`（新维度须有通过的用例），或
  `{"kind": "feature_removed", "reason": "..."}`（清单、EBNF 或实现都已删除），或
  `{"kind": "never_existed", "member": "模块.类.成员", "reason": "..."}`（清单误收、从未存在的模块类成员）。
  `never_existed` 只适用于锚点提交中已标记 `phantom` 的条目，之后补标无效；`member_history.py` 逐个核对锚点至 HEAD 的
  每个提交和当前工作树，类须一直存在，且类体、基类和注册处都不提供该成员；
  除自身声明和模块导出外，产品源码（含同一文件）再引用该类也会拒绝。继承自 `object` 的成员、类改名、
  曾经存在过、源码无法确定或历史不完整时一律拒绝。
  用例显式引用的场景必须是清单声明的维度，或列入台账的 `supplementary`（补充证据，不计入覆盖率）。
- 历史校验：`coverage_history.py` 把基线、台账和豁免与锚点提交及其后的 Git 历史比较，默认档在构建前运行。
  须有完整历史，浅克隆会失败；CI 使用 `fetch-depth: 0`。含锚点的分支只能快进或合并，不能压缩合入。
- EBNF 对账：每条规则须归属某个特性的 `ebnfRules`，或写入 `auxiliaryEbnfRules` 并说明理由。
- 共享文件：`manifest.json` 入口写 `scenarioIds`（如 `SYN-OP-009:normal`）后计入覆盖，未写的只执行、不计入。
- 精确已知缺陷：`tests/Catalog/known-defects.json`。每条必须有 DefectId、Todo 链接、稳定 TestId、
  平台范围、正确期望与实际失败指纹；禁止按名称前缀或异常大类放行。`pr` 接受并列出为 KnownFailure，
  `strict` 失败；修复后必须清理基线，当前通过而基线仍在时门禁失败。
- 环境契约：`tests/Catalog/environment-contracts.json`；每个服务声明 `platforms`、`probe` 与 `requires`，
  `tests/Environment/prepare.py` 校验平台范围、Python/native/TTY 依赖及 Docker Compose，缺依赖返回 3。
  通过后把 `env.json` 路径经 `O8_ENVIRONMENT_PLAN` 传给测试；`prepare.py` 解析 pythonnet 所需的
  libpython 共享库并通过 `PYTHONNET_PYDLL` 注入测试进程。`EnvironmentContractTests` 对请求的服务
  做真实连接（Loopback TCP/HTTP/WS、SQLite、Jint、Python extern、MQTT 连接、MySQL/Postgres SELECT、
  native 编译加载、TTY 伪终端交互），未请求的服务不执行探针。环境档还按 `--environment` 过滤
  `Service=<服务名>` 测试套件，`Service=plan` 的契约用例总是执行。

对账：`python3 tests/Tools/reconcile_results.py --run-dir tests/artifacts/<runId>` 校验七项目计划、
TRX 与 summary 的计数和终态一致。

CI（`.github/workflows/` 共 7 个职责清晰的工作流，全部定时/跨平台/长稳任务归 CI 异步执行）：

| 工作流 | 触发 | 内容 |
|--------|------|------|
| `.github/workflows/conformance-gate.yml` | PR、push 到 master、每周日 02:00（北京时间）、手动 | Linux 七项目默认档（`--gate pr`）+ 契约报告 + `Docs/examples` 三模式全文本运行；周日/手动追加 Windows 与 macOS 默认档 |
| `.github/workflows/codeql.yml` | PR、push 到 master、每周一 04:23（北京时间）、手动 | C#（.NET 10 手动构建）与 GitHub Actions 安全分析，结果上传 Code scanning |
| `.github/workflows/pages.yml` | push 到 master、手动 | 发布 WebAssembly Playground 到 GitHub Pages |
| `.github/workflows/contract-nightly.yml` | 每日 02:00（北京时间）、手动 | `run_tests.py --profile extended --gate pr`（全量矩阵 + 随机程序对比），上传证据与缩小后的失败程序 |
| `.github/workflows/performance-regression.yml` | 每日 03:00（北京时间）、手动 | 生命周期间歇/边界 + 基准 cross-mode/phase5/30 分钟 soak（PR 只跑默认档中的 PerformanceSmoke） |
| `.github/workflows/release.yml` | 打 tag、手动（可选 `pr`/`strict` 门禁） | 默认档门禁 + CLI 语法检查与 `Docs/examples` 三模式运行 + 4 平台打包，tag 推送时自动发布 GitHub Release |
| `.github/workflows/cloud-acceptance.yml` | 手动（`acceptance/<任务>/<短SHA>` 分支） | 候选分支受信任/独立核验专项验收（支持 `default`/`strict`/`platform`/`platform-strict`/`performance`/`soak`/`full` 七档） |

CodeQL 使用默认安全查询集，独立于功能测试运行；首次接入先审查历史告警，再按需配置新增高危/严重问题的合并保护。
工作流本身不修改分支保护规则。公开仓库可使用 Code scanning；私有仓库需确认所属组织已启用 GitHub Code Security。
若仓库已启用 CodeQL default setup，需先切换到 advanced setup，避免与本工作流冲突。
CodeQL 不直接分析 `.old8` 语料，也不替代三模式契约测试、依赖漏洞检查或密钥扫描。
配置依据：[GitHub CodeQL advanced setup](https://docs.github.com/en/code-security/how-tos/find-and-fix-code-vulnerabilities/configure-code-scanning/configuring-advanced-setup-for-code-scanning)。

---

## 4. 新语法的测试顺序

先写契约用例，再逐级实现，前一级不过不进下一级：

**语法测试 → 解释模式 → IL 模式 → 虚拟机模式（含字节码往返）**

完整流程见 [DEVELOPMENT_WORKFLOW.md §1](./DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程)。

### 4.1 Contract：契约用例的统一入口

新语法和 API 的行为用例只用 `Contract` 编写，经 `ConformanceHarness` 执行，不自行创建后端：

```csharp
[Trait("Category", "Conformance")]
public class NameofContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-OP-013-N1", "SYN-OP-013:normal", """
            count <- 1
            PrintLine(nameof(count))
            """, "count"),

        Contract.Error("SYN-OP-013-E2", "SYN-OP-013:unknown_name_negative", """
            x <- 1
            PrintLine(nameof(missing))
            """, code: "NAME_ERROR", line: 2)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#412-nameof-名称解析")
            .StageIn(ExecutionMode.Vm, ExecutionStage.Compile, "Docs/Old8Lang_Grammar.md#412-nameof-名称解析")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Nameof_PassesAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
```

`Cases` 必须是公开静态成员，覆盖率从这里收集用例。完整文件见
`tests/Old8Lang.Tests.Conformance/Language/ControlFlow/NameofContractTests.cs`。

| 写法 | 含义 |
|------|------|
| `Contract.Ok(编号, 场景, 源码, 输出)` | 输出逐字一致，末尾换行可省略 |
| `Contract.OkWithOutputSuffix(编号, 场景, 源码, 输出)` | 断言非空输出后缀；用于此前允许存在不保证格式的诊断输出 |
| `Contract.Error(编号, 场景, 源码, code, line, stage)` | 错误码、行号、阶段都一致；`stage` 默认为执行期 |
| `.Staged()` | 开发期逐级推进，完成后去掉 |
| `.StageIn(模式, 阶段, 文档位置)` | 该模式在其他阶段报同一错误，如 IL 在编译期 |
| `.WithoutRoundTrip(理由)` | 关闭字节码往返。默认执行，关闭须写明理由 |
| `.Also(场景, …)` | 同一段程序还覆盖的其他场景，每一项都须由输出证明 |
| `.ThroughCli("-D", "FLAG")` | 在独立进程中经命令行执行，可附加参数；可能终止进程的程序也用它 |
| `.KnownDefect("CMD-027", ExecutionMode.Il)` | 登记已知缺陷，见 [§4.4](#44-登记已知缺陷)。各模式违反原因不同时可多次调用 |
| `Contract.Undecided(…)` | 正确行为待裁定，只记录现状，见 [§4.5](#45-待裁定) |

需要操作界面（点击按钮、检查窗口文字）时，用 `GuiStep` 写操作与断言，并以 `GuiScenario.Verify` 作为 `CustomVerifier`，
示例见 `Api/GuiAsyncAndWindowCrossModeTests.cs`。

需要附带文件、标准输入或观察全局变量时，用 `with` 补充 `ConformanceCase` 的其他属性，上述要求仍然生效。

布局门禁（`check_layout.py`）对此有两条规则：

- **R-LAYOUT-10**：Conformance 中 `Infrastructure/` 以外的文件不得创建 `LangInterpreter`、`VirtualMachine` 或调用 `Compiler.Compile`。
- **R-LAYOUT-11**：负例必须同时写明错误码和行号，包括直接使用 `ExpectError` 的用例和共享文件清单。

早于规则的存量记在 `tests/Catalog/legacy-contract-debt.json`（25 个文件直接创建后端），按处数计，只减不增。
清单与 Git 历史比较，新增、改名、移动条目或删除清单都会失败。把存量用例改写为 `Contract` 后，运行
`python3 tests/Tools/contract_rules.py --shrink` 移除对应条目。

命令行参数、退出码，以及只能经 `check` 观察的规约导出，用 `CliContract` 编写。它在独立进程中依次运行真实的 Old8Lang.App：

```csharp
new CliContract("API-CLI-002-C2",
    new CliStep(0, "-compile", "throws.old8", "throws.o8c") { Stdout = ["编译成功"], NotInStdout = ["before"] },
    new CliStep(1, "-execute", "throws.o8c") { Stdout = ["before\n", "boom"] })
{
    ScenarioIds = ["API-CLI-002:exit_code"],
    Files = new Dictionary<string, string> { ["throws.old8"] = "PrintLine(\"before\")\nthrow \"boom\"" }
}
```

- 每一步核对退出码、标准输出、标准错误（默认须为空），以及用 `Produces`、`Absent` 声明的产物文件。
- 每个用例使用独立的工作目录和用户目录，不访问网络。
- 证据的模式为 `Cli`。命令行场景只能由它覆盖，它也不能覆盖其他场景，否则门禁失败。
- 完整示例见 `Api/ApiCliContractTests.cs`、`Language/Functions/ContractExportCliTests.cs`。

### 4.2 新增语法/API 必须补的清单与用例

| 变更 | 必须补什么 | 落点 |
|------|------------|------|
| 新语法规则 | 特性条目（ID、来源锚点、`modeExpectation`、场景） | `tests/Catalog/syntax-catalog.json` |
| 新全局函数/实例方法/模块方法 | API 条目（ID、签名锚点、`modeExpectation`、场景维度） | `tests/Catalog/api-catalog.json` |
| 命令行参数 | `CliContract`，至少覆盖退出码、输出和非法参数 | `tests/Old8Lang.Tests.Conformance/Api/ApiCliContractTests.cs` |
| 行为用例 | `Contract.Ok` / `Contract.Error`，每个适用维度至少一条 | `tests/Old8Lang.Tests.Conformance/Language/` 或 `Api/` |
| 语法片段 | 每项语法一个最小片段，矩阵把它放进 17 种语境；缺少片段时测试失败 | `Combinatorial/Matrix/SyntaxSnippets.*.cs` |
| 支持矩阵 | `Docs/MODE_SUPPORT.md` 新增一行，并绑定特性或场景 | `tests/Catalog/mode-support-bindings.json` |
| 跨模式共享文件用例 | 入口 `.old8` + manifest 的 `entries`/`resources` 登记，用 `scenarioIds` 关联场景；负例写明 `errorCode` 与 `line` | `tests/TestFiles/Conformance/` |
| 语法解析细节 | 显式 AST/位置断言（不得只断言 `NotNull`） | `tests/Old8Lang.Tests.Parser/` |
| 后端机制/现场 | 只在对应后端项目验证 | `tests/Old8Lang.Tests.Backends/` |

必跑检查按改动级别选择（详见 [AGENTS.md](../AGENTS.md#ai-分级验证矩阵何时跑什么)）：
- **小功能 / 局部修复**：`python3 tools/dev_check.py --tier small --features <ID>` 或 `--tier small --project <项目> --filter <名>`（仅跑相关测试 + `Docs/examples` 全文本三模式运行，不因未映射文件回退到全量契约）。
- **中等改动 / 新增跨后端特性**：`python3 tools/dev_check.py`（含 Architecture、受影响契约、`Docs/examples` 全文本运行）。
- **大改动 / 公共运行时 / 合入验收**：`python3 tools/dev_check.py --tier full`（等价 `run_tests.py --profile default --configuration Release --gate pr` + `Docs/examples` 全文本运行）。清单悬空、零发现、Skip 或未声明差异均失败。

`dev_check.py` 标准档根据改动的契约文件、清单条目、EBNF 规则、共享文件和 API 实现文件确定特性。其他语言实现（如某个后端的
通用代码）和测试框架无法对应到具体特性，标准档会运行全部契约用例；小功能开发用 `--tier small` 配合 `--features` 或 `--project/--filter` 避免误触发全量契约。
命令行契约和共享文件的真实 CLI 重放在 App 改动时运行，后者在文件桥接改动时也会运行。自检小功能档不能代替大改动合入前的完整门禁。

另有两项自动对账：

- 每种可执行的 AST 节点至少被一个契约用例解析出来，例外写在 `tests/Catalog/ast-node-exemptions.json` 并说明理由。
- `MODE_SUPPORT.md` 每一行都绑定用例。标为支持的模式须有通过的用例；缺陷表与用例登记的缺陷编号须完全一致，
  因此登记新缺陷要加一行，修复后要删掉该行。

### 4.3 三种模式结果不一致时的裁定规则

用例写正确行为，不以任何一种模式的现状为准，多数模式一致也不等于正确。按顺序判断，前一条能得出结论就停止：

1. **书面语义**：[Old8Lang_Grammar.md](./Old8Lang_Grammar.md)、[Old8Lang.ebnf](./Old8Lang.ebnf) 的明确描述。
2. **C# 与 Python 一致**：采用两者的共同行为。
3. **两者不同**：
   - 类型约束、类与重载、作用域、资源释放、异步：参考 C#。
   - 名称绑定、推导式、生成器、容器动态行为：参考 Python。
4. **仍不能确定，或书面语义与两者都相悖**：由维护者决定，不自行选择。

[MODE_SUPPORT.md](./MODE_SUPPORT.md) 描述现状，不能作为第 1 条的依据。

结论落到用例：

| 结论 | 写法 |
|------|------|
| 某些模式不符合正确行为 | 断言正确行为，用 `KnownDefect` 登记违反的模式 |
| 由维护者决定 | 用 `Contract.Undecided` 记录现状和待回答的问题 |
| 既定差异 | 只限**报错阶段不同**（`StageIn`）和**明确不支持的能力**（`ModeOverrides` 加文档位置）。计算结果不同不是既定差异 |

### 4.4 登记已知缺陷

```csharp
Contract.Ok("CMD-035-MOD", "SYN-OP-001:div_mod_zero_negative",
    "PrintLine((1.0 % 0.0000001) < 0.0000001)", "true")
    .KnownDefect("CMD-035", ExecutionMode.Interpreter, ExecutionMode.Il)
```

列出 VM 时包含字节码往返。同时在 `tests/Catalog/known-defects.json` 的 `conformanceEntries` 中为每个失败的模式登记一条，
写明实际的失败表现。条目由工具按执行证据生成，不必手抄：

```bash
python3 tests/Tools/known_defects.py <证据目录>           # 列出需要新增、更新或移除的条目
python3 tests/Tools/known_defects.py <证据目录> --write
```

```json
{ "defectId": "CMD-035", "caseId": "CMD-035-MOD", "mode": "Il", "stage": "Execute",
  "assertionId": "status", "failureContains": ["ZeroDivisionError (Code=ZERO_DIVISION_ERROR): 除零错误"] }
```

以下情况都会失败：没有登记、失败表现与登记不一致、未列出的模式失败、缺陷已修复但登记还在。
严格档不接受任何已知缺陷。只登记已经实测并按 §4.3 裁定的缺陷，不能用它来跳过没查清原因的失败。

工具只处理用例中已经声明归属的失败。已有条目的失败表现变化时它会停下，确认原因后再加 `--accept-changes`。

### 4.5 待裁定

待裁定用例照常执行并留下证据，但**不算覆盖**，严格档失败。

| 写法 | 用途 | 门禁 |
|------|------|------|
| `Contract.Undecided(编号, 场景, 源码, 问题, 当前输出)` | 正确行为待维护者决定，只记录现状；其他模式的表现用 `.ObservedIn` 声明 | 输出变化即失败 |

VM 分层任务已合入，VM 与字节码往返违反契约的用例现在直接使用 `KnownDefect` 登记到 `known-defects.json`；原等待基线入口已删除。

### 4.6 矩阵与随机对比

位于 `tests/Old8Lang.Tests.Conformance/Combinatorial/`，预期都来自语言设计，不取自任何执行模式。

| 内容 | 默认档 | 扩展档 |
|------|--------|--------|
| 类型约束 × 写入点 | 全部组合 | 同左 |
| 语法 × 语境 | 每项语法固定抽 5 种语境，加上已登记缺陷；修复过大范围缺陷的语法保留全部语境；语法有变化的特性跑全部语境 | 全部组合 |
| API × 非法实参 | 每个 API 抽一种，加上已登记缺陷 | 全部组合 |
| 随机程序 | 只跑生成器、求值器和缩小过程的自测 | 从 `O8_RANDOM_SEED` 起生成 `O8_RANDOM_COUNT` 个程序 |

矩阵的缺陷按根因写在 `*Defects.cs` 的规则表中，一条规则对应一个缺陷编号和受影响的组合。规则写多或写少都会失败。

随机对比失败时，程序自动缩小后写入 `tests/artifacts/random/`，文件开头有重现用的种子。落入已登记缺陷的结果按编号归类，
不重复报告。人工确认后，把缩小的程序转成固定用例。重现一次失败：

```bash
O8_RANDOM_SEED=16 O8_RANDOM_COUNT=1 dotnet test tests/Old8Lang.Tests.Conformance \
  --settings tests/RunSettings/extended.runsettings --filter FullyQualifiedName~RandomPrograms_MatchLanguageDesign
```

---

## 5. 测试报告

测试结论落到对应 change 的 `test.md`，不往 `Reports/` 新建报告。无 change 的单点改动在回复里给「命令 + 结果 + 结论」。
`Reports/` 仅作 VM 性能基准输出目录。

与本任务无关的错误记到 `changes/Todo.md`；不再使用的测试文件及时删除。

---

## 6. 覆盖率

```bash
python3 tests/Tools/run_tests.py --profile default --gate pr
# 或在单项目上：
dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj --collect:"XPlat Code Coverage"
```

新功能建议至少 80% 覆盖率；Bug 修复必须补回归测试。
