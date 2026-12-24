# 技术与视觉设计方案：JetBrains New UI 视觉体系 + IDE 智能化三大模块

- **关联规范**：[spec.md](spec.md)
- **目标风格**：JetBrains New UI（Islands Dark / Islands Light，克制扁平、岛屿分层、工具窗条带、编辑器为视觉唯一主角）
- **适用范围**：`apps/Old8Lang.Ide`、`Old8Lang.Ide.Core`、`Old8Lang.Tooling.Protocol`、`Old8Lang.LanguageServer`、`Old8Lang.Observability`、`apps/Old8Lang.App`、`apps/Old8Lang.Tooling.Worker`

---

# 第一部分：JetBrains New UI 视觉、主题与布局参数规范

## 1.1 组件库选型与主题基座方案（`Semi.Avalonia` + `Irihi.Ursa`）

### 现状问题与备选方案对比
| 方案 | 做法 | 优点 | 缺点 | 结论 |
|---|---|---|---|---|
| 方案 A：保留 `DevolutionsMacOsTheme` 打补丁 | 仅覆盖局部样式 | 改动小 | 原生 macOS 拟态控件与 Fluent/自写样式三方打架，长期补丁维护成本极高 | ❌ 放弃 |
| 方案 B：官方 `FluentTheme` + 全手写 `ControlTheme` | 自行重写 12+ 基础控件、弹窗与表格 | 零第三方 UI 依赖 | 需维护数千行 XAML 模板与自建 `IdeDataTable`/Overlay 组件，代码量过大 | ❌ 放弃 |
| 方案 C：`Piccolo.Forge` 全家桶 | 替换主题与整个 Dock/Tab 壳层 | 原生 JetBrains 视觉最像 | 社区新库（~5k 下载），无 `AvaloniaEdit` 配套主题，且会重做整套布局测试 | ❌ 备选 |
| **方案 D（选定）：`Semi.Avalonia` + `Irihi.Ursa` + JetBrains New UI 语义色板覆写** | 采用成熟 MIT 组件库统一全部基础控件、`AvaloniaEdit`、表格与浮层，再通过极薄一层 `ThemeDictionaries` 把色板与圆角收口成 JetBrains New UI（Islands Dark / Light） | **77 万+ 下载、原生支持 `net10.0` + `Avalonia 12.2`**；自带 `AvaloniaEdit`、`DataGrid`、`TreeDataGrid` 主题；`Ursa` 直接提供 `OverlayDialog` / `Drawer` / `Toast` / `Badge` / `Divider`，大幅减少手写 XAML；保留既有 `LayoutRules` 与集成测试 | 需维护一层 ~120 行的 `SemiColor*` → JetBrains New UI 色板映射与壳层 Stripe 样式 | ✅ **采用** |

### NuGet 依赖清单（均已核对 NuGet 12.x 正式版与 MIT 许可）

在 [Directory.Packages.props](/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Directory.Packages.props) 与 [Old8Lang.Ide.csproj](/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/apps/Old8Lang.Ide/Old8Lang.Ide.csproj) 中：
- **移除**：`Devolutions.AvaloniaTheme.MacOS`、`Avalonia.Themes.Fluent`（仅 IDE 不再需要，若其它项目未引用可一并清理）
- **新增**：
  | NuGet 包 | 建议版本 | 用途 | 省掉的自研代码 |
  |---|---|---|---|
  | `Semi.Avalonia` | `12.2.0` | 全套标准控件主题（Light / Dark） | 省掉 6 份手写 `Controls.*.axaml` |
  | `Semi.Avalonia.AvaloniaEdit` | `12.0.0` | 统一 `AvaloniaEdit` 滚动条、查找替换栏与补全窗口外观 | 替代 `AvaloniaEdit/Themes/Fluent`，消除编辑器割裂感 |
  | `Semi.Avalonia.DataGrid` | `12.2.0` | 问题、引用、性能 Hot Spots、VM OpCode 可排序/调宽数据表 | 省掉自研 `IdeDataTable` |
  | `Semi.Avalonia.TreeDataGrid` | `12.0.0` | 调试三列变量树（名称/值/类型）、性能 Call Tree、测试套件树 | 省掉手写树形多列表格 |
  | `Irihi.Ursa` + `Irihi.Ursa.Themes.Semi` | `2.3.2` | `OverlayDialog`、`Drawer`、`WindowNotificationManager`、`Badge`、`Divider`、`TagInput`、`SelectionList` | 替代所有裸 C# `new Window` 弹窗与手写 Toast/徽章 |

> **关于 `Dock.Avalonia` 的取舍**：当前不强行引入 `Dock.Avalonia` / `Semi.Avalonia.Dock`（一方面 `Semi.Avalonia.Dock 12.0.0.2` 仍依赖 `Irihi.Avalonia.Shared 0.4.0` 与 `Semi.Avalonia 12.2.0` 的 `0.5.0` 存在小版本错位，另一方面现有 `LayoutRules.cs` + 集成测试已完整覆盖四区伸缩与响应式折叠）。我们只需保留现有四区 `Grid` 骨架，外加轻量左/右 38px Stripe 条带即可获得纯正 JetBrains New UI 体验。

### `App.axaml` 接入顺序与极简样式文件结构

```xml
<Application.Styles>
    <semi:SemiTheme Locale="zh-CN" />
    <u-semi:SemiTheme Locale="zh-CN" />
    <StyleInclude Source="avares://Semi.Avalonia.AvaloniaEdit/Index.axaml" />
    <StyleInclude Source="avares://Semi.Avalonia.DataGrid/Index.axaml" />
    <StyleInclude Source="avares://Semi.Avalonia.TreeDataGrid/Index.axaml" />
    <StyleInclude Source="avares://Old8Lang.Ide/Styles/Shell.NewUi.axaml" />
</Application.Styles>
```

原本 800+ 行的 `XcodeControls.axaml` 与计划中的 8 份手写样式文件，大幅瘦身为 **3 份薄文件**（每份 ≤ 250 行）：

```text
apps/Old8Lang.Ide/Styles/
├── Theme.JetBrainsTokens.axaml  # Islands Dark/Light 语义色板（Surface/Text/Debug/Diff/Profiler）与尺寸令牌
├── Theme.SemiOverrides.axaml    # 将 SemiColor* 全局令牌映射到 JetBrains New UI 精确色值与圆角
└── Shell.NewUi.axaml            # 仅包含 IDE 专属壳层样式：Island 容器、Stripe 条带、Tab 2.5px 蓝条、隐形 Splitter
```

### `Semi.Avalonia` → JetBrains New UI 全局令牌覆写映射（`Theme.SemiOverrides.axaml`）

