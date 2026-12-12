# Old8Lang 测试指南

本文是 Old8Lang 测试相关约定的**唯一权威说明**：测试怎么跑、测试代码与资源放哪、失败怎么判定，都以此为准。
代理（AI）在动手写测试前先读本文件，并按 `AGENTS.md` 末尾索引定位到需要的章节。

相关文档：语法定义 [Old8Lang.ebnf](./Old8Lang.ebnf) / [Old8Lang_Grammar.md](./Old8Lang_Grammar.md)，
开发流程 [DEVELOPMENT_WORKFLOW.md](./DEVELOPMENT_WORKFLOW.md)，模式支持 [MODE_SUPPORT.md](./MODE_SUPPORT.md)。

---

## 1. 七个测试项目

`tests/` 下是七个可发现的 xUnit 项目和一个非测试工具库：

| 项目 | 职责 |
|------|------|
| `Old8Lang.Tests.Parser` | 词法、预处理、语法、AST 与语法诊断 |
| `Old8Lang.Tests.Conformance` | 三模式共享契约、Api 语言绑定、组合与文件桥接 |
| `Old8Lang.Tests.Runtime` | 运行时值、类型系统、分派、诊断与并发机制 |
| `Old8Lang.Tests.Backends` | 解释 / IL / 字节码后端的专属机制与现场验证 |
| `Old8Lang.Tests.Libraries` | 库的直接 C# 能力 |
| `Old8Lang.Tests.LanguageServer` | LSP 协议端到端与文档状态 |
| `Old8Lang.Tests.Integration` | CLI、项目系统、程序集边界与测试工具自测 |
| `Old8Lang.Tests.Shared` | 非测试工具库（IO、进程、配置、产物），禁止导入测试 SDK |

职责边界与逐文件清单见 [file-layout.md](../changes/2026-12-08-测试职责收敛与去重方案/file-layout.md)。
布局与依赖边界由 `tests/Tools/check_layout.py` 与 `Old8Lang.Tests.Integration/Architecture/` 校验。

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
- 返回码：0 门禁接受；1 未登记失败 / 缺陷表现变化 / strict 失败；2 计划、发现或结果基础设施错误；3 必需环境缺失。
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
| 默认档 | `tests/RunSettings/default.runsettings` | 排除 Performance 与 EnvironmentRequired，包含 PerformanceSmoke |
| 性能档 | `tests/RunSettings/performance.runsettings` | Performance + PerformanceSmoke |
| 环境档 | `tests/RunSettings/environment.runsettings` | EnvironmentRequired |
| 扩展档 | `tests/RunSettings/extended.runsettings` | 排除 EnvironmentRequired 的其余用例 |

性能档必须显式替换默认 runsettings；不能把多个 TestCaseFilter 叠加成零匹配。
内存测试分开验证结果、分配和可回收性：全进程 `GC.GetTotalMemory` 前后差可能为负，
不能用净增量证明分配；同步负载可用 `GC.GetAllocatedBytesForCurrentThread`，并先校验完整结果。

---

## 2. 测试资源（`tests/TestFiles/`）

测试项目构建时会把 `tests/TestFiles/**` 复制到输出目录的 `TestFiles/` 下；C# 测试按用途分组引用。
入口和依赖由 manifest / `resource-index.json` 显式登记，**不按扩展名扫描执行**。

### 2.1 `.old8` 文件规范

- 扩展名 `.old8`，注释用 `//`，用 `PrintLine` 打印结果。
- **期望失败**的用例在文件最后一行写 `error`（大小写不敏感）。
- 共享文件契约（`tests/TestFiles/Conformance/`）必须在同目录 `manifest.json` 登记入口、期望 stdout /
  错误阶段与行号、依赖资源；未登记为入口的文件只作资源。

### 2.2 目录归属

