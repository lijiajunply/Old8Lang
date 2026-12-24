# 分阶段实施计划：Old8Lang IDE JetBrains New UI 与智能化升级

- **关联文档**：[spec.md](spec.md) · [design.md](design.md)
- **执行原则**：先收敛视觉与布局基座（P0），再逐项交付调试（P1）、性能可视化（P2）与跨文件重构（P3）；每个阶段均可独立构建、通过门禁验收并具备清晰回滚点。

---

## 阶段总览与依赖关系

```text
[P0: JetBrains New UI 基座与布局收口]
        │
        ├──▶ [P1: 调试体验重构]（依赖 P0 的底部工作台、Overlay/Popover 与 Debug 色板令牌）
        │
        ├──▶ [P2: 性能分析可视化工作台]（依赖 P0 的通用 Document Tab Host 与 Semi DataGrid/TreeDataGrid）
        │
        └──▶ [P3: 跨文件重构引擎升级]（依赖 P0 的通用 Document Tab Host 与 Diff 色板令牌）
```

> 说明：P0 完成后，P1 / P2 / P3 之间相互解耦，可按优先级串行或并行推进；建议顺序为 **P0 → P1 → P2 → P3**（先立竿见影提升日常写代码与排错手感，再放大性能与重构深度）。

---

## 阶段 P0：JetBrains New UI 视觉基座与信息架构收口

### 目标
彻底消除“三套主题缝合感”、“套娃圆角/边框噪点”与“空间错位”，建立统一可控的 JetBrains New UI（Islands Dark / Light）壳层。

### 关键步骤
1. **组件库迁移与 JetBrains 色板覆写**：
   - 在 `Directory.Packages.props` 与 `apps/Old8Lang.Ide/Old8Lang.Ide.csproj` 中移除 `Devolutions.AvaloniaTheme.MacOS`，接入 `Semi.Avalonia (12.2.0)`、`Semi.Avalonia.AvaloniaEdit (12.0.0)`、`Semi.Avalonia.DataGrid (12.2.0)`、`Semi.Avalonia.TreeDataGrid (12.0.0)`、`Irihi.Ursa (2.3.2)` 与 `Irihi.Ursa.Themes.Semi (2.3.2)`；
   - 更新 `App.axaml` 样式加载顺序，收拢为 3 份薄文件：`Theme.JetBrainsTokens.axaml`、`Theme.SemiOverrides.axaml`、`Shell.NewUi.axaml`（替代原 817 行 `XcodeControls.axaml`）；
   - 同步补齐 `Old8Lang.Ide.Core/Ui/HighContrastPalette.cs` 新增语义键（含 `SemiColor*` 映射）并更新对比度单测。
2. **清理硬编码样式与裸弹窗**：
   - 移除 `MainWindow.axaml.cs` 的硬编码暗色 `HoverBackground/Foreground/Border` 与 `EditorDecorations.cs` 的硬编码色值，改为动态解析语义资源；
   - 将转到行、代码操作列表、断点编辑、重命名确认等裸 `new Window` 迁移为 `Ursa` `OverlayDialog` / 编辑器就地浮层，并接入 `WindowNotificationManager` 统一非阻断通知。
3. **布局重排与通用 Document Tab Host**：
   - 引入左/右 38px Tool Window Stripes，重排顶部 40px Main Toolbar（无边框分组 Run Widget + 显性性能分析入口）与底部 ≤ 5 标签工作台；
   - 升级主编辑器 Tab 区支持 `CodeDocument`、`WelcomeTab`（空态欢迎页）、`ProfilerReportTab`、`RefactorPreviewTab`；
   - 将问题/引用面板迁移至 `Semi` `DataGrid`，测试面板迁移至 `TreeDataGrid`。

### 验证与回滚点
- **验证**：`python3 tools/dev_check.py` + `Old8Lang.Tests.Integration`（含布局规则、高对比度对比度检查、快捷键与视图模型单测）+ macOS 深/浅/高对比三主题人工实机走查。
- **回滚点**：P0 独立提交为一个 PR/阶段里程碑，不影响 LSP/DAP/Observability 协议。

---

## 阶段 P1：沉浸式调试体验重构

### 目标
把调试从左侧 250px 窄栏解放出来，补齐现代 IDE 高频调试交互与 Old8Lang 三模式协同。

### 关键步骤
1. **核心状态模型（`Old8Lang.Ide.Core`）**：
   - 新增 `WatchItem` 多行持久监视模型、`DebugValueDiffTracker`（同帧单步值变化比对）、临时断点（Run to Cursor）状态管理。
2. **底部三栏调试工作台 + 悬浮控制条（`apps/Old8Lang.Ide`）**：
   - 实现可拖拽顶部悬浮调试条；
   - 实现底部「调试」三栏工作台（调用栈+断点 / 变量三列表+多行 Watch / 调试控制台 REPL 与输出分流）；
   - 瘦身左侧调试区为启动配置与远程 Attach 面板。
