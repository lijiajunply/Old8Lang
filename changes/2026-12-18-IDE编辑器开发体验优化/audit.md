# 变更完成度复核（2026-12-19，当前 HEAD 独立复核）

复核基线：`fe5d72c42aa9032140bc9470f72a2d93d1008830`（工作区干净，macOS arm64，.NET SDK 11.0.100）。

本文件只记录本次独立复核的结论：静态阅读关键实现与测试、在本机重新执行构建与默认门禁、启动真实 LanguageServer 进程做协议探针。**未在真实桌面操作 Avalonia 窗口**，因此不把自动化测试通过等同于实机验收通过。

## 1. 清单与验收表的真实状态

- `task.md` 共 **61** 项：仅 **MEM-04** 已勾选（1/61），其余 **60** 项未勾选。
- `test.md` 顶部 R01–R13 验收表共 **61** 行：仅 **MEM-04** 结果为“通过”（依据第 121 轮服务端测试），其余 **60** 项仍为“未执行”。
- 真实桌面证据：`test.md` 只有第 120 轮记录了一次断点栏真实点击/悬停/拖动预览（当前环境无法复现或重新取证）；`spec.md` §5 要求首轮至少在真实桌面走通的“一次断点暂停、一次右击符号操作、一次不完整调用中的局部变量补全”三项流程，**没有任何一项有完整的实机验收记录**。
- 因此按本 change 自己的完成定义，**首轮交付尚未完成，不能判定为验收通过**。当前状态是“实现覆盖较大 + 自动化回归较多 + 验收与实机证据远未完成”。

## 2. 本轮实际执行的构建与测试

| 命令 | 实际结果 |
|---|---|
| `dotnet build Old8Lang.slnx -c Release --no-restore` | 通过：0 错误，3 个既有警告（Syntax CS9107、Compiler CS0162、LanguageServer 测试 xUnit2013） |
| `dotnet build Old8Lang.slnx --no-restore`（Debug） | 通过：0 错误，同样 3 个警告 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | **exit 0**；Parser 1370/1370、Conformance 1279/1279、Runtime 409/409、Backends 2791/2793（2 跳过）、Libraries 170/170、LanguageServer 909/909、Integration 537/537；总计 7467，通过 7465、跳过 2、失败 0，无 known/unregistered/infrastructure failure |
| `dotnet test …Integration.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~MainViewModel_ExecuteShortcutCommand_ResolvesF5AndReportsDisabledReasons"` | 通过 1/1；该测试明确锁定 IL 模式下 F5 不执行（与下方 R03 缺口对应） |

真实 LanguageServer 进程探针（使用当前 Release `Old8Lang.LanguageServer.dll`，LSP initialize + didOpen + textDocument/completion）：

- 未闭合函数块（外层 `}` 缺失）且当前行未闭合调用：`func greet(userName:string) -> void {\n    userAge <- 2\n    PrintLine(us` → **515** 项，全部是关键字/全局函数/操作符/片段等通用项，**不含** `userName`、`userAge`。
- 同类未闭合块：`func greet(userName:string) -> void {\n    userAge <- 2\n    user` → **515** 项，同样不含局部变量/参数。
- 未闭合函数块内成员前缀：`class User { name: string }\nfunc run() -> void {\n    user <- User()\n    user.na` → **0** 项。
- 平衡花括号对照（同文档补上 `}` 后）`user.na` → 返回 `name` 1 项，证明问题只在块未闭合时触发。
- 其它已覆盖探针场景（第 121–122 轮记录，本轮未重复运行 UI）：标准库/Gui 成员补全、类型位置、导入位置等由自动化测试覆盖，见下方复核。

## 3. 按需求复核

