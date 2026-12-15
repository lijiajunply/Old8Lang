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

## 2026-12-15 D 批：项目索引、绑定、诊断、导入修复与补全附加编辑

新增服务：`ModuleImportExtractor`（AST 与 token 提取 import/别名位置）、`ProjectContextResolver`（最近 `o8package.json` → 项目根）、`BindingResolver`（词法作用域 → 实际 import → 模块导出 → 同项目唯一候选推测；引用、重命名与自动导入候选共享）、`AutoImportPlanner`（保留头部注释/宏/条件编译边界/导入顺序/换行）、`WorkspaceIndexStatus` 与 `old8lang/workspaceIndex*` 自定义请求。重命名测试由“无 import 也跨文件改写”改为“必须实际导入，独立脚本仅可推测导航”，并保留同项目同名导出各自绑定仅改本文件的正例。

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings` | 通过 598/598，0 失败，0 跳过。含 `ProjectBindingResolverTests` 7 项、`AutoImportTests` 7 项、`WorkspaceIndexTests` 新增预算/监听/版本快照/项目隔离 5 项。 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings` | 通过 384/384，0 失败，0 跳过。含 `WorkspaceIndexStatusTests` 2 项与真实 LSP 进程 `LspClient_WorkspaceIndexStatusAndBudgetControl`（状态、追加预算、重建）。 |
| `cd vscode-old8lang && npm test` | 全部通过：新增索引状态 / 追加预算 / 重建 LSP 协议测试、索引状态摘要与命令契约测试；TextMate、共享 1A 契约、未信任工作区、扩展契约、LSP 与 DAP 端到端测试保持通过。 |
| `dotnet build Old8Lang.LanguageServer/Old8Lang.LanguageServer.csproj -c Debug --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误（扩展测试 `locateBinary` 会优先使用 Debug 产物）。 |
| `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build` | 通过，运行 ID `20261215T111724Z-cb000cbc`。Parser 1098、Conformance 1071、Runtime 285、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 598、Integration 384 项通过，无失败或基础设施错误。 |

### D 批仍未验证与限制

- 真实 VS Code 扩展宿主与桌面 Avalonia GUI 中的索引状态栏/设置页按钮、自动导入快速修复与补全附加编辑的实际交互未执行；验证范围为纯逻辑、ViewModel/命令注册、stdio 协议与编译后的扩展模块。
- 超过 1000 文件预算的真实大仓库手工容量验收（同时索引、移动/删除、继续与重建）未执行；自动化用缩小预算覆盖了截断、追加与重建路径。

## 2026-12-15 E 批：测试发现、筛选与结果协议

实现：Runtime `TestRunner` 可选 `Filter` 与注册/开始/完成回调（无筛选时保持原行为，结果附带套件/用例顺序）；Syntax `TestDiscovery` 只扫描 `TestRunner.Describe/It/Test` 字符串字面量（支持嵌套套件、重复名按位置区分、忽略动态注册）；LSP `old8lang/discoverTests`；CLI 全局选项 `--test-filter`/`--test-events`/`--test-run-id` 并在 `FromFileCommand`/`VMCommand`/`CompilerCommand` 接入测试会话（独立 JSONL 事件文件、三模式共用、零匹配/失败非零退出、取消/中断无 finish）；VS Code `TestController`（静态发现树、运行全部/所选、失败定位、动态用例展示、无入口指引）；桌面底部测试面板（测试树、运行记录、刷新/运行全部/运行所选/重跑失败、选中跳转源码、命令注册）。

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings` | 通过 599/599，0 失败，0 跳过；新增 `TestDiscoveryHandlerTests` 覆盖字面量发现、重复名位置、项目相对路径与不执行源码。 |
| `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter "FullyQualifiedName~TestDiscoveryTests"` | 通过 4/4：字面量 `Describe/It/Test`、重复名位置 ID、动态注册/顶层 `It` 忽略、嵌套套件花括号范围。 |
| `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter "FullyQualifiedName~TestRunnerExecutionHooksTests"` | 通过 2/2：无筛选保持全量并触发事件；筛选仅执行选中用例并恢复到全量行为。 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter "FullyQualifiedName~TestRunProtocolCliTests|FullyQualifiedName~TestProtocolTests|FullyQualifiedName~LspClient_DiscoverTests"` | 通过全部：CLI 筛选事件（start/case/finish、runId、项目相对路径、位置、动态标记）、零匹配 `no-match` 非零退出、失败用例错误事件与非零退出；桌面协议纯逻辑；真实 LSP 进程 `old8lang/discoverTests`。 |
| `cd vscode-old8lang && npm test` | 全部通过：新增测试协议纯逻辑（入口解析/参数构建/事件解析/未完成判定）、LSP 测试发现协议与扩展契约；既有 TextMate、1A 契约、未信任工作区、LSP/DAP 端到端保持通过。 |
| `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build` | 通过，运行 ID `20261215T115727Z-376ede13`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 599、Integration 391 项通过，无失败或基础设施错误。 |

### E 批仍未验证与限制

- **测试用例 DAP 调试未实现**：VS Code/桌面目前只提供运行全部、运行所选与重跑失败，未注册 Debug 测试配置，也未把单例筛选参数传入 DAP 会话并在调试器内回传结果；该项仍待在 `task.md` 中完成。
- 真实 VS Code 扩展宿主中的 `TestController` 树展示/点击运行/失败装饰，以及桌面 Avalonia 底部测试面板的真实交互与运行记录渲染未执行；当前验证为纯逻辑、协议、ViewModel/命令注册与编译产物。
- `TestDiscovery` 只识别位置参数形式的字符串字面量 `Describe/It/Test`；命名参数形式与动态注册不产生静态候选（动态注册在运行时事件中以 `runtimeDiscovered` 呈现）。

## 2026-12-15 F 批：持久解释会话（CLI + VS Code 首段）

实现：App `old8lang session` 持久解释进程（同一 `LangInterpreter` 增量 `Build` + `ExecutionModeDispatcher.Execute`，自定义 `AbsOutputProvider` 把输出/错误转为 JSON 事件，`ReadLine` 读入 `stdin` 请求，`reset` 新建解释器，错误按 `lineOffset` 换算并带来源）；VS Code 会话协议扫描顶层语句（支持块语句、残缺检测）、Shift+Enter 发送选区/当前语句、会话复用 key（项目根/工具/参数/环境/环境变量）、输出历史通道、输入框应答、错误跳转、重置/停止与配置/工作区变更回收。

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter "FullyQualifiedName~SessionProtocolCliTests"` | 通过 1/1：绑定跨片段存活、函数定义保留、重复定义报 `DUPLICATE_NAME_ERROR` 后会话仍可用、断言异常后恢复、标准输入应答、`reset` 清空绑定、错误行偏移（9→10）与来源、`exit` 退出码 0。 |
| `cd vscode-old8lang && npm test` | 全部通过：新增顶层语句提取（块语句/残缺选区/空位置）、会话请求构造、事件解析、会话启动计划与命令/快捷键/源码契约；既有测试保持通过。 |
| `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build` | 通过，运行 ID `20261215T120422Z-337f0f76`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 599、Integration 392 项通过，无失败或基础设施错误。 |

