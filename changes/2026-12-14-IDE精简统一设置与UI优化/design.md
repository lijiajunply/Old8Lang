# 详细设计：IDE 精简、统一设置与 UI 优化

[需求](spec.md) · [计划](plan.md) · [任务](task.md) · [验证](test.md)

## 1. 技术选型基线（纯原生稳健路线）

- **保留主题底座**：继续使用 `Devolutions.AvaloniaTheme.MacOS`（`App.axaml`），不切换 `Cupertino.Avalonia`（iOS 移动风格不适配桌面 IDE 密度与树/菜单控件）。
- **保留原生材质通道**：窗口外框继续由 `IdeAppearance.ApplyWindowTransparency` 控制 `WindowTransparencyLevel.AcrylicBlur` 与 `None` 降级，不引入 `LiquidGlass.Avalonia`（其真桌面采样仅限 Windows，macOS/Linux 会降级渐变，且与 `AvaloniaEdit` 高频重绘和无障碍透明降级存在耦合风险）。
- **视觉质感来源**：通过**信息降噪 + Islands 底框岛屿分区 + 三段式胶囊工具栏 + 语义明度层次 + 1px 高光描边 + 轻盈非阻塞动效**，在三端获得一致的「Xcode 27 外壳 + Rider 内核」体验。

---

## 2. 减法与信息架构重构

### 2.1 目标布局草图

```text
原生菜单（文件 / 编辑 / 视图 / 运行；设置入口 Cmd+,）
┌─────────────────────────────────────────────────────────────────────────┐
│ [交通灯区] [左栏] 项目名▾   [目标·模式·环境▾ | ▶ 🐞 ▾ ■ | 活动状态]   [⇧⇧] [⚙] [底|右] │
├─────────────────────────────────────────────────────────────────────────┤
│ ╔══════════════╗  ╔══════════════════════════════════╗  ╔═════════════╗ │
│ ║ 文件/大纲/   ║  ║ [Tab1 ×] [Tab2]                  ║  ║ [AST|VM|IL] ║ │
│ ║ 搜索/调试    ║  ║ 路径 › 当前符号         [源码/表单] ║  ║             ║ │
│ ║              ║  ║                                  ║  ║  检查器内容  ║ │
│ ║  导航内容    ║  ║         AvaloniaEdit / 表单       ║  ║  (默认折叠)  ║ │
│ ║              ║  ║                                  ║  ║             ║ │
│ ║              ║  ╚══════════════════════════════════╝  ║             ║ │
│ ║              ║  ╔══════════════════════════════════╗  ║             ║ │
│ ║              ║  ║ 问题 | 输出 | 构建 | 性能    [清空×] ║  ║             ║ │
│ ║              ║  ║           底部面板内容            ║  ║             ║ │
│ ╚══════════════╝  ╚══════════════════════════════════╝  ╚═════════════╝ │
├─────────────────────────────────────────────────────────────────────────┤
│ ● 会话状态 | 消息提示                ⚠ 0  ✕ 0 | Ln 1, Col 1 | UTF-8 | LSP ● │
└─────────────────────────────────────────────────────────────────────────┘
  注：双线框 ╔═╗ 表示圆角岛屿（标准 10px / 紧凑 8px），岛屿间为 4px / 3px 底框间隙。
```

### 2.2 逐项精简清单