| 需求 | 代码与自动测试现状 | 本轮核查结论 |
|---|---|---|
| R01 发现与命中 | `IdeMargin` 实现左侧断点/测试栏视觉行命中、空白悬停预览、左右键分离；第 120 轮有真实桌面断点栏点击/悬停记录 | 有实现；本轮无法实机复验；主题资源缺失（见 §4.6）；BP 任务全部未勾选 |
| R02 断点生命周期 | `MainWindow` 列表菜单/批量启禁/确认删除全部/双击定位，`MainViewModel` 断点状态、行跟踪、改名迁移、`FileBreakpointSyncCoordinator` 串行与修订保护，相关集成测试存在 | 有代码与自动化；真实适配器暂停、拒绝/断连、桌面右键与状态显示未验收；DBG-03/04 未执行 |
| R03 模式策略 | 可编辑 `.old8` 可在 IL 下预设断点；`StartDebugCoreAsync` 有临时选择器实现 | **未满足 F5/命令入口与设计一致**：`IdeCommandRegistry.cs:660` 仍在 IL 禁用 `debug.start`，F5 走命令注册表被挡住；只有工具栏 `StartDebugCommand` 直接调用 `StartDebugCoreAsync` 能打开选择器。既有测试反而断言 F5 在 IL 下失败；实机临时调试未验证 |
| R04 菜单目标 | `EditorContextSelectionResolver`、`EditorContextSymbolTarget`、`OnEditorContextMenuOpening` 已接入选区/右击目标/行尾规则并有模型测试 | 模型级测试存在；真实右键、键盘菜单键/Shift+F10、焦点归还、行尾实际行为未验收 |
| R05 语义操作 | 右键语义组（定义/引用/重命名/快速文档）、异步“代码操作”子菜单、运行选区/当前文件/调试入口、工作区编辑安全入口已实现 | 仅模型/集成入口测试；真实菜单点击、快速修复/提取预览、跨文件重命名、只读/离线实机未验收；菜单加载流程没有直接 UI 测试 |
| R06 不完整源码恢复 | `CompletionRecovery` 当前行悬空点/括号修复、保守 token 局部回退；相关 Completion 测试覆盖闭合外层花括号场景 | **真实探针发现未闭合块场景缺口**（见 §2、§4.2）；设计 §4.3 第 3 级“最近有效快照 + 偏移映射”未在补全路径实现，仅保留 DocumentManager 旧 SymbolTable 回退而 CompletionHandler 不消费它；任务未勾选 |
| R07 成员语境/来源 | 成员三态、未知接收者空集、标准库/Gui/基础类型/模块别名/联合类型来源补齐，`CompletionHandler_StandardLibraryInstanceTests` 等语言服务全量 909 项测试通过 | 自动测试覆盖较好；实机成员补全与未知接收者 UI 未验收；MEM-04 已勾选，其余 MEM 任务未勾选 |
| R08 输入、窗口与请求 | `CompletionCandidatePolicy`、`CompletionStatusPresenter`、`CompletionAcceptancePolicy`、`CompletionInsertionGuard`、输入法取消/定时器逻辑已实现，相关模型测试存在 | 真实输入法、焦点、控件窗口刷新、Esc/Enter 交互未验收；EDIT-04 自动闭合括号跳过逻辑缺失（见 §4.8）；UI/EDIT 任务全部未勾选 |
| R09 排序与语境 | 类型位置过滤、导入模块候选、声明名静默、期望类型排序、去重与稳定性模型测试通过；`IdeCompletionPreferenceTests` 仅反射验证 AvaloniaEdit 匹配质量 | 任务 RANK-01/02/03/05 全未勾选；类体/语句/表达式的完整关键词优先级矩阵未实现/未验证；**手工补全本地片段与 LSP 片段可能重复**（见 §4.4）；详情区/种类图标未实现（见 §4.5） |
| R10 调用体验 | 签名帮助独立请求、格式化、活动参数切分、90ms 光标刷新、右括号/退格刷新已实现；`IdeSignatureHelpTests` 与 14 项服务端签名测试通过 | 签名栏视觉/遮挡/窄窗口/嵌套恢复的实机未验收；`SignatureHelpBar` 为不可命中、隐藏滚动条、底部固定浮层，无空间翻转/顶部降级实现（见 §4.6）；SIG-01/02/03 未勾选 |
| R11 高级断点 | `BreakpointEditRules`、能力位门控、编辑对话框、DAP 字段传递、持久化往返、VM 后端条件/命中/日志测试存在 | 真实适配器能力切换、实机条件暂停/日志不暂停、对话框取消/非法反馈未验收；ADV 任务全部未勾选 |
| R12 可选偏好 | `CompletionHistoryPreference` 默认关闭、有界、按工作区隔离、清除与不持久化；设置页开关/清除按钮已接入 | 仅模型测试与构建/设置筛选；真实控件优先级、清除按钮实机与非持久化端到端未验收；HIST 任务未勾选 |
| R13 兼容/性能 | 本轮 Release/Debug 构建与完整默认门禁全部通过；PerformanceSmoke 用例在门禁内通过；文档已更新 | 真实桌面、VS Code/其他 LSP 客户端、跨平台、端到端 P95 指标未验收；COMP/PERF 任务全部未勾选 |

