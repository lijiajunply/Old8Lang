# 验证记录与验收计划

## 2026-12-15 已执行

基线 `4ab0e00f`。本次仅新增方案和索引，以下验证已有功能。

| 命令 | 结果 |
|---|---|
| `cd vscode-old8lang && npm test` | 通过。含 TextMate、项目创建工具与 CLI JSON、LSP stdio、重启与重复关闭、DAP stdio。使用本地可用二进制，未启动真实扩展宿主。 |
| `unzip -Z1 vscode-old8lang/old8lang-0.3.0.vsix` | 本地包有 extension/out/extension.js、extension/server/Old8Lang.LanguageServer.dll，未列出 Old8Lang.App.dll。未检查其他分发版本。 |
| `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-build --settings tests/RunSettings/default.runsettings` | 563 通过，0 失败，0 跳过。 |

沙箱内首轮出现 MSBuild 服务连接超时和 VSTest 绑定套接字权限错误，以上 .NET 结论取自沙箱外重跑。未跑七项目全量、桌面交互、真实 VSIX 安装或性能测量。

## 2026-12-15 首个里程碑 0 / 1A / 1B 实施验证

共享样例位于 `samples/`（项目 A/B、重名、提取 unsafe、无效清单、工具夹具与 `context-contract.json`），由 TS 与 C# 测试共同读取；审核修复后静态样例已迁至 `tests/TestFiles/Integration/Ide/`，夹具改为临时生成（见下节）。实现工作区未提交。

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --disable-build-servers -m:1 --filter "FullyQualifiedName~SafetyGateTests\|FullyQualifiedName~CodeActionHandlerTests"` | 通过 21/21（其中新增 `SafetyGateTests` 12 项）。 |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings` | 通过 575/575，0 失败，0 跳过（基线 563，含新增安全门禁用例）。 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --disable-build-servers -m:1 --filter "FullyQualifiedName~IdeWorkspaceEditSafetyTests"` | 通过 10/10。 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings` | 最终通过 377/377，0 失败，0 跳过。首轮 376/377：`IdeExecutionSessionTests` 暴露 1A 回归（同一项目内切换活动标签未刷新“当前文件”运行目标），已修复并在最终轮验证；同时按 design 更新 IL 模式调试用例为“选择临时调试后端或取消”，不再隐式禁用。 |
| `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `cd vscode-old8lang && npm test` | 全部通过：TextMate、共享 1A resolution contract（上下文、工具、参数、cwd、模式、环境、不可用原因）、LSP stdio 与重启/重复关闭、DAP stdio。未启动真实扩展宿主。 |

### 未验证与限制

- 真实桌面 GUI 交互（Avalonia 窗口中的多文件预览确认、冲突刷新、编辑器内撤销）未执行；桌面端结论来自协调器、ViewModel、AvaloniaEdit 文档编辑测试和 Release 构建。
- 真实 VS Code 扩展宿主、干净配置下的 VSIX 安装、独立分发版本与仓库外首次运行手工流程未验证；仅验证 TypeScript 测试、stdio 协议与本地可用二进制。
- 计划 0 的真实安装环境复现与 A 的独立安装验证受环境限制未完成，`task.md` 中对应复选项保持未勾选。
- 未运行七项目全量默认档与性能档；本轮只跑 LanguageServer、Integration、解决方案构建和扩展测试，性能预算按计划留待固定机器采样。

## 2026-12-15 审核问题修复验证

针对 `ide-lsp-review` 审核结论逐项修复并补充回归；共享静态样例位于 `tests/TestFiles/Integration/Ide/`，夹具 DLL/伪源码仓库由 C# 与 TS 测试在临时副本中动态生成，不再依赖 `changes/` 或 gitignored 文件。

| 审核项 | 修复与回归 |
|---|---|
| 1 PATH CLI 误用于 LSP/Worker | `ToolPathsResolver` 仅 CLI 探测 PATH，LSP/Worker 不可用时提示随附工具/设置/构建项目；新增 `ToolPathsResolver_PathCli_IsNeverUsedForLspOrWorker`。 |
| 2 VS Code 资源作用域与状态栏 environment | `environment`、`compiler.mode` 等配置声明 `scope: resource`；扩展/DAP/项目命令通过共享 `ScopedOld8LangSettings` 按文档或项目根 URI 读取；状态栏与 QuickPick 摘要传入 environment；TS 测试覆盖多根 A(dev)/B(prod) 与摘要文本。 |
| 3 夹具被 gitignore 忽略、测试依赖 changes/ | 静态样例迁至 `tests/TestFiles/Integration/Ide/`；C# `PreparedSamples` 与 TS `testResolutionContract` 均在临时目录复制样例并动态创建夹具 DLL、可执行 `old8lang` 与伪仓库；`changes/.../samples` 已移除。 |
| 4 跨文件重命名冲突与字典首键 | `BuildCrossFileRename` 校验顶层与可见局部同名冲突；`IsNamedArgumentKey` 排除 `{` 前导；清理重复成员检查与冗余 targetUri；新增对应 `SafetyGateTests`。 |
| 5 提取函数嵌套局部函数与缩进 | 拒绝嵌套作用域符号与局部函数引用，保留调用点首行缩进；新增 3 项 `SafetyGateTests`。 |
| 6 未命名标签崩溃/临时调试偏好/只读预检 | 启动前拦截未命名脏标签；临时调试不再写回 `Debug.DebugMode`；捕获磁盘文件检查 `FileInfo.IsReadOnly`；新增 `MainViewModel_UntitledDirtyTab_AbortsRunAndDebugWithoutCrashing`、`MainViewModel_WorkspaceEdit_RejectsReadOnlyDiskFileWithoutWriting`。 |
| 7 未信任工作区与桌面设置路径 UI | `package.json` 增加 `capabilities.untrustedWorkspaces`（`supported: limited`、restrictedConfigurations 与说明）；运行/检查/性能分析/调试 launch（含 DAP descriptor 与 launch 配置解析）/项目脚本/入口/任务提供器/新建项目/模板安装均检查 `workspace.isTrusted`；桌面设置页暴露工具路径与开发仓库目录并支持搜索/重置，新增 `SettingsViewModel_ExposesAndPersistsToolPathsAndRepositoryRoot`。 |
| 8 VS Code untitled 另存误判与 CRLF | `saveDocumentCheckingVersion` 通过打开事件/当前文档解析另存后的新 file 文档并校验磁盘文本，调用方使用返回文档；新增 `resolveDocumentSaveResult` 单测；`extension.ts` 行尾统一 LF 并由测试断言。 |

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-build --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings` | 通过 580/580，0 失败，0 跳过。 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings` | 通过 381/381，0 失败，0 跳过。 |
| `cd vscode-old8lang && npm test` | 全部通过：TextMate、项目创建工具、共享 1A 契约（临时夹具）、新增扩展契约（资源作用域/多根环境与摘要/未信任策略/untitled 另存/源码作用域与行尾守卫）、LSP stdio 与重启/重复关闭、DAP stdio。 |

### 审核修复后仍未解决/未验证

- 真实桌面 GUI（Avalonia 窗口中的设置页工具路径编辑、只读文件拦截、未命名标签交互）与真实 VS Code 扩展宿主（多根 `.vscode/settings.json` 生效、untitled 另存事件、未信任工作区 restrictedConfigurations 行为、DAP descriptor 实际启动）未在本环境运行；当前验证限于编译后的纯逻辑模块、ViewModel/协调器测试、stdio 自动化与源码契约检查。
- 真实 VSIX 打包安装、独立安装环境首次运行与仓库外手工修复流程仍未验证，`task.md` 对应复选项保持未勾选。
- 未运行七项目全量默认档与性能档；本轮回归范围为上述 LanguageServer、Integration、解决方案构建与扩展测试。

## 2026-12-15 复审遗留两项修复验证

| 复审项 | 核实与修复 |
|---|---|
| 1 未信任 VS Code 工作区 LSP 自动探测 | 核实 `resolveToolForExtension` 原先把 `workspaceRoots` 与工作区 `workingDirectory` 传给 `resolveTool`，未信任时仍可能经仓库探测或显式源码工程执行工作区 DLL/csproj。新增 `resolveExtensionTool`（`toolResolution.ts`）与 `resolveTool` 的 `trustedToolSourcesOnly` 模式：未信任时只读取用户级全局显式工具路径（必须为绝对路径）与扩展随附工具，不传工作区根/工作目录/源码工程/仓库设置并禁用 PATH 与仓库自动探测；`extension.ts` 经该入口解析。新增 `testUntrustedToolResolution`：临时夹具含 `Old8Lang.slnx`、LSP/CLI DLL 与 csproj，以及指向这些文件的工作区设置；验证未信任 LSP/CLI 均返回未受信原因且不解析工作区仓库、随附 DLL 仍可用且忽略工作区 `dotnet.path`、全局显式绝对路径可用、相对全局路径被拒绝；同一夹具在受信任工作区仍解析仓库 LSP。 |
| 2 23 个未跟踪 NuGet 临时文件 | 用 `git status --porcelain=v1 --untracked-files=all` 精确列出 23 个文件：22 个项目目录下 `.nuget/NuGet/NuGet.Config`（时间戳 2026-12-15 17:04:34，内容为默认 nuget.org 配置，与已跟踪根 `.nuget/NuGet/NuGet.Config` 相同）及 `tests/Old8Lang.Tests.LanguageServer/.local/share/NuGet/Migrations/1`（17:04:35，0 字节）；逐一确认未被 git 跟踪后仅删除这 23 个文件与空目录。`.gitignore` 增加 `/*/.nuget/`、`/apps/*/.nuget/`、`/libs/*/.nuget/`、`/tests/*/.nuget/`、`/**/.local/share/NuGet/`；`git check-ignore -v` 确认命中，根 `.nuget/NuGet/NuGet.Config` 保持跟踪，清理后 `git status` 不再出现这些临时文件。 |

| 命令 | 结果 |
|---|---|
| `cd vscode-old8lang && npx tsc --noEmit` | 通过。 |
| `cd vscode-old8lang && npm test` | 全部通过：新增 `untrusted workspace tool resolution`，以及 TextMate、项目创建工具、共享 1A 契约、扩展契约、LSP stdio 与重启/重复关闭、DAP stdio。 |

仍受环境限制：未在真实 VS Code 扩展宿主中复验未信任工作区行为（本轮验证为编译后的纯逻辑模块与临时夹具测试）；未重新运行 .NET 测试（本轮无 C# 改动）。

## 2026-12-15 最终默认档门禁

- `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q`：通过，0 警告、0 错误。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build`：通过，运行 ID `20261215T104339Z-992e7d33`。Parser 1098、Conformance 1071、Runtime 285、Backends 2522、Libraries 170、LanguageServer 580、Integration 381 项通过；Backends 另有 2 项跳过，无失败或基础设施错误。
- 首次默认构建因 MSBuild 服务器连接超时退出；沙箱内无构建重跑因测试运行器创建本地套接字被拒绝而零发现。上述成功门禁在禁用构建服务器完成构建后、允许本地套接字的环境中运行。
- 性能档以及下列真实安装和交互验收仍未执行。

## 实施时逐端验收，均待执行

在临时目录准备独立项目 A、B，路径含中文和空格，配置不同入口、环境和同名导出。分别在桌面发布版和干净的 VS Code 配置中执行。桌面若只支持单根，用切换工作区和嵌套项目验证隔离。每条记录版本、系统、操作、期望、实际和脱敏日志。

| 场景 | 操作 | 通过条件 |
|---|---|---|
| A 安装 | 仓库外打开 B，依次模拟 CLI 缺失、路径错误、选择有效工具 | 仍可编辑，提示可修复，修复后不用复制仓库即可运行 |
| B 上下文 | 从 A 切到 B，运行、检查、分析、调试，取消一次保存 | 参数与 cwd 指向 B，显示的模式与实际一致，取消时无子进程 |
| B 断点 | 解释和 VM 在 main 可执行行停下，再从 IL 发起调试，检查自定义 launch | 验证行号和局部变量，IL 不静默切换，显式配置保留 |
| C 保护 | 选择半条语句、捕获局部变量或已有同名函数，再在预览后改文件 | 危险操作禁用或提示刷新，文件无部分覆盖 |
| D 绑定 | 同名导出、后导入覆盖、别名、局部遮蔽、未保存修改、移动与删除 | 跳转和引用集合一致，重命名不改无关项目，导入保留注释和 CRLF，可一次撤销 |
| D 容量 | 两根共超过 1000 个文件，查询末尾文件，边索引边输入 | 完成前有明确状态，完成后能找到目标，旧诊断不覆盖新版本 |
| E 测试 | 成功、失败、同名、动态注册、零匹配、取消，重跑失败项 | 结果与实际执行集合相符，失败能定位，脚本级入口不虚报用例数 |
| F 会话 | 定义变量，下一次读取，触发错误后继续，切项目并重置 | 同会话保留状态，错误行可定位，不跨项目共享，关闭后子进程退出 |

自动化分工遵循[测试指南](../../Docs/TESTING_GUIDE.md#1-七个测试项目)。LanguageServer 覆盖绑定和版本，Integration 覆盖 CLI、桌面服务与协议，扩展增加真实宿主安装测试。项目资源走现有测试目录与清单，避免向跟踪夹具写入会话。性能与并发测试标记 Performance，使用 performance.runsettings。固定机器分别记录冷启动、热补全和诊断的中位数、P95、峰值内存与样本量。若改变模块装配或作用域派生，追加 Architecture 测试。