| 模块 | 删除 / 收敛项 | 保留或新归口 | 影响文件 |
| :--- | :--- | :--- | :--- |
| **TitleToolbar** | 移除打开文件、打开文件夹、保存、格式化 4 枚图标按钮 | 原生菜单、快捷键、命令面板 | `Views/Shell/TitleToolbarView.axaml` |
| **TitleToolbar** | 移除「运行上次脚本」「运行项目入口」2 枚重复按钮 | 统一由 `RunTargetSelector` 候选列表选择；命令面板保留直达命令 | `TitleToolbarView.axaml` |
| **TitleToolbar** | 移除主题切换、密度切换、恢复默认布局 3 枚低频按钮 | 统一设置中心（`Cmd+,`）+ 命令面板 | `TitleToolbarView.axaml` |
| **TitleToolbar** | 移除独立 `-D` Flyout、语法检查、性能分析 3 枚按钮 | 运行胶囊下拉菜单（运行 / 调试 / 性能分析 / 仅语法检查 / 编辑 `-D` 符号）+ 设置中心 | `TitleToolbarView.axaml` |
| **Jump Bar** | 移除右侧 `CaretPositionText` 与 `EncodingName` | 移至底部 `StatusBarView` 统一展示；Jump Bar 专注显示文件路径、当前符号与「源码/表单」切换按钮 | `Views/MainWindow.axaml` |
| **StatusBar** | 移除 `ActiveDocumentBreadcrumb`、`WorkspaceTitle` 与独立 `WorkerStatusText` 文本段 | 工作区名称移至顶栏左侧；面包屑保留在 Jump Bar；LSP 与 Worker 合并为一个「服务状态徽章」（悬停看明细、点击开设置服务页） | `Views/Shell/StatusBarView.axaml` |
| **底部 Debug 栏头** | 移除右侧重复的 `WorkerStatusText`；移除「构建与服务」顶部 `LSP 通信跟踪` 复选框 | `LSP 通信跟踪` 移入设置中心「语言服务与诊断」；构建日志栏仅保留「重启服务 / 清空日志」 | `Views/MainWindow.axaml` |
| **左侧搜索页** | 移除「工作区符号搜索」输入框与按钮 | 双 Shift / 统一搜索「符号」分类全量覆盖；左侧专注项目全文搜索（Find in Files） | `Views/MainWindow.axaml` |
| **原生菜单** | 「视图」菜单移除 5 个零散开关（密度、浅/深色、高对比、减少动画、双 Shift） | 改为一个 `设置... (Cmd+,)` 入口；保留面板显隐与「恢复默认布局」 | `Views/MainWindow.axaml` |
| **样式资源** | 清理 `MainWindow.axaml` 对旧 `Xcode*` 颜色键的调用；移除 `XcodeColors.axaml` 兼容别名及未使用样式 `Border.xcode-activity-pill` | 统一使用 `Surface.*` / `Text.*` / `Border.*` / `Control.*` / `Status.*` 语义键 | `Styles/XcodeColors.axaml`、`XcodeControls.axaml`、`MainWindow.axaml` |

---

## 3. 统一设置中心设计（`Cmd/Ctrl + ,`）

### 3.1 数据分层与迁移策略（`Old8Lang.Ide.Core`）

新增纯数据模型 `IdeSettings`（位于 `Old8Lang.Ide.Core/Ui/IdeSettings.cs`）与加载/保存服务 `IdeSettingsStore`（原子写入复用 `AtomicFile`）：

1. **全局设置文件（`settings.json`）**
   - 默认路径：
     - macOS：`~/Library/Application Support/Old8Lang.Ide/settings.json`
     - Linux：`${XDG_CONFIG_HOME:-~/.config}/old8lang-ide/settings.json`
     - Windows：`%APPDATA%\Old8Lang.Ide\settings.json`
   - 支持测试通过构造参数或环境变量 `OLD8LANG_IDE_SETTINGS_PATH` 隔离路径，保证自动化测试不污染真实用户配置。
   - 核心字段（分节组织，全部带安全范围夹紧 `Normalize()`）：
     - **Appearance**：`Theme`（System/Light/Dark）、`Density`（Standard/Compact）、`UseIslandsLayout`（默认 `true`）、`HighContrast`（默认 `false`）、`EnableWindowTransparency`（默认 `true`）、`Motion`（System/Normal/Reduced）
     - **Editor**：`FontFamily`（空表示默认等宽链）、`FontSize`（`11–24`，默认 `13`）、`TabSize`（`2/4/8`，默认 `4`）、`ConvertTabsToSpaces`（默认 `true`）、`WordWrap`（默认 `false`）、`ShowLineNumbers`（默认 `true`）、`ShowWhitespace`（默认 `false`）、`FormatOnSave`（默认 `false`）
     - **Navigation**：`DoubleShiftSearchEnabled`（默认 `true`）、`DoubleShiftWindowMs`（`200–600`，默认 `350`）
     - **Run**：`DefaultExecutionMode`（Interpreter/Vm/Il）、`DefaultPreprocessorSymbols`（`List<string>`）、`AutoSaveBeforeRun`（默认 `true`）、`FocusOutputOnRun`（默认 `false`，保持编辑器焦点）
     - **Debug**：`DefaultDebugMode`（Interpreter/Vm）、`StopOnEntry`（默认 `false`）、`DefaultRemoteHost`（默认 `127.0.0.1`）、`DefaultRemotePort`（默认 `4711`）
     - **Services**：`LspTraceEnabled`（默认 `false`）
