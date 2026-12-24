# 执行清单（Task Checklist）

- **关联文档**：[spec.md](spec.md) · [design.md](design.md) · [plan.md](plan.md) · [test.md](test.md)

---

## P0：`Semi.Avalonia` + `Ursa` 底座与 JetBrains New UI 视觉收口

- [x] 移除 `Devolutions.AvaloniaTheme.MacOS`，接入 `Semi.Avalonia (12.2.0)`、`Semi.Avalonia.AvaloniaEdit (12.0.0)`、`Semi.Avalonia.DataGrid (12.2.0)` 与 `Irihi.Ursa` / `Irihi.Ursa.Themes.Semi (2.3.2)`（注：`Avalonia.Controls.TreeDataGrid 12.x` 需要商业许可，层级/多列表格改用开源 MIT `Semi.Avalonia.DataGrid` + `TreeView`）
- [x] 建立 3 份精简样式文件：`Theme.JetBrainsTokens.axaml`、`Theme.SemiOverrides.axaml`（`SemiColor*` → Islands Dark/Light 映射）、`Shell.NewUi.axaml`，移除旧 `XcodeControls.axaml` / `XcodeColors.axaml` / `Dimensions.axaml`
- [x] 同步扩展 `HighContrastPalette.cs` 新语义键（含 `Debug.*` / `Diff.*` / `Profiler.*` / `SemiColor*`）并补齐 WCAG 对比度单元测试
- [x] 清理 `MainWindow.axaml.cs`、`MainWindow.HoverAndShortcuts.cs`、`EditorDecorations.cs` 等处硬编码颜色，改为 `ThemeResourceResolver` 动态解析语义资源
- [x] 建立 `IdeModalService`（应用内 JetBrains 模态浮层 + `Ursa.Controls.WindowNotificationManager`），替换全部裸 `new Window` 弹窗（输入提示、确认、多文件预览、IL 调试后端选择、位置选择、转到行、断点编辑、代码操作、重命名、签名影响）
- [x] 引入左/右 38px Tool Window Stripes，重排顶部 40px Main Toolbar（无嵌套胶囊 Run Widget + 一级性能分析入口）并关闭默认假透明 `AcrylicBlur`
- [x] 升级主编辑区为通用 Document Tab Host（支持 `CodeDocument`、`ProfilerReport`、`RefactorPreview`），补充无打开文件时的 `WelcomeTabView` 空态欢迎页
- [x] 将问题、引用、测试面板迁移为 `Semi.Avalonia.DataGrid`
- [x] 跑通 `Old8Lang.Tests.Integration` 全量 Architecture + IDE 回归

## P1：沉浸式调试体验重构

- [x] 在 `Old8Lang.Ide.Core/Dap/DebugWorkbenchModels.cs` 实现持久多行 Watch 模型、`DebugValueDiffTracker`、`RunToCursorTracker`、`DebugReplHistory` 与 `IlExceptionStackParser`
- [x] 实现编辑器顶部悬浮调试控制条（`FloatingDebugBarView`）与底部三栏「调试工作台」（`DebugWorkbenchPanelView`：调用栈+断点 / 变量三列 DataGrid+多行 Watch / 调试控制台 REPL+IL 异常栈）
- [x] 接入暂停态编辑器悬停 `Debug DataTip`（复用 DAP `evaluate`）
- [x] 实现单步变量值变更差异高亮（`DebugValueDiffTracker` + `InlineHintKind.DebugChangedValue`）与当前帧/历史帧不同背景高亮（`Debug.CurrentFrameBg` / `Debug.HistoryFrameBg`）
- [x] 增强 `IdeMargin` 断点语义区分图标（普通红圆、条件双环、橙菱形 Logpoint、灰空心禁用、警告菱形拒绝）
- [x] 实现行内异常浮标卡片与「运行到光标」（`RunToCursorAsync`）
- [x] 接入当前指令指针追踪（`CurrentInstructionPointer`）与 IL 异常源码栈点击定位 +「以 VM 在此位置调试」一键桥接
- [x] 补齐 `IdeDebugWorkbenchTests` 单元测试

## P2：性能分析可视化工作台

- [x] 在 `Old8Lang.Observability/Profiler/CallStackAggregator.cs` 实现线程本地 `CallStackAggregator`、`PhaseBreakdown`、`GcTimelineEvent`、`VmOpCodeMetric` 与 Profile v2 JSON 序列化
- [x] 升级 `Old8Lang.Ide.Core/Profiler/ProfilerReportParser.cs`（完整兼容 v1/v2）并新增 `ProfilerSnapshotHistory` 与 `ProfilerDiffCalculator`（快照历史、函数 Diff、三模式对比）
- [x] 实现主区 `ProfilerReportTabView` 文档标签页（KPI 卡片、火焰图/冰柱图、Hot Spots、内存 & GC 时间轴、快照对比、后端洞察）
- [x] 实现全响应式原生自绘 `FlameGraphControl`（冰柱/火焰切换、CPU/Alloc 切换、单击缩放聚焦、搜索高亮、双击精确跨文件跳转）
- [x] 实现全响应式 `MemoryGcTimelineControl`（堆面积折线 + GC 事件竖线）
- [x] 接入编辑器源码热力边条叠加开关（`EditorOverlayRenderer.ProfilerLineHeatRatios`）与源码变更过期提示
- [x] 补齐 `IdeProfilerWorkbenchTests`（含 5,000 帧 `PerformanceSmoke` 冒烟测试）

## P3：跨文件重构引擎升级

- [x] 在 `Old8Lang.LanguageServer` 实现统一重构协议 `old8lang/refactor/{prepare,plan,planMoveFiles}`（`CrossFileRefactorHandler`）与 `Proven / DynamicUncertain / Blocked` 分级模型
- [x] 实现 `MoveFilesRefactorPlanner`：文件与目录移动/重命名自动更新被移文件及全项目调用方 `import` 相对路径（阻断只读 `packages/`）
- [x] 实现 `ChangeSignatureV2Planner`：支持参数改名/重排/新增默认实参/删除，并区分静态 `Proven` 与动态接收者 `DynamicUncertain`
- [x] 实现 `SafeDeleteAndMoveSymbolPlanner`（安全删除 + 跨文件移动顶层声明）
- [x] 在 `Old8Lang.Ide.Core/Lsp/RefactorTransactionHistory.cs` 实现基于 SHA-256 内容哈希校验的跨文件原子撤销历史栈
- [x] 实现主区 `RefactorPreviewTabView` 文档标签页（确定/疑似勾选树 + `Diff.AddedBg`/`Diff.RemovedBg` 差异预览 + 索引不完整提示）
- [x] 补齐 `CrossFileRefactorEngineTests` 与 `IdeRefactorTransactionTests` 并记录 `test.md`
