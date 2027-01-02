# 底座解耦、WASM 宿主（方案 A）与 Web GUI（路线 1）需求

日期 2027-01-01 · 状态为方案已定稿，待实施。

## 目标

1. **底座轻量化与解释器解耦**：清除 `Old8Lang.Runtime` 中的重型外部依赖与历史解释器残留，切断 `Old8Lang.VirtualMachine`、`Old8Lang.Compiler` 与 `Old8Lang.Playground.Core` 对 `Old8Lang.Interpreter` 和 `VariateManager` 的硬耦合，让 `Old8Lang.Runtime` 回归“纯运行时值 + 公共语义 + 最小共享契约”。
2. **WASM 宿主模式（方案 A）**：以现有 `.NET WebAssembly + Old8Lang.VirtualMachine` 为基础，将浏览器 Playground 升级为通用的 Web/WASM 运行时宿主（VM 模式的 Web 分发形态），支持 `.o8c` 字节码直跑与浏览器异步模型，不引入第四种语言语义后端。
3. **Gui 原生 Web 支持（路线 1）**：在零第三方 UI 框架依赖的 `Old8Lang.GuiLib` 之上新增 `Old8Lang.GuiLib.Web` 原生 HTML DOM 适配器，先落地本机 HTTP + WebSocket 驱动浏览器 DOM 的运行形态，再复用同一套协议接入浏览器 WASM / Playground 实现交互式 GUI 预览。

## 已确定的决策与范围

### 1. 底座解耦与解释器迁出
- 移除 `Old8Lang.Runtime` 中不再使用的重型 NuGet 依赖（`Microsoft.CodeAnalysis.*`、`dnlib`），并将动态脚本外部提供器（`Jint`、`pythonnet`）迁出 `Old8Lang.Runtime`，改为宿主按需注册。
- 收口源码前端解析入口，解除 `Old8Lang.Playground.Core` 对 `Old8Lang.Interpreter` 的项目引用。
- 引入轻量共享上下文契约 `IRuntimeContext`，清零 `Old8Lang.VirtualMachine` 中 32 处 `VariateManager` 引用（含迁出混居的解释器 DAP 宿主）与 2 处原生函数 `.Run(VariateManager)` 调用（其余 6 处 `.Run(` 为 `Task.Run`，保留），同步清理 `Old8Lang.Compiler` 中 5 处 `VariateManager` 引用。
- 将 `Old8Lang.Runtime/Execution/LegacyNodeExtensions/`、纯 AST 求值路径（如 `FuncLangValue.Execution.cs`）及 `Old8Lang.Runtime/Interpreter/` 中的 `VariateManager` 作用域栈实现逐步迁入 `Old8Lang.Interpreter`。
- `LangValueType` 运行时值模型由解释器与 VM 深度共享，本专项不拆分。

### 2. WASM 宿主模式（方案 A）
- 定位为 VM 模式的 Web 分发形态：支持 `RunSource`（在线编辑）与 `RunBytecode`（加载预编译 `.o8c` 字节码）双入口。
- 突破首版 Playground 仅支持同步程序的限制，补齐浏览器单线程异步/Promise 调度桥接，并修复预置 `Result.CaptureAsync` 导致的同步 `Result` 预检误拒。
- 维持 `_framework` 预压缩 Brotli 体积 ≤ 6,000,000 字节的发布门禁，保持执行超时、输出上限与递归熔断保护。

### 3. Web GUI（路线 1：`Old8Lang.GuiLib.Web`）
- 新增 `libs/Old8Lang.GuiLib.Web`，以统一视图树 JSON / 事件协议驱动原生 HTML DOM，覆盖现有全部 10 类 `GuiView`：`Text`、`Button`、`Stack`（`VStack`/`HStack`）、`Padding`、`TextField`、`Checkbox`、`Select`、`Slider`、`Scroll`、`Table`。
- **形态 1A（本机 Web 宿主）**：通过宿主/CLI 选项启用 `LocalWebGuiDesktop`，在 `127.0.0.1` 启动轻量 HTTP + WebSocket 服务并打开浏览器，完全兼容现有 `Gui.Run` 同步阻塞契约与解释/IL/VM 三模式，且可直接使用本机文件、网络、数据库与 ML 扩展库。
- **形态 1B（浏览器 WASM 宿主）**：复用同一套 DOM 协议，为 `GuiApplication` 增加非阻塞宿主生命周期入口，使 Playground 可直接运行并交互预览 `Gui` 脚本。

## 明确的非目标

- 不新建第四个“Old8Lang → 原生 `.wasm` 字节码”编译器后端。
- 不引入 `Avalonia.Browser`（避免 10–20 MB Skia/字体体积膨胀与 Canvas 交互局限）。
- 不修改现有 `Gui.*` Old8Lang 语言侧 API 签名（仅扩展宿主后端选择能力）。

## 验收标准

1. **依赖与边界**：`Old8Lang.Runtime.csproj` 不再引用 `Microsoft.CodeAnalysis.*`、`dnlib`、`Jint`、`pythonnet`；`Old8Lang.VirtualMachine` 与 `Old8Lang.Compiler` 中 `VariateManager` 引用归零；`Old8Lang.Playground.Core` 不再引用 `Old8Lang.Interpreter`；`ArchitectureProjectDependencyTests` 全绿。
2. **三后端回归**：解耦完成后 `python3 tools/dev_check.py --tier full` 全量通过，三模式契约与 `Docs/examples` 无退化。
3. **WASM 宿主**：支持 `.o8c` 字节码与异步代码在浏览器运行；同步 `Result` 语料在 Chrome 与 Integration 测试通过；`_framework` Brotli 体积保持 ≤ 6 MB。
4. **Web GUI**：现有全部 Gui 示例（10 类控件、状态刷新、异步按钮、多窗口）在 `LocalWebGuiDesktop`（形态 1A）与 Playground WASM（形态 1B）均可通过自动化浏览器测试。

详细架构设计见 [设计](design.md)，分阶段实施与回滚见 [计划](plan.md)，实施清单见 [任务](task.md)。