利用 `Semi.Avalonia` 的全局语义资源机制，在 `Application.Resources` 的 `ThemeDictionaries` 中直接覆写以下 `SolidColorBrush` 键，**无需重写任何控件模板即可让全部 Semi & Ursa & AvaloniaEdit 控件自动呈现 JetBrains New UI 色调**：

| Semi 全局令牌 Key | Islands Dark 覆写值 | Islands Light 覆写值 | 作用范围 |
|---|---|---|---|
| `SemiColorBackground0` | `#1E1F22` | `#FFFFFF` | 编辑器、主内容底色 |
| `SemiColorBackground1` | `#212226` | `#F7F8FA` | 工具窗面板、侧栏底色 |
| `SemiColorBackground2` | `#26282E` | `#F0F2F6` | 卡片、次级面板底色 |
| `SemiColorBackground3` | `#2B2D30` | `#FFFFFF` | 浮层、弹窗、下拉菜单底色 |
| `SemiColorBackground4` | `#32353B` | `#EBECF0` | 悬浮提示、高亮块底色 |
| `SemiColorFill0` | `#16FFFFFF` | `#0C000000` | 控件常态浅填充 / 悬停 |
| `SemiColorFill1` | `#22FFFFFF` | `#14000000` | 控件悬停态填充 |
| `SemiColorFill2` | `#2EFFFFFF` | `#1E000000` | 控件按下态填充 |
| `SemiColorBorder` | `#32353B` | `#D3D5DB` | 输入框、下拉框、表格与分隔线 |
| `SemiColorFocusBorder` | `#3574F0` | `#3574F0` | 焦点描边（JetBrains Blue） |
| `SemiColorText0` | `#DFE1E5` | `#1D1F23` | 主文字 |
| `SemiColorText1` | `#BCBEC4` | `#383B44` | 常规正文文字 |
| `SemiColorText2` | `#9DA0A8` | `#5A5D6B` | 次级说明文字 |
| `SemiColorText3` | `#747882` | `#7A7E8C` | 占位符 / 禁用提示 |
| `SemiColorPrimary` | `#3574F0` | `#3574F0` | 主强调色（按钮、开关、选中） |
| `SemiColorPrimaryPointerover` | `#4682F5` | `#2E65D8` | 主强调色悬停 |
| `SemiColorPrimaryActive` | `#2D63CC` | `#2453B8` | 主强调色按下 |
| `SemiColorPrimaryLight` | `#2E436E` | `#D4E2FF` | 选中项淡蓝底色 |
| `SemiColorDanger` | `#F75464` | `#DB3B4B` | 错误 / 停止 / 危险操作 |
| `SemiColorWarning` | `#E0A53C` | `#B26B00` | 警告 / 疑似风险 |
| `SemiColorSuccess` | `#57965C` | `#2E8540` | 运行 / 测试通过 / 性能提升 |
| `SemiColorInfo` | `#548AF7` | `#3574F0` | 信息提示 |

### 现成组件直接替代清单（拒绝重复造轮子）
- **所有模态弹窗**（转到行、新建项目、设置中心、危险确认）→ **`Ursa.Controls.OverlayDialog`**（统一遮罩、Esc 关闭、焦点回收、零系统窗口割裂感）；
- **轻量通知与后台反馈**（索引完成、跨文件撤销结果、保存冲突提醒）→ **`Ursa.Controls.WindowNotificationManager`**（右下角非阻断 Toast）；
- **侧滑辅助面板**（可选：远程 Debug Attach 配置、过滤器详情）→ **`Ursa.Controls.Drawer`**；
- **状态计数与类型标签**（错误数、疑似风险数、模式徽章）→ **`Ursa.Controls.Badge` / `Tag`**；
- **扁平多列数据表**（问题列表、引用列表、性能 Hot Spots、VM OpCode）→ **`Semi.Avalonia.DataGrid`**；
- **层级多列树表**（调试三列变量树、性能 Call Tree、测试套件树）→ **`Semi.Avalonia.TreeDataGrid`**。

### 材质与窗口 Chrome 规范
1. **关闭默认窗口级 `AcrylicBlur`**：`MainWindow.TransparencyLevelHint` 默认设为 `None`，使用纯不透明高精度色阶分层（彻底消除假透明/边缘露馅与三端渲染差异）。
2. **消灭“外圆胶囊套方框”与“高光白线”**：
   - 删除 `Border.GlassHighlight` 与 `CornerRadius="14"` 胶囊壳；
   - 顶栏 Run Widget 改为 JetBrains 经典的 **`CornerRadius="6"` 轻底色分组块**，内部 `Semi` 无边框（`Borderless` 类）下拉控件仅悬停显底。
3. **消灭所有裸 C# `new Window` 弹窗**：轻量输入走 `OverlayDialog` / 编辑器就地 `Popup`，复杂审阅视图（性能报告、跨文件重构 Diff）直接作为**主编辑器 Document Tab** 打开。

---

## 1.2 精确语义色板参数（JetBrains New UI Islands Dark / Light）

> 设计原则：
> 1. **Dark 模式**：最外层画布最深（`#141518`），编辑器岛屿（`#1E1F22`）与工具窗岛屿（`#212226`）亮度差控制在 2% 以内，避免侧栏比代码更亮抢戏；正文用柔和冷白 `#DFE1E5` / `#BCBEC4` 降低长时阅读眩光（与 `#1E1F22` 对比度分别为 **12.5:1** 与 **9.1:1**）。
> 2. **Light 模式**：最外层画布冷灰（`#EBECF0`），工具窗岛屿浅灰（`#F7F8FA`），编辑器岛屿纯白（`#FFFFFF`）成为唯一高光主角。
> 3. **强调色**：统一使用 JetBrains Blue `#3574F0`（深色文本高亮 `#548AF7`），Run/Debug 图标采用 JetBrains 标志性柔绿 `#57965C`（Dark）/ `#369650`（Light），Stop 用柔红 `#DB5C5C`（Dark）/ `#DB3B4B`（Light）。

### A. 壳层与表面色（Surfaces & Borders）

