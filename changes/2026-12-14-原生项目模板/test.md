# 验证记录与测试计划

[需求编号](spec.md) · [技术设计](design.md) · [进度](task.md)

## 1. 已验证的现状 · 2026-12-14

使用工作区已有的 `apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll`，在仓库外创建临时用户项目，通过 `dotnet <绝对 DLL 路径> <参数>` 调用。以下仅为既有 CLI 的行为抽样，未重新构建，不能据此证明当前源码或新模板已通过验收。临时项目已清理。

| 参数和操作 | 观察结果 |
|---|---|
| `init -y` | 退出 0，生成 src/main.old8、tests/test_main.old8、项目配置等文件 |
| `run start` | development / interpreter，输出 Hello, Old8Lang!、项目名和版本，退出 0 |
| `run test`，保留原始文件 | 打印所有测试通过，退出 0，文件内没有断言 |
| 临时项目测试入口换成 `Assert.Equal(2, 1 + 1)`，执行 `run test` | 退出 0 |
| 将期望值改成 3，执行 `run test` | ASSERTION_ERROR，退出 1 |
| [设计 §6](design.md#6-测试模板如何避免误报成功) 中的统计检查，执行 `run test` | 总数 1，通过 1，失败 0，退出 0 |
| 同一用例期望改为 3 | 总数 1，通过 0，失败 1，最终断言失败，退出 1 |
| 移除 Describe 注册，保留统计检查 | 总数 0，通过 0，失败 0，总数断言失败，退出 1 |

未实测正式模板中的跨文件业务调用、IL/VM、安装器、远程签名链或 HTTP 回调。本次仅编写方案，无新增产品代码，不运行全套产品回归。

## 2. 实施后的测试矩阵（全部待执行）

测试默认在隔离的用户目录、项目目录和仓库替身中运行。安装与卸载前后对当前项目文件、全局仓库配置和普通依赖缓存做摘要比对。不得向公共仓库发布测试包或使用用户真实凭据。

| 组别 | 正常路径 | 失败及边界 | 断言 |
|---|---|---|---|
| G1 命令与分派 | list、帮助、参数换序、四种 -n/-o 组合、中文名及含空格父目录 | 未知短名、缺值、重复项、非法名称、所在项目有无效 DSL 插件 | 帮助不写盘，错误返回 1，模板命令不加载插件，普通命令保持原行为 |
| G2 清单与写入 | copy、text、append、project、条件分支、点文件及空 dll 目录 | 未知字段、非法 when、源缺失、绝对路径、父级回退、链接、归一化重名、只读目标、提交冲突 | 输出清单准确，无越界写入，旧文件摘要不变，临时资源可清理 |
| G3 官方项目 | console 有无测试、library、init 的默认与自定义入口，实际执行 start/test/build | 故意改坏业务函数、移除全部用例、已有 README 和环境文件 | 文件树、配置、脚本和说明一致，无测试时无 test 键，失败与零用例均非零退出 |
| G4 本地包 | 安装双模板包、重复安装、移除源后离线创建、升级、卸载 | 内置短名冲突、包内第二项无效、同版本不同摘要、写入中断、坏索引 | 整包提交，旧版本可用，无幽灵条目，不影响已生成项目 |
| G5 远程包 | 最新稳定版、精确版本、原源升级、显式回退、批量更新 | 断网、错误身份、签名缺失或不可信、摘要不符、解压超限、跨源跳转、部分更新失败 | 激活前验证，失败保留原版，凭据不得出现在日志和索引 |
| G6 WebAPI | 生成项目，先 test 再 start，对四条路由发真实请求，验证端口覆盖和 Ctrl+C | 端口 0、65536、占用，400/404/405/413/415/500/503，客户端断开、队列满、回调抛错 | 比对 JSON 结构、状态码、媒体类型和 Allow，错误后下一次请求成功，退出后端口可重新绑定 |
| G7 兼容与发布 | 发布产物在干净环境离线创建，验证 init、普通 install、Net 客户端及架构边界 | 缺少 Web 组件、未知模板格式、不同工作目录、不同操作系统 | 普通项目运行不受影响，未支持能力明确报错，帮助与实测一致 |

### G6 的进程测试细节

- 服务端库测试可请求系统分配临时端口，模板 CLI 仍拒绝用户传入端口 0。CLI 场景在隔离环境选择可用端口，检测占用并对测试基础设施的竞争做有限重试。
- 等待明确的监听成功信号和健康请求，设置总截止时间，不用固定休眠推断就绪。每个用例在 finally 中回收进程和临时文件，失败时保留脱敏标准输出与错误输出。
- 异常、取消、停止和并发场景用可控测试处理器触发，无需把故障路由放进正式模板。用不同请求标识验证响应无串扰。并发与性能用例按仓库要求进入 Performance 档。
- 真实外部环境或凭据依赖标为 EnvironmentRequired。默认档用本地替身覆盖确定性行为，单独记录依赖外部服务的实测结果。

## 3. 测试归属和命令

按 [TESTING_GUIDE §1–§4](../../Docs/TESTING_GUIDE.md) 分配。CLI、项目系统、模板安装和跨进程测试放 Integration，服务端 CLR 能力放 Libraries，语言绑定放 Conformance，后端机制放 Backends。产品模板位于 templates，独立测试语料按用途放 tests/TestFiles，跨模式入口及资源登记到 Conformance/manifest.json。新增模块 API 同步 tests/Catalog/api-catalog.json 和对应场景。

对新增语言侧示例按语法、解释、IL、VM 顺序验证，前一级失败先定位。WebAPI 首版只承诺解释模式，其他模式单列实测结果和限制。长驻服务由测试宿主控制生命周期。改装配或作用域后运行架构测试。

```bash
dotnet build Old8Lang.slnx
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj
dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/run_tests.py --profile performance --gate strict
```

## 4. 后续记录格式

按日期追加提交版本、操作系统、CLI 和运行时版本、命令、测试组、发现数、通过数、失败与跳过原因、复现步骤、对应 AC 和是否允许交付。未执行与已通过分开记录。与本任务无关的失败登记到 changes/Todo.md。

---

## 5. 实施与验收实测记录 · 2026-12-14

- **基线提交**：`e73c53bf`（含本次原生项目模板与 `Net.WebApiServer` 工作区改动）
- **操作系统**：`Darwin 27.2.0 arm64`（macOS）
- **SDK / 目标运行时**：.NET SDK `11.0.100`，目标框架 `net10.0`（`Microsoft.NETCore.App 10.0.0`）
- **P0-B 远程包协议核查结论**：核对 `Old8Lang.PackageManager.Core 1.2.0` 的 `PackageArchiveService` 与 `RemotePackageSource` 后确认：现有归档验证仅识别 `o8package.json`/`package.json`（不识别 `o8templates.json`），且远程 `v3` 下载端点未提供解包前签名获取接口。按 `spec.md §4` 与 `design.md §4.3` 约定，本期不填充假入口、不公开未验证的远程模板安装（`G5` / `AC06` 暂缓，调用远程包名时明确报错返回 1），仅交付已完整验证的本地目录快照安装能力（`G4` / `AC05`）。

### 5.1 实测命令与结果

| 测试组 | 执行命令 | 发现数 | 通过 | 失败 | 跳过 | 结论 |
|---|---|---:|---:|---:|---:|---|
| 构建 | `dotnet build Old8Lang.slnx -c Release --no-restore` | 34 项目 | 34 | 0 | 0 | 0 警告 0 错误 |
| G1 / G2 / G3 / G4 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~TemplateCoreAndValidationTests\|FullyQualifiedName~NewCommandCliTests\|FullyQualifiedName~InitAndRunScriptTests"` | 23 | 23 | 0 | 0 | 全部通过 |
| G6（库级） | `dotnet test tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj -c Release --filter "FullyQualifiedName~WebApiHttpServerTests"` | 3 | 3 | 0 | 0 | 全部通过（0 警告） |
| G6（端到端） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~WebApiTemplateEndToEndTests"` | 3 | 3 | 0 | 0 | 全部通过 |
| 架构边界 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 74 | 74 | 0 | 0 | 全部通过 |
| G7（发布产物） | `dotnet publish apps/Old8Lang.App/Old8Lang.App.csproj -c Release -o <tmp>` + 仓外干净目录离线创建并执行 `console --tests` / `library` / `webapi --tests` | 1 套件 | 全部 | 0 | 0 | 通过；`runtimeconfig.json` 仅依赖 `Microsoft.NETCore.App 10.0.0`，无 ASP.NET Core 依赖 |
| 全量默认档回归 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（`runId: 20261214T143757Z-7cf2e502`） | 5888 | 5886 | 0 | 2 | 通过（Parser 1093/1093、Conformance 1035/1035、Runtime 285/285、Backends 2486/2488 含 2 既有跳过、Libraries 147/147、LanguageServer 563/563、Integration 277/277） |
| G5（远程包） | 未执行（依赖外部 `Old8Lang.PackageManager` 协议升级） | - | - | - | - | 未公开远程安装，本地安装与冲突/卸载已由 G4 覆盖 |

### 5.2 验收标准（AC）核对

| 编号 | 状态 | 依据 |
|---|---|---|
| AC01 | 已通过 | G1、G7 发布产物离线列出/创建/运行 `console`、`library`、`webapi` |
| AC02 | 已通过 | G1 四种 `-n`/`-o` 组合、参数换序、中文名与含空格父目录、DSL 插件隔离；G2 严格清单校验与冲突保护 |
| AC03 | 已通过 | G3 `console` 有无 `--tests` 文件/脚本/README 同步，改坏业务函数及零用例均返回非零 |
| AC04 | 已通过 | `InitAndRunScriptTests`、`NewCommandCliTests.G3_LibraryTemplateAndInitCompatibility` 验证旧 `init`、已有文件保护与 `library` 构建 |
| AC05 | 已通过 | `NewCommandCliTests.G4_LocalTemplatePackageLifecycle_ConflictsAndCorruptRegistryRecovery` 验证多模板安装、幂等、删源离线创建、冲突拒绝、升级、卸载与坏索引保留 |
| AC06 | 暂缓 | P0-B 核查确认外部包仓库客户端/协议暂不支持纯模板包与下载前签名验证；CLI 已明确限制为本地安装 |
| AC07 | 已通过 | `WebApiHttpServerTests` 与 `WebApiTemplateEndToEndTests` 验证四条路由、400/404/405/413/415/500/503、端口覆盖、闭包状态、异常隔离、循环引用与优雅停机；普通 CLI 无 Web 框架依赖 |
| AC08 | 已通过 | 已同步 `Docs/CLI_GUIDE.md`、`Docs/ENVIRONMENT_GUIDE.md`、`Docs/API_REFERENCE.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md` 并附完整实测记录 |

**交付结论**：**允许交付第一批与 WebAPI 稳定能力**（`console`、`library`、`webapi` 内置模板、本地模板包安装/卸载、`init` 兼容与 `Net.WebApiServer` 解释模式服务端）；远程模板仓库安装（AC06）继续保留为未启用状态直至包管理协议独立升级。

---

## 6. P4 远程模板包协同升级与 G5 验收实测记录 · 2026-12-15

- **协同仓库**：
  - `Old8Lang.PackageManager`（`Old8Lang.PackageManager.Core 1.3.0` + `Old8Lang.PackageManager.Server` EF Migration `AddPackageType`）
  - `Old8Lang`（`Old8Lang.ProjectSystem` 升级引用 `Old8Lang.PackageManager.Core 1.3.0`、`Old8Lang.App`、`Old8Lang.Tests.Integration`）
- **操作系统**：`Darwin arm64`（macOS）
- **SDK / 目标运行时**：.NET SDK `11.0.100`，目标框架 `net10.0`

### 6.1 实测命令与结果

| 仓库 / 测试组 | 执行命令 | 发现数 | 通过 | 失败 | 跳过 | 结论 |
|---|---|---:|---:|---:|---:|---|
| `Old8Lang.PackageManager` 全量测试（含 `TemplatePackageProtocolTests`） | `dotnet test Old8Lang.PackageManager.sln -c Release` | 117 | 117 | 0 | 0 | 全部通过（覆盖纯模板包打包/签名/发布、双向类型隔离、`/signature` 下载、发布者信任与跨源重定向拦截） |
| `Old8Lang.PackageManager.Core` 打包 | `dotnet pack Old8Lang.PackageManager.Core.csproj -c Release -o artifacts/nupkg` | 1 包 | 1 | 0 | 0 | 生成 `Old8Lang.PackageManager.Core.1.3.0.nupkg` |
| `Old8Lang` 解决方案构建 | `dotnet build Old8Lang.slnx -c Release --no-restore` | 36 项目 | 36 | 0 | 0 | 0 警告 0 错误 |
| G5（远程模板包端到端与安全边界） | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~RemoteTemplatePackageG5Tests"` | 3 | 3 | 0 | 0 | 全部通过（最新稳定版、精确版本、显式回退、原源升级、批量更新、部分失败保留旧版、断网、401、签名缺失/不可信、摘要不符、ZIP 炸弹超限、跨源跳转、类型隔离、凭据同源隔离与脱敏、`publish` 纯模板包） |
| 架构边界 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 74 | 74 | 0 | 0 | 全部通过 |
| `Old8Lang` 全量默认档回归 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（`runId: 20261215T153641Z-5b2f4a35`） | 6194 | 6192 | 0 | 2 | 通过（Parser 1102/1102、Conformance 1071/1071、Runtime 287/287、Backends 2522/2524 含 2 既有跳过、Libraries 170/170、LanguageServer 608/608、Integration 432/432） |

### 6.2 AC06 验收核对

| 编号 | 状态 | 依据 |
|---|---|---|
| AC06 | **已通过** | `TemplatePackageProtocolTests`（PackageManager 侧）与 `RemoteTemplatePackageG5Tests`（Old8Lang CLI 侧）验证指定版本、最新稳定版、可信发布者签名校验、原源升级、显式回退、批量更新、类型隔离、受限解包与凭据脱敏，且已生成项目内容不变 |

**最终交付结论**：**AC01–AC08 全部通过，允许交付完整原生项目模板能力（含本地与远程模板包安装、更新与回退）。**