### F 批仍未验证与限制

- 桌面 IDE 尚未接入持久解释会话（底部/侧边会话输出与历史、运行选区、重置/停止、项目切换回收）。
- 真实 VS Code 扩展宿主中的 `Shift+Enter` 发送、选区/语句提取、输入框应答、错误跳转与进程复用未执行；当前验证为纯逻辑、CLI 进程协议、扩展契约与编译产物。
- 运行中片段的协作式取消未实现：停止命令通过关闭会话进程回收；长执行片段的并发/取消/超时边界待后续验证。
- 重复定义按语言既有语义拒绝（会话保持可用），未提供同名函数热替换；重置会话可清空定义。

## 2026-12-15 F 批续：桌面解释会话接入

实现：Core `Sessions/SessionProtocol`（顶层语句/块语句/残缺选区提取与事件解析）、`Sessions/InterpreterSessionClient`（按需启动 `old8lang session`、JSON lines 请求/结果等待、stdin 应答、退出与回收）；桌面 MainViewModel 新增 `RunSnippetInSessionAsync`/重置/停止/面板状态、环境与项目切换回收；底部新增「解释会话」面板并使用 AvaloniaEdit 选区或光标语句，错误自动跳转到源码位置；命令注册表新增视图与解释会话命令。

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter "FullyQualifiedName~SessionProtocolTests"` | 通过 3/3：块语句与选区提取、残缺/空位置判定、事件解析；真实 CLI 会话客户端绑定保留、stdin 应答、reset 清空绑定、Dispose 回收进程。 |
| `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |

