# 开发计划

按“底座先轻量化 → 再做 Web GUI → 再升级 WASM 宿主并融合预览”的依赖顺序推进。每个里程碑结束时仓库均处于可构建、可测试、可独立回滚的稳定状态。

## M1 底座减负与重依赖剥离

1. 从 `Old8Lang.Runtime.csproj` 移除未使用的 `Microsoft.CodeAnalysis.Common`、`Microsoft.CodeAnalysis.CSharp`、`dnlib`，确保 `Old8Lang.Compiler.csproj` 显式持有自身依赖。
2. 在 `Old8Lang.Runtime` 抽象 `IExternProviderRegistry`，将 `JavaScriptProvider`（`Jint`）与 `PythonProvider`（`pythonnet`）及对应值类型迁出至独立扩展程序集并由 `Old8HostBuilder` 注册。
3. 抽离无后端依赖的 `SourceParser.Parse`，解除 `Old8Lang.Playground.Core` 对 `Old8Lang.Interpreter` 的引用；同步精简 `apps/Old8Lang.Playground/Old8Lang.Playground.csproj` 的 `<TrimmableAssembly>` 列表。
4. 更新 `ArchitectureProjectDependencyTests` 守门测试。

- **通过条件**：`Old8Lang.Runtime.csproj` 零重型外部 NuGet 依赖；`Old8Lang.Playground.Core` 无 `Interpreter` 引用；`python3 tools/dev_check.py --tier full` 与 `python3 tools/publish_playground.py` 全绿。
- **回滚点**：若外部脚本互操作（Python/JS）测试出现兼容问题，可仅回退第 2 步并保留第 1、3 步。

## M2 清理 VM/Compiler 的 `VariateManager` 耦合与解释器迁出

1. 在 `Old8Lang.Runtime` 引入轻量共享契约 `IRuntimeContext` 与 `IModuleGlobalStore`，为原生函数与 `Converse` 等跨后端入口提供基于 `IRuntimeContext` 的调用路径。
2. 将 `VmDapServer.Interpreter.cs` 与 `VmDapServer.InterpreterHooksAndFrames.cs` 从 `Old8Lang.VirtualMachine` 迁入 `Old8Lang.Interpreter/Debugger/`，在组合根统一路由 DAP 会话。
3. 逐项清理 `Old8Lang.VirtualMachine` 剩余 17 处 `VariateManager` 与 2 处原生函数 `.Run(VariateManager)`，以及 `Old8Lang.Compiler` 中的 5 处 `VariateManager`。
4. 将 `Old8Lang.Runtime/Execution/LegacyNodeExtensions/`、`FuncLangValue.Execution.cs` 及 `Old8Lang.Runtime/Interpreter/` 中的 `VariateManager*.cs`、`ScopeLayer`、`ControlFlowManager`、`AsyncGeneratorStateMachine` 等解释器专属实现迁入 `Old8Lang.Interpreter`，收紧 `InternalsVisibleTo`。

- **通过条件**：`Old8Lang.VirtualMachine` 与 `Old8Lang.Compiler` 对 `VariateManager` 的引用归零；三模式契约、DAP 调试测试、Architecture 测试及 `python3 tools/dev_check.py --tier full` 全绿。
- **回滚点**：第 1–3 步与第 4 步可独立提交；若第 4 步迁移触发隐藏反射/序列化依赖，可回退至第 3 步稳定点。

## M3 `Old8Lang.GuiLib.Web` 协议与本机 Web 宿主（形态 1A）

1. 新建零外部依赖的 `libs/Old8Lang.GuiLib.Web`，实现 `GuiWebProtocol v1`（覆盖全部 10 类 `GuiView`）、`WebRenderHost` 及内嵌单文件 DOM 渲染器（`o8-gui-dom.js` + `o8-gui.css`）。
2. 实现 `LocalWebGuiDesktop : IGuiDesktop`（`127.0.0.1` HTTP + WebSocket + 一次性随机 Token + UI 线程阻塞队列 + 多窗口支持）。
3. 在 `Old8Lang.Hosting` 与 `apps/Old8Lang.App` 接入 `--gui web` / `--gui-port` / `--no-open` 与 `OLD8_GUI_BACKEND=web`。
4. 编写 `Old8Lang.Tests.Libraries` 协议单元测试及端到端浏览器交互测试，验证现有全部 Gui 示例在三模式下的行为一致性。

- **通过条件**：10 类控件渲染、双向绑定、异步按钮防重入、多窗口与错误收口全部通过；桌面端 `AvaloniaGuiDesktop` 无回归。
- **回滚点**：`Old8Lang.GuiLib.Web` 为纯增量程序集，回滚仅需撤回宿主注册入口。

## M4 WASM 方案 A 升级（VM 模式的 Web 分发形态）

1. 将 `BytecodePreflight` 改为基于入口调用图可达性的校验，修复同步 `Result` 被预置 `Result.CaptureAsync` 误拒的问题。
2. 在 `Old8Lang.Playground.Core`（或演进后的 `Old8Lang.Wasm.Runtime`）新增 `RunBytecodeAsync` 入口，支持直接加载并执行预编译 `.o8c` 字节码。
3. 实现浏览器单线程异步/Promise 桥接（`BrowserAsyncBridge`），开放浏览器内安全 `async`/`await` 执行，并对不支持的线程阻塞原语保留明确诊断。
4. 验证发布体积门禁（`_framework` Brotli ≤ 6 MB）与 Chrome 端到端回归。

- **通过条件**：`Todo.md` 中 Playground 同步 `Result` 三条语料全绿；`.o8c` 直跑与异步语料在 Chrome 通过；体积门禁通过。
- **回滚点**：异步桥接与 `.o8c` 入口可按功能开关分步合入，不影响同步基线。

## M5 Playground 与 `GuiLib.Web` 融合（形态 1B）与交付

1. 在 `Old8Lang.GuiLib` 增加非阻塞托管会话入口，在 `Old8Lang.GuiLib.Web` 实现 `WasmWebGuiDesktop`（通过 Worker `postMessage` 复用 `GuiWebProtocol v1`）。
2. 在 `apps/Old8Lang.Playground` 集成同一份 `o8-gui-dom.js` 与右侧「预览（GUI）」面板，新增至少 2 个官方 Gui 交互示例。
3. 同步更新 `Docs/ARCHITECTURE.md`、`Docs/PLAYGROUND.md`、`Docs/CLI_GUIDE.md`、`Docs/CHANGELOG.md`（仅记录用户可见 API/CLI 变化），跑完 `python3 tools/dev_check.py --tier full` 与浏览器全量测试，将实测结果写入 `test.md`。

- **通过条件**：Playground 内可直接运行并交互预览 Gui 示例；全量测试与 6 MB 体积门禁全绿。

## 验证命令

- 局部迭代：`python3 tools/dev_check.py --tier small --project <项目> --filter <名>`
- 跨端与架构边界：`python3 tools/dev_check.py`（默认 `--tier standard`）
- 公共 Runtime 变更与里程碑合入：`python3 tools/dev_check.py --tier full`
- Playground 发布与浏览器回归：`python3 tools/publish_playground.py && python3 tests/Tools/playground_browser_test.py --timeout 180`
