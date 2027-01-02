# 底座解耦、WASM 宿主（方案 A）与 Web GUI（路线 1）需求

日期 2027-01-02 · 版本 v3（第 3 轮终审通过；用户已确认并授权在 master 上开发）。

## 目标

1. **底座轻量化与后端解耦**：清除 `Old8Lang.Runtime` 中的重型第三方依赖，切断 `Old8Lang.Playground.Core` 对 `Old8Lang.Interpreter` 的引用，清零 `Old8Lang.VirtualMachine` 与 `Old8Lang.Compiler` 对 `VariateManager` 及解释器 DAP 宿主的直接耦合，使 `Old8Lang.Runtime` 不再把重型包或后端耦合传递到 WASM 与其它宿主。
2. **WASM 宿主模式（方案 A）**：保持 `Old8Lang.Playground.Core` 命名稳定，以 `.NET WebAssembly + Old8Lang.VirtualMachine` 为基础升级为通用 Web/WASM 运行时宿主（VM 模式的 Web 分发形态），支持源码运行与安全校验后的 `.o8c` 字节码直跑，并补齐浏览器单线程真异步 VM 执行路径，不引入第四种语言语义后端。
3. **Gui 原生 Web 支持（路线 1）**：在零第三方 UI 框架依赖的 `Old8Lang.GuiLib` 之上新增分层清晰的原生 HTML DOM 适配器：纯协议/渲染器程序集 `Old8Lang.GuiLib.Web`（零网络栈依赖，供本机与 WASM 共用）与本机回环宿主程序集 `Old8Lang.GuiLib.Web.Local`（形态 1A），并通过拆分轻量语言绑定程序集 `Old8Lang.Modules.Gui` 将同一套 Web GUI 接入 Playground WASM（形态 1B）。

## 已确定的决策与范围

### 1. 底座减负与 `Playground.Core` 解耦（M1）
- 从 `Old8Lang.Runtime.csproj` 移除未使用的 `Microsoft.CodeAnalysis.Common`、`Microsoft.CodeAnalysis.CSharp` 与全仓未使用的 `dnlib`（同步从 `Directory.Packages.props` 与 `Old8Lang.Playground.csproj` 移除 `dnlib`）；确认 `Old8Lang.Compiler.csproj` 显式持有自身所需的 `Microsoft.CodeAnalysis.CSharp`。
- 在 `Old8Lang.Runtime/ExternProviders/` 保留抽象契约与可注入注册表 `IExternProviderRegistry`（含解释器提供器、VM 脚本外部调用器与统一关闭钩子 `ShutdownAll()`），将 `Jint` / `pythonnet` 相关实现（含 `JavaScriptProvider`、`PythonProvider`、`JavaScriptFunctionLangValue`、`PythonFunctionLangValue` 及原位于 `Old8Lang.VirtualMachine/Bytecode/Interop/ExternFunctionWrapper.cs` 的 Python/JS 执行路径）统一迁出至新建扩展程序集 `libs/Old8Lang.Extern.Scripting`，由桌面/CLI/测试组合根通过 `Old8HostBuilder` 显式注册，**不**并入 `OfficialModules.RegisterAll()`（保持 `build-dll` 产物依赖稳定）。
- 在 `Old8Lang.Runtime/Frontend/` 提供无解释器后端依赖的 `SourceParser.Parse(...)`（统一 `StaticSemanticFrontend` 入口），完整保留 `LangInterpreter.BuildCore` 的全部 6 项运行时步骤；在 `FuncLangValue` 补充已求值参数的原生直调路径，并将 `VirtualMachine.Helpers.ReflectionAndTasks.cs` 元组路径改为 `TupleLangValue.FromValues(...)`，确保断开 `Old8Lang.Playground.Core` 对 `Old8Lang.Interpreter` 的引用与移除 `InterpreterBackend.Register()` 后，所有 6 个标准库模块、选择性导入与元组实例方法在真实浏览器 WASM 中零崩溃。
- `apps/Old8Lang.Playground/Old8Lang.Playground.csproj` 仅删除已从 Runtime 彻底消失的 6 项 `<TrimmableAssembly>`（保留仍经 `Old8LangLib`/`NetLib` 引入的 `MQTTnet`、`YamlDotNet`）。