2. **工作区会话文件（`<workspace>/.old8ide/session.json`）**
   - 职责收敛为**项目/窗口级状态**：`WorkspaceRoot`、`OpenFiles`、`ActiveFile`、`RecentFiles`、`RecentFolders`、`EntryFileOverride`、`SelectedMode`（项目级覆盖）、`SelectedEnvironment`、`PreprocessorSymbols`（项目级附加）、`Breakpoints`、`LastScriptName`、面板尺寸与可见性/活动页签。
3. **无损兼容迁移**
   - 首次启动且全局 `settings.json` 尚不存在时，若检测到旧 `session.json` 中含有 `ThemePreference`、`DensityPreference`、`HighContrastEnabled`、`MotionPreference`、`DoubleShiftSearchEnabled`，自动将其一次性迁入全局 `settings.json`；旧字段反序列化保持兼容，配置文件损坏时静默回退默认值并在状态栏给出温和提示。

### 3.2 设置中心 UI 与交互契约（`apps/Old8Lang.Ide`）

- **视图与视图模型**：
  - `Old8Lang.Ide.Core/Ui/SettingsSearchIndex.cs`（纯逻辑）：定义所有设置条目的分类、标题、关键词、摘要，用于实时搜索过滤与单测覆盖。
  - `apps/Old8Lang.Ide/ViewModels/SettingsViewModel.cs`：双向绑定当前 `IdeSettings`、实时防抖/立即写盘、支持「恢复本页默认」「重置全部设置」与诊断动作回调（重启 LSP / 重启 Worker / 恢复默认布局）。
  - `apps/Old8Lang.Ide/Views/Shell/SettingsOverlay.axaml`：窗口内居中模态浮层（宽 `780 DIP`，高 `560 DIP`，最小适应 `880×560`），挂在 `MainWindow` 顶层 `ZIndex="110"`。
- **Esc 与焦点闭环**：
  - 扩展 `EscapeLayerResolver`，将 `SettingsOverlay` 纳入最上层模态层（优先级：`Popup/Completion` → `SettingsOverlay` → `UnifiedSearchOverlay` → `ToolPanelFocusToEditor`）。
  - 打开设置中心时保存当前焦点控件与编辑器光标，按 `Esc` 或点击遮罩关闭后准确恢复焦点。
- **统一命令目录注册**：
  - 在 `IdeCommandRegistry` 新增 `AppOpenSettings = "app.openSettings"`（标题「打开设置...」，快捷键 `Cmd+,` / `Ctrl+,`，关键词 `settings/preferences/config/设置/偏好`），原生菜单、顶栏齿轮与命令面板共用同一入口。

### 3.3 编辑器新设置接线（`AvaloniaEdit`）

在 `MainWindow.axaml.cs` 增加 `ApplyEditorSettings(IdeSettings settings)`，每次设置变更与文档切换时同步到 `CodeEditor`：
- `CodeEditor.FontSize = settings.Editor.FontSize`
- `CodeEditor.FontFamily`（若用户指定字体则优先，否则回退 `Typography.CodeFontFamily`）
- `CodeEditor.WordWrap = settings.Editor.WordWrap`
- `CodeEditor.ShowLineNumbers = settings.Editor.ShowLineNumbers`
- `CodeEditor.Options.IndentationSize = settings.Editor.TabSize`
- `CodeEditor.Options.ConvertTabsToSpaces = settings.Editor.ConvertTabsToSpaces`
- `CodeEditor.Options.ShowSpaces / ShowTabs = settings.Editor.ShowWhitespace`
- `SaveActiveDocumentAsync`：当 `FormatOnSave == true` 且当前为可编辑 `.old8` 且 LSP 已连接时，先执行格式化再保存（失败不阻断保存，仅提示状态栏）。