| 语义令牌 Key | Islands Dark | Islands Light | 用途说明 |
|---|---|---|---|
| `Surface.Frame` | `#141518` | `#E7E9EE` | 窗口最外层 Islands 底框托盘、Tool Window Stripe 背景 |
| `Surface.Window` | `#141518` | `#E7E9EE` | 窗口根背景、主工具栏外底 |
| `Surface.Toolbar` | `#18191C` | `#EBECF0` | 顶栏主工具栏与底部状态栏（与底框自然融合，不硬切） |
| `Surface.Editor` | `#1E1F22` | `#FFFFFF` | 代码编辑器、欢迎页、性能报告/Diff 主文档区 |
| `Surface.EditorGutter` | `#1E1F22` | `#FFFFFF` | 行号与断点边栏（与编辑器同底色，减少垂直割裂感） |
| `Surface.Panel` | `#212226` | `#F7F8FA` | 左右/底部工具窗岛屿背景（Dark 比 Editor 仅亮 3 阶，柔和不抢眼） |
| `Surface.PanelHeader` | `#212226` | `#F7F8FA` | 工具窗标题栏（与内容同底色，仅靠底部分隔线区隔） |
| `Surface.TabBar` | `#1E1F22` | `#F7F8FA` | 编辑器标签栏背景（Dark 与编辑器融为一体） |
| `Surface.TabHover` | `#2B2D30` | `#EBECF0` | 标签页悬停底色 |
| `Surface.TabActive` | `#25272B` | `#FFFFFF` | 选中标签页微提亮底色（配合底部 2.5px Accent 指示条） |
| `Surface.JumpBar` | `#1E1F22` | `#FFFFFF` | 编辑器面包屑条（取消异色底条，改为 1px 淡分隔线） |
| `Surface.Card` | `#26282E` | `#FFFFFF` | 设置卡片、KPI 指标卡、Run Widget 分组块 |
| `Surface.Popup` | `#2B2D30` | `#FFFFFF` | 补全弹窗、悬浮提示、右键菜单、Command Palette |
| `Surface.Input` | `#1E1F22` | `#FFFFFF` | 输入框、下拉框内部背景 |
| `Border.Island` | `#2C2E33` | `#D7D9E0` | 岛屿外描边（1px，极克制，替代原过重边框） |
| `Border.Default` | `#32353B` | `#D3D5DB` | 控件边框、面板内部分隔线 |
| `Border.Subtle` | `#292B30` | `#E4E6EC` | 列表行分隔、标签栏底线、表头底线 |
| `Border.Popup` | `#3E4148` | `#C9CCD6` | 浮层外描边（配合阴影增强层级） |
| `Border.Focus` | `#3574F0` | `#3574F0` | 键盘焦点环（2px 实线） |

### B. 文字、交互与强调色（Text, Interaction & Accent）

| 语义令牌 Key | Islands Dark | Islands Light | 用途说明 |
|---|---|---|---|
| `Text.Primary` | `#DFE1E5` | `#1D1F23` | 主标题、编辑器代码、主列表文本（对比度 Dark 12.5:1 / Light 16.4:1） |
| `Text.Secondary` | `#9DA0A8` | `#5A5D6B` | 次级标签、面板标题、未选中 Tab、路径后缀（对比度 > 5.5:1） |
| `Text.Muted` | `#747882` | `#6E7280` | 行号、快捷键提示、占位符、图表刻度（对比度 > 4.0:1） |
| `Text.Disabled` | `#5A5D66` | `#9FA3B0` | 禁用控件文案 |
| `Text.OnAccent` | `#FFFFFF` | `#FFFFFF` | 主色按钮与徽章上的文字 |
| `Accent` | `#3574F0` | `#3574F0` | JetBrains Blue：选中指示条、焦点环、主按钮、链接 |
| `Accent.Hover` | `#4682F5` | `#2E65D8` | 主按钮悬停 |
| `Accent.Text` | `#6B9BFA` | `#2459C7` | 暗/亮底上的可点击文字链接（保证高可读性） |
| `Accent.Soft` | `#263574F0` | `#1A3574F0` | 选中条带图标背景、次级强调底 |
| `Selection.Active` | `#2E436E` | `#D4E2FF` | 聚焦态树/列表/补全选中行底色 |
| `Selection.Inactive` | `#34373E` | `#E2E5EC` | 失焦态选中行底色 |
| `Control.Hover` | `#16FFFFFF` | `#0F000000` | 透明图标按钮/菜单项悬停 |
| `Control.Pressed` | `#24FFFFFF` | `#1A000000` | 按钮按下态 |
| `Control.SegmentedBg` | `#2B2D30` | `#E6E8EE` | Run Widget 分组槽、分段控件底槽 |
| `Control.SegmentedActive` | `#393B40` | `#FFFFFF` | 分段控件激活项 |
| `Control.DisabledBackground` | `#232529` | `#EFEFF3` | 禁用按钮底色 |

### C. 状态、调试、性能与 Diff 专用色（彻底消除硬编码颜色）

| 语义令牌 Key | Islands Dark | Islands Light | 用途说明 |
|---|---|---|---|
| `Status.Error` | `#F75464` | `#DB3B4B` | 错误图标、波浪线、断点实心圆 |
| `Status.ErrorSoft` | `#29F75464` | `#1ADb3B4B` | 错误行内条、异常浮标背景 |
| `Status.Warning` | `#E0A53C` | `#B26B00` | 警告图标、波浪线、疑似风险徽章 |
| `Status.WarningSoft` | `#26E0A53C` | `#1AB26B00` | 警告提示条背景 |
| `Status.Success` | `#57965C` | `#2E8540` | Run/Debug 播放图标、测试通过、性能提升 |
| `Status.Info` | `#548AF7` | `#3574F0` | 信息提示、索引进度 |
| `Debug.CurrentFrameBg` | `#3B341E` | `#FFF3C4` | 调试暂停：当前顶层执行行高亮 |
| `Debug.HistoryFrameBg` | `#1F3047` | `#E3F0FF` | 调试暂停：查看历史调用栈帧高亮 |
| `Debug.BreakpointLineBg` | `#29DB5C5C` | `#18DB3B4B` | 断点所在行微弱背景（可选） |
| `Debug.Logpoint` | `#E09145` | `#C76A15` | Logpoint 橙色菱形图标 |
| `Debug.InlineValueFg` | `#8F98A8` | `#586375` | 行内调试变量值文字（替代原硬编码 `#E5C07B`） |
| `Debug.InlineValueBg` | `#2A2E37` | `#EEF1F6` | 行内调试变量值徽章底色 |
| `Debug.ChangedValueFg` | `#F0B45A` | `#B85D00` | 单步后值发生变化的变量高亮前景 |
| `Debug.ChangedValueBg` | `#383020` | `#FFF0D6` | 单步后值发生变化的变量高亮底色 |
| `Editor.InlayHintFg` | `#7A7E87` | `#6E7280` | 参数名 / 推断类型静态内联提示文字 |
| `Editor.InlayHintBg` | `#27292E` | `#EFF1F5` | 静态内联提示底色 |
| `Editor.SymbolHighlightBg` | `#2D3B55` | `#DCE8FF` | 同符号高亮底色 |
| `Diff.AddedBg` | `#1F3626` | `#E6F6EA` | 重构 Diff 新增行背景 |
| `Diff.AddedWordBg` | `#2F593A` | `#BBE6C6` | 重构 Diff 新增词内高亮 |
| `Diff.RemovedBg` | `#3D2326` | `#FDEAEB` | 重构 Diff 删除行背景 |
| `Diff.RemovedWordBg` | `#633238` | `#F8C5C9` | 重构 Diff 删除词内高亮 |
| `Profiler.HeatCold` | `#2E6A9E` | `#6AA6E8` | 火焰图低占比（< 5%） |
| `Profiler.HeatWarm` | `#C98A2C` | `#E6A23C` | 火焰图中占比（5%–20%） |
| `Profiler.HeatHot` | `#D65745` | `#E05246` | 火焰图高占比热点（> 20%） |
| `Profiler.AllocSeries` | `#9B72CF` | `#7C4DFF` | 内存分配趋势/火焰图主色 |
| `Profiler.GcMarker` | `#E0A53C` | `#D47A00` | 时间轴 GC 竖向事件线 |

