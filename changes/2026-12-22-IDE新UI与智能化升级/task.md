# 执行清单（Task Checklist）

- **关联文档**：[spec.md](spec.md) · [design.md](design.md) · [plan.md](plan.md)

---

## P0：`Semi.Avalonia` + `Ursa` 底座与 JetBrains New UI 视觉收口

- [ ] 移除 `Devolutions.AvaloniaTheme.MacOS`，接入 `Semi.Avalonia (12.2.0)`、`Semi.Avalonia.AvaloniaEdit (12.0.0)`、`Semi.Avalonia.DataGrid (12.2.0)`、`Semi.Avalonia.TreeDataGrid (12.0.0)` 与 `Irihi.Ursa` / `Irihi.Ursa.Themes.Semi (2.3.2)`
- [ ] 建立 3 份精简样式文件：`Theme.JetBrainsTokens.axaml`、`Theme.SemiOverrides.axaml`（`SemiColor*` → Islands Dark/Light 映射）、`Shell.NewUi.axaml`，替代旧 `XcodeControls.axaml`
- [ ] 同步扩展 `HighContrastPalette.cs` 新语义键并补齐 WCAG 对比度单元测试
- [ ] 清理 `MainWindow.axaml.cs` 与 `EditorDecorations.cs` 全部硬编码颜色，改为动态绑定语义资源
- [ ] 使用 `Ursa` `OverlayDialog` / `WindowNotificationManager` 替换所有裸 `new Window` 弹窗（转到行、代码操作、断点编辑、重命名确认、签名影响）
- [ ] 引入左/右 38px Tool Window Stripes，重排顶部 40px Main Toolbar 与底部 ≤ 5 标签工作台
- [ ] 升级主编辑区为通用 Document Tab Host，补充无打开文件时的 `WelcomeTab` 空态页
- [ ] 将问题、引用面板迁移为 `Semi` `DataGrid`，测试面板迁移为 `TreeDataGrid`，淘汰固定列宽裸列表
- [ ] 跑通 `python3 tools/dev_check.py` 与 `Old8Lang.Tests.Integration` 全量回归，并在深/浅/高对比主题实机走查

## P1：沉浸式调试体验重构

- [ ] 在 `Old8Lang.Ide.Core` 实现持久多行 `WatchItem` 模型、`DebugValueDiffTracker` 与 Run-to-Cursor 临时断点协调
- [ ] 实现编辑器顶部悬浮调试控制条与底部三栏「调试」工作台（调用栈+断点 / 变量三列表+Watch / 调试控制台 REPL）
- [ ] 瘦身左侧调试栏为启动配置、异常断点与远程 TCP Attach 面板
- [ ] 实现暂停态编辑器悬停 `Debug DataTip`（树形懒加载、Pin、加入 Watch、复制值）
- [ ] 实现单步变量值变更差异高亮与当前帧/历史帧不同背景高亮
- [ ] 实现边栏就地断点编辑气泡（普通/条件/命中/Logpoint）与语义区分图标
- [ ] 实现行内异常浮标（`exceptionInfo`）与「运行到光标」
- [ ] 接入 VM 字节码检查器当前 `IP` 同步高亮与指令级单步
- [ ] 接入 IL 异常源码栈点击定位与「以 VM 在此位置调试」一键桥接
- [ ] 补齐调试模型单元测试并完成 VM / Interpreter / IL 三模式实机验证

## P2：性能分析可视化工作台

- [ ] 在 `Old8Lang.Observability` 实现 `CallStackAggregator`、`PhaseBreakdown`、GC 事件采样与 Profile v2 JSON 输出
- [ ] 接入 `VMProfiler`（含 `vmTopOpCodes`）、解释器详细监控钩子与 IL `IlFunctionProfiler`
- [ ] 升级 `Old8Lang.Ide.Core/Profiler/ProfilerReportParser.cs`（兼容 v1/v2）并新增快照管理与 Diff 对比计算器
- [ ] 实现主区 `ProfilerReportTab` 文档标签页（阶段拆解条、KPI 卡片、快照/三模式横向对比视图）
- [ ] 实现全响应式原生自绘 `FlameGraphControl`（冰柱/火焰切换、缩放聚焦、搜索高亮、双击精确跨文件跳转）
- [ ] 实现全响应式 `MemoryGcTimelineControl`（堆面积折线 + GC 事件竖线 + 时间刷选过滤）
- [ ] 实现编辑器源码热力标签与边栏热力条叠加开关（含源码过期检测）
- [ ] 补齐 v1/v2 解析与对比单测、采集开销冒烟测试与三模式实机验证

## P3：跨文件重构引擎升级

- [ ] 在 `Old8Lang.LanguageServer` 实现统一重构协议 `old8lang/refactor/{prepare,plan,planMoveFiles}` 与 `Proven / DynamicUncertain / Blocked` 分级模型
- [ ] 实现文件/目录移动与重命名自动更新全项目 `import` 相对路径规划器
- [ ] 扩展 `StructuralRenameService` 联动 `TypeHierarchyHandler` 支持跨继承链方法重命名
- [ ] 升级 `ChangeSignatureAnalyzer` 支持导出函数与类方法的参数改名/重排/增删
- [ ] 实现 `SafeDeleteAnalyzer` 与 `MoveSymbolAnalyzer`
- [ ] 扩展 `WorkspaceEditCoordinator` 支持文件创建/移动/删除与基于内容哈希校验的 `RefactorTransactionHistory` 跨文件撤销
- [ ] 在 IDE 实现 `F2` 行内重命名与右上角受影响文件提示胶囊
- [ ] 实现主区 `RefactorPreviewTab`（确定/疑似分组勾选树 + Old8Lang 语法着色 Diff + 索引补全重算）
- [ ] 接入文件树重命名/拖拽自动触发 `import` 更新预览
- [ ] 补齐 LSP 重构与客户端跨文件事务撤销自动化测试并记录 `test.md`