### 2. 清零 VM 与 Compiler 对 `VariateManager` 的直接引用（M2）
- 在 `Old8Lang.Runtime` 引入轻量共享上下文契约 `IRuntimeContext` 与 `IModuleGlobalStore`，并将通用 DAP 协议壳（`DapServer`）与后端路由从 `Old8Lang.VirtualMachine` 抽离至 `Old8Lang.Hosting/Debugging/`（契约放 `Old8Lang.Runtime/Debugging/`），VM 与 Interpreter 各自实现 `IDapSessionBackend`。
- 清零 `Old8Lang.VirtualMachine` 全部 13 个文件 / 32 处 `VariateManager` 引用与 2 处原生函数 `.Run(VariateManager)` 调用（保留 6 处 `Task.Run`）；对 `IInstanceMethod.Execute`（~290+ 实现）采用 `IRuntimeContext` 桥接策略避免全仓大面积签名扰动。
- 清零 `Old8Lang.Compiler` 中全部 `VariateManager` 引用（含转译代码生成、模块图、泛型推断、导入与持久化 DLL 接口），同步改造 `Old8Lang.Runtime/IlSupport/*` 与 `Old8Lang.Runtime/Contracts/{IlExecutionContext,IOld8CompiledModule}` 使其面向 `IRuntimeContext` / `IModuleGlobalStore`。
- 顺手清理全仓零引用的孤立遗留文件（如经确认无引用的 `ScopeLayer.cs`）。

### 3. Web GUI 协议、DOM 渲染器与本机宿主（形态 1A，M3）
- 新增两个零第三方 NuGet 依赖的程序集：
  - `libs/Old8Lang.GuiLib.Web`（仅引用 `Old8Lang.GuiLib`）：提供 `GuiWebProtocol v1`（覆盖全部 10 类 `GuiView`，区分 `vstack`/`hstack`，由服务端复用 `GuiChildReconciler.MatchOldIndices` 分配单调唯一 `nodeId` 并管理 `GuiButtonRunner` 生命周期）、`WebRenderHost`、源生成 JSON 序列化及内嵌 `o8-gui-dom.js` + `o8-gui.css`。
  - `libs/Old8Lang.GuiLib.Web.Local`（引用 `Old8Lang.GuiLib` + `Old8Lang.GuiLib.Web`）：提供 `LocalWebGuiDesktop : IGuiDesktop`，通过 `127.0.0.1` 回环随机端口 + 会话级 256-bit Token + 安全响应头/Origin 校验驱动浏览器 DOM，兼容同步阻塞 `Gui.Run` 契约、多窗口、刷新重连与解释/IL/VM 三模式。
- 在 `apps/Old8Lang.App` 组合根通过延迟解析包装器接入 `--gui <avalonia|web>`、`--gui-port <port>`、`--no-open`（URL 仅写 `stderr`）与 `OLD8_GUI_BACKEND=web`，遵守 `.old8env` / `o8package.json` 环境变量加载时序与参数校验规范。

### 4. WASM 宿主模式升级（方案 A，M4）
- 保持 `Old8Lang.Playground.Core` 名称不变，补充 `RunBytecodeAsync(ReadOnlyMemory<byte> o8cBytes, ...)`，基于实际入口 `BytecodeFile.ReadFrom(BinaryReader)` 增加反序列化硬上限与完整 `ValidateStructure()` 校验；扩展 `BytecodePreflight` 扫描 `Functions` + `Classes`/`Mixins`/`Extensions` 全部方法体与 `BytecodeFile.Dependencies`，去除反序列化后失效的引用相等假设。
- **保留 `BytecodePreflight` 全函数从严扫描契约**（不改为入口可达性分析，确保既有 `PlaygroundPreflightTests` 语义不被弱化）；核实 `master` 已有 `ResultPrelude.UsesResultCaptureAsync` 按需注入修复并清理 `changes/Todo.md` 过时条目。
- 泛化 `VirtualMachine.Async.cs` 既有的帧挂起状态机，在 VM 实现真异步执行路径 `ExecuteAsync` / `ExecuteFrameAsync`（在 `OpCode.Await` 处真实 `await` 且绕过同步 JIT 委托），配套单线程协作任务调度器替换 WASM 下的 `Task.Run`，并将 `PlaygroundExports` 改为 `[JSExport] Task<string> RunAsync(...)` / `RunBytecodeAsync(...)`；对浏览器不可行的阻塞原语（`Task.WaitAll/WaitAny`、未完成任务同步 `.Result`/`.Wait()`、`Thread.*`/`Spawn`/`Sleep`/`GetCurrentThreadId`、`ParallelMap`、`ChannelReceive`/阻塞锁）保持预检与运行期双重拒绝。
- 维持 `_framework` 预压缩 Brotli 体积 ≤ 6,000,000 字节、100 KB 源码上限、1M 输出上限与递归熔断门禁。