### 桌面解释会话仍未验证

- 真实 Avalonia 窗口中的面板操作、编辑器选区发送、错误跳转、标准输入与项目/环境切换回收未手工执行；当前验证为 Core 协议/客户端真实进程测试、ViewModel 编译与命令注册。
- 运行中片段的协作式取消未实现（停止命令关闭会话进程）。

## 2026-12-15 E 批收尾：测试 DAP 调试

实现：Runtime `TestRunRecorder` 供 CLI/DAP 共用，支持精确筛选、事件写入与取消不写 finish；`VmDapServer` 读取 launch 的 `testFilter`/`testEvents`/`testRunId`，在解释与 VM 执行路径前后接入并补齐解释调试宿主的静态类全局对象；VS Code `TestController` 增加 Debug profile（仅允许单用例，结果/位置回传，取消标记跳过）；桌面测试面板增加「调试所选」按钮与 DAP 单例调试结果处理（终止事件读取事件并更新状态/运行记录）。

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter "FullyQualifiedName~DapClient_TestRunFilter"` | 通过：真实 DAP 进程解释模式按 `suite/case two` 只执行单个用例，独立事件文件仅含该 case、finish `passed`/`total=1`，runId 一致。 |
| `cd vscode-old8lang && npm test` | 全部通过：新增 Debug profile/testFilter/testEvents 源码契约；既有测试保持通过。 |
| `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build` | 通过，运行 ID `20261215T121414Z-67c16ee4`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 599、Integration 396 项通过，无失败或基础设施错误。 |

### 仍未验证

- 真实 VS Code 扩展宿主与桌面 Avalonia GUI 中的测试调试（断点命中、取消调试、结果回传、调试所选按钮）尚未手工执行。
- VM 模式测试调试未单独实测（DAP 解释路径已覆盖；VM 路径共用 `TestRunRecorder` 但需补充真实运行验证）。

## 2026-12-15 G 批：已安装依赖索引、更多安全重构与性能回归

实现：`InstalledPackageIndex` 扫描项目/工作区 `packages/` 与全局 `~/.old8lang/packages/`，按目录清单与包清单/入口元数据缓存并解析入口导出；项目本地包优先于全局包，版本化目录按版本选择，包升级/替换/工作区 `Invalidate` 后失效；索引状态响应增加 `installedPackageCount`（TS/Core 状态模型同步）。自动导入快速修复与补全支持包导出，模块说明符使用包名并复用已有包别名。新增安全重构「提取为变量」（单行简单赋值右侧完整 token 表达式、禁用控制流/声明/导入/注释、token 边界校验、名称冲突避让、保留缩进与换行）。补充包索引缓存性能烟雾测试。

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --disable-build-servers -m:1 --filter "FullyQualifiedName~PackageIndexAutoImportTests|FullyQualifiedName~ExtractVariableTests"` | 通过：包导出快速修复/补全/真实包导入解析、包升级失效与显式失效；提取变量正例、名称避让与 6 类危险选区拒绝。 |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter "FullyQualifiedName~InstalledPackageIndex_CachesRepeatedLookups"` | 通过：20 个包入口索引预热后 20 次缓存查询低于 1500ms 粗阈值（Category=PerformanceSmoke）。 |
| `cd vscode-old8lang && npm test` | 全部通过：索引状态可选 `installedPackageCount` 兼容既有客户端；既有协议与宿主测试保持通过。 |
| `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build` | 通过，运行 ID `20261215T122054Z-d575c55c`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 605、Integration 396 项通过，无失败或基础设施错误。 |

### G 批与整体仍未验证

- 真实 VS Code/桌面宿主中的包索引状态显示、包自动导入/补全、提取变量对话框与快捷键交互尚未手工验收。
- 更多安全重构/批量重构、大项目实际包数量与完整性能/交互回归采样仍待后续试用数据（当前仅提供缓存性能烟雾与现有性能基线）。
- 各批次遗留的真实扩展宿主/桌面 GUI/VSIX/独立安装/超预算容量手工验收受当前环境限制尚未执行。

## 2026-12-15 独立安装与性能档补充验证

独立安装（仓库外，无仓库源码）：使用 `dotnet publish` 将 `Old8Lang.App` 与 `Old8Lang.LanguageServer` 发布到 `/tmp/old8-standalone-*`，在仓库外临时项目执行：

| 检查 | 结果 |
|---|---|
| 仓库外项目 `run test --test-events` | 退出码 0；事件 `finish` 为 `passed`、`total=1`、`passed=1`、`failed=0`。 |
| 仓库外 `dotnet Old8Lang.LanguageServer.dll` stdio | `initialize` 返回 capabilities；`old8lang/workspaceIndexStatus` 返回 `indexedFileCount=2`、`isComplete=true`、`installedPackageCount=4`、`fileBudget=1000`；`shutdown`/`exit` 退出码 0。 |

性能档（`dotnet test tests/Old8Lang.Tests.LanguageServer/... --settings tests/RunSettings/performance.runsettings`）：通过 4/4，实测：

- 1000 行：解析+诊断均值 13.6ms，按行索引 0.27ms（相对线性 19.1x），补全 19.21ms。
- 2000 行：解析+诊断均值 10.8ms，按行索引 0.04ms（141.6x），补全 3.35ms。
- 5000 行：解析+诊断均值 32.2ms，按行索引 0.04ms（194.1x），补全 4.71ms。
- 20 个包 ×20 次缓存查询 16.53ms；防抖 15 次编辑 `scheduleAll=0.30ms`、`publishCount=1`；2000 行解析+语义 8ms、1026 次索引查询 0.09ms。

以上为当前开发机采样，固定机器复测时可直接对照；未运行七项目全量性能档与真实大项目采样。

## 2026-12-15 真实 VS Code 扩展宿主验收（开发扩展 + 临时工作区）

使用本机 VS Code 1.150.0 以 `--extensionDevelopmentPath` 启动开发扩展，临时工作区设置显式 `old8lang.languageServer.path` / `old8lang.compiler.path` 指向 Release 产物；扩展宿主测试通过 `/tmp` 中的测试模块驱动并检查行为。测试日志证据：

| 场景 | 结果 |
|---|---|
| 包补全/快速修复 | 打开含 `PrintLine(demoFunc)` 的 `main.old8`（项目 `packages/demo` 导出 `demoFunc`）：完成项 `demoFunc` 的 Detail 为 `自动导入自 "demo"`；诊断含未定义符号，CodeAction 标题 `从 "demo" 导入 'demoFunc'`；命令注册包含 `old8lang.runSelectionInSession` / `showTestGuide` / `showIndexStatus`。 |
| 解释会话 | 在临时工作区选中断句执行 `old8lang.runSelectionInSession`，进程列表出现 `Old8Lang.App.dll session`（1→2）；重置后执行停止命令，进程回落到基线（2→1）。 |
| 提取变量重构 | 在 `result <- alpha + beta` 选中 `alpha + beta`，真实编辑器中 `vscode.executeCodeActionProvider` 返回标题以 `提取为变量` 开头的 CodeAction；应用编辑后文档为 `extractedValue <- alpha + beta` 与 `result <- extractedValue`。 |

以上验证了真实扩展宿主中的命令注册、LSP 补全/快速修复、会话进程生命周期与提取变量编辑；未验证 VSIX 安装态、干净用户配置、桌面 Avalonia GUI、断点测试调试与别名重命名交互（仍需对应宿主环境手工复验）。

## 2026-12-15 真实扩展宿主追加验收与 VSIX 干净打包

| 场景 | 结果 |
|---|---|
| 别名重命名 | 在真实扩展宿主打开 `alias.old8`，对 `hello` 的使用点执行 `vscode.executeDocumentRenameProvider`（等待 LSP 返回非空编辑）并应用；得到 `import { greet as hi }`、`PrintLine(hi())`，导出 `greet` 未变。 |
| DAP 测试启动 | 在真实扩展宿主通过 `vscode.debug.startDebugging` 以 `testFilter: ['suite/case two']`、`testEvents`、`testRunId: 'host-debug-run'` 启动解释模式调试；终止事件后读取事件文件：仅 `case two`，`finish.status=passed`、`total=1`、runId 一致。 |
| 多根中文/空格项目 | `.code-workspace` 含 `项目 A` 与 `项目 B`：A 的补全只有 `funcA`（无 `funcB`），B 只有 `funcB`（无 `funcA`），A 有对应快速修复。首次运行暴露跨项目包泄漏，修复 `WorkspaceIndex.GetInstalledPackages` 的包根作用域后复测通过；LanguageServer 新增多根隔离回归测试。 |
| VSIX 干净打包 | 先把残留 `vscode-old8lang/server`（含旧 self-contained 运行时文件，导致 apphost 找不到 .NET 10）移至 `/tmp/old8lang-server-stale-*`，重新 `prepare:server` 后干净服务器目录不含 `System.Private.CoreLib.dll`/`libcoreclr.dylib`；打包 `/tmp/old8lang-host-test-clean.vsix` 并安装到新的 user-data/extensions 目录，扩展包内容作为开发扩展启动测试时，随附 LSP 在无仓库 `languageServer.path`/`repositoryRoot` 配置的工作区完成 `demoFunc` 包补全（`自动导入自 "demo"`），命令注册齐全。 |

打包注意：`npm run prepare:server` 不会清理旧的 `server/`，若此前目录含 self-contained 发布残留，必须先把旧目录移走再发布；否则随附 apphost 会因混合运行时文件启动失败。该限制已记录，本次未修改打包脚本。

### 本轮回归结果

- `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q`：通过，0 警告、0 错误。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build`：通过，运行 ID `20261215T123607Z-2643c698`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 606（新增多根包隔离回归）、Integration 396 项通过。
- Debug 构建后 `cd vscode-old8lang && npm test`：全部通过（含扩展 E2E、LSP 与 DAP stdio 测试）。