---

## 1.3 排版、尺寸、间距与动效参数（Standard / Compact 两档）

### 排版阶梯（全仓严格收敛为 4 档字号，禁止手写 `10.5 / 11.5 / 12.5`）
- **UI 字体栈**：`Inter, SF Pro Text, PingFang SC, Segoe UI, Microsoft YaHei, Noto Sans CJK SC`
- **代码字体栈**：`JetBrains Mono, SF Mono, Cascadia Code, Menlo, Consolas, monospace`

| 令牌 Key | Standard | Compact | 字重 | 行高 | 用途 |
|---|---|---|---|---|---|
| `Typography.TitleSize` | `14` | `13` | SemiBold (600) | `20` | 浮层标题、设置分类头、空态标题 |
| `Typography.BodySize` | `13` | `12` | Regular (400) | `18` | 正文、文件树、标签页、输入框、按钮 |
| `Typography.CaptionSize` | `12` | `11` | Medium/Regular | `16` | 面板头、表头、状态栏、次级说明 |
| `Typography.MicroSize` | `11` | `10` | Medium (500) | `14` | 快捷键徽章、行号、图表轴刻度、小标签 |
| `Typography.CodeSize` | `13` | `12` | Regular (400) | `1.45×` (~19px) | 代码编辑器、控制台、Diff 预览 |

### 壳层与控件尺寸参数（单位：DIP）

| 参数令牌 | Standard（默认） | Compact（紧凑） | 说明 |
|---|---|---|---|
| `Density.ToolbarHeight` | `40` | `34` | 顶部主工具栏高度（原 44 偏高，40 是 New UI 黄金高度） |
| `Density.StripeWidth` | `38` | `32` | 左/右外缘 Tool Window Stripe 宽度 |
| `Density.TabBarHeight` | `36` | `30` | 编辑器文档标签栏高度 |
| `Density.JumpBarHeight` | `26` | `22` | 编辑器面包屑栏高度 |
| `Density.PanelHeaderHeight` | `34` | `28` | 工具窗岛屿头部高度 |
| `Density.StatusBarHeight` | `26` | `22` | 底部状态栏高度 |
| `Density.ControlHeight` | `28` | `24` | 按钮、输入框、下拉框统一标准高度（消灭同行基线错位） |
| `Density.CompactControlHeight` | `24` | `22` | 工具窗内联筛选按钮/徽章高度 |
| `Density.RowHeight` | `26` | `22` | 树节点、列表行、表格数据行统一行高 |
| `Density.IslandGap` | `6` | `4` | Islands 岛屿间隙（关闭 Islands 时退回 `1`） |
| `Density.WorkspacePadding` | `6` | `4` | 外框画布到岛屿边缘的内边距（关闭 Islands 时退回 `0`） |
| `Density.PanelPadding` | `8` | `6` | 工具窗内容区默认内边距 |
| `Radius.Island` | `10` | `8` | 岛屿圆角（关闭 Islands 时 `0`） |
| `Radius.Popup` | `8` | `8` | 浮层、弹窗、菜单圆角 |
| `Radius.Control` | `6` | `5` | 按钮、输入框、选中树行、工具条图标块圆角 |
| `Radius.Small` | `4` | `3` | 内联徽章、快捷键标签、进度条圆角 |
| `Icon.ToolbarSize` | `16` | `14` | 主工具栏与 Stripe 图标尺寸 |
| `Icon.InlineSize` | `14` | `13` | 文件树、Tab、按钮内嵌图标尺寸 |

### 阴影与动效参数
- **Popup / Overlay 阴影**：
  - Dark：`BoxShadow="0 8 24 0 #66000000, 0 0 1 0 #3E4148"`
  - Light：`BoxShadow="0 8 24 0 #26000000, 0 0 1 0 #C9CCD6"`
- **动效纪律**（克制干脆，不拖沓）：
  - Hover / Selection：`80ms`；Overlay 淡入：`120ms`；**取消按钮 `scale(0.97)` 弹跳缩放**（IDE 工具栏按钮缩放偏消费级 App，JetBrains 风格以瞬时背景色反馈为主）。

---

## 1.4 JetBrains New UI 信息架构与空间重排

```text
+---------------------------------------------------------------------------------------------------+
| [●●●]  [📁 Old8Lang ▾]           [▶ main.old8 ▾ | VM ▾ | dev ▾ | ▶ | 🐞 | 📊 | ⋮]    [🔍] [⚙]   |  40px Main Toolbar
+----+--------------------+--------------------------------------------------------------------+----+
|    | 项目文件     [+][↻] | [main.old8 ×]  [分析: main.old8 ×]  [重构预览: 4 文件 ×]          |    |
| 📁 | ▾ src              | src › main.old8 › calculateTotal                                   | 🌳 |
| ☰  |   📄 main.old8     | ------------------------------------------------------------------ | ⚙  |
| 🔍 |   📄 utils.old8    |       [VM · ⏸ 已暂停 | ▶ ⏭ ⬇ ⬆ ↻ ⏹]   <-- 调试期悬浮控制条         | IL |
| 🧪 | ▾ tests            |  12 ● | func calculateTotal(items: list) -> double {               |    |
|    |   📄 calc.old8     |  13 ▶ |     sum <- 0.0   [sum = 0.0]  [items = List(12)]            |    |
| -- |                    |  14   |     for item in items { ... }                            |    |
| ⚠  |                    |       |     ┌─ ⚠ RuntimeError: Division by zero ──────── [复制栈] ┐ |    |
| 🐞 |                    |       +-----------------------------------------------------------+ |    |
| >_ |                    +--------------------------------------------------------------------+    |
| 📊 |                    | [问题 2] [运行与控制台] [调试 ●] [解释会话] [引用/层次]     [□] [×] |    |
| ⑂  |                    |  调用栈 & 断点      | 变量 (名称|值|类型) & Watch | 调试控制台/REPL |    |
+----+--------------------+--------------------------------------------------------------------+----+
| ● 就绪  |  已索引 142 文件 (包 6)  |  ⚠ 0  ✕ 2  |  行 13, 列 9  |  UTF-8  |  VM  |  ● LSP       |  26px Status Bar
+---------------------------------------------------------------------------------------------------+
 38px                                                                                           38px
Left Stripe                                                                                 Right Stripe
```