| 用途 | 目录 |
|------|------|
| Parser 语料 | `tests/TestFiles/Parser/Syntax/` |
| 解释 / IL / VM 语料 | `tests/TestFiles/Backends/{Interpreter,Compiler,VirtualMachine}/` |
| 三模式共享契约 | `tests/TestFiles/Conformance/` |
| 库资源 | `tests/TestFiles/Libraries/` |
| 项目/CLI 集成资源 | `tests/TestFiles/Integration/Projects/` |
| 人工场景 | `tests/TestFiles/Manual/` |
| 性能输入 | `tests/TestFiles/Performance/` |
| 工具脚本 | `tests/TestFiles/Scripts/` |

旧的四个模式 runner 已退役；单个 `.old8` 用 CLI 验证：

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
- 迁移映射：`tests/Catalog/migration-map.json`（742 个旧文件、7,686 个方法及去向；
  `check_layout.py` 同时校验每个目标路径存在、项目归属一致且无占位符，整文件去重删除以
  `dedup-map.json` 的 `deletedTarget` 登记为准）
- 场景清单：`tests/Catalog/scenario-catalog.json`。新增/修改 Conformance 用例后先运行
  `ScenarioInventoryTests` 刷新 `TestResults/conformance-inventory.json`，再运行
  `python3 tests/Tools/update_scenario_catalog.py` 重生成；契约报告会拒绝未登记用例。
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

CI：

| 工作流 | 触发 | 内容 |
|--------|------|------|
| `.github/workflows/conformance-gate.yml` | PR、push、手动；每周 Windows/macOS 完整档 | `run_tests.py --profile default --gate pr` + 契约报告 |
| `.github/workflows/ci-cd.yml` | tag | 严格默认档 + CLI 真实启动验收 |
| `.github/workflows/performance-regression.yml` | nightly、手动 | 生命周期间歇/边界 + 基准 cross-mode/phase5/soak（PR 只跑默认档中的 PerformanceSmoke） |
| `.github/workflows/codeql.yml` | PR、push 到 master、每周一 04:23（北京时间）、手动 | C#（.NET 10 手动构建）与 GitHub Actions 安全分析，结果上传 Code scanning |

CodeQL 使用默认安全查询集，独立于功能测试运行；首次接入先审查历史告警，再按需配置新增高危/严重问题的合并保护。
工作流本身不修改分支保护规则。公开仓库可使用 Code scanning；私有仓库需确认所属组织已启用 GitHub Code Security。
若仓库已启用 CodeQL default setup，需先切换到 advanced setup，避免与本工作流冲突。
CodeQL 不直接分析 `.old8` 语料，也不替代三模式契约测试、依赖漏洞检查或密钥扫描。
配置依据：[GitHub CodeQL advanced setup](https://docs.github.com/en/code-security/how-tos/find-and-fix-code-vulnerabilities/configure-code-scanning/configuring-advanced-setup-for-code-scanning)。

---

## 4. 新语法的测试顺序

新增语法必须逐级推进，前一级不过不进下一级：

**语法测试 → 解释模式 → IL 模式 → 虚拟机模式**

完整流程见 [DEVELOPMENT_WORKFLOW.md §1](./DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程)。

### 4.1 新增语法/API 必须补的清单与用例

| 变更 | 必须补什么 | 落点 |
|------|------------|------|
| 新语法规则 | 特性条目（ID、来源锚点、`modeExpectation`、场景） | `tests/Catalog/syntax-catalog.json` |
| 新全局函数/实例方法/模块方法 | API 条目（ID、签名锚点、`modeExpectation`、场景维度） | `tests/Catalog/api-catalog.json` |
| 行为用例 | `ConformanceCase`：正常例断言值/输出/副作用，负例 `ExpectError(stage, errorCode, line)` | `tests/Old8Lang.Tests.Conformance/Language/` 或 `Api/` |
| 跨模式共享文件用例 | 入口 `.old8` + manifest 的 `entries`/`resources` 登记 | `tests/TestFiles/Conformance/` |
| 语法解析细节 | 显式 AST/位置断言（不得只断言 `NotNull`） | `tests/Old8Lang.Tests.Parser/` |
| 后端机制/现场 | 只在对应后端项目验证 | `tests/Old8Lang.Tests.Backends/` |

必跑检查：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj`、
`python3 tests/Tools/run_tests.py --profile default --gate pr`。清单悬空、零发现、Skip 或未声明差异均失败。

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
