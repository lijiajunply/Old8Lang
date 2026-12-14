# 分阶段实施计划

方向：坚持**纯原生稳健路线**（保留 `Devolutions.AvaloniaTheme.MacOS` + 原生 `AcrylicBlur`），先删多余入口与重复状态，再建统一设置中心并拆分全局/项目配置，最后完成 Islands + 轻玻璃层次 UI 与动效升级。

[需求](spec.md) · [详细设计](design.md) · [任务](task.md) · [验证](test.md)

| 阶段 | 核心交付 | 依赖 | 验收点 | 粗估人日 |
|---|---|---|---|---:|
| **Stage 1：做减法与信息去重** | 重构 `TitleToolbarView` 为三段式胶囊 Run Widget；去除 Jump Bar / StatusBar / 底部栏头 / 左侧搜索页 / 菜单栏的重复项；清理 `MainWindow.axaml` 与 `XcodeColors.axaml` 旧 `Xcode*` 别名及死样式 | 无 | `960×620` 与 `1440×900` 顶栏清爽无截断；面包屑/光标/服务状态各自唯一展示；既有运行/调试/搜索全链路无退化 | 1.5–2 |
| **Stage 2：统一设置中心与配置拆分** | `Old8Lang.Ide.Core` 拆分全局 `IdeSettings` 与项目 `IdeSessionState`（含旧会话一次性无损迁移）；实现 `SettingsSearchIndex`、`SettingsViewModel`、`SettingsOverlay`（`Cmd/Ctrl+,`，6 分类 + 实时搜索 + 即时生效）；接入 `AvaloniaEdit` 字体/字号/缩进/换行/空白符/保存格式化；扩展 `EscapeLayerResolver` 与 `IdeCommandRegistry` | Stage 1 | 设置搜索过滤、修改即时生效、重启与切换工作区全局持久化、`Esc` 准确恢复焦点、旧 `session.json` 平滑迁移 | 2.5–3 |
| **Stage 3：Islands 布局与视觉动效升级** | `LayoutRules` / `Dimensions` 增加 `IslandRadius` 与 `IslandGap`；主工作区改为外框托底 + 圆角岛屿 + 隐形分割热区；升级浅/深/高对比度语义色板（`Surface.Frame` / `Surface.Capsule` / `Border.GlassHighlight`）；Tab 胶囊态与右键菜单；表单与 Profiler 卡片统一；按钮按压微缩放与浮层淡入上浮（遵守减少动画降级） | Stage 2 | 真实桌面窗口截图验收（浅/深 × 标准/紧凑 × 高对比/减少动画 × Islands 开/关）；无裁切、无面板尺寸漂移 | 2–3 |
| **Stage 4：交互补全与全量回归** | 补齐 `Cmd/Ctrl+1~4` 左侧导航单键切/收与归焦；补齐集成单元测试；执行真实桌面窗口自动化演示脚本与 PR 门禁；更新 `test.md` 实测证据与 `Docs/DEVELOPER_TOOLS.md` 变更摘要 | Stage 1–3 | IDE Core 与桌面回归测试全绿；默认档 PR 门禁通过；截图与日志留痕完备 | 1–1.5 |

总计粗估 7–9.5 人日（不含 Windows/Linux 跨平台环境回归）。

## 逐阶段回退策略

- **Stage 1**：所有被移除的顶栏按钮对应能力均继续保留在 `IdeCommandRegistry` 与原生菜单中，若某项被高频怀念可单点放回 Run 胶囊下拉或工具栏。
- **Stage 2**：`IdeSessionState` 保留旧字段反序列化兼容，全局 `settings.json` 损坏或缺失时自动回退默认；可独立关闭设置入口而不影响工作区加载。
- **Stage 3**：设置中心内置 `UseIslandsLayout` 开关（关掉即退回零间隙贴合边框布局），动效受 `MotionRules` 一键降级为减少动画模式。
- **Stage 4**：独立测试与文档提交，随时可按阶段单独回滚。

## 最终端到端演示脚本

1. 在干净隔离目录启动 IDE，打开含 `o8package.json` 的项目，检查 `1440×900` 与 `960×620` 顶栏胶囊布局、岛屿圆角与间隙、Jump Bar 与 StatusBar 无重复信息。
2. 按 `Cmd+,` 打开统一设置中心，搜索「字号」修改代码字号为 `15` 并开启自动换行，验证 `CodeEditor` 实时变化；按 `Esc` 关闭并验证光标留在原编辑器位置。
3. 在设置中心切换「深色 / 浅色」「标准 / 紧凑」「Islands 开 / 关」「高对比度」「减少动画」，分别核对视觉、透明降级与面板尺寸稳定性。
4. 关闭并重启 IDE（及切换到另一目录），验证全局偏好（主题、字号、换行、密度）跨工作区保留，工作区会话（打开标签、断点）按项目隔离。
5. 使用 `Cmd+1~4` 切换与收起左侧导航，双 Shift 搜索跳转文件，通过中央 Run Widget 胶囊执行运行与停止，核对输出自动打开且编辑器保持焦点。
