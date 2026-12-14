# 验证计划与记录

## 最终复审与整体测试（2026-12-14）

- agy 独立复审通过：首轮六组问题均已修复，未发现阻塞项或新增回归。鼠标拖拽验证使用合成指针事件，非物理鼠标。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：通过；七个项目共 5834 通过、2 跳过、0 失败，Release 构建 0 警告、0 错误。运行记录：`20261214T104140Z-748387c8`。
- 首次沙箱内运行因 MSBuild 服务器连接失败而在构建阶段停滞，已中止；上述结果来自随后在沙箱外完成的完整运行。

## 本次方案验证

2026-12-14：仅创建方案文档与索引；未修改产品代码，未执行构建或运行时测试，未验收任何 UI 功能。

- 已对照 MainWindow.axaml、现有样式、MainViewModel 搜索入口、项目引用与桌面功能文档。
- 本地 Markdown 相对链接存在性检查：通过（见本次执行输出）。
- `git diff --check`：通过（见本次执行输出）。

## 首批 P0–P1 实施记录（2026-12-14）

### 交付范围

- **P0 视觉系统**：`Styles/XcodeColors.axaml` 增加 Light / Dark 语义色板（`Surface.*`、`Text.*`、`Border.*`、`Accent`、`Selection.*`、`Control.*`、`Status.*`），保留旧 `Xcode*` 键为别名；新增 `Styles/Dimensions.axaml`（字号/圆角/密度令牌）与 `Styles/ShellControls.axaml`；`Styles/XcodeControls.axaml` 统一 hover / pressed / selected / focus-visible / disabled 状态、2 DIP 焦点环、分隔条 6 DIP 命中区与 1 DIP 线；`XcodeIcons.axaml` 增补溢出/布局/密度图标；`Services/IdeAppearance.cs` 负责运行时主题与 `Density.*` 资源切换。
- **P0 密度**：标准档（工具栏 48 / 标签栏 32 / 面板头 32 / 控件 28 / 行 28 / 侧栏入口 40 / 状态栏 24 / 内边距 12）与紧凑档（40 / 28 / 28 / 24 / 24 / 32 / 22 / 8），由 `Old8Lang.Ide.Core/Ui/LayoutRules.cs` 定义并由 ViewModel/工具栏切换。
- **P1 布局与持久化**：`IdeUiPreferences`、`LayoutRules.Compute` 实现默认 1440×900、最小 960×620、左右/底部尺寸夹紧、编辑器最小 480×240、工具栏溢出阈值（标准 1120 / 紧凑 1040）、未聚焦右检查器窄窗临时收起（不覆盖持久化偏好）；`WorkspaceService` 支持可选 app-data 根用于测试，启动时优先读取 `<workspace>/.old8ide/session.json`，损坏时回退全局会话，保存时镜像到 app-data；新增 `ResolveStartupSession` / `SaveSessionState(..., mirrorToAppData)`。
- **P1 壳层与操作**：工具栏、状态栏、面板头拆为 `Views/Shell/{TitleToolbarView,StatusBarView,PanelHeaderView}`（编译绑定继承主窗口 DataContext）；窗口/分隔条尺寸变化写回偏好；`ResetLayout` 恢复默认可见性与尺寸；项目搜索入口保持 `左栏可见 + LeftTabIndex=2`；面板收起后编辑器占满；键盘聚焦分隔条可调节尺寸。
- **测试**：`tests/Old8Lang.Tests.Integration/IdeLayoutPreferencesTests.cs` 现为 13 项（默认值、密度表、解析容错/夹紧、宽/窄/最小/临时折叠/聚焦检查器布局、底部高度夹紧、重置与 ViewModel、会话往返/旧会话迁移/损坏回退、全局镜像与工作区会话优先，以及复核时新增的「合法但缺 workspaceRoot 的工作区会话」）；与既有 `IdeEnhancementTests` 31 项合计 44 项。

### 对比度实测（WCAG 2.x 相对亮度，脚本对最终资源值计算）

| 主题 | 令牌 | 对表面最小–最大 |
|---|---|---|
| Light | Text.Primary `#1D1D1F` | 13.78–16.83 |
| Light | Text.Secondary `#55555A` | 6.07–7.41 |
| Light | Text.Muted `#626267` | 4.97–6.07 |
| Light | Accent `#0069D9` | 4.28–5.22（白字 on Accent 5.22） |
| Light | Status.Error / Warning / Success | 4.60 / 5.26 / 4.75（最小） |
| Light | Text.Primary on Selection.Active | 13.64 |
| Dark | Text.Primary `#ECECF1` | 11.11–14.11 |
| Dark | Text.Secondary `#AEAEB6` | 5.94–7.54 |
| Dark | Text.Muted `#9A9AA3` | 4.69–5.95 |
| Dark | Accent `#59A7FF` | 5.23–6.64（Text.OnAccent `#1D1D1F` on Accent 6.73） |
| Dark | Status.Error / Warning / Success | 5.73 / 9.07 / 7.55（最小） |
| Dark | Text.Primary on Selection.Active | 8.45 |

