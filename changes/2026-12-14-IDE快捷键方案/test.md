# 验证计划与记录

2026-12-14 方案阶段。静态核对微软 General 表与仓库命令、菜单和按键处理代码。确认 F5 未区分修饰键、Ctrl+Shift+S 已有用途。未修改可执行代码，未运行构建、xUnit 或桌面交互测试。

实施时在 tests/Old8Lang.Tests.Integration 增加 IDE 快捷键测试，复用 IdeCommandAndSearchTests、IdeSettingsTests 的上下文。运行以下命令并逐阶段补记结果。

```sh
dotnet build Old8Lang.slnx
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Ide"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

| 阶段 | 输入 | 预期 |
|---|---|---|
| A | 遍历预设、平台和焦点 | ID 有效、无歧义，提示与分发一致，未知配置安全回退 |
| A | 空闲、暂停、调试中、IL 下分别按三种 F5 | 只执行目标命令一次或解释禁用原因，绝不误启动 |
| A | Ctrl+Shift+S、Alt+F12、按住 F5 | 不误保存、不跳定义、不重复启动 |
| B | 模拟时钟超时、Esc、错误第二键、切换标签 | 清空等待，无串键或吞字 |
| B | 反向多行选区、空行、只读、撤销 | 范围正确，一次撤销恢复 |
| C | 多个脏文档中途取消或遇到磁盘冲突 | 不覆盖冲突文件，未保存项仍标脏 |
| C | 无结果、非法行号、首末条诊断 | 无异常，给出边界反馈 |

每阶段在 Windows、macOS、Linux 实机检查原生菜单与窗口是否重复触发、中文输入法选词、补全弹窗、表单、搜索框、终端输入、功能键占用及预设切换重启。记录系统、键盘布局、可复现步骤和结果。

---

## 实施记录（2026-12-14 / 2026-12-15）

### 交付范围

- **统一绑定表与分发器**（`Old8Lang.Ide.Core/Ui`）：`ShortcutModels.cs`（预设/平台/结构化键码与修饰键/格式化/容错 JSON 转换器）、`ShortcutBindingTable.cs`（Old8Lang 与 Visual Studio 两套预设、平台展开、优先级覆盖、冲突校验、提示/平台别名/差异计算、F5 合成命令解析）、`ShortcutDispatcher.cs`（精确修饰键匹配、焦点策略、连续按键 2 秒超时、Esc 取消、错误第二键重分发、重复按键与 IME/死键处理、状态栏序列提示）。
- **命令与编辑逻辑**：`IdeCommandRegistry.cs` 新增 `file.saveAll`、`edit.commentLines`、`edit.uncommentLines`、`edit.complete`、`edit.find`、`edit.replace`、`edit.goToLine`、`view.showOutput`、`view.nextProblem`、`view.previousProblem`、`view.toggleNavFiles/Outline/Search/Debug`，提示改由绑定表派生；`IdeSettings.NavigationSettings.ShortcutPreset` 持久化与未知值回退；`SettingsSearchIndex` 增加预设条目；`UnifiedSearchEngine` 提示随预设并支持按按键查找；`LineCommentOperations`（独立注释/取消注释）、`DiagnosticNavigation`、`GoToLineNavigation`。
- **窗口与桌面壳层**：`MainWindow.axaml(.cs)` 以统一分发替换窗口/编辑器两套按键处理；焦点推导（Editor/TextInput/Overlay/Popup/UiControl，含 SearchPanel、ComboBox 下拉、PopupRoot/OverlayPopupHost、逻辑祖先）；IME 生命周期（当前事件掩码为准 + 1 秒粘性兜底 + 命令修饰键/失焦/关闭清除）；连续按键计时器与状态栏提示；原生菜单由绑定表动态派生（**复用同一根 `NativeMenu`，只清空/重填 `Items`**，规避 Avalonia 12.2.1 替换根菜单的 exporter 异常）；macOS 全局单步组合由原生菜单接管并从窗口分发排除；编辑器作用域与序列仍走窗口分发；`ShortcutKeyMapper` 映射物理键（`OemPipe`/`OemBackslash` 均映射反斜杠、小键盘数字映射数字）。
- **设置与提示**：`SettingsViewModel` 预设选择、切换前的差异清单（改变用途/新增/移除）、应用/取消、速查表按动作名或按键反查、作用域/平台别名/禁用原因、未绑定命令仍可执行；`SettingsOverlay.axaml` 预设卡片与差异面板；`TitleToolbarView` 去除写死的 Cmd 提示，改为随预设/平台更新的绑定属性。
- **文档**：`Docs/DEVELOPER_TOOLS.md` 快捷键节按两套预设与 A/B/C 阶段重写并补充焦点、连续按键、菜单与限制；`Docs/CHANGELOG.md` 记录配置项与用户可见能力；`task.md` 勾选 A/B/C 与自动化/文档，跨平台实机项保留未勾选。
- **测试**：新增 51 项自动化测试：`IdeShortcutBindingTests.cs`（19）、`IdeShortcutEditingSupportTests.cs`（23）、`IdeShortcutViewModelTests.cs`（9）。

### 关键实现决策（与方案/技术约束对应）

1. **Ctrl+Shift+S**：C 阶段已交付，VS 预设下 Win/Linux 与 macOS 的 `Ctrl+Shift+S` 固定为全部保存且不回退成保存当前文档；macOS 的 `Cmd+Shift+S` 继续为另存为（与 Ctrl 键并存），另存为仍可从命令面板/菜单调用。
2. **F5**：绑定为合成命令 `debug.startOrContinue`，按 `CanDebugContinue` 解析为 `debug.continue`，否则 `debug.start`；运行中调试会话时 `debug.start` 被注册表禁用（“已有调试会话进行中”），不会重启；IL 模式给出 IL 禁用原因；`Ctrl+F5` 独立映射为 `run.start`，`Alt+Ctrl+F5` 等未绑定组合不触发。
3. **连续按键**：`Ctrl+K, Ctrl+C/U/D`（编辑器作用域）与 `Ctrl+\, Ctrl+E`（全局）每步都要求按住 Ctrl；状态栏提示与设计示例一致（`已按 Ctrl+K，C 注释 / U 取消注释 / D 格式化（需按住 Ctrl）`）；Esc 取消并消费按键；错误第二键提示后按普通单键重新分发一次（如 `Ctrl+K` 后 `Ctrl+F5` 执行运行并带提示），普通字符交回控件且不回放前缀；失焦、切换标签、打开浮层/补全、点击、输入法、切换预设时清空。
4. **查找/替换/转到行（先核对原生能力）**：AvaloniaEdit 12.0.0 的 `SearchPanel` 已内建查找/替换（macOS 原生为 `Cmd+F` / `Cmd+Alt+F`，Windows/Linux 为 `Ctrl+F` / `Ctrl+H`），窗口仅在其上接入 VS 预设的 `Ctrl+F/ Ctrl+H` 并预填单行选区；AvaloniaEdit 无内建转到行，新增轻量模态输入框并复用 `GoToLineNavigation` 做非法/越界反馈与首末行跳转。
5. **macOS 原生菜单**：只挂载一次根 `NativeMenu`，预设切换时清空并重建同一个根的 `Items`（Avalonia 12.2.1 替换根实例会触发已知异常）；全局单步组合设为菜单 `Gesture` 并加入窗口排除集合，菜单项统一走 `ExecuteShortcutCommandAsync`；编辑器作用域与连续按键不设 `Gesture`，菜单项标题包含按键提示，点击仍可执行（兼作系统截获功能键时的入口）。
6. **焦点策略落地**：`ShortcutFocusKind.Popup`（补全窗口、菜单/下拉/控件弹层）一律 PassThrough；悬停文档浮层不抢焦点、不按 Popup 处理（避免鼠标停在代码上时快捷键整体失效，执行快捷键时收起悬停）；`Overlay`（设置/统一搜索/新建项目）仅允许 `app.openSettings`；`TextInput`（搜索框、终端输入、表单、编辑器内 SearchPanel）与 `UiControl` 仅允许全局命令；`Editor` 允许全部；对应 `ShortcutDispatcher.IsAllowed` 与 `MainWindow.ResolveShortcutFocus`。
7. **输入法**：`ImeProcessed`/`DeadCharProcessed` 不设 `Handled` 且直接返回；`_isImeComposing` 不再作为长期总闸：当前事件掩码为主，另以 1 秒时间窗兜底，并在失焦/关闭/真实命令修饰键/TextInput 提交时清除，避免取消组合后快捷键被长期误拦；`Ctrl+Space` 仅编辑器作用域，输入框内不抢。
8. **全部保存**：按标签顺序保存脏文档；按标签顺序逐项校验项目配置与外部修改冲突（复用 `CheckExternalModification`），遇冲突/配置无效/保存失败立即停止，不强制覆盖，状态栏列出已保存、失败与未处理项，冲突文档与未处理文档保持脏状态。现有 IDE 没有阻塞式“外部变更确认”对话框，故以现有冲突检测与草稿保留语义承载“取消即停止”的验收行为。
9. **设置切换**：下拉选择目标预设后**先展示**改变用途/新增/移除清单，点击“应用切换”才立即生效并持久化；取消或关闭保持原预设；“恢复本页默认/重置全部设置”会把预设恢复为 Old8Lang。

### 只读 review 后的修订（2026-12-15）

按只读审查结论修复（审查未发现阻断项）：

- 悬停文档浮层不再把焦点判为 `Popup`，鼠标停在符号上时快捷键仍可用；执行快捷键时自动收起悬停。
- macOS 原生菜单接管按键时同步清空连续按键等待，避免 `Ctrl+K` 后按菜单键再按 `Ctrl+C` 串键。
- 错误第二键重分发为可执行命令时，窗口层保留“序列未匹配”提示（状态栏与命令自身状态合并展示）。
- VS 预设下保留的旧平台主键（`Cmd+S`、`Cmd+W`、`Cmd+R`、`Cmd+Shift+P`、`Cmd+1` 等）在设置页平台别名与跨平台别名中可见（新增 `ShortcutBindingTable_PlatformAliasesExposeRetainedMacCmdKeys` 覆盖三平台）；`双 Shift` 作为统一搜索的别名与可搜索关键词；VS 预设 IL 下 F5 禁用原因追加“可用 Ctrl+F5 直接运行”。
- 计时器偶发早触发时继续等待而非残留提示；`Shift+Esc` 也可取消等待；小键盘数字不参与 macOS 菜单排除，避免 AppKit 不匹配时静默失效。

### 自动化与构建验证（本轮实测）

环境：macOS（本机 Aqua 会话），.NET SDK 11.0.100，Avalonia 12.2.1，AvaloniaEdit 12.0.0；键盘布局未专门记录。

```sh
dotnet build Old8Lang.slnx
# 成功：0 个警告，0 个错误

dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Ide" --nologo -v q
# 通过：135，失败：0，跳过：0（含新增 51 项：`FullyQualifiedName~IdeShortcut` 51/51）

python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
# 最终轮（review 修订后全量档）退出码 0，failures 为空：
#   Parser 1093、Conformance 1035、Runtime 285、Backends 2488（2486 通过 / 2 既有 Skip）、
#   Libraries 147、LanguageServer 563、Integration 332 全部通过；
#   合计 5943 项：5941 通过 / 2 Skip / 0 失败。
```

说明：

- 第一轮 PR 档曾出现 1 次与本任务无关的偶发失败：`ApiTestRunnerStaticClassConformanceTests.TestRunnerStaticContract_PassesThreeModes(API-STC-TR002-N1)`；隔离重跑该测试类 10/10 通过，其后两轮全量档 Conformance 均 1035/1035 通过，三轮脚本退出码均为 0。已按硬规则 6 记入 `changes/Todo.md`，未修改相关生产/测试代码。
- **合并 `master`（bfa7c1f9，含 GUI 方案文档与 WebAPI 三模式）后复验**：`dotnet build Old8Lang.slnx` 成功（仅 NuGet 漏洞数据缓存权限告警 NU1900，非代码问题）；`--filter "FullyQualifiedName~Ide"` 134/134 通过（`IdeShortcut` 51/51）；全量 PR 档退出码 0、failures 为空：Parser 1093、Conformance 1044、Runtime 285、Backends 2491（2489 通过 / 2 既有 Skip）、Libraries 151、LanguageServer 563、Integration 347，合计 5974 项：5972 通过 / 2 Skip / 0 失败。
- 全量构建后再跑 `IdeToolingIntegrationTests` 8/8 通过（首轮单独跑 Integration 时因 Worker/LSP 尚未构建出现 3 项进程退出，属构建顺序而非代码回归）。
- 启动冒烟：分别以默认 Old8Lang 预设与 `OLD8LANG_IDE_SETTINGS_PATH` 指向 `{"navigation":{"shortcutPreset":"visualStudio"}}` 启动 IDE 进程各 8–10 秒（含 review 修订后的复跑），进程存活（`timeout` 退出码 124）、无未处理异常/崩溃输出，验证了初始化与“预设非默认时的原生菜单首次挂载 + 重建”路径不触发 Avalonia 12.2.1 的根菜单替换异常。
- 方案阶段预留的测试文件清单：新增 3 个 `IdeShortcut*Tests.cs`；未改动 `IdeCommandAndSearchTests`、`IdeSettingsTests`，旧断言全部保持通过。

### 验收矩阵对照

| 阶段 | 输入 | 结果 | 自动化证据 |
|---|---|---|---|
| A | 遍历预设、平台和焦点 | 通过 | `IdeShortcutBindingTests`：两预设×三平台 `Validate()` 为空、ID 全有效、提示与分发一致；未知 JSON 字符串/整数安全回退且不判损坏 |
| A | 空闲、暂停、调试中、IL 下分别按三种 F5 | 通过（自动化） | `IdeShortcutBindingTests` F5 四态与精确修饰键；`IdeShortcutViewModelTests.ExecuteShortcutCommand_ResolvesF5AndReportsDisabledReasons` |
| A | Ctrl+Shift+S、Alt+F12、按住 F5 | 通过 | `IdeShortcutBindingTests`（旧预设 saveAs、VS 全部保存、macOS Ctrl/Cmd 并存、Alt+F12 不触发、F12/Shift+F12、重复 F5 Swallow） |
| A | 旧预设回归 | 通过 | `IdeShortcutBindingTests` 旧预设 21 项键位/提示回归（含数字键独立用例）与 `IdeCommandAndSearchTests`/`IdeSettingsTests` |
| B | 模拟时钟超时、Esc、错误第二键、切换标签 | 通过（逻辑层） | `IdeShortcutBindingTests` 序列提示精确文案、Esc/IME/死键/焦点/预设清空、2 秒超时、错误第二键重分发与不回放前缀；切换标签清空由窗口 `OnActiveTabChanged`/`ResetShortcutSequence` 实现（UI 层，未做按键注入） |
| B | 反向多行选区、空行、只读、撤销 | 通过（逻辑层 + 静态/探针） | `IdeShortcutEditingSupportTests` 23 项覆盖范围/反向/空行/CRLF/偏移映射；`IdeShortcutViewModelTests` 只读/表单可用性与事件门控；一次撤销由 `TextDocument.RunUpdate()` 实现，AvaloniaEdit 12 探针验证分组撤销与反向选区恢复，UI 实际撤销按键未纳入无头自动化 |
| C | 多个脏文档中途取消或遇到磁盘冲突 | 通过 | `IdeShortcutViewModelTests.SaveAllSavesInOrder_AndStopsOnExternalConflictWithoutOverwriting`、`SaveAllCompletesWhenNoConflicts_AndIsDisabledWhenClean`（冲突文件不被覆盖、未处理项仍脏、状态栏列出失败/未处理） |
| C | 无结果、非法行号、首末条诊断 | 通过 | `IdeShortcutEditingSupportTests`（转到行空/非法/0/超范围/首末行；诊断空/首末回绕/过滤）；`IdeShortcutViewModelTests.NavigateProblemWrapsAtBoundaries_AndHandlesEmpty` |

### 尚未完成的实机验证（保留待办）

以下为 `spec.md`/`test.md` 要求但本轮无法在无头环境完成的实机项，需在 Windows、macOS、Linux 上按上表继续复核并补记系统、键盘布局与步骤：

- 真实按键注入下原生菜单与窗口是否重复触发、菜单项启用/禁用与按键落点；
- 中文输入法选词（含拼音输入源下 IME 掩码、`Ctrl+Space` 被占用）、补全弹窗、表单、搜索框、终端输入焦点；
- Windows/Linux 的 `Ctrl` 组合与桌面环境占用（Linux 全局菜单/功能键）、macOS 功能键（Fn / F5/F10/F11 等系统占用）与 Hold 按键重复行为；
- 预设切换后的重启保留、原生菜单刷新时序（应用切换后立刻按键的场景）；
- 编辑器内批量注释/取消注释的实际渲染、撤销（一次 Ctrl+Z）与反向选区恢复（UI 交互层）。

已知边界（记录以便实机核对）：

- macOS 原生菜单的全局单步 `Gesture` 是应用级拦截；当设置/搜索/新建项目浮层打开时，这些全局组合（例如 `F5`、`Ctrl+Shift+N`）仍会由菜单触发，而窗口分发的 `Overlay` 焦点策略只约束非菜单接管的组合与编辑器作用域/序列。如需严格“浮层下禁用所有全局菜单快捷键”，需在菜单命令的可用性/点击处理中再查焦点（会同时影响鼠标点击菜单项）。
- 编辑器作用域命令（`F12`、`F9`、`Ctrl+F/H/G`、`Ctrl+/`、`Ctrl+Space`、`Ctrl+K` 序列）不挂原生菜单 `Gesture`，由窗口分发按焦点策略处理；菜单项以标题附注按键提示并可点击执行。
- 原生菜单项保持可点击（不因暂时不可用而禁用），执行时走统一注册表；不可用时在状态栏给出原因。这样避免“菜单禁用 → AppKit 不消费按键 → 窗口又已排除 → 按键静默丢失”。
- `Ctrl+Shift+S` 在 A/B 阶段尚未交付全部保存时应给出尚未可用提示；本实现已交付 C 阶段，故不再存在“C 前提示”分支。
- 旧的 `ToggleLineComment`（`Ctrl+/`）保留单行切换语义；批量注释/取消注释为两个独立命令，不改变 `Ctrl+/` 行为。
- 全部保存目前不逐项触发“保存时自动格式化”（单文件保存触发）；开启该设置时两者行为存在差异，待后续统一 LSP 同步后接入或按产品决策调整。
