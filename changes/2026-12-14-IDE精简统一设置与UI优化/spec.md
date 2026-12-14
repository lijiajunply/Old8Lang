# Old8Lang Studio 精简、统一设置与 UI 优化需求

状态：方案阶段已完成，待分阶段实施。日期：2026-12-14。

## 背景与目标

[前序 IDE 视觉与操作体验方案](../2026-12-14-IDE视觉与操作体验方案/plan.md) 已完成语义色板、密度两档、统一命令目录、统一搜索、运行/调试会话状态机与 macOS 动效/高对比度基础。在此基础上，当前桌面 IDE 仍存在三个直接影响日常使用体验的问题：

1. **界面冗余与信息重复**：顶部 `TitleToolbarView` 堆砌 20+ 个按钮，与原生菜单/运行目标下拉高度重复；面包屑与光标位置在 Jump Bar 和 StatusBar 双重展示；`WorkerStatusText` 在底部栏头与状态栏重复展示；左侧搜索页保留已被双 Shift 统一搜索覆盖的「工作区符号搜索」；`XcodeColors.axaml` 与 `MainWindow.axaml` 混用大量旧 `Xcode*` 兼容别名。
2. **设置项碎片化且与工作区耦合**：外观、密度、动效、高对比度、双 Shift、`-D` 预处理符号、LSP 跟踪、默认调试模式散落在菜单栏、工具栏 Flyout、底部服务栏和左侧调试边栏，且缺少字体/字号/缩进/换行/保存格式化等基础编辑器设置；全局偏好与项目会话混存在 `.old8ide/session.json`，切换项目后全局偏好无法沿用。
3. **视觉层次与交互质感仍偏扁平**：工作区四板块紧贴靠 `1px` 线硬切，暗色模式窗口底框与编辑器明度差不足，顶栏缺少收拢式 Run Widget 胶囊，表单/卡片与标签页样式未完全对齐「Xcode 27 外显质感 + Rider Islands 信息架构」。

本 change 的目标是：**坚持纯原生稳健路线**（继续保留 `Devolutions.AvaloniaTheme.MacOS` 与 Avalonia 原生 `AcrylicBlur`，不引入 `Cupertino.Avalonia` 或 `LiquidGlass.Avalonia` 等额外渲染依赖），系统性完成「删多余内容 → 建统一设置中心 → 升级 Islands + 轻玻璃质感 UI」。

## 范围与明确不做项

### 范围内

- 顶部工具栏瘦身与三段式胶囊 Run Widget 重构，去重 Jump Bar / StatusBar / 底部栏头 / 左侧搜索页 / 原生菜单栏的重复入口。
- 清理 `MainWindow.axaml` 等处的旧 `Xcode*` 颜色别名与未使用死样式。
- `Old8Lang.Ide.Core` 拆分**用户全局设置（`IdeSettings`）**与**工作区会话（`IdeSessionState`）**，提供从旧 `session.json` 的无损兼容迁移。
- 新增统一设置中心（`SettingsOverlay`，`Cmd/Ctrl + ,`），支持实时搜索、6 个分类、绝大多数设置即时生效、恢复默认与 Esc 分层关闭。
- 补齐高频基础编辑器设置（字体、字号、Tab 宽度/空格、自动换行、显示行号/空白符、保存时自动格式化）并真实接入 `AvaloniaEdit`。
- 工作区 Islands 岛屿化布局（外框托底 + `10/8 px` 圆角岛屿 + `4/3 px` 间隙与隐形分割热区）、浅/深/高对比度语义色板明度拉开、Tab 胶囊态、表单卡片统一与非阻塞微动效。
- 补齐 Rider 风格高频小细节（`Cmd/Ctrl + 1~4` 侧栏单键切/收、编辑器标签页右键菜单）。

### 明确不做

- 不切换基础主题框架（不引入 `Cupertino.Avalonia`），不引入第三方 SkSL 液态玻璃着色器库（不引入 `LiquidGlass.Avalonia`）。
- 不引入自由拖拽停靠框架（Dock/Float/Window 多窗脱离），保持既有左/中/下/右四区骨架与 `LayoutRules` 约束。
- 不删除 Old8Lang 特色能力（右侧 AST / VM / IL 检查器、底部 Profiler、`o8package.json` / `.env` 表单、DAP 调试与远程附加）。
- 不新增语言语法、执行后端依赖、CLI 命令格式或 `Old8Lang.Tooling.Protocol` 协议字段。
- 不在第一版实现可视化快捷键自定义录制（设置中心快捷键页首期为可搜索只读速查表）。

## 约束

1. **纯原生稳健技术路线**：保持 `Avalonia 12.2.1` + `Devolutions.AvaloniaTheme.MacOS` + `AvaloniaEdit 12.0.0`，不新增第三方 UI 主题或着色器 NuGet 包。
2. **程序集边界不变**：`Old8Lang.Ide.Core` 保持纯 C# 无 Avalonia 依赖；`apps/Old8Lang.Ide` 不直接引用执行后端或 AST 活对象。
3. **既有契约兼容**：
   - 保留 `IdeCommandRegistry` 中已有命令 ID（移除顶栏冗余按钮不等于删除命令面板能力），保证既有 60 项 IDE 集成测试兼容或按新契约同步演进。
   - 仅 `.old8` 发送至 LSP；`o8package.json` 与 `.env` 继续走既有本地无损编辑与敏感值默认遮盖；远程调试 Auth Token 绝不落盘、绝不写日志。
   - 已有快捷键（`Cmd+O/S/R/B/.`、`Cmd+0`、`Cmd+Shift+Y/P`、`Cmd+Alt+0`、双 Shift、`Alt+Enter`、`F5/F9/F10/F11`）全部保持有效。
4. **参数诚实原则**：文档中的所有色值、圆角、间隙、动画时长均为 Old8Lang 设计建议值，须在真实桌面窗口核对视觉与对比度，不得宣称为 Apple / JetBrains 原厂实测值。
5. **可访问性与降级**：高对比度模式、减少动画模式或系统关闭透明时，窗口透明降级为 `None`、取消位移/缩放动画、正文字体对比度保持满足 WCAG AA/AAA 要求。

## 验收标准

- **精简与去重**：`960×620` 与 `1440×900` 窗口下顶栏无拥挤裁切；面包屑、光标、Worker 状态在界面中各自只有唯一主展示位；`MainWindow.axaml` 不再依赖旧 `Xcode*` 颜色别名。
- **统一设置闭环**：通过菜单、顶栏齿轮、`Cmd/Ctrl+,` 或命令面板可打开设置中心；搜索过滤生效；修改主题、密度、Islands 开关、编辑器字体/字号/换行/Tab 宽度、双 Shift、LSP 跟踪等立即可见并在重启或切换工作区后保持；`Esc` 关闭后焦点准确回到原编辑器光标。
- **Islands 与视觉质量**：在真实桌面窗口下验证「浅色 / 深色 × 标准 / 紧凑 × 高对比 / 减少动画」组合，岛屿圆角与间隙整洁、无视觉裁切、面板反复开关与分隔条拖拽无尺寸漂移。
- **回归门槛**：`Old8Lang.Ide.Core` 新增与既有单元测试全部通过；`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 通过；真实桌面窗口操作脚本与截图记入 [test.md](test.md)。