## 2026-12-15 F 批补充：协作式取消

实现：Runtime 新增进程内 `ExecutionCancellation`，解释器在块语句边界与 while/for/for-in 循环迭代检查；`old8lang session` 改为读取线程 + 执行线程，新增 `cancel` 请求（保留会话），执行线程在取消后返回 `status: "cancelled"`；VS Code 与桌面客户端新增取消 API/命令/按钮。

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter "FullyQualifiedName~Session_CancelsRunningSnippet"` | 通过：执行无限 while 循环后发送 cancel，cancel 返回 ok，execute 返回 cancelled，随后 `PrintLine(x)` 仍可读取取消前绑定。 |
| `dotnet test ... --filter "FullyQualifiedName~SessionProtocolTests"` | 通过 4/4：新增桌面 Core 会话客户端 `CancelAsync`/`IsExecuting` 测试，取消后会话复用且输出保留。 |
| 真实 VS Code 扩展宿主取消流程 | 执行无限循环后调用 `old8lang.cancelInterpreterExecution`，`runSelectionInSession` 在取消后完成；会话进程保留（1→2→2），随后运行另一片段成功，停止后回收到 1；日志标记 `SESSION_CANCEL_OK`/`EXTENSION_HOST_CANCEL_OK`。 |
| `cd vscode-old8lang && npm test` | 全部通过：新增取消命令与 `hasActiveExecution` 契约断言。 |

等待输入期间取消：Integration 用例 `Session_CancelWhileWaitingForInputKeepsSessionAlive` 通过（`ReadLine` 阻塞时取消返回 `cancelled`，会话随后继续执行）。仍需验证：并发请求排队与客户端超时边界；阻塞在非解释器循环（如长时间原生调用）中的取消可能延迟，此时停止会话回收进程。

## 2026-12-15 取消功能最终回归

- `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q`：通过，0 警告、0 错误。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build`：通过，运行 ID `20261215T124448Z-be415fde`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 606、Integration 399 项通过（含会话取消、等待输入取消、Core 客户端取消与多根包隔离测试）。
- Debug 构建后 `cd vscode-old8lang && npm test`：全部通过（新增取消命令/`hasActiveExecution` 契约）。