- 初见问题已修正：浅色 `Text.Muted` 由 `#6B6B70` 调为 `#626267`（最小值由 4.34 提升至 4.97，达到正文 ≥4.5:1）；深色强调色上的文字由白色改为 `Text.OnAccent #1D1D1F`（2.5 → 6.73），AST 版本徽章改用 `Text.OnAccent`，深色截图中为深色文字。
- `Border.Default` 为结构分隔线（Light 1.25–1.52、Dark 1.38–1.75），不承担正文或关键交互图形；焦点环/选中图形/状态色均 ≥4.28:1，满足关键图形 ≥3:1。禁用态文字不参与正文对比度门槛。

### 真实窗口视觉与交互验证

在 macOS 上启动真实 Avalonia 桌面窗口（`UsePlatformDetect` + `ClassicDesktopStyleApplicationLifetime`，实际 `RenderScaling=2` / 200% 显示缩放，Inter 字体，Devolutions MacOS 主题）执行场景；截图以 1x 逻辑像素 `RenderTargetBitmap` 从实际窗口捕获，操作结果与截图保存在 `screenshots/`：

- 操作日志：`screenshots/window-scenario.txt`、`screenshots/startup-restore.txt`（`.log` 会被仓库 `.gitignore` 忽略，故改为 `.txt`；第二轮复验日志为 `screenshots/review-fixes.txt`）
- 截图：`screenshots/01-default-light-1440x900.png` … `13-startup-restored-dark-compact-1440x900.png`

实测通过项（日志中均为 `PASS`，最终 `SCENARIO_OK`）：

1. 默认 1440×900 浅色标准档：右检查器隐藏，左 250，底 220，编辑器宽 1186，无溢出（`01`）。
2. 通过真实 `ToggleButton` 绑定打开右检查器：宽 320，编辑器 862，左右底部同时可见（`02`）。
3. 工具栏按钮切换紧凑档：ViewModel `Density=Compact`，工具栏高 40（`03`）。
4. 工具栏按钮切换深色：ViewModel `Theme=Dark`，紧凑档保持，徽章/文字可读（`04`）。
5. 1000×620：次级动作隐藏、溢出按钮显示，左 250 / 右 258 / 编辑器 484（`05`）。
6. 最小 960×620：左右均可见，左 228 / 右 240 / 编辑器 484 ≥ 480，溢出显示（`06`）。
7. 900×620（低于设计最小宽）：未聚焦右检查器临时隐藏，持久化 `IsRightInspectorVisible` 仍为 true，左侧保持 250；回宽 1440×900 后仅恢复临时折叠，右检查器重新可见（`07`）。
8. 1440×900 下键盘焦点移入检查器控件（`FocusManager.Focus(..., NavigationMethod.Tab)` 到 `RadioButton`）：右检查器保持可见，焦点环可见（`08`）。该步只覆盖宽窗口，窄窗聚焦路径见下文第二轮复验。
9. 聚焦左分隔条并发送 `Key.Right`：左栏 250 → 258，`MainViewModel.LeftPaneWidth` 同步为 258（键盘调节生效并写回偏好）。
10. 三个面板全部收起：左/右/底均隐藏，编辑器宽 1440 占满（`09`）。
11. `恢复默认布局`：可见性、左 250 / 右 320 / 底 220 与标签页索引恢复默认（`10`）。
12. `搜索项目` 工具栏入口：左侧可见且 `LeftTabIndex=2`（`11`）。
13. 工具栏按钮焦点：实际伪类包含 `:focus-visible`，2 DIP 焦点环可见（`12`）。
14. 真实重启恢复（独立进程 `CAPTURE_STARTUP_ONLY=1`）：工作区 session 恢复 Dark / Compact / 右检查器可见 / 左 300 / 右 360 / 底 150，重新打开工作区与 `main.old8`，`RenderScaling=2`，`client=1440x900`（`13`）。

### 自动化测试

