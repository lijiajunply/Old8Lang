# 执行清单

## 方案阶段

- [x] 对照现有桌面文档、样式、主窗口及已有增强计划。
- [x] 建立需求、视觉/组件/动画规范、操作流程与边界。
- [x] 明确建议参数与外部证据的区别。
- [x] 划分实施阶段、回退路径与验收场景。
- [x] 补充仓库文档索引并检查本地链接。

## 实施阶段（P0–P3 已完成；P4 macOS 实现与验收已完成，待 Windows/Linux 回归）

- [x] P0：语义资源、状态样板、主题/密度与对比验证（密度面板内边距已绑定 `Density.PanelPadding` 并经真实窗口验证 12/8；图标名称与焦点态内边距补偿已补；hover/pressed 仅做样式核对、未逐态截图）。
- [x] P1：工作区组件拆分、布局恢复、窄窗口验证（真实窗口驱动与截图见 test.md 与 screenshots/；键盘调节与真实窗口内合成指针拖拽均已验证，含约束、写回与会话文件；窄窗 900×620 聚焦检查器路径已实测）。
- [x] P2：统一命令和搜索、取消/过期保护、焦点与 IME（统一命令目录 `IdeCommandRegistry`、统一搜索引擎 `UnifiedSearchEngine`、双 Shift `DoubleShiftDetector`、Esc 分层消费 `EscapeLayerResolver`、`UnifiedSearchOverlay` 弹窗与焦点/光标恢复已实施并通过自动化与真实窗口验证）。
- [x] P3：运行/调试会话反馈与防重复启动（`ExecutionSessionController`、`DebugSessionController`、`RunTargetOption` 工具栏目标选择、会话 ID 隔离、输出自动打开与编辑器焦点分离、IL 禁用断点与调试提示已实施并通过自动化与真实窗口验证）。
- [ ] P4：动效、可访问性及跨平台回归（`MotionRules` 动效令牌、`SystemAccessibilityProbe`、浅/深高对比度色板与 WCAG AAA 对比度、减少动画与透明降级、反复开关面板无漂移已在 macOS 实测通过；依 plan.md 约束，Windows / Linux 跨平台回归环境不足前暂不标为完成）。

每阶段完成后把实测证据写入 test.md；未启动桌面应用不得勾选视觉或焦点验收。
本批已启动真实 Avalonia 桌面窗口（macOS，RenderScaling=2）并保存截图与操作日志；第二轮已按 agy 独立审核逐项修复 GridSplitter 事件、溢出菜单禁用条件、缺 workspaceRoot 会话、无障碍/焦点样式、密度内边距、启动列宽、临时折叠呈现与死代码。尚未做人工物理鼠标与 OS 级录屏验收，详见 test.md「独立审核问题复核」与「已知限制与未验证项」。