### 关键架构变化说明
1. **引入左右 Tool Window Stripes（38px）**：
   - **左条带上半区（控制左侧岛屿）**：项目文件、文档大纲、项目搜索、测试树；
   - **左条带下半区（控制底部岛屿）**：问题、运行与控制台、调试、解释会话、引用/层次（按需激活）；
   - **右条带（控制右侧岛屿）**：AST 树、VM 字节码、.NET IL 反汇编。
   - **收益**：彻底消灭左侧顶栏 4 图标拥挤和底部 8 标签横排溢出的问题，同时符合 JetBrains New UI 的肌肉记忆。
2. **主工具栏做减法与语义上色**：
   - 左侧：`TrafficLightSpacer(76px on macOS)` + 项目切换按钮（悬停显底，无外框）；
   - 中右区：统一 **Run Widget**（`CornerRadius=6`，`Control.SegmentedBg` 轻槽）：`目标选择 | 模式(VM/Interp/IL) | 环境` + **绿色播放 ▶** + **绿色调试 🐞** + **性能分析 📊**（直接提拔为一级入口！）+ `⋮` 更多菜单（构建、语法检查、运行配置）；运行中切换为 **红色停止 ⏹ + 绿色重启 ↻**；
   - 右侧：仅保留全局搜索 `🔍` 与设置齿轮 `⚙`（面板显隐交给左右 Stripe 与快捷键，状态栏不再重复显示活动胶囊文案）。
3. **编辑器标签页升级为“通用文档宿主（Document Tab Host）”**：
   - 支持 4 种 Tab 类型：`CodeDocument`（源码/表单）、`WelcomeTab`（无打开文件时的欢迎空态：最近项目、新建项目、快捷键速查）、`ProfilerReportTab`（性能分析工作台）、`RefactorPreviewTab`（跨文件重构审阅与 Diff）；
   - 激活标签采用 JetBrains 经典的 **底部 2.5px `Accent` 圆角指示条**，未激活标签透明融入 `Surface.TabBar`，悬停才显关闭按钮。
4. **数据表格与层级树全面采用现成 `Semi` 控件**：
   - 问题、引用、性能 Hot Spots、VM OpCode 直接使用 **`Semi.Avalonia.DataGrid`**（自带列头、排序、列宽拖拽与虚拟化）；
   - 调试三列变量树、性能 Call Tree、测试套件树直接使用 **`Semi.Avalonia.TreeDataGrid`**，彻底告别固定像素 `Grid` 裸列表。

---

# 第二部分：跨文件重构（Cross-File Refactoring）架构与交互方案

## 2.1 现有基线与演进目标
- **复用基线**：`BindingResolver`（项目隔离、实际 import、别名边）、`WorkspaceIndex`、`StructuralRenameService`、`ChangeSignatureImpactHandler`、`WorkspaceEditCoordinator`（快照 + 版本冲突检测 + 失败回滚）。
- **核心升级**：从“单点重命名 + 受限非导出参数改名”升级为**统一协议驱动、动态安全分级、可审阅可撤销的跨文件重构平台**。

## 2.2 统一 LSP 重构协议与安全分级模型

在 `Old8Lang.LanguageServer` 新增统一协议簇（DTO 同步定义在 `Old8Lang.Ide.Core/Lsp/`）：
- `old8lang/refactor/prepare`：校验光标/文件目标，返回可用重构列表与不可用原因；
- `old8lang/refactor/plan`：生成结构化 `RefactorPlan`；
- `old8lang/refactor/planMoveFiles`：文件/目录移动与重命名专用路径重写规划。

### `RefactorPlan` 核心数据结构
```csharp
public enum RefactorCertainty { Proven, DynamicUncertain, Blocked }

public sealed record RefactorFileChange(
    string Uri,
    string RelativePath,
    int? ExpectedVersion,
    IReadOnlyList<RefactorEditItem> Edits,
    string? NewUri = null,              // 文件重命名/移动目标
    bool IsCreate = false,
    bool IsDelete = false);

public sealed record RefactorEditItem(
    string EditId,
    LspRange Range,
    string OriginalText,
    string NewText,
    RefactorCertainty Certainty,
    bool DefaultSelected,               // Proven=true, DynamicUncertain=false
    string Category,                    // "declaration" | "call" | "import" | "override" | "speculative"
    string Explanation);

public sealed record RefactorPlan(
    string PlanId,
    string Kind,                        // "rename" | "moveFiles" | "changeSignature" | "safeDelete" | "moveSymbol"
    string Title,
    bool IsWorkspaceIndexComplete,
    string? IndexIncompleteReason,
    IReadOnlyList<RefactorFileChange> FileChanges,
    IReadOnlyList<string> BlockingReasons);
```

### 动态语言安全分级规则（针对 Old8Lang 语义）
1. **`Proven`（默认勾选）**：由 `BindingResolver` 严格证明的同项目定义、显式 `import`、别名成员、显式类型接收者方法调用、以及继承链上的 `extends`/`implements`/`with` 覆写声明。
2. **`DynamicUncertain`（默认不勾选，可逐条跳转核查并手动勾选）**：未标注类型的动态接收者同名成员访问、逃逸函数引用（作为高阶参数传递）、独立脚本无 import 的同名推测引用。**不再因为存在疑似项就阻断确定项的应用**，而是清晰分栏展示并要求用户明确确认。
3. **`Blocked`（硬阻断）**：工作区外只读包（`packages/`）、目标作用域命名冲突/遮蔽、语法错误导致无法安全生成 AST 编辑。

## 2.3 五大跨文件重构能力设计