- `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release`：通过，0 warning / 0 error。（默认 Debug 构建的既有 `WithDeveloperTools` CS1061 问题与本次无关，已按硬规则 6 记录到 `changes/Todo.md`，本批未改。）
- 定向集成测试（第二轮复核后）：`dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-restore --filter "FullyQualifiedName~IdeLayoutPreferencesTests|FullyQualifiedName~IdeEnhancementTests"` → **44 passed / 0 failed / 0 skipped**。
- 默认档 PR 门禁（第二轮复核后）：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` → 全部项目 `exitCode=0`：Parser 1093/1093、Conformance 1035/1035、Runtime 285/285、Backends 2486 passed + 2 skipped（共 2488）、Libraries 144/144、LanguageServer 563/563、Integration 228/228；合计 5834 passed、0 failed、2 skipped（总计 5836）。
- `git diff --check`：通过。
- 验证期间临时构建目录与真实用户 app-data 会话均已清理/还原；截图与日志仅保存在本 change 的 `screenshots/`。

#### 独立审核问题复核（2026-12-14 第二轮）

对 agy 在 `ide-visual-review` 中提出的 P0–P1 问题逐项处理；复核使用真实 Avalonia 桌面窗口（macOS，`RenderScaling=2`），并通过 `HOME=/tmp/ide-review/home` 隔离用户 app-data，未触碰用户真实会话。复验日志 `screenshots/review-fixes.txt`，截图 `20`–`24`。

| 审核问题 | 处理 | 复验证据 |
|---|---|---|
| GridSplitter 继承 Thumb，XAML 的 `PointerPressed/PointerReleased` 会被标记 handled，动态约束与尺寸写回不触发 | 移除 XAML 指针事件；在构造时对三个分隔条注册 `Thumb.DragStartedEvent` / `Thumb.DragCompletedEvent`（`MainWindow.axaml.cs`） | 在真实窗口内向控件发送 `PointerPressed/PointerMoved/PointerReleased`：左 250→320 且 `LeftPaneWidth=320`；继续拖到 400 触发 `MaxLeftWidth` 夹紧；右 320→380、底 220→165 均写回 VM；调用编辑器 `SaveSession()` 后工作区 `session.json` 中三项与 VM 完全一致 |
| 窄窗口溢出菜单缺少运行/脚本禁用条件 | 溢出 `MenuFlyout` 的两项补齐 `IsEnabled="{Binding HasLastScript}"` / `IsEnabled="{Binding !IsRunning}"` | 1000×620 打开真实 `MenuFlyout`：无上次脚本且空闲时“运行上次项目脚本”禁用、“运行项目入口”可用；设置 `HasLastScript=true, IsRunning=true` 后状态互换（`21`） |
| 合法但省略 `workspaceRoot` 的工作区会话被误判损坏 | 新增 `WorkspaceService.TryLoadSessionState`：仅 JSON 解析失败/空文档判为无效；缺 `workspaceRoot` 时锚定当前工作区；`ResolveStartupSession` 改用该结果 | 新增集成测试 `StartupSession_AcceptsValidWorkspaceSessionWithoutWorkspaceRoot`；原有损坏 JSON 回退测试仍通过 |
| `.log` 证据被 `.gitignore` 忽略、测试数量记录错误、窄窗聚焦仅在 1440 验证 | 日志改为 `.txt`；计数按实测修正并补 1 项会话测试；补充真实窄窗路径 | 本文件链接已更新；定向测试 13 + 31 = 44；先在 960×620 聚焦检查器，再临时将 `MinWidth=0` 收窄到 900×620（低于产品最小宽，与首轮场景一致），聚焦检查器保持可见（`22`）；焦点移到左栏后临时收起并呈现状态（`23`），回宽后恢复（`24`） |
| 图标按钮缺无障碍名称；nav/segment/subtle 焦点环 2 DIP 导致抖动；ListBox/TreeView 缺 `:focus-visible` 且 `Selection.Inactive` 未使用 | 左侧 4 个导航图标、标签页关闭、底部收起补 `AutomationProperties.Name`；焦点态同步扣减 Padding；列表/树补 `:focus-visible` 边框与 `Selection.Inactive` 背景 | 复验读取控件属性：导航名称“项目文件”、关闭名称“关闭标签页/收起底部面板”；导航焦点 `BorderThickness=2` 且 `Padding=6,3`，分段标签 `2`/`8,2`，标签关闭 `2`/`2`，subtle 样式改为 `9,3`；未选中树项焦点边框 1、内容背景为 `Selection.Inactive`（`#E6E6EB`） |
| `Density.PanelPadding` 未落地；启动右列 320 闪烁；临时折叠仍高亮；`CaptureFocusedPaneSize` 死代码 | 左/右/底内容区改用 `Density.PanelPadding` 并去掉重复子边距；右列初始宽度改为 0；临时折叠增加 toolbar 状态类/提示并覆盖选中外观；删除死方法 | 标准/紧凑 Margin 实测 12/8（`20`）；窗口 Show 前右列宽为 0，隐藏后仍为 0；临时折叠时 ToggleButton 背景 `Transparent`、前景 muted、提示为“右侧检查器因窗口过窄临时收起”（`23`），回宽后恢复 `#1F0069D9`/强调色与常规提示（`24`）；全仓无 `CaptureFocusedPaneSize` 引用 |