---

## 4. UI 视觉与动效升级设计

### 4.1 语义色板升级（Old8Lang 设计建议值）

在 `Styles/XcodeColors.axaml` 中新增底框色 `Surface.Frame`、浮层高光边 `Border.GlassHighlight` 与胶囊容器底色 `Surface.Capsule`，拉开 Dark 模式底框 / 编辑器 / 面板三层明度差：

| 语义键 | Light | Dark | 用途 |
| :--- | :--- | :--- | :--- |
| `Surface.Frame` | `#EAEAEF` | `#16171A` | 窗口底层托盘（Islands 间隙露出的底框） |
| `Surface.Window` | `#F4F4F7` | `#1B1C20` | 主窗口/顶栏底色（透明开启时叠加原生 Acrylic） |
| `Surface.Editor` | `#FFFFFF` | `#1E1F22` | 代码编辑器与主表单岛屿（严格实底不透明） |
| `Surface.Panel` | `#F7F8FA` | `#26282C` | 左侧导航、底部输出、右侧检查器岛屿 |
| `Surface.Popup` | `#FFFFFF` | `#2D2F35` | 统一搜索、设置中心与弹出浮层 |
| `Surface.Capsule` | `#10000000` | `#14FFFFFF` | 顶栏 Run Widget、分段开关胶囊外框 |
| `Border.Default` | `#D4D4DA` | `#3A3D45` | 常规细描边 |
| `Border.GlassHighlight` | `#99FFFFFF` | `#1CFFFFFF` | 浮层/胶囊顶边 1px 轻玻璃折射高光 |
| `Accent` | `#0069D9` | `#4C8DFF` | 主强调色、聚焦环、活跃指示线 |
| `Selection.Active` | `#D8E9FF` | `#244675` | 列表/树/标签聚焦选中态 |
| `Status.Error / Warning / Success` | `#C62828` / `#875300` / `#20743A` | `#FF7B72` / `#F2C94C` / `#5FD48B` | 状态徽章（始终配图标或文字） |

> 高对比度色板（`HighContrastPalette.cs`）同步补充 `Surface.Frame`、`Surface.Capsule`、`Border.GlassHighlight` 映射，保持正文 ≥ 7:1、关键边界 ≥ 4.5:1，且高对比度下岛屿边界显式呈现高对比 `1px` 边框。

### 4.2 Islands 岛屿化布局参数（`LayoutRules.cs` & `Dimensions.axaml`）

在 `DensityMetrics` 中补充 `IslandRadius` 与 `IslandGap`：

| 令牌 | Standard（标准） | Compact（紧凑） | 说明 |
| :--- | ---: | ---: | :--- |
| `Density.ToolbarHeight` | `44` | `36` | 收紧后的三段式胶囊顶栏高度 |
| `Density.TabBarHeight` | `34` | `28` | 适配胶囊化标签页内边距 |
| `Density.PanelHeaderHeight` | `32` | `28` | 侧栏与底部栏头高度 |
| `Density.ControlMinHeight` | `28` | `24` | 按钮、输入框、下拉基线 |
| `Density.IslandRadius` | `10` | `8` | 岛屿容器圆角（`UseIslandsLayout=false` 时为 `0`） |
| `Density.IslandGap` | `4` | `3` | 岛屿间距与工作区外边距（`UseIslandsLayout=false` 时为 `1`） |
| `Density.PanelPadding` | `10` | `8` | 面板内边距 |

- **分割线交互**：`GridSplitter` 放置在岛屿间隙位置，常态 `Background=Transparent`（零硬线），`:pointerover` / `:focus-visible` 时居中显示 `2 DIP` 圆角强调色指示条；命中宽度仍保持 ≥ `6 DIP`，键盘微调步长 `8 DIP` 不变。

### 4.3 顶栏三段式胶囊 Run Widget