| 重构能力 | 触发方式 | 服务端分析要点 | 特殊边界处理 |
|---|---|---|---|
| **1. 文件/目录移动与重命名** | 文件树拖拽 / 重命名（`F2`） | 扫描 `WorkspaceIndex` 所有引用原路径的 `import`；同步重算**被移动文件内部**引用的相对路径与**所有引用方**的相对路径 | 保留原引号风格、`as` 别名、命名导入列表顺序与换行；遇到目录移动批量计算全部子 `.old8` |
| **2. 跨继承链与模块重命名 v2** | 编辑器 `F2` | 联动 `TypeHierarchyHandler` 同步基类/接口/子类方法；支持区分“重命名模块导入别名”与“重命名导出源符号并更新所有 import 原名” | 检测目标作用域是否引发遮蔽（`Blocked`） |
| **3. 完整变更函数签名 v2** | 光标于函数/方法声明或调用处触发 | 扩展 `ChangeSignatureAnalyzer` 支持导出函数与类方法：参数**改名、重排、新增（带默认实参值）、删除**；同步调整所有位置实参与命名实参 | 动态/变参/逃逸调用归入 `DynamicUncertain`；删除仍被函数体使用的参数标为警告并定位 |
| **4. 安全删除（Safe Delete）** | 符号右键 / 文件树删除 | 全工作区扫描引用、导出暴露与继承覆写；无引用直接删，有引用打开审阅 Tab 列出全部引用与可自动清理的 `import` | 支持一键移除仅导入该符号的整行 `import` |
| **5. 跨文件移动顶层声明** | 顶层 `func`/`class`/`record`/`enum` 触发 | 分析声明内部对原文件私有符号/外部模块的依赖；向目标文件追加声明及所需 `import`；更新原文件与全项目调用方 `import` | 若原文件私有辅助函数被依赖，提示“一并移动”或“提升为导出”；可选在原文件保留转发导入 |

## 2.4 IDE 交互与跨文件原子撤销设计

1. **行内重命名（Inline Rename）**：
   - 按 `F2` 在编辑器内高亮当前符号与本文件全部同步命中点（`Border.Focus` 1px 虚框），原位输入实时联动预览；
   - 光标右上方悬浮轻量提示条（`Surface.Popup`）：`将修改 4 个文件 · Enter 应用 · Shift+Enter 审阅预览 · Esc 取消`；
   - 若涉及跨文件且存在 `DynamicUncertain` 或索引不完整，按 `Enter` 自动升级进入审阅 Tab，避免盲改。
2. **主区「重构预览」Document Tab（替换原 980px 裸弹窗）**：
   - 顶栏：重构标题 + 统计徽章（`确定 12 处`、`疑似 2 处`、`冲突 0`）+ 若索引不完整则显示一键“补全索引并重算”按钮 + `应用选中修改` / `取消`；
   - 左侧（320px）：按 `确定修改 / 疑似受影响（需复核）` 分组的文件树，每文件/每条带 `CheckBox`；
   - 右侧（`*`）：带 Old8Lang 语法高亮的 **统一/并排 Diff 视图**（使用 `Diff.AddedBg` / `Diff.RemovedBg` 与词内高亮），单击左侧条目平滑滚动到对应 Diff 块，双击直接打开源文件定位。
3. **跨文件原子事务撤销（`RefactorTransactionHistory`）**：
   - 在 `Old8Lang.Ide.Core/Lsp/WorkspaceEditCoordinator.cs` 上扩展事务记录栈（最多保留最近 10 次跨文件重构）：
     - 打开的标签页走单次 `document.RunUpdate()` 撤销组；
     - 未打开的磁盘文件保存修改前内容与 SHA-256 哈希；
   - 命令面板与菜单提供「撤销上次跨文件重构」：执行前核对所有涉及文件的当前内容哈希与修改后的期望哈希，任一文件被外部二次改动则中止并报告冲突文件，保证零数据损毁。

---

# 第三部分：性能分析可视化（Performance Profiling Visualization）方案

## 3.1 现有基线与数据缺口
- **已有能力**：`Old8Lang.Observability`（`PerformanceMonitor`/`PerformanceData`）、`VMProfiler`（函数统计 + `OpCode` 频次）、IL `IlFunctionProfiler`、CLI `--perf --perf-detailed --perf-output <json>`、`ProfilerReportParser`。
- **核心缺口**：扁平函数列表看不出调用链与 Self Time；靠前端正则猜单文件行号；无阶段耗时拆解；无 GC 事件时间轴；VM OpCode 未上送；前端图表固定 `420×96` 且挤在 `220px` 底部条里。

## 3.2 Profile v2 数据协议（向后兼容 v1）

在 `Old8Lang.Observability` 输出 JSON 中增加 `"schemaVersion": 2`（`ProfilerReportParser` 保持 v1 兼容）：

```json
{
  "schemaVersion": 2,
  "mode": "vm",
  "entryFile": "/abs/path/main.old8",
  "sourceHashes": { "/abs/path/main.old8": "sha256:..." },
  "phaseBreakdown": {
    "parseMs": 4.2,
    "compileMs": 11.8,
    "executeMs": 184.5
  },
  "summary": {
    "totalTimeMs": 200.5,
    "peakManagedHeapBytes": 18452000,
    "totalAllocatedBytes": 64120000,
    "gcGen0": 8, "gcGen1": 2, "gcGen2": 0,
    "gcPauseRatio": 0.034,
    "functionCallCount": 142800
  },
  "callTree": [
    {
      "id": 1, "parentId": 0,
      "functionName": "<main>",
      "sourceFile": "/abs/path/main.old8", "line": 1,
      "callCount": 1,
      "totalTimeMs": 184.5, "selfTimeMs": 6.1,
      "totalAllocatedBytes": 64120000, "selfAllocatedBytes": 240000
    }
  ],
  "timeline": {
    "samples": [ { "elapsedMs": 10.0, "managedBytes": 4200000, "allocatedBytes": 8100000 } ],
    "gcEvents": [ { "elapsedMs": 42.3, "generation": 0, "durationMs": 1.4, "beforeBytes": 12400000, "afterBytes": 5100000 } ]
  },
  "backendMetrics": {
    "vmTopOpCodes": [ { "opCode": "Call", "count": 142800, "ratio": 0.19 } ],
    "objectPools": [ ... ]
  }
}
```