## 4. 已确认的代码缺口与偏差

1. **IL 模式 F5/快捷键入口仍禁用调试，未与工具栏共用临时后端选择器**（已由代码与测试双重核实）
   - `Old8Lang.Ide.Core/Ui/IdeCommandRegistry.cs:660` 在 `ctx.IsIlMode` 禁用 `debug.start`；`MainWindow` 的 F5 经 `ExecuteShortcutCommandAsync` → 注册表执行，因此不会调用 `MainViewModel.StartDebugCoreAsync`。
   - `apps/Old8Lang.Ide/ViewModels/MainViewModel.cs:2745-2761` 已有 IL 临时后端选择逻辑且仅由工具栏按钮的 `StartDebugCommand` 触发；直接调用 `StartDebugAsync` 的测试通过，但 F5 测试断言禁用。
   - `design.md` §2.3 明确要求“工具栏调试与 F5 共用已有临时选择器，提供 VM、解释器、取消”。

2. **未闭合代码块的补全恢复会退回大量全局项且丢失局部变量/参数**（真实 LanguageServer 进程探针复现）
   - `CompletionHandler.cs:75-93` 的保守回退要求 `CompletionRecovery.HasBalancedBraces(document)`；`CompletionRecovery` 只修复当前行未闭合括号/悬空点，不补函数体缺失的 `}`。
   - 结果：外层 `}` 缺失时 `CompletionHandler` 跳过局部恢复，但常规分支仍无条件加入关键字、操作符、片段与内置函数（`CompletionHandler.cs:95-109`），返回 515 项通用候选且无任何局部/参数；同样状态下成员前缀返回 0 项（`GetMemberCompletions` 因 AST 为空直接返回空）。这与 R06“未闭合调用/半截表达式优先看到可证明局部与参数、无无关候选”在真实可出现的编辑状态下不符，且现有测试都预先闭合外层 `}`，没有覆盖此状态。

3. **REC-03 的“最近有效快照映射”未真正接入补全路径**
   - `DocumentManager.cs:512-546` 在语法错误时会回退旧 `RootScope/SymbolTable`，但 `CompletionHandler.cs:44-50、114-139` 明确要求 `completionDocument.Ast != null` 才使用符号/成员；`CompletionRecovery` 没有最近有效版本缓存、偏移映射或“可证明绑定保留”实现。
   - 现有测试 `RecoveryUsesCurrentVersionInsteadOfDeletedDeclarationsInPreviousSnapshot` 证明的是当前文本重新解析/保守回退不泄漏旧删除声明，并不能证明“最近有效快照保留可证明绑定”。任务 REC-03 未完成。

4. **手工补全时本地片段与 LSP 片段重复，未落实本地/LSP 去重**
   - `MainWindow.axaml.cs:2258-2301` 先对 LSP 候选调用 `CompletionItemOrdering.Order(items)` 并填充窗口，随后在 `includeSnippets && !memberAccess` 时无条件追加 `_snippets`，没有按标签/编辑信息去重。
   - 服务端 `CompletionHandler.cs:102、805` 已返回 17 个 snippet（`CompletionItemKind.Snippet` 15），其标签与本地 `vscode-old8lang/snippets/old8lang.json` 中 `func`、`if`、`ifelse`、`for`、`forin`、`while`、`try`、`switch`、`class` 等重叠；手工触发时会出现重复项，违反设计 §4.4 的本地片段与 LSP 重复合并要求（RANK-04）。