- **左段**：交通灯留白（macOS `76 DIP`）+ 左侧导航栏切换按钮 + 工作区/项目名轻量按钮（悬停显示完整路径，点击打开「打开项目文件夹」或后续扩展近期项目菜单）。
- **中段（核心胶囊组）**：
  - 统一包在 `Border.ide-capsule`（圆角 = 高度一半，带 `Border.GlassHighlight`）内：
  - `[RunTarget ▾] [Mode ▾] [Env ▾] | [▶ 运行] [🐞 调试] [▾ 更多执行] [■ 停止]`
  - 构建或运行中时，右侧并列轻量 **Activity 状态胶囊**（显示脉冲点 + 简短活动文案，点击直达底部输出/构建面板）。
- **右段**：
  - 统一搜索胶囊（放大镜 + `⇧⇧` 徽标）+ 设置齿轮按钮（`Cmd+,`）+ 底部/右侧面板切换分段组。
- **窄窗口自适应（`960×620`）**：
  - 先压缩工作区名称最大宽度与环境/模式选择器宽度；仍不足时将「模式/环境」与「调试」折叠进运行胶囊右侧溢出下拉，确保 `RunTarget`、`▶`、`■`、搜索、设置与面板开关在 `960px` 下永不裁切。

### 4.4 组件细节与微动效规范

- **编辑器标签页**：去直角竖线，改为圆角 `6 px` 胶囊标签；选中标签底色为 `Surface.Editor` 并配柔和强调指示条；未激活标签静默，悬停或选中时展示关闭按钮 `×`；支持右键上下文菜单（关闭、关闭其他、关闭右侧、复制相对路径）。
- **表单与分组卡片**：新增 `Border.ide-card`（背景 `Surface.Card`、圆角 `8 px`、边框 `1 px Border.Subtle`、内边距 `12 px`），统一用于设置中心、`o8package.json` 表单、`.env` 表单与 Profiler 概览卡。
- **动效参数（`MotionRules.cs` 延续，全为 Old8Lang 建议值）**：
  - 胶囊按钮/分段切换：颜色过渡 `100 ms`，按下微缩放 `ScaleTransform(0.97)` 时长 `60 ms`（`CubicEaseOut`），松开 `120 ms` 复位；减少动画模式下禁用 `ScaleTransform`。
  - 居中浮层（`UnifiedSearchOverlay` / `SettingsOverlay`）：打开 `140 ms` 淡入 + `6 DIP` 轻上浮（受 `AllowPopupTranslation` 控制），关闭 `90 ms` 淡出；减少动画模式下 `0 ms` 瞬显。
  - 分隔条拖动、代码跳转、补全弹出保持 `0 ms`，绝不阻塞键盘流。

---

## 5. 程序集与文件变更范围

- **`Old8Lang.Ide.Core`**（无 Avalonia 依赖）：
  - 新增：`Ui/IdeSettings.cs`、`Ui/IdeSettingsStore.cs`、`Ui/SettingsSearchIndex.cs`
  - 调整：`Ui/LayoutRules.cs`（补充 `IslandRadius` / `IslandGap` / `UseIslandsLayout`）、`Ui/IdeUiPreferences.cs`（对接 `IdeSettings`）、`Ui/IdeCommandRegistry.cs`（新增 `app.openSettings`）、`Ui/EscapeLayerResolver.cs`（增加设置层）、`Ui/HighContrastPalette.cs`（补齐新语义键）、`Workspace/WorkspaceModels.cs`（会话字段注释与迁移兼容）
- **`apps/Old8Lang.Ide`**：
  - 新增：`ViewModels/SettingsViewModel.cs`、`Views/Shell/SettingsOverlay.axaml(.cs)`
  - 调整：`Views/Shell/TitleToolbarView.axaml(.cs)`、`Views/Shell/StatusBarView.axaml(.cs)`、`Views/MainWindow.axaml(.cs)`、`ViewModels/MainViewModel.cs`、`Services/IdeAppearance.cs`、`Styles/XcodeColors.axaml`、`Styles/XcodeControls.axaml`、`Styles/Dimensions.axaml`、`Styles/XcodeIcons.axaml`
- **`tests/Old8Lang.Tests.Integration`**：
  - 新增设置序列化/迁移/搜索索引与新布局/Esc 规则测试，回归全部既有 IDE 测试。