### 后端采集改造点（最小侵入，零默认档开销）
1. **调用栈聚合（`CallStackAggregator` 位于 `Old8Lang.Observability`）**：在线程本地维护轻量调用帧栈（仅 `--perf-detailed` 时启用），`Enter(funcName, file, line)` / `Exit()` 按 `(parentNodeId, funcName, file, line)` 原地累加 `TotalTime`、`CallCount`、`AllocatedBytes`，退出时自动由 `Total - ΣChildren` 推导 `SelfTime` 与 `SelfAlloc`，内存占用 $O(\text{唯一调用路径数})$，避免录制海量原始事件。
2. **统一三后端打点接入**：
   - **VM**：`VMProfiler` 接入 `CallStackAggregator`（函数原型已有 `SourceFile`/`Line` 元数据），并导出 `vmTopOpCodes`；
   - **Interpreter**：`InterpreterVisitor` 详细监控钩子传入 AST 节点位置与函数名；
   - **IL**：`IlFunctionProfiler` 接入同一聚合器并额外输出 Roslyn `compileMs`。
3. **GC 与阶段耗时**：在 `PerformanceCollector` 中通过 `GC.CollectionCount(0/1/2)` + `GC.GetTotalPauseDuration()` 记录时间轴增量与 GC 标记；在 CLI 管线分段计时 `Parse / Compile / Execute`。

## 3.3 主区性能分析工作台设计（`ProfilerReportTab`）

运行性能分析后，在主编辑器区域打开 **`分析: <文件名> (<模式>)`** 文档标签页（可保存/重载 `.o8prof.json`），结构从上到下分为 4 层：

1. **顶部操作与阶段分解栏（Height `44px` + 堆叠条 `10px`）**
   - 左侧：采样模式徽章（`VM` / `Interpreter` / `IL`）、时间戳、源码一致性警告（若有修改）；
   - 右侧：维度切换分段（`耗时 CPU` | `内存分配 Alloc`）、`设为对比基线`、`对比其他快照 ▾`、`三模式一键对比`、`在编辑器叠加热点` 开关、`导出 JSON`；
   - 阶段比例条：横向三段色块直观展示 `解析 (蓝) | 编译 (紫) | 执行 (绿)` 毫秒与百分比，悬浮显示明细。
2. **精简 KPI 概览条（5 卡自适应均分，Height `60px`）**
   - `执行总耗时` | `峰值托管堆` | `累计分配 & 分配速率 (MB/s)` | `GC (G0/G1/G2 · 暂停%)` | `函数调用次数`。
3. **中段核心交互区（上下可拖拽分割）**
   - **上半区：原生自绘响应式火焰图 / 冰柱图（`FlameGraphControl : Control`）**
     - 完全按容器实际 `Bounds` 渲染，彻底告别写死 `420×96`；
     - 支持模式切换：**冰柱图（自顶向下，JetBrains Profiler 默认）** / **火焰图（自底向上）**；
     - 颜色按 `Self%` 映射到 `Profiler.HeatCold → Warm → Hot`（分配视图切换为 `Profiler.AllocSeries` 阶梯）；
     - 交互：单击帧平滑放大聚焦、顶部面包屑返回上层、框内搜索高亮匹配函数、悬浮气泡显示 `函数名 / 文件:行 / Self / Total / Calls / Alloc`、**双击直接跳转对应文件精确行号**。
   - **下半区：多视图分析标签（基于 `Semi.Avalonia.DataGrid` / `TreeDataGrid`）**
     - `Hot Spots（按 Self 排序）`：直击真正耗时/耗内存的函数本身；
     - `Call Tree（树形展开）`：按调用层级展开占比条；
     - `内存 & GC 时间轴`：响应式面积折线图（带 Y/X 刻度、十字准星 Tooltip、叠加 `Profiler.GcMarker` 竖线），支持鼠标横向刷选时间区间；
     - `后端洞察`：VM 显示 `OpCode Top 20` 分布条 + 对象池复用率；IL 显示编译与方法指标。
4. **快照历史对比与三模式横向基准（Diff View）**
   - IDE 内存维护最近 10 次报告快照；选择基线后表格新增 `Δ 耗时`、`Δ 占比`、`Δ 分配` 三列（下降标绿 `Status.Success`，恶化标红 `Status.Error`）；
   - 点击「三模式一键对比」自动依次以 `Interpreter`、`VM`、`IL` 执行当前文件并生成横向对比卡片（拆解 Parse/Compile/Execute 柱状对比 + 函数级加速比）。
5. **编辑器源码热力叠加（Inline Perf Gutter & Lens）**
   - 开启后，通过 `EditorOverlayRenderer` + `InlineHintElementGenerator` 在对应 `.old8` 文件的函数声明行右侧渲染柔和热力徽章（如 `42.3% · 84.2 ms · 1.2 MB`），并在边栏绘制 `3px` 宽热力色条；点击徽章可反向聚焦火焰图中的对应帧。

---

# 第四部分：调试体验（Debugging Experience）重构方案

## 4.1 布局重构：从“250px 窄栏堆叠”升级为“调试态工作台”

| 区域 | 旧版做法（痛点） | 新版 JetBrains New UI 设计 |
|---|---|---|
| **执行控制** | 藏在左侧 250px 栏的 `WrapPanel` 6 个文字按钮 | 调试启动后，在**编辑器顶部居中悬浮精简控制条**（Height `34px`，`Surface.Popup` + 阴影，支持横向微调拖动）：`[VM/Interp 徽章] ▶继续 ⏸暂停 ⏭步过 ⬇步入 ⬆步出 ↻重启 ⏹停止` |
| **核心监控** | 全部塞在左侧单列 `ScrollViewer` 里多层嵌套滚动 | **底部「调试」岛屿三栏工作台**（默认高度展开至 `280px`，三栏 `GridSplitter` 可调）：<br>• **左栏（24%）**：调用栈（顶部）+ 断点速览折叠区<br>• **中栏（44%）**：变量树（三列 `名称 \| 值 \| 类型` + 搜索框）+ 下方可折叠**多行持久 Watch 列表**<br>• **右栏（32%）**：调试控制台（程序输出与交互式只读 REPL 求值合一/可筛选） |
| **左侧调试区** | 运行期重度面板 | 瘦身为轻量**调试配置与断点中心**：入口模式、入口暂停、异常断点勾选（Caught/Uncaught）、函数断点、远程 TCP Attach 表单与全部断点管理 |

## 4.2 编辑器内沉浸式调试能力

1. **暂停态悬浮查值（Debug DataTip）**
   - 暂停时（`Debug.IsPaused == true`），鼠标悬停在源码标识符或当前选区（如 `orders[i].total`）上超过 `280ms`：
     - 优先向 DAP 发送当前选中 `frameId` 的只读 `evaluate` 请求（而非静态 LSP Hover）；
     - 弹出 JetBrains 风格可展开树形 `DataTip` 浮层：顶部显示 `表达式 (类型) = 摘要值`，支持懒加载展开对象/字典/列表子项；
     - 浮层右上提供三个快捷图标：**📌 Pin 固定到行旁**（随单步自动刷新）、**👁 添加到 Watch**、**📋 复制值**。
