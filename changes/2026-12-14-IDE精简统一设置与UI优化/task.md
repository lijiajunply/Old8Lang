# 执行清单

## 方案阶段

- [x] 盘点当前 `apps/Old8Lang.Ide` 与 `Old8Lang.Ide.Core` 的视图、样式、偏好与命令实现。
- [x] 对比评估 `Cupertino.Avalonia` 与 `LiquidGlass.Avalonia`，敲定纯原生稳健路线（保留 `Devolutions.AvaloniaTheme.MacOS` + 原生 `AcrylicBlur`）。
- [x] 建立 `spec.md`、`design.md`、`plan.md`、`task.md`、`test.md` 方案文档。
- [x] 同步补充 `AGENTS.md` 文档索引入口。

## 实施阶段

### Stage 1：做减法与信息去重
- [x] 重构 `TitleToolbarView.axaml(.cs)` 为左/中/右三段式胶囊布局（收拢 Run Target / Mode / Env / Run / Debug / 更多执行 / Stop 与轻量活动指示，移除重复文件/外观/脚本按钮）。
- [x] 精简 `MainWindow.axaml` Jump Bar 与 `StatusBarView.axaml`，消除面包屑、光标位置与 `WorkerStatusText` 的重复展示，合并状态栏 LSP/Worker 服务状态徽章。
- [x] 精简左侧搜索面板（移除与双 Shift 重复的「工作区符号搜索」输入框）与底部「构建与服务」顶部低频控件。
- [x] 精简原生「视图」菜单碎片开关，并清理 `MainWindow.axaml` / `XcodeColors.axaml` / `XcodeControls.axaml` 中遗留的 `Xcode*` 颜色别名与未使用死样式。
- [x] 构建并回归既有 IDE 集成测试，确保精简不破坏已有命令与布局契约。

### Stage 2：统一设置中心与配置拆分
- [x] 在 `Old8Lang.Ide.Core/Ui/` 新增 `IdeSettings`、`IdeSettingsStore`（原子写入 + 路径可注入）与 `SettingsSearchIndex`，实现从旧 `session.json` 到全局 `settings.json` 的一次性兼容迁移。
- [x] 扩展 `IdeCommandRegistry`（新增 `app.openSettings`，快捷键 `Cmd/Ctrl+,`）与 `EscapeLayerResolver`（纳入设置模态层）。
- [x] 实现 `SettingsViewModel` 与 `SettingsOverlay.axaml(.cs)`（居中模态浮层、左侧分类 + 实时搜索、右侧 6 分类分组卡片、即时生效与重置默认）。
- [x] 在 `MainWindow.axaml.cs` 与 `MainViewModel.cs` 接线编辑器新设置（字体、字号、Tab 宽度、空格替代、自动换行、显示行号、空白字符、保存时自动格式化）与服务/运行默认项。
- [x] 编写 `IdeSettings` 持久化、迁移、范围夹紧、搜索索引与 `EscapeLayerResolver` 单元测试。

### Stage 3：Islands 布局与视觉动效升级
- [x] 更新 `LayoutRules.cs`、`Dimensions.axaml` 与 `IdeAppearance.cs`，支持标准/紧凑两档 `IslandRadius`（`10/8`）与 `IslandGap`（`4/3`）以及 `UseIslandsLayout` 开关。
- [x] 升级 `XcodeColors.axaml` 与 `HighContrastPalette.cs`，新增 `Surface.Frame`、`Surface.Capsule`、`Border.GlassHighlight` 并拉开暗色层级明度差。
- [x] 将 `MainWorkspaceGrid` 四板块改为圆角岛屿容器，调整 `GridSplitter` 为常态透明、悬停/聚焦显强调条。
- [x] 优化编辑器标签页胶囊态（含悬停关闭按钮与右键菜单：关闭/关闭其他/关闭右侧/复制路径），统一 `o8package.json`、`.env`、Profiler 与设置中心的 `Border.ide-card` 卡片样式。
- [x] 在 `XcodeControls.axaml` 与浮层视图中落地胶囊微缩放反馈与浮层轻上浮淡入，严格接入 `MotionRules` 减少动画降级。

### Stage 4：交互补全与全量回归
- [x] 补齐 `Cmd/Ctrl+1~4` 切换/收起左侧导航页并归焦编辑器的快捷交互。
- [x] 启动真实 Avalonia 桌面窗口执行端到端演示脚本，采集浅/深/紧凑/高对比/减少动画/设置中心截图并记录日志到 `test.md`。
- [x] 跑完 IDE 定向测试与默认档 PR 门禁（`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`），汇总结果至 `test.md`。
- [x] 按需同步更新 `Docs/DEVELOPER_TOOLS.md` 中的桌面 IDE 说明。