补充说明：上述拖拽使用真实窗口内的合成指针事件与 Avalonia 实际路由/Thumb 处理链，不是 OS 级物理鼠标注入；它覆盖了审核指出的 handled 事件路径，但不等同人工鼠标验收。OS 级录屏权限在此环境仍不可用。

## 已知限制与未验证项

- **截图方式**：使用真实窗口内的 `RenderTargetBitmap`（1x 逻辑像素）而非 OS 级屏幕录制；当前环境此前系统截屏/辅助功能权限不可用。已覆盖 200% 系统缩放的运行行为，但未逐一生成 100% 缩放截图。
- **交互方式**：工具栏按钮通过真实控件 `Command.Execute`/点击事件触发，右检查器开关使用真实 `ToggleButton.IsChecked` 绑定，键盘焦点与分隔条调节使用真实 Avalonia `FocusManager` / `KeyDown` 事件；第二轮已在真实窗口内向分隔条发送合成指针按下/移动/释放并验证约束与持久化，但仍**未做人工物理鼠标拖拽与 hover/pressed 逐态截图**，hover/pressed 外观按样式实现核对。
- **P0 高对比度模式**、减少动效、Windows/Linux 回归属于 P4，本批未执行；P2 命令/搜索与 IME、P3 运行/调试会话反馈本批未执行。
- 方案阶段要求的客观对比度、布局规则、会话迁移与损坏恢复均有自动化测试；真实窗口验证为自动化驱动真实桌面窗口，独立审核可按上述命令与截图复核。

## 实施后验收矩阵

| 阶段 | 场景 | 预期 | 当前 |
|---|---|---|---|
| P0 | 浅/深/高对比、hover/选中/焦点/禁用 | 状态可辨、正文与关键图形达对比目标 | 部分通过：浅/深色、对比度、选中/焦点/禁用及真实窗口截图已验证；高对比属 P4 未执行，hover/pressed 未逐态截图 |
| P1 | 960×620、1440×900、100%/200% 缩放 | 关键动作可达，无区域遮挡 | 通过（真实窗口 `RenderScaling=2`；100% 缩放行为由布局规则/逻辑像素截图覆盖） |
| P1 | 拖动尺寸、收起面板、重启、损坏偏好 | 恢复合理布局或安全默认 | 通过（自动化真实窗口内合成指针拖拽验证约束与持久化；未做人工物理鼠标验收） |
| P2 | 快速连续搜索与慢结果晚到 | 仅最新查询结果有效 | 未执行 |
| P2 | 无结果、服务异常、取消、Enter | 空/错态清楚，取消恢复焦点，接受定位正确 | 未执行 |
| P2 | 中文 IME、键盘导航、嵌套弹窗 Esc | 无误触发，一次关闭一层 | 未执行 |
| P3 | 连点运行、启动失败、停止中重入 | 无重复会话，动作状态最终恢复 | 未执行 |
| P3 | 旧输出延迟到达、新会话启动 | 会话隔离，状态与退出码归属正确 | 未执行 |
| P3 | 调试暂停/继续/单步、IL 模式 | 动作随状态变化，保留现有限制 | 未执行 |
| P3 | 无效 JSON、未保存脚本、环境值切页 | 不误跑旧配置，保留原保存与遮盖规则 | 未执行 |
| P4 | 减少动画、关闭透明、反复开关面板 | 无状态漂移，焦点和命中区正确 | 未执行 |
| P4 | macOS、Windows、Linux | 记录可用环境、字体/窗口控制差异 | 未执行 |

## 实施时的检查入口

- 定向构建：`dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj`（当前默认 Debug 存在既有 `WithDeveloperTools` 问题，见 Todo；本批以 `-c Release` 验证）。
- 保留已有功能回归：`dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter FullyQualifiedName~IdeEnhancementTests`。
- 命令可用条件、查询取消/过期、布局偏好和会话迁移应补行为测试到 Integration；避免只测试资源常量。
- 阶段放行按影响范围补测，最终执行默认门禁：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`。
- 桌面视觉/键盘验收使用真实窗口并保存截图与操作结果到本 change；自动化逻辑测试不替代人工界面验证。
- 本期不改语法，无需将纯样式验收套入四级语法测试；若后续扩大到模块装配，按开发流程追加 Architecture 测试。