## 2026-12-15 大工作区、并发与调试断点补充验收

| 场景 | 结果 |
|---|---|
| 超过 1000 文件预算 | 新增真实 LSP 集成测试：临时工作区 1005 个 `.old8` 文件，默认状态 `fileBudget=1000`、`disk=1000`、`indexed=1000`、`isTruncated=true`；`ContinueIndexing(100)` 后预算 1100、`disk`/`indexed` 达到 1005 且不再截断；`RebuildIndex` 保持完整。 |
| 会话并发排队 | 新增 Integration 测试：无限循环执行期间发送 `ping`，随后 cancel；结果为 execute `cancelled`、cancel `ok`、ping `ok`，且 ping 结果在 execute 结果之后（请求按序排队处理）。 |
| 真实宿主调试断点 | 真实 VS Code 扩展宿主对 `debug.old8` 第 2 行设置断点并启动解释模式源码调试，调试适配器跟踪器收到 `{"reason":"breakpoint","threadId":1,"allThreadsStopped":true}`；调用停止调试后收到终止事件。 |

## 2026-12-15 本轮补充门禁

- `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q`：通过，0 警告、0 错误。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build`：通过，运行 ID `20261215T124940Z-6bbf8820`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 606、Integration 401 项通过。

## 2026-12-15 桌面发布版启动冒烟与状态显示

- 桌面 Release 版启动：以临时 `OLD8LANG_IDE_SETTINGS_PATH` 启动 `dotnet apps/Old8Lang.Ide/bin/Release/net10.0/Old8Lang.Ide.dll`，进程稳定运行；macOS 截图中主窗口标题为 `Old8Lang Studio`，可见顶部工具栏、编辑器、项目树与底部「问题/输出控制台/构建与服务/性能与内存分析/测试/解释会话」标签；工具栏「打开项目...」按钮可触发系统文件夹选择器。未完成该选择器中的路径导航/项目打开与后续面板手工交互，测试后已关闭进程。
- 包索引状态显示：新增 TS 断言 `summarizeIndexStatus` 的 tooltip 包含「已索引依赖包 4」；桌面 `WorkspaceIndexStatusFormatter` 在 `InstalledPackageCount=3` 时 tooltip 包含「已索引依赖包 3」。`WorkspaceIndexStatusTests` 通过 2/2，`cd vscode-old8lang && npm test` 全部通过。

## 2026-12-15 客户端优雅退出修复与最终门禁

- 首次门禁运行 `20261215T125557Z-cf386a70` 发现 `SessionProtocolTests.Client_PreservesStateSupportsInputResetAndDispose` 偶发失败：`InterpreterSessionClient.Dispose` 写入 exit 后立即 `Kill`，导致进程退出通知未到达。修复为写入 exit 后最多等待 500ms 优雅退出，再兜底终止；该用例连续 5 次通过。
- 复跑：`dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` 通过（0 警告/0 错误）；`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build` 通过，运行 ID `20261215T125914Z-02379243`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 606、Integration 401 项通过。

## 2026-12-15 包别名复用与版本化目录回归

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --disable-build-servers -m:1 --settings tests/RunSettings/default.runsettings --filter "FullyQualifiedName~PackageIndexAutoImportTests"` | 通过 5/5：新增包别名复用测试（快速修复替换为 `demo.demoFunc`、补全 `demo.demoFunc` 且无 `AdditionalTextEdits`）与版本化目录测试（`versioned@2.0.0` 导出 `newFunc`，不包含 `@1.0.0` 的 `oldFunc`）。 |