### 5. Playground 与 Web GUI 融合（形态 1B，M5）
- 将 `Old8Lang.Modules.Official/GuiBinding.cs` 迁入新建轻量共享程序集 `Old8Lang.Modules.Gui`（仅引用 `Old8Lang.Runtime`、`Old8Lang.Modules.Abstractions`、`libs/Old8Lang.GuiLib`），由 `OfficialModules` 与 `PlaygroundModules` 共同引用并保持绑定定义完全一致；同步将 `Old8Lang.Modules.Gui.dll` 加入 `PersistedIlCompiler.CopyRequiredRuntimeDependencies` 的复制清单，确保 `build-dll` 独立持久化产物无回归。
- 在 `Old8Lang.GuiLib` 新增异步托管入口 `IHostedGuiDesktop` 与 `GuiApplication.RunHostedAsync(...)`，建立在 M4 `VirtualMachine.ExecuteAsync` 与 `NativeCallContext` 宿主挂起任务槽位之上：严格保持 `public static void Gui.Run(object? title, object? body)` 的 C# 与语言侧签名不变，在 WASM 下通过 `NativeCallContext.RegisterPendingHostTask(...)` 挂起脚本执行直到窗口关闭或停止按钮触发（完整保留 `Gui.Run` 后置语句顺序、输出/异常作用域与回调重入），由 `WasmWebGuiDesktop` 通过 Worker `postMessage` 复用 `GuiWebProtocol v1` 在 Playground 右侧「预览（GUI）」面板渲染原生 DOM，进入交互态后暂停 30 秒运行超时。

## 明确的非目标

- 不新建第四个“Old8Lang → 原生 `.wasm` 字节码”编译器后端。
- 不引入 `Avalonia.Browser`。
- 不修改现有 `Gui.*` Old8Lang 语言侧 API 签名（仅扩展宿主后端选择与托管运行能力）。
- **不在本专项中将 `VariateManager`、`FuncLangValue.Execution.cs`、`SuperProxy`、`ObjectPool*`、`AsyncGeneratorStateMachine` 或仍被 Runtime 内部调用的 `LegacyNodeExtensions` 整体迁出 `Old8Lang.Runtime`**（其与 `LangValueType`、`partial class FuncLangValue`、`IRuntimeVisitor<TResult>` 及 `Old8Lang.Tests.Runtime` 强绑定，单列为后续独立架构重构，不在本专项冒进拆分）。
- 不将 `Old8Lang.Playground.Core` 重命名为 `Old8Lang.Wasm.Runtime`（避免跨测试与文档的无收益机械改名）。
- 不把阻塞 `Gui.Run` 的脚本直接裸放 `Docs/examples/`（避免阻塞 `tools/run_examples.py` 无头三模式门禁）。

## 验收标准

1. **依赖、项目数与架构边界**：
   - `Old8Lang.Runtime.csproj` 不再引用 `Microsoft.CodeAnalysis.*`、`dnlib`、`Jint`、`pythonnet`；全仓不再残留 `dnlib`。
   - `Old8Lang.VirtualMachine` 与 `Old8Lang.Compiler` 源码中 `VariateManager` 引用归零（且无 `using Jint;` / `using Python.Runtime;`）。
   - `Old8Lang.Playground.Core` 不再引用 `Old8Lang.Interpreter`、`Old8Lang.Modules.Official` 或 `Old8Lang.GuiLib.Web.Local`。
   - `ArchitectureProjectDependencyTests`（项目数由 39 同步演进至 43 及对应白名单）与更新后的 `PlaygroundBoundaryTests` 全绿。
2. **三后端回归与无解释器隔离验证**：
   - M1 与 M2 完成后均通过 `python3 tools/dev_check.py --tier full`，三模式契约、DAP 调试、`build-dll` 持久化与 `Docs/examples` 无退化。
   - M1 新增不注册 `InterpreterBackend` 的隔离测试与 `python3 tools/publish_playground.py && python3 tests/Tools/playground_browser_test.py --timeout 180` 全绿。
3. **WASM 宿主（M4）**：
   - 畸形/恶意 `.o8c` 反序列化限额、结构校验与跨类/Mixin/扩展方法体预检测试全绿。
   - `.o8c` 字节码直跑与浏览器 `async`/`await`、`Delay`/`TaskCompletionSource`/`WhenAll`、异步错误传播语料在 Integration 与 Chrome 端到端测试全绿；阻塞原语拒绝测试全绿；`_framework` Brotli 体积 ≤ 6,000,000 字节。
4. **Web GUI（M3 & M5）**：
   - `Old8Lang.Tests.Libraries` 覆盖 `GuiWebProtocol v1`、`WebRenderHost`（含 `nodeId` 唯一性、按钮防重入与状态回执、10 类控件属性）与 `LocalWebGuiDesktop` 协议/安全单测。
   - `Old8Lang.Tests.Integration` 新增覆盖全部 10 类控件、状态刷新、异步按钮、多窗口与错误收口的独立测试夹具，在 `LocalWebGuiDesktop`（形态 1A，覆盖解释/IL/VM 三模式 + CLI 参数）与 Playground WASM（形态 1B，含至少 2 个 Playground 官方 GUI 示例）均通过自动化浏览器测试，M5 同步通过 `build-dll` 持久化产物回归测试，且 `_framework` Brotli 体积保持 ≤ 6,000,000 字节。

详细架构设计见 [设计](design.md)，分阶段实施与回滚见 [计划](plan.md)，实施清单见 [任务](task.md)。
