# 需求与约束规范：Old8Lang IDE JetBrains New UI 改版与智能化升级

- **Change 目录**：`changes/2026-12-22-IDE新UI与智能化升级/`
- **创建日期**：2026-12-22
- **状态**：方案评审中（仅文档设计，尚未进入代码实现）

---

## 1. 背景与要解决的问题

当前桌面端 IDE（`apps/Old8Lang.Ide`）已具备较完整的 LSP / DAP / Profiler 基础链路，但在真实使用中存在两大核心问题：

1. **视觉与布局“拼装感”明显（体验偏差的根因）**
   - `App.axaml` 同时叠加 `DevolutionsMacOsTheme`、`AvaloniaEdit Fluent` 与自写 `XcodeControls.axaml`（Xcode + Islands + 玻璃胶囊），且大量业务弹窗通过 C# 裸建 `Window` 并硬编码颜色，导致同一应用内呈现三套冲突的视觉语言。
   - 窗口开启 `AcrylicBlur` 却被全不透明色块覆盖；外圆胶囊内套原生方角 `ComboBox`；多层边框与圆角叠加造成视觉噪点高。
   - 深色模式面板（`#26282C`）比编辑器（`#1E1F22`）更亮，主次颠倒；未打开文件时缺少空态引导。
   - 空间分配错位：底部 `220px` 面板硬塞 8 个常驻标签（含需要大视野的性能图表、测试树、引用/层次）；调试工作台全挤在左侧 `250px` 窄栏的单一 `ScrollViewer` 中；性能图表写死 `420×96` 像素无法响应缩放。

2. **三大智能化场景深度与闭环不足**
   - **跨文件重构**：缺少文件/目录移动自动更新 `import`、安全删除、导出函数/类方法的完整签名变更与跨文件移动声明；动态类型不确定项采用“一刀切禁用”策略，且无行内重命名、无语法高亮 Diff 预览、无跨文件原子撤销。
   - **性能分析可视化**：只有扁平函数耗时 Top 10 与固定尺寸折线图，缺少调用栈层级（Total vs Self）、解析/编译/执行阶段拆分、GC 事件时间轴、历史/三模式（Interpreter / VM / IL）对比与编辑器热力叠加；源码行号依赖正则猜测，跨文件无法跳转。
   - **调试体验**：布局局促，缺少悬浮调试控制条、持久多行 Watch、暂停态悬浮查值（DataTip）、单步变量变更差异高亮、就地断点编辑气泡、行内异常浮标、运行到光标以及 VM 字节码指令级联动。

---

## 2. 目标与范围

### 2.1 目标
1. **以 JetBrains New UI（Islands Dark / Islands Light）为统一视觉语言**，完成主题基座、色板令牌、排版密度、工具窗条带（Tool Window Stripes）与信息架构的全面收口，消除一切“拼装感”与硬编码视觉样式。
2. **构建跨文件重构闭环**：统一 LSP 三阶段重构协议、分级确定性模型（确定 / 疑似 / 冲突）、行内重命名、主区 Diff 预览 Tab 与跨文件撤销。
3. **构建主区性能分析可视化工作台**：升级 Profile v2 协议，提供响应式火焰图、调用树、堆与 GC 时间轴、基线/三模式横向对比以及编辑器源码热力叠加。
4. **重构沉浸式调试体验**：建立底部三栏调试工作台与悬浮控制条，补齐 DataTip、变更差异高亮、就地断点/异常气泡、运行到光标及 VM/IL 模式协同。

### 2.2 明确不做的部分（非目标）
- **不推翻 Avalonia / AvaloniaEdit 技术栈**，不引入重型 WebView/Chromium 内核来渲染图表或 Diff（保持纯原生 Avalonia 轻快启动与低内存占用）。
- **不破坏程序集架构边界**：`apps/Old8Lang.Ide` 仍严禁直接引用 `Old8Lang.Syntax`、`Old8Lang.Runtime`、三个执行后端、`Old8Lang.LanguageServer` 与 `apps/Old8Lang.Tooling.Worker`。
- **不实现 IL 模式源码级单步调试**（IL 模式保持既有定位：支持运行、Portable PDB 异常源码栈定位与一键切换 VM 复现调试）。
- **不引入全自动无确认的动态反射/字符串改写**：凡无法通过静态绑定证明的动态引用，一律列为 `DynamicUncertain` 供开发者人工确认，绝不静默修改。
- **不破坏现有快捷键体系**：保留 VS Code / VS 两套预设与 `ShortcutBindingTable` 统一分发机制，新命令只增不破。

---

## 3. 硬约束

