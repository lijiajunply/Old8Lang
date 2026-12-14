# 验证计划与记录

实施日期：2026-12-14。环境：macOS (darwin-arm64)，.NET 10。

## 自动化结果

| 命令 | 结果 |
|---|---|
| `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj`（Debug） | 成功，0 警告 / 0 错误 |
| `dotnet build Old8Lang.slnx` | 成功，0 警告 / 0 错误 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~IdeEnhancementTests"` | 17/17 通过 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~LspClient_FlushesOrderedChangesBeforeRequests"` | 1/1 通过 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 通过（最终工作树复跑）：合计 5809，通过 5807，跳过 2，失败 0；Parser 1093、Conformance 1035、Runtime 285、Backends 2486/2488、Libraries 144、LanguageServer 563、Integration 201 |
| `python3 -m json.tool vscode-old8lang/package.json` | 通过（清单合法） |

新增回归在 `tests/Old8Lang.Tests.Integration/IdeEnhancementTests.cs`，覆盖：文档分类与 LSP 同步白名单、环境文件两种语义与无损替换、JSON 局部编辑与重复键、按层字段/值补全、项目脚本索引与脱敏、编辑上下文抑制、片段展开、断点行跟踪、原子写入（BOM + 权限）。`IdeToolingIntegrationTests.LspClient_FlushesOrderedChangesBeforeRequests` 通过真实语言服务器验证：未等待的变更会在请求前刷新，连续多版本变更按序到达（版本不一致时服务端返回 stale，测试会失败）。

## 实施中修复的缺陷

- LSP 文档同步原先由未受控的 `Task.Run` 逐个发送，连续输入时 `didChange` 可能乱序，补全请求也可能抢在同步之前。已在 `LspClient` 内改为单队列按序发送 `didOpen/didChange/didSave/didClose`，并在任何请求前刷新队列；`MainViewModel` 改为在 UI 线程同步入队。真实语言服务器端到端用例覆盖请求前刷新与多版本顺序。
- `JsonSourceIndex` 把 `Utf8JsonReader` 的 UTF-8 字节偏移当作字符偏移，且用未转义的 `ValueSpan.Length` 计算原始 token 长度，导致表单编辑含中文、转义引号的字符串时产生 `"run new"d"` 类损坏。已改为字节→字符映射，并用 `BytesConsumed` 计算原始区间；测试覆盖中文与 `\"`。
- JSON 值补全用“所在对象路径”判断枚举，`"runtime": ` 永远拿不到 `interpreter/vm/il`。已改为使用待填键的完整路径。
- `F9` 可向非 `.old8` 文档添加断点；已在快捷键、行号边栏与 `ToggleBreakpointAsync` 三处限制为 `.old8` 源码。

## 阶段验收对照

| 阶段 | 自动化/静态核对 | 图形会话人工复验项 |
|---|---|---|
| P0 隔离 | 分类与 `LspClient.IsSyncableDocument` 白名单测试；非源码调用在发送前返回 | 打开混合项目，抓取报文确认 JSON/env 零文档请求 |
| P0 本地编辑 | JSON/env 解析、诊断、替换与重复键测试 | 着色、错误波浪线与修复后清除的实际显示 |
| P0 会话/重连/另存 | 会话恢复工作区根与最近脚本；重连重放已打开源码；新增「另存为」重建标签并按新扩展名重新分类 | 重启 IDE 恢复标签、另存后 LSP 切换 |
| P1 补全 | 前缀替换、片段展开与取消逻辑；JSON 分层补全测试；VS Code `configurationDefaults` | IDE 与 VS Code 中 `fu`、成员点号、注释/字符串抑制、IME 组字 |
| P1 悬浮 | 350 ms 延迟、位置与版本校验、切页取消位于 UI 层 | 同名遮蔽、中文/emoji 行、慢响应切页 |
| P2 断点 | `BreakpointLineTracker` 边界用例；DAP 协议用例随默认门禁通过 | 点击/F9、空心→实心、适配器拒绝提示、VM 与解释模式实际命中 |
| P3 运行 | 脚本索引仅顶层与环境脚本；`run <script>` 从项目根执行；CLI 项目脚本用例随门禁通过 | 工具栏重跑/停止、输出退出码、保存并运行提示 |
| P4 表单 | 局部编辑保留未知字段/CRLF/中文/转义；无效 JSON/重复键暂停；冲突横幅与重载/覆盖命令；原子保存测试 | 切源码撤销一步、外部修改演练、只读目录保存失败后草稿保留 |
| P5 表单 | `.old8env` 保留值内 `#`、通用 `.env` 注释剥离；增删改/重复键定位；遮盖与搜索仅键名；保存后/切页/失焦恢复遮盖 | 逐字核对空行、CRLF、文件末尾换行与外部冲突 |