5. **补全详情区/种类图标未实现**
   - `MainWindow.axaml.cs` 的 `Old8CompletionData.Image => null`，`Content` 只渲染标签和一段 `description`，不展示 LSP `Documentation`、详情展开或种类图标；`Description` 仅拼接 Detail/LabelDetails/“片段”标记。
   - 与设计 §4.5 的“种类图标、右侧类型/签名/导入来源、详情区可展开”以及 UI-06/RANK-05 的验收要求不符；现有测试只覆盖模型字段与控件匹配质量，不覆盖实际呈现。

6. **断点边栏未使用主题资源，高对比/主题自适应缺少实现证据**
   - `IdeMargin.cs:25-32` 全部为写死的 `SolidColorBrush`/`Pen` 静态颜色，没有 DynamicResource/主题资源绑定或高对比模式变体。
   - 任务 BP-02 要求“实现预览、主题资源”；当前只有形状区分（空心/实心/菱形）与 tooltip 文本，实机高对比/主题验收未做。

7. **签名栏为不可交互的裁剪浮层，降级/空间策略未落实**
   - `MainWindow.axaml:499-511` 的 `SignatureHelpBar` 设置 `IsHitTestVisible="False"`、`HorizontalScrollBarVisibility="Hidden"`，且没有 `ToolTip.Tip`（`test.md:312` 记录称“完整文本同时作为工具提示”与实际 XAML 不符）；长签名只能被裁剪，用户无法用鼠标滚动查看。
   - 没有实现设计 §4.5/SIG-03 的“空间不足翻转或退回顶部文本”；自动测试仅验证 `SignatureHelpFormatter` 分段/参数序号，不能证明真实浮层不遮挡、不裁切或可读。

8. **自动闭合括号后的右括号跳过逻辑缺失（EDIT-04 风险）**
   - `MainWindow.axaml.cs:1792-1811` 的 `OnEditorTextEntered` 在输入 `(`/`[`/`{`/`"` 时自动插入闭合字符并把光标放回闭合前，但输入 `)`/`]`/`}` 时没有“光标后是同一闭合字符则只移动光标”的处理；按代码路径继续输入右括号会再插入一个右括号。没有对应 MainWindow/控件级测试，需实机确认。

9. **测试层级与声明不一致的风险**
   - 新增 `IdeEditorContextMenuTests`、`IdeBreakpointMarginMenuTests`、`IdeBreakpointEditTests`、`IdeSnippetPlaceholderTests`、`IdeCompletionHistoryTests`、`IdeCompletionAcceptanceTests`、`IdeCompletionResponseTests` 等主要是纯模型/工具类/ViewModel 测例，不实例化 Avalonia 控件、不验证真实点击/焦点/输入法/渲染；`IdeCompletionPreferenceTests` 只反射 AvaloniaEdit 私有 `GetMatchQuality`。
   - 因此全量 7467 项通过只能证明当前代码逻辑与回归未被破坏，不能替代 `spec.md` §5 要求的真实桌面验收与性能端到端测量。

## 5. 仍未覆盖（本环境无法验证）

- 真实桌面鼠标/键盘/输入法/焦点/浮层层级与主题视觉（当前会话无桌面操作权限/截图能力；第 120 轮记录也不能在当前会话复现）。
- VM / 解释器真实 DAP 会话中的断点暂停、继续、栈帧、内联值、条件/命中/日志断点。
- VS Code 或未声明扩展的第三方 LSP 客户端兼容性（COMP-01）。
- Windows/Linux 跨平台、跨平台快捷键与高对比主题（COMP-02）。
- 真实端到端输入至首屏 P95 ≤ 150ms、本地过滤 P95 ≤ 16ms（当前仅隔离模型路径采样，PerformanceSmoke 预算为宽松档）、真实菜单/断点首帧 ≤ 50ms、取消与资源释放压力（PERF-03）。