1. **架构边界约束**：所有改动后 `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"` 与 `python3 tools/dev_check.py` 必须 100% 通过。
2. **对比度与无障碍约束**：
   - 标准深/浅色主题正文对比度 ≥ 4.5:1（WCAG AA），辅助说明文字 ≥ 3.5:1；
   - 高对比度模式继续保持正文 ≥ 7:1（WCAG AAA），且所有新增语义色键（`Debug.*`、`Profiler.*`、`Diff.*`、`Stripe.*`）同步补齐 `HighContrastPalette.cs` 并由单元测试校验。
3. **零硬编码样式红线**：`apps/Old8Lang.Ide` 的 `.cs` 与 `.axaml` 中禁止出现 `Brushes.Gray` / `Brushes.OrangeRed` / 硬编码 `#RRGGBB` 弹窗配色（语义令牌定义文件与默认回退常量除外）；禁止新增无样式裸 `new Window` 对话框。
4. **文件规模与代码规范**：遵循 `.NET 10 / C# 14` 与根 `.editorconfig`，新增 `.cs` 文件不超过 600 行，零新增编译警告。
5. **性能与响应性**：
   - 编辑器滚动、输入、补全与调试单步不引入主线程阻塞；
   - 性能火焰图在 5,000+ 聚合栈帧下缩放/平移保持 ≥ 60 FPS；
   - 跨文件重构在工作区索引未完成时显式提示并提供补全入口，不静默漏改。

---

## 4. 验收标准

### P0：Semi.Avalonia + Ursa 底座与 JetBrains New UI 视觉收口
- [ ] 移除 `Devolutions.AvaloniaTheme.MacOS` 与 `AvaloniaEdit/Themes/Fluent` 混搭，统一接入 `Semi.Avalonia` + `Semi.Avalonia.AvaloniaEdit` + `Semi.Avalonia.DataGrid` / `TreeDataGrid` + `Irihi.Ursa` (`Irihi.Ursa.Themes.Semi`)，并叠加 JetBrains New UI Islands Dark/Light 语义色板覆写。
- [ ] 深色（Islands Dark）与浅色（Islands Light）双套完整语义令牌落地，浅色模式下悬停提示、内联提示、断点与诊断颜色全部正确适配，无黑框/看不清现象。
- [ ] 引入左右 Tool Window Stripes 条带，底部面板常驻标签收敛至 ≤ 5 个，支持复杂视图在主编辑器区域以 Document Tab 打开；无打开文件时显示空态欢迎页。
- [ ] 所有既有裸 `Window` 弹窗（代码操作、转到行、签名影响、断点编辑、重命名确认）统一迁移为 `Ursa` `OverlayDialog` / 编辑器就地浮层或主区预览 Tab；问题/引用/测试/热点/变量列表全部迁入 `Semi` `DataGrid` / `TreeDataGrid`。

### P1：调试体验重构
- [ ] 启动调试时自动出现悬浮调试控制条与底部三栏调试工作台（调用栈+断点 / 变量树+多行持久 Watch / 调试控制台），彻底移除左侧 250px 窄栏嵌套滚动布局。
- [ ] 暂停态支持：编辑器变量/选区悬停 DataTip（可展开、可 Pin、可加 Watch）、单步变量值变更差异高亮、历史栈帧与当前执行帧颜色区分、行内异常浮标、就地断点编辑气泡、运行到光标。
- [ ] VM 模式调试暂停时，右侧字节码检查器自动同步高亮当前指令并支持指令级单步；IL 模式异常输出可点击源码栈并提供“以 VM 在此行重新调试”快捷入口。

### P2：性能分析可视化工作台
- [ ] Profile v2 协议输出阶段耗时（Parse/Compile/Execute）、带真实文件与行号的调用树（Total/Self Time & Alloc）、GC 时间轴事件与 VM OpCode 热点；旧版 JSON 报告仍可向后兼容解析。
- [ ] 性能报告在主编辑器区域作为独立 Document Tab 打开，包含全响应式火焰图/冰柱图、Call Tree/Hot Spots 排序表、堆+GC 关联时间轴（支持刷选过滤）与快照/三模式对比视图。
- [ ] 支持在 `.old8` 源码编辑器中开关热力标签叠加，双击火焰图或热点表可跨文件精确跳转，源码变更后明确提示快照过期。

### P3：跨文件重构引擎升级
- [ ] LSP 提供统一三阶段重构协议与 `Proven / DynamicUncertain / Blocked` 分级结果。
- [ ] 支持文件/目录移动与重命名自动更新全项目 `import`、跨继承链重命名、完整签名变更（导出函数与类方法支持增/删/重排/改名参数）、安全删除与跨文件移动顶层声明。
- [ ] IDE 具备行内重命名（`F2`）、主区带语法高亮的可勾选 Diff 预览 Tab、以及跨文件原子撤销能力（含打开文档与未打开磁盘文件版本冲突校验）。