## 未执行与限制

- 未在真实图形会话中逐项点验 Avalonia 交互（当前环境无法启动并操作桌面 UI）；相应项目在表中列为人工复验项。
- 未启动 VS Code 图形客户端录制协议追踪；仅验证清单配置合法，补全/悬浮需按上表人工复验。
- VM/解释模式断点的 DAP 协议层由既有测试覆盖，断点图标与命中体验需 GUI 复验。
- 未提交、未推送、未发布。

## agy 复审修复轮（2026-12-14）

针对 agy 审核报告的 16 项问题逐项修复并补回归测试。本轮只动 IDE 侧（`Old8Lang.Ide.Core`、`apps/Old8Lang.Ide`）与 Integration 测试，未改 Old8 语法与后端。

### 自动化结果

| 命令 | 结果 |
|---|---|
| `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj`（Debug） | 成功，0 警告 / 0 错误 |
| `dotnet build tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release` | 成功，0 警告 / 0 错误 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~IdeEnhancementTests|FullyQualifiedName~IdeToolingIntegrationTests"`（Debug） | 37/37 通过 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj`（Debug，全项目） | 213/213 通过 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~IdeEnhancementTests"` | 29/29 通过 |

`IdeEnhancementTests` 由 17 项增至 29 项；Integration 由 201 增至 213。新增 `apps/Old8Lang.Ide` 项目引用以覆盖表单 ViewModel 回归（架构测试不限制测试项目引用应用层）。全量默认门禁留待主线程复审后执行。

### 逐项修复与验证

| # | 问题 | 修复位置 | 验证 |
|---|---|---|---|
| 1 | `EscapeKey` 返回空键 | `ProjectJsonTextEditor.EscapeKey` 逐字符转义 | `ProjectJsonTextEditor_AddsAndRemovesPropertiesAndArrayItems`（键名 `a"b\c`） |
| 2 | 删除非末尾行连带删掉前一项逗号 | `ProjectJsonTextEditor.TryRemoveNode`：按被删项是否带行尾逗号区分；末尾项才移除前一项逗号 | 同上（删中间/末尾属性；数组首/尾项） |
| 3 | 前导空白后的引号值偏移重复累加 `leading` | `EnvDocument.ParseValue` 的闭合引号位置与 `tokenEnd` 改为相对 `valueTokenStart` | `EnvDocument_QuotedValueAfterWhitespaceIsParsedAndReplacedInPlace` |
| 4 | 非 `.old8` 文档仍触发 LSP 能力/诊断/快照 | `LspClient` 全部文件型请求加 `IsSyncableDocument` 守卫；`MainViewModel` 的格式化、悬浮/签名、定义、引用、重命名、诊断回调、`ClearDebugInlineSnapshotAsync` 加 `IsOld8File` 守卫 | `LspClient_NonOld8DocumentsAreIsolatedFromRequests` |
| 5 | 滚动后命中测试坐标缺少 `ScrollOffset` | `MainWindow.OnEditorPointerMoved` 与 `IdeMargin.GetLine` 使用 `e.GetPosition(textView) + textView.ScrollOffset` | 构建通过；真实滚动手感列入人工复验 |
| 6 | 跨行删除的 `changedEndLine` 未覆盖被删行；无去重/DAP 同步 | `BreakpointLineTracker.ComputeChangedEndLine`、`MainViewModel.TrackBreakpointsAfterChange`（夹取行号、按行去重、`SyncBreakpointsAfterEditAsync`） | `BreakpointLineTracker_MultiLineDeletionCoversRemovedSpan` |
| 7 | 构建/运行可指向非源码入口 | `MainViewModel.BuildAsync`、`ExportO8cAsync`、`RunInternalAsync` 入口扩展名校验 | 构建通过；提示文案列入人工复验 |
| 8 | `user1.` 被当成小数抑制成员补全 | `Old8EditContext.IsDecimalPoint` 识别数字前仍紧邻标识符字符 | `Old8EditContext_DistinguishesDecimalFromIdentifierMemberAccess` |
| 9 | 环境文件分类传全路径；`.env` 引号内 `#` 被当注释 | `MainWindow.ApplyDocumentLanguage` 改传 `Path.GetFileName`；`EnvLineColorizer` 注释扫描跟踪引号与转义 | 构建通过；JSON/env 分类测试既有；着色列入人工复验 |
| 10 | 悬浮弹窗清空坐标导致同字符移动反复重开 | `MainWindow.ShowHoverPopup` 改用 `CloseHoverPopup` 并保留 `_hoverLine/_hoverColumn` | 构建通过；GUI 列入人工复验 |
| 11 | 项目表单布局/无环境写入/父对象补齐/类型判断/保存校验/遮罩 | `MainWindow.axaml`（EnvRuntime `Grid.Column="1"`、无环境禁用）、`ProjectFormViewModel`（`HasSelectedEnvironment`、`AddScript` 走 `SetOrAddString`、`AddDependency` 用 `JsonSourceIndex` 判类型、`MaskAllRevealed`）、`MainViewModel.SaveTabAsync` + `SaveDirtyDocumentsBeforeActionAsync`、`MaskSensitiveForms` + 窗口 `Deactivated` | `ProjectConfigValidator_RejectsBrokenStructuresOnSave`、`ProjectFormViewModel_AddScriptAndDependencyRespectExistingShape`、`ProjectFormViewModel_RejectsDependencyWhenReferencesIsNotArray`、`ProjectFormViewModel_EnvironmentFieldsRequireSelectionAndValuesCanBeMasked` |
| 12 | 字符串枚举补全未加引号、布尔重复、接受后残留自动闭合引号 | `JsonCompletionProvider`（枚举 `JsonSerializer.Serialize`、候选去重、`GetStringValueCandidates`）；`MainWindow.ShowJsonCompletion`/`Old8CompletionData.trailingRemoval` | 补全用例扩充（引号枚举、唯一 `true`、值字符串候选） |
| 13 | 双引号值读取不解转义、写出再转义导致反斜杠倍增 | `EnvDocument.UnescapeDoubleQuoted` 读取时还原 `\\` 与 `\"` | 同第 3 项（`a\\b\"c` 往返不变） |
| 14 | 外部修改检测容忍 1 秒且只比时间戳 | `DocumentTabViewModel` 改用 SHA-256 内容哈希；`MarkDiskContent` 同步重载与保存 | `DocumentTabViewModel_DetectsExternalOverwriteByContentHash`（同秒覆盖 + 时间戳回退） |
| 15 | 工具栏环境变量注入覆盖脚本命令的 `--env` | `ProjectScriptIndex.CommandDeclaresEnvFile`；`MainViewModel.RunProjectScriptAsync` 命中时跳过注入并提示 | `ProjectScriptIndex_DetectsExplicitEnvFileArguments` |
| 16 | 回归测试缺口 | 上述用例全部落在 `tests/Old8Lang.Tests.Integration/IdeEnhancementTests.cs` | 29/29 通过 |