## 2026-12-15 本轮最终门禁

- `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q`：通过，0 警告、0 错误。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build`：通过，运行 ID `20261215T130240Z-250e60dc`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 608、Integration 401 项通过。

## 2026-12-15 桌面数据根隔离与会话面板实机验证

- 新增 `WorkspaceService.DataRootEnvVar = "OLD8LANG_IDE_DATA_ROOT"`，构造 `WorkspaceService` 时允许环境变量覆盖全局会话 AppData 根目录；Integration 测试 `WorkspaceService_DataRootEnvVar_IsolatesGlobalSession` 验证保存/加载会话落在隔离目录。
- 使用隔离数据根与预置 `Old8Lang.Ide/session.json`（`workspaceRoot` 指向临时项目、`openFiles` 包含 `session.old8`、`bottomTabIndex: 5`）启动 Release 版桌面应用：
  - 主窗口自动恢复项目 `proj`、打开 `session.old8`，底部选中「解释会话」面板。
  - 真实鼠标点击「运行选区/当前语句」按钮后检测到 `Old8Lang.App.dll session` 进程启动，面板输出 `解释会话 · session.old8:1`、发送的 `x <- 21` 与「执行完成」，状态栏显示解释会话执行完成。
  - 真实鼠标点击「停止会话」按钮后会话进程回收；测试后关闭桌面进程。
  - 选区发送、标准输入与错误跳转尚未在此轮自动化验证。

## 2026-12-15 数据根隔离最终门禁

- `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q`：通过，0 警告、0 错误。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build`：通过，运行 ID `20261215T130916Z-371bab71`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 608、Integration 402 项通过。