3. **编辑器内调试互动**：
   - 实现暂停态鼠标悬停 `Debug DataTip`（复用 DAP `evaluate` + 树形懒加载 + Pin/Watch/Copy）；
   - 实现就地断点编辑气泡（普通/条件/命中/Logpoint）、行内异常浮标（`exceptionInfo`）、历史帧 vs 当前帧差异背景色与单步变更高亮；
   - 接入「运行到光标」。
4. **VM / IL 模式协同**：
   - VM 暂停同步高亮右侧字节码当前 `IP` 指令，提供指令单步；
   - IL 运行异常栈支持点击跳转与“以 VM 在此位置调试”一键桥接。

### 验证与回滚点
- **验证**：新增 `DebugValueDiffTracker`、多行 Watch、Run-to-Cursor 临时断点生命周期单测；实机验证 VM & Interpreter 双模式断点、悬停 DataTip、异常浮标与 VM 字节码联动。
- **回滚点**：所有调试 UI 与状态均集中在 IDE 与 Ide.Core，不破坏既有 DAP 协议兼容。

---

## 阶段 P2：性能分析可视化工作台

### 目标
建立带真实调用栈、阶段耗时、GC 时间轴与三模式对比的原生主区性能工作台。

### 关键步骤
1. **后端与协议升级（`Old8Lang.Observability` / `Old8Lang.Tooling.Protocol` / 后端接入）**：
   - 实现线程本地轻量 `CallStackAggregator` 与 Profile v2 JSON 输出（保留 v1 向下兼容）；
   - 接入 `VMProfiler`（含 `vmTopOpCodes`）、解释器详细监控钩子、IL `IlFunctionProfiler`（含 `compileMs`）与 `PerformanceCollector` GC 事件采样；
   - CLI `--perf-detailed` 产出 v2 报告，确保默认不开启 `--perf` 时零额外开销。
2. **纯模型与 Diff 引擎（`Old8Lang.Ide.Core`）**：
   - 升级 `ProfilerReportParser` 解析 v2 `callTree` / `phaseBreakdown` / `timeline` / `backendMetrics`；
   - 实现快照历史管理与 `ProfilerReportDiffCalculator`（同模式前后对比 & 三模式对比）。
3. **主区工作台与自绘图表（`apps/Old8Lang.Ide`）**：
   - 实现 `ProfilerReportTab` 文档标签页（阶段条、KPI 卡、快照与三模式对比入口）；
   - 实现响应式 `FlameGraphControl`（冰柱/火焰切换、缩放聚焦、搜索高亮、双击精确跨文件跳转）与 `MemoryGcTimelineControl`（面积折线 + GC 竖线 + 时间刷选）；
   - 实现编辑器源码热力标签与边栏热力条开关。

### 验证与回滚点
- **验证**：v1/v2 报告解析与 Diff 单测、`CallStackAggregator` 性能冒烟测试（确保无退化）、实机跑三模式基准脚本验证火焰图流畅度与跨文件跳转。
- **回滚点**：v2 字段全部为可选增量，老格式报告与 CLI 默认路径不受影响。

---

## 阶段 P3：跨文件重构引擎升级

### 目标
打通跨文件移动/重命名/改签名/安全删除闭环，提供确定性与动态风险清晰分层的审阅体验及跨文件撤销。

### 关键步骤
1. **LSP 统一重构引擎（`Old8Lang.LanguageServer`）**：
   - 新增 `old8lang/refactor/prepare`、`plan`、`planMoveFiles` 协议与 `RefactorCertainty`（`Proven / DynamicUncertain / Blocked`）分级输出；
   - 实现文件/目录移动相对路径自动重写器（含被移文件内部 import + 全项目引用方 import）；
   - 扩展 `StructuralRenameService` 联动 `TypeHierarchyHandler` 支持跨继承链方法重命名；
   - 升级 `ChangeSignatureAnalyzer` 支持导出函数与类方法的增/删/重排/改名参数；
   - 实现 `SafeDeleteAnalyzer` 与 `MoveSymbolAnalyzer`。
2. **客户端协调与事务撤销（`Old8Lang.Ide.Core`）**：
   - 扩展 `WorkspaceEditCoordinator` 支持 `Create/Rename/Delete` 文件操作与 `RefactorTransactionHistory`（基于内容哈希校验的跨文件撤销）。
3. **IDE 交互体验（`apps/Old8Lang.Ide`）**：
   - 实现编辑器内 `F2` 行内重命名与右上角受影响文件提示胶囊；
   - 实现主区 `RefactorPreviewTab`（确定/疑似分组勾选树 + 带 Old8Lang 语法着色的并排/行内 Diff 预览 + 索引不完整一键补全入口）；
   - 接入文件树重命名/拖拽触发自动更新 `import`。

### 验证与回滚点
- **验证**：`Old8Lang.Tests.LanguageServer` 补齐 5 类重构的确定项/动态疑似项/冲突阻断/多文件路径重写单测；`Old8Lang.Tests.Integration` 覆盖 `WorkspaceEditCoordinator` 跨文件应用、冲突回滚与撤销测试。
- **回滚点**：新增 `old8lang/refactor/*` 扩展协议独立于标准 LSP `textDocument/rename`，老客户端（如 VS Code 扩展旧版）保持完全兼容。