### 本轮未覆盖

- Avalonia 真实补全/IME/滚动命中、悬浮弹窗、冲突横幅、表单撤销等图形交互仍无法在无桌面环境中自动验证，保留为人工复验项。
- `MainViewModel` 的诊断守卫、入口守卫与 DAP 同步属于 UI 入口逻辑，通过编译与共享纯逻辑测试间接覆盖，未做窗口级自动化。

## agy 第二轮复审修复（2026-12-14）

第二轮复审通过首轮 16 项中的 15 项，本轮修复剩余 2 项。

| # | 问题 | 修复位置 | 验证 |
|---|---|---|---|
| 1 | JSON 属性名补全在编辑器自动闭合引号内接受候选后残留尾引号 | 闭合引号吞并逻辑提取为 `JsonCompletionProvider.GetTrailingStringRemovalLength`（属性名与字符串值两个分支共用，含光标后残留字符）；`MainWindow.ShowJsonCompletion` 属性名分支设置 `quotedKey` 后同步计算 `trailingRemoval`；移除窗口内重复的 `FindJsonStringClosingQuote` | `JsonCompletion_AutoClosedPropertyQuoteIsConsumedOnAccept`（`""` 内输入 `m` 接受 `main` 后得到 `"main": ` 且无残留引号；光标后残留字符一并吞掉） |
| 2 | 校验器不接受已知可选字符串/对象字段的显式 `null` | `ProjectConfigValidator`：字符串字段拆为必需（`projectName`/`version`）与可选（`description`/`author`/`license`/`projectUrl`/`main`/`framework`/`registry`/`old8lang.version`/`old8lang.runtime`）；`CheckKind` 新增 `allowNull`，环境级 `runtime`/`logLevel`/`dependencies`/`scripts` 允许 `null`；`tags`/`scripts`/`references`/`sources`/`old8lang`/`environments`/`plugins`/`env` 与 `debug` 仍拒绝 `null`，未知类型校验未放宽 | `ProjectConfigValidator_AllowsExplicitNullForOptionalFields`（可选字段全 `null` 通过；必需字段、结构容器与布尔字段的 `null` 仍被拒绝） |