## 2026-12-15 桌面解释会话选区发送

在隔离数据根、预置会话恢复项目中打开 `session.old8`（`x <- 21` 与 `PrintLine(x * 2)`），使用真实编辑器键盘 `Cmd+A` 选择全文，再真实鼠标点击「运行选区/当前语句」：面板显示 `解释会话 · session.old8:1`、完整两行发送语句及结果 `42`，会话进程正常启动。随后关闭桌面实例与会话进程。

## 2026-12-15 桌面解释会话标准输入、错误定位与退出回收

| 场景 | 结果 |
|---|---|
| 标准输入 | 隔离数据根启动并恢复 `input.old8`；在输出控制台 stdin 输入框键入 `hello`，切回解释会话并 Cmd+A 选中 `ReadLine` + `PrintLine` 片段后运行，面板输出 `in=hello`，会话进程正常启动。 |
| 错误定位 | 隔离数据根恢复 `error.old8`（第 3 行 `PrintLine(missingSymbol)`），Cmd+A 选中全文运行时面板显示 `解释会话: 执行失败` 与 `[NAME_ERROR] 名称 'missingSymbol' 未定义`，编辑器光标跳转到第 3 行（状态栏 `Ln 3, Col 11`），错误计数 1。 |
| 退出回收 | 会话运行中 Cmd+Q 退出桌面应用，桌面进程与 `Old8Lang.App.dll session` 进程均在 3 秒内退出。 |

仍未验证：桌面内切换项目时回收会话（当前仅验证应用退出回收）；桌面取消当前片段按钮的真实交互。本轮未修改代码。

## 2026-12-15 真实桌面测试面板

隔离数据根恢复测试项目并打开 `tests/test_main.old8`、底部切到「测试」：

- 初始状态显示「测试: 未发现入口」；点击「刷新」后（`TestRunner.Describe/It` 静态发现）显示 `suite / case one`、`suite / case two` 两行及「未运行」。
- 点击「运行全部」后运行 CLI 测试脚本；面板状态为 `测试: passed (2/2 通过)`，两行显示 `passed` 与耗时，右侧生成运行记录（`passed`、时间、`全部用例`），状态栏记录退出码 0 与 `测试: passed (2/2 通过)`。
- 测试后关闭桌面实例，未遗留进程。

## 2026-12-15 真实桌面测试调试所选

隔离数据根恢复测试项目并打开 `tests/test_main.old8`、底部测试面板；刷新发现 2 个用例后选中 `case one` 并点击「调试所选」：

- 桌面启动 `Old8Lang.App.dll --dap`，调试会话结束后该行状态显示 `passed`（1ms），面板状态为 `测试调试: passed (1/1 通过)`；
- 运行记录新增 `DAP 单例调试: suite > case one`；
- 随后 Cmd+Q 退出桌面应用，`Old8Lang.App.dll --dap` 进程随应用退出回收。

未验证：桌面测试调试的断点命中与取消测试调试、VS Code TestController 树中触发单例调试的真实交互。

## 2026-12-15 桌面重命名入口与多文件预览

- 桌面新增 `EditRename`（「重命名符号」，F2）命令、命令面板项与输入对话框；`MainViewModel.RenameSymbolRequested` 由主窗口读取光标位置并经 `RenameSymbolAsync` 提交 LSP 重命名；`IdeShortcutBindingTests` 补充 F2 断言并通过 19/19。
- 真实桌面验证：打开 `lib.old8`/`alias.old8`，光标置于 `greet`（Ln 1, Col 6），通过命令面板搜索 `rename` 执行「重命名符号」，输入 `salutation` 后出现「确认多文件编辑」对话框，列出：
  - `alias.old8` 的 `greet -> salutation`（导入原名替换，别名 `hello` 保留）
  - `lib.old8` 的 `greet -> salutation`
- 确认应用后两个标签页显示未保存标记，状态栏提示「已重命名为 salutation（影响 2 个文件）」；保存后磁盘内容为 `func salutation()` 与 `import { salutation as hello }`。