2. **单步变量变更差异高亮（Step Value Diff）**
   - `DebugSessionViewModel` 为每个 `(frameKey, variablePath)` 缓存上一次暂停的序列化值；
   - 单步推进后若仍处于同一函数帧，值发生变化的变量在**变量树**与**编辑器行内 `InlineValue`** 中自动切换为 `Debug.ChangedValueFg / Debug.ChangedValueBg` 高亮，一眼识别被当前语句改写的状态。
3. **当前执行帧 vs 历史查看帧视觉区分**
   - 顶层活动暂停行：背景使用 `Debug.CurrentFrameBg`，边栏显示黄色实心右箭头；
   - 在调用栈点击切到外层历史帧时：目标行背景使用 `Debug.HistoryFrameBg`，边栏显示蓝色空心右箭头，防止误判当前执行指针。
4. **就地断点编辑气泡（Inline Breakpoint Popover）**
   - 在断点边栏右键或 `Shift+点击` 弹出贴边轻量气泡（无需去断点列表右键弹窗）：
     - 顶部三段切换：`普通断点` | `条件 / 命中` | `日志点 (Logpoint)`；
     - 输入框实时按当前 DAP 能力位提示可用性与语法校验，按 `Enter` 立即保存并同步 DAP；
   - **边栏图标语义统一**：
     - 普通已绑定：实心红圆（`Status.Error`）
     - 条件/命中：实心红圆内嵌 `?` 标识
     - 日志点：实心橙菱形（`Debug.Logpoint`）
     - 禁用：灰空心圆（`Text.Disabled`）
     - 未绑定/适配器拒绝：黄色感叹菱形（`Status.Warning`），悬停直接显示拒绝原因。
5. **行内异常浮标（Inline Exception Card）**
   - 当 DAP 因异常暂停（`stopped` reason = `exception`）时，调用 `exceptionInfo` 获取异常类型、消息与栈摘要；
   - 在异常触发行下方嵌入轻量非模态红色横条（`Status.ErrorSoft` 底 + `Status.Error` 左竖条 3px），展示 `异常类型: 消息` 及 `复制堆栈` / `关闭` 按钮。
6. **运行到光标（Run to Cursor）**
   - 编辑器右键菜单与悬停行号左侧微显的快捷图标支持「运行到此处」：向 DAP 临时注册一次性行断点（记录在 `DebugSessionSyncService` 的临时集合中）并执行 `continue`，命中或终止后自动清理该临时断点。
7. **交互式持久 Watch 与调试控制台体验**
   - `DebugViewModel` 将单行 `WatchExpression / WatchResult` 升级为 `ObservableCollection<WatchItemViewModel>`（每项含表达式、类型、值、错误态、是否支持子展开、变更标记）；
   - 调试控制台 REPL 输入框支持 `↑/↓` 历史命令回溯，并结合当前栈帧局部变量提供轻量补全。

## 4.3 三执行模式调试协同（发挥 Old8Lang 语言特色）

1. **VM 字节码指令级联动**：
   - VM 暂停时，若右侧 Inspector 打开了 VM 字节码面板，根据栈帧 `instructionPointerReference` 自动切换目标函数并高亮当前 `IP` 指令行；
   - 悬浮控制条在 VM 字节码面板打开时显露「指令单步（Step Instruction）」按钮，配合底部变量与字节码指令对照，极大提升 VM 排错与教学体验。
2. **解释器模式边界透明化 & 后端补强**：
   - 短期（IDE 侧）：解释器模式下在类方法行下断点若被适配器拒绝，边栏悬停清晰提示原因并提供一键切换 VM 调试；
   - 中期（后端配合）：在 `Old8Lang.Interpreter` 中扩展 `IDebugExecutionHook` 覆盖至类方法调用与模块帧，消除两种调试后端的行为鸿沟。
3. **IL 模式异常 → 一键 VM 重调试桥接**：
   - IL 运行抛错时，利用 Portable PDB 与 `IlExecutionLocationTracker` 输出的 `[Old8Lang] 路径(行:列)` 解析为底部可点击的源码异常栈；
   - 附带操作按钮「以 VM 在此位置调试」：自动在触发异常行前设置临时断点并以 VM 模式拉起 DAP 会话。

---

# 第五部分：受影响程序集与架构边界核对

| 程序集 | 变更职责 | 边界合规校验 |
|---|---|---|
| `Old8Lang.Tooling.Protocol` | 新增 Profile v2 DTO、跨文件重构通用 DTO（如需跨 Worker 共享） | 纯 DTO，零执行后端/UI 依赖 ✅ |
| `Old8Lang.Observability` | 新增 `CallStackAggregator`、`PhaseBreakdown`、GC 时间轴事件与 Profile v2 序列化 | 侧向程序集，不依赖后端与 UI ✅ |
| `Old8Lang.VirtualMachine` / `Old8Lang.Interpreter` / `Old8Lang.Compiler` | 仅在详细分析模式将函数进出与阶段耗时喂给 `Old8Lang.Observability`；可选扩展解释器 `DebugHook` | 后端互不引用 ✅ |
| `Old8Lang.LanguageServer` | 新增 `old8lang/refactor/{prepare,plan,planMoveFiles}` Handler，扩展 `ChangeSignatureAnalyzer`、`MoveSymbolAnalyzer`、`SafeDeleteAnalyzer`、`MoveFilesPlanner` | 独立进程通过 JSON-RPC 通信 ✅ |
| `Old8Lang.Ide.Core` | 扩展 `HighContrastPalette` 新语义键、`LayoutRules`（Stripe + 三栏调试布局）、`ProfileReportDto` v2 解析与 Diff 计算、`RefactorTransactionHistory`、`DebugValueDiffTracker`、`WatchItem` 纯状态模型 | 无 Avalonia 依赖，100% 单元测试可覆盖 ✅ |
| `apps/Old8Lang.Ide` | 迁移 `Semi.Avalonia` + `Semi.Avalonia.AvaloniaEdit` + `Semi.Avalonia.DataGrid/TreeDataGrid` + `Irihi.Ursa` + 3 份 JetBrains New UI 色板与壳层覆写文件、左右 Stripe、通用 Document Tab Host、悬浮调试条与底部三栏调试工作台、自绘火焰图/时间轴控件、行内重命名与主区 Diff Tab | 仍严禁引用 Syntax/Runtime/后端/LSP/Worker ✅ |