### 自动化结果

| 命令 | 结果 |
|---|---|
| `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Debug` | 成功，0 警告 / 0 错误 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Debug --filter "FullyQualifiedName~IdeEnhancementTests"` | 31/31 通过（29 + 2 新增） |
| `dotnet build tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release` | 成功，0 警告 / 0 错误 |
| `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~IdeEnhancementTests"` | 31/31 通过 |

### 本轮未覆盖

- 自动闭合引号的属性名补全接受流程通过 Core 辅助逻辑与接受后文本组合模拟验证；Avalonia `CompletionWindow` 中的实际按键与 IME 行为仍列入人工复验。
- 显式 `null` 的存储侧兼容（`ProjectConfig` 反序列化后各可选字段的空值消费）由模型可空性与现有使用点核对确认，未新增 CLI 打包/发布端到端用例。

## agy 复审后最终默认门禁（2026-12-14）

agy 第三轮只读复审通过，原 16 项 findings 全部核验通过，未发现新增回归；最后一次默认测试结果：

| 项目 | 总数 | 通过 | 跳过 | 失败 |
|---|---:|---:|---:|---:|
| Parser | 1093 | 1093 | 0 | 0 |
| Conformance | 1035 | 1035 | 0 | 0 |
| Runtime | 285 | 285 | 0 | 0 |
| Backends | 2488 | 2486 | 2 | 0 |
| Libraries | 144 | 144 | 0 | 0 |
| LanguageServer | 563 | 563 | 0 | 0 |
| Integration | 215 | 215 | 0 | 0 |
| **合计** | **5823** | **5821** | **2** | **0** |

| 命令 | 结果 |
|---|---|
| `DOTNET_CLI_USE_MSBUILD_SERVER=0 MSBUILDDISABLENODEREUSE=1 dotnet build Old8Lang.slnx --configuration Release --nologo --disable-build-servers -m:1` | 成功；0 错误。NuGet 漏洞源不可达产生 NU1900 警告，不影响构建 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --no-build`（沙箱外执行；使用上述成功的 Release 构建产物） | 门禁通过，exit 0；runId `20261214T070509Z-270c70f3`；七项目共 5823，5821 通过、2 跳过、0 失败，0 基础设施错误 |

执行限制记录：默认 runner 首次尝试在沙箱内构建因 MSBuild server 启动超时退出；无构建模式在沙箱内的 VSTest 被系统拒绝绑定本地 TCP socket，七项目均零发现。确认 Release 构建成功后，在沙箱外重跑同一默认七项目门禁（`--no-build`）通过。报告与 TRX 保存在 `tests/artifacts/20261214T070509Z-270c70f3/`。

agy 建议保留的人工 GUI 验收：Avalonia 桌面补全/IME、滚动后的断点与脚本行命中、悬浮弹窗、项目与环境表单撤销/冲突/脱敏、VS Code 实际补全与悬浮，以及 VM/解释模式 DAP 图形调试。