## 2026-12-15 重命名入口最终门禁

- `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q`：通过，0 警告、0 错误。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build`：通过，运行 ID `20261215T132001Z-e6e4a93d`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 608、Integration 402 项通过。

## 2026-12-15 桌面重命名冲突刷新

在真实桌面中恢复 `lib.old8`/`alias.old8`，触发跨文件重命名为 `newGreet`，确认多文件预览对话框出现后从外部向 `alias.old8` 追加内容，再确认应用：

- 状态栏显示「提交前检测到 alias.old8 存在外部修改冲突，已中止并刷新状态，未写入任何文件。」；
- 两个文件内容未被自动改写（`lib.old8` 仍为 `greet`，`alias.old8` 仅包含外部追加内容），`alias.old8` 标签显示外部修改标记；
- 关闭桌面实例后无遗留进程。

## 2026-12-15 桌面解释会话项目切换回收

- 在隔离数据根启动桌面并打开项目，启动解释会话后通过工具栏「打开项目...」打开系统文件夹选择器；
- 使用真实键盘 `Cmd+Shift+G` 与选择器切换到另一目录后，原会话状态变为 `解释会话: 已停止`，`Old8Lang.App.dll session` 进程退出；
- 随后以非正常退出方式关闭桌面测试实例，并确认误选目录未写入 `.old8ide` 会话文件。
- 本轮未修改代码；F 批所有子项至此均已勾选。

## 2026-12-15 桌面 LSP 代码操作入口与提取变量

- 新增桌面 `EditContextActions` 的 LSP 代码操作路径：主窗口按当前选区/光标构造 LSP Range，VM 只带重叠诊断请求 `textDocument/codeAction`，对话框列出操作并按统一 WorkspaceEdit 安全流程应用。
- 真实桌面验证（隔离数据根）：
  - 打开含 `PrintLine(demoFunc)` 的 `main.old8`，光标位于第 2 行第 15 列，调用「显示上下文动作」；列表显示「定义变量」「定义函数」「从 "demo" 导入 'demoFunc'」；应用包导入后保存，文件插入 `import { demoFunc } from "demo"`。
  - 打开 `extract.old8`，选择 `alpha + beta` 后调用上下文动作；列表包含「提取为函数」「提取为变量 'extractedValue'」；应用提取变量并保存，得到 `extractedValue <- alpha + beta` 与 `result <- extractedValue`。

## 2026-12-15 代码操作最终门禁

- `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q`：通过，0 警告、0 错误。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build`：通过，运行 ID `20261215T132824Z-4de446e8`。Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 608、Integration 402 项通过。

## 2026-12-15 桌面索引详细提示接入

- 桌面 `MainViewModel.ServiceHealthTooltip` 接入 `WorkspaceIndexStatusFormatter.FormatTooltip(status)` 的最近一次详细摘要，包含已索引依赖包数量；刷新/继续/重建索引后更新。真实桌面悬停提示未能在自动化中稳定捕获，仍保留为界面交互验收项。
- 最终门禁：Release 构建 0 警告/0 错误；默认档门禁通过，运行 ID `20261215T133305Z-e237deec`，Parser 1102、Conformance 1071、Runtime 287、Backends 2524（2 项跳过）、Libraries 170、LanguageServer 608、Integration 402 项通过。

## 2026-12-15 干净 VSIX 常规窗口激活

- 使用已安装干净 VSIX 的扩展目录，以全新 user-data 启动常规 VS Code 窗口并打开项目与 `main.old8`；
- 扩展日志确认以 `onLanguage:old8lang` 激活，`Old8Lang Language Server` 日志无错误，随附 LSP 正常启动。

## 2026-12-15 桌面索引状态提示实测

真实桌面隔离实例恢复项目后，将鼠标悬停在状态栏索引徽章上，工具提示显示：

- `LSP: 已连接`、`Worker: 待命`；
- `索引: 11 个文件`、`磁盘 11 / 打开 0（预算 1000）`、`状态：完整`；
- 项目根与 `已索引依赖包：5 个`；
- CLI/LSP/Worker 路径解析摘要与点击提示。

修复工具提示中徽章与详细摘要重复显示的问题；VS Code 宿主侧索引状态显示仍未完成自动化验收，更多大项目采样仍保留。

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
