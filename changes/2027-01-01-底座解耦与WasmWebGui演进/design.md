# 底座解耦、WASM 宿主（方案 A）与 Web GUI（路线 1）设计

[需求](spec.md) 是本设计的实施基线。三个模块按“底座减负 → 运行时与解释器解耦 → Web GUI 原生 DOM → WASM 宿主与预览融合”依次咬合，共用一套契约与验证体系。

---

## 1. 底座轻量化与解释器解耦

### 1.1 清理 `Old8Lang.Runtime` 的重型外部依赖

现状审计表明，`Old8Lang.Runtime/Old8Lang.Runtime.csproj` 当前直接引用了 5 个外部包：
- `Microsoft.CodeAnalysis.Common`、`Microsoft.CodeAnalysis.CSharp`、`dnlib`：在 `Old8Lang.Runtime` 源码中**无任何引用**（仅被 `Old8Lang.Compiler` 使用），属于早期拆分遗留。
- `Jint`、`pythonnet`：仅用于 `Old8Lang.Runtime/ExternProviders/{JavaScriptProvider,PythonProvider}.cs` 与 `AST/Expression/Value/Special/{JavaScriptFunctionLangValue,PythonFunctionLangValue}.cs`。

**改造方案**：
1. 直接从 `Old8Lang.Runtime.csproj` 移除 `Microsoft.CodeAnalysis.Common`、`Microsoft.CodeAnalysis.CSharp`、`dnlib`（确认 `Old8Lang.Compiler.csproj` 显式持有自身所需引用）。
2. 在 `Old8Lang.Runtime/ExternProviders/` 中保留纯抽象契约 `IExternProvider` 与宿主可注入的注册表 `IExternProviderRegistry`（随 `StandardLibraryCatalog` 或 `IRuntimeContext` 传递，避免进程级全局可变状态）。
3. 将 `JavaScriptProvider`、`PythonProvider` 及对应的 `JavaScriptFunctionLangValue`、`PythonFunctionLangValue` 迁出到独立扩展程序集 `libs/Old8Lang.Extern.Scripting`（或归口至 `Old8Lang.Modules.Official` 装配），仅由桌面/CLI/测试组合根通过 `Old8HostBuilder` 注册。
4. 完成后 `Old8Lang.Runtime.csproj` 实现**零重型第三方 NuGet 依赖**，同步清理 `apps/Old8Lang.Playground/Old8Lang.Playground.csproj` 中不再需要的 `<TrimmableAssembly>` 裁剪项。

### 1.2 收口前端解析入口，解除 `Playground.Core` 对 `Interpreter` 的引用

现状中，`Old8Lang.Playground.Core/PlaygroundRunner.cs` 仅为了调用 `interpreter.Build(source)` 而引用了整个 `Old8Lang.Interpreter`。

**改造方案**：
1. 在 `Old8Lang.Syntax`（或 `Old8Lang.Runtime` 门面层）提供无后端依赖的解析入口 `SourceParser.Parse(string source, string? filePath = null)`，封装词法分析、预处理与 `LangParser` 调用。
2. `LangInterpreter.Build` 内部委托给 `SourceParser.Parse`，对外 API 保持兼容。
3. `Old8Lang.Playground.Core` 改用 `SourceParser.Parse` 与无 `Interpreter` 依赖的 `BytecodeCompiler(_catalog).Compile(ast)`，移除对 `Old8Lang.Interpreter` 的 `<ProjectReference>`。

### 1.3 引入轻量共享契约 `IRuntimeContext`，清零 VM 与 Compiler 对 `VariateManager` 的依赖

代码扫描确认了 `Old8Lang.VirtualMachine` 中的 32 处 `VariateManager`、2 处真实 `.Run(...)`（其余 6 处 `.Run(` 为 `Task.Run`）以及 `Old8Lang.Compiler` 中的 5 处 `VariateManager`，按成因分为 5 类并逐一收口：

| 来源 | 现状位置与数量 | 解耦方案 |
|---|---|---|
| **1. 解释器 DAP 宿主混居** | `Old8Lang.VirtualMachine/Bytecode/Debugger/VmDapServer.Interpreter.cs`（11 处）、`VmDapServer.InterpreterHooksAndFrames.cs`（4 处） | 将解释器 DAP 实现迁入 `Old8Lang.Interpreter/Debugger/`；在 `Old8Lang.Runtime/Debugging/` 保留最小 `IDapSessionBackend` 接口，由组合根按模式路由 VM DAP 或 Interpreter DAP |
| **2. 仅传标准库目录与类型系统** | `BytecodeCompiler.cs`、`BytecodeVisitor.Generics.FunctionSpecialization.cs`、`VirtualMachine.Helpers.{CallDispatch,ModuleAndObject,ReflectionAndTasks,ObjectFields}.cs`（共 12 处） | 在 `Old8Lang.Runtime` 定义轻量 `IRuntimeContext`（暴露 `StandardLibraries`、`TypeSystem`、`Output`、`CancellationToken`、`ExternProviders`），由 `TypeAnnotationManager`、静态类 `Dot` 辅助和反射辅助接收 `IRuntimeContext` 而非 `VariateManager` |
| **3. 原生函数 `.Run(VariateManager)` 分派** | `VirtualMachine.Helpers.CallDispatch.cs` L327、L498（2 处） | 在原生函数抽象上提供 `Invoke(IRuntimeContext context, ...)` 共享入口，VM 直接传入轻量 `VmRuntimeContext`（复用实例，零临时 `VariateManager` 分配） |
| **4. `Converse` 与扩展方法签名** | `BytecodeGeneratorLangValue.cs`、`BytecodeAsyncGeneratorLangValue.cs`、`BytecodeAsyncStreamLangValue.cs`、`BytecodeExtensionMethod.cs`（4 处） | 将 `LangValueType.Converse` 等跨后端虚方法签名由 `VariateManager` 迁移为 `IRuntimeContext`（分阶段先加默认桥接重载，全部调用点迁移后删除旧重载） |
| **5. IL 编译器模块导出与泛型推断** | `CSharpTranspiler.cs`（2 处）、`RoslynModuleGraph.cs`（1 处）、`CSharpTranspiler.GenericInference.cs`（1 处）、`CSharpTranspiler.Imports.cs`（1 处） | 改用 `IRuntimeContext` 与 `IModuleGlobalStore`（纯键值对读写契约），解除转译生成代码对 `Old8Lang.Interpreter.VariateManager` 类型名的硬编码 |

### 1.4 逐步迁出 `LegacyNodeExtensions`、纯 AST 求值路径与 `VariateManager`

当 M2 前半段将 `IRuntimeContext` 贯通、VM 与 Compiler 对 `VariateManager` 引用归零后，按依赖自底向上迁入 `Old8Lang.Interpreter`：

1. **第一批**：`Old8Lang.Runtime/Execution/LegacyNodeExtensions/` 下全部仅服务于 AST 直接求值与控制流的扩展类，以及 `Old8Lang.Runtime/Execution/Nodes/FuncLangValue.Execution.cs`、`SuperProxy.cs` 中纯解释执行辅助。
2. **第二批**：`Old8Lang.Runtime/Interpreter/` 中解释器专属状态管理——`VariateManager*.cs`（6 个 partial 文件）、`ScopeLayer.cs`、`ControlFlowManager.cs`、`CapturedFrameEnvironment.cs`、`CapturedScope.cs`、`SymbolTableCache.cs`、`VariableCache.cs`、`AsyncGeneratorStateMachine.cs`、`IFramePoppingListener.cs`、`ObjectPool*.cs`。
3. **保留在 `Old8Lang.Runtime` 的最小共享集**：`ILangInterpreter`、`IRuntimeContext`、`AbsOutputProvider`/`ConsoleOutputProvider`、`RuntimeVisitors`、`LangValueType` 及其公共值/方法/类型/模块/语义/字节码格式。
4. 同步收紧 `Old8Lang.Runtime.csproj` 的 `InternalsVisibleTo` 并在 `ArchitectureProjectDependencyTests.cs` 新增守门断言，禁止 `Old8Lang.VirtualMachine`、`Old8Lang.Compiler`、`Old8Lang.Playground.Core` 再次引入解释器类型。

---

## 2. WASM 宿主模式（方案 A：VM 模式的 Web 分发形态）

### 2.1 模块分层与定位

不新增第四个语言语义后端，而是把现有 Playground 升级为可复用的 **WebAssembly VM 运行时宿主**：

```text
浏览器页面 / Worker JS
        │  [JSExport] / [JSImport] / postMessage
        ▼
apps/Old8Lang.Playground（.NET WASM 入口与静态资源，未来可抽共用宿主模板）
        │
        ▼
Old8Lang.Wasm.Runtime（由 Old8Lang.Playground.Core 演进，无浏览器 UI 依赖）
        ├── SourceParser + BytecodeCompiler（源码运行入口）
        ├── BytecodeFile.Deserialize（.o8c 字节码直跑入口）
        ├── ReachabilityPreflight（基于调用图可达性的能力/异步预检）
        ├── BrowserAsyncBridge（微任务/Promise 调度桥接）
        └── VirtualMachine + PlaygroundModules（轻量沙箱标准库目录）
```

### 2.2 双入口执行：源码运行与 `.o8c` 字节码直跑

- `RunSourceAsync(string source, WebRunOptions options)`：供在线编辑器、文档内嵌示例使用。
- `RunBytecodeAsync(ReadOnlyMemory<byte> o8cBytes, WebRunOptions options)`：供应用分发场景使用——开发者本地用 `old8 -compile app.old8 app.o8c` 预编译字节码，Web 端直接加载执行，省去浏览器端词法/语法分析与字节码编译时间。
- 复用同一套标准库白名单目录（`Math`、`Time`、`Regex`、`Csv`、`Scope`、`TemplateEngine`、`Crypto` 及按需注入的 `Gui` 宿主），不允许越权访问本地文件系统或原生 DLL。

### 2.3 浏览器异步桥接与 `BytecodePreflight` 误拒修复

1. **修复同步 `Result` 误拒（关联 `Todo.md` 遗留问题）**：
   - 根因：预置 `ResultPrelude` 注入了 `Result.CaptureAsync`，当前 `BytecodePreflight` 扫描字节码中所有函数（包含未被调用的预置函数），导致纯同步代码 `Result<int, string>.Ok(1).GetOrNull()` 被误判为包含异步调用。
   - 设计：将 `BytecodePreflight` 改为从顶层入口函数出发做**字节码调用图可达性分析**（含直接调用、闭包/函数值引用与虚分派保守集合），仅对可达函数做禁用能力检查，既消除同步 `Result` 误拒，又保留对真实不支持调用的精确报错与源码定位。
2. **浏览器单线程异步支持**：
   - 在 WASM 环境中，`Task.Run` 无法派生真实 OS 线程；`BrowserAsyncBridge` 为 VM 提供单线程 `SynchronizationContext` / 微任务泵，将 Old8Lang 的 `async`/`await`、异步定时器（如受限 `Delay`）与 `Gui` 异步按钮回调桥接到 JS Promise / `setTimeout`。
   - 对真正需要多线程阻塞的原语（如 `Thread.Spawn`、同步阻塞锁竞争）继续在预检期和运行期明确拒绝，并给出清晰的浏览器能力提示。

### 2.4 体积与安全守门

- 继续执行 `_framework` 预压缩 Brotli ≤ 6,000,000 字节门禁（M1 移除 Runtime 重依赖后将获得显著余量，为后续纳入 `Old8Lang.GuiLib` + `Old8Lang.GuiLib.Web` 留出空间）。
- 维持源码大小上限（100 KB）、输出上限（1M UTF-16 单元）、Worker 级强制中止超时与 `RECURSION_ERROR` 熔断重启机制。

---

## 3. `Old8Lang.GuiLib.Web`（路线 1：原生 HTML DOM 适配器）

### 3.1 分层与零外部依赖策略

`libs/Old8Lang.GuiLib` 已经实现了与渲染平台完全解耦的声明式视图树（`GuiView`）、细粒度响应式状态（`GuiState` / `GuiBinding`）、会话状态机（`GuiSession`）与节点对账（`GuiChildReconciler`）。

新增项目 `libs/Old8Lang.GuiLib.Web/Old8Lang.GuiLib.Web.csproj`：
- **项目引用**：仅引用 `libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj`。
- **外部包依赖**：零第三方 NuGet 包（纯 BCL：`System.Text.Json`、`System.Net.HttpListener`、`System.Net.WebSockets`）。
- 内部划分为两层：
  1. **共享协议层（`Protocol/`）**：`GuiWebSerializer`、`GuiWebTreeState`、`GuiWebMessage`、`WebRenderHost : IGuiRenderHost`、内嵌前端渲染资源（`o8-gui-dom.js` + `o8-gui.css`）。
  2. **双形态传输层**：
     - **形态 1A**：`LocalWebGuiDesktop : IGuiDesktop`（本机 HTTP + WebSocket 驱动浏览器）。
     - **形态 1B**：`WasmWebGuiDesktop`（浏览器 WASM 进程内/Worker `postMessage` 驱动同一页面 DOM）。

### 3.2 统一视图树 JSON 与事件协议（`GuiWebProtocol v1`）

#### 1. 节点标识与状态保持
每个视图节点分配稳定 `nodeId`（优先使用 `GuiView.KeyId`，否则基于父路径 + 类型 + 同级序号生成）。前端按 `nodeId` 复用真实 DOM 节点并就地更新属性，避免重渲染时丢失 `<input>` 光标焦点或滚动条位置。

#### 2. 全量 10 类 `GuiView` 到原生 DOM 映射

| `GuiView` 类型 | 序列化 `kind` | 关键属性 | 原生 HTML DOM | 回传事件 |
|---|---|---|---|---|
| `TextGuiView` | `text` | `text`, `fontSize?` | `<span class="o8-text">` | 无 |
| `ButtonGuiView` | `button` | `label`, `disabled` | `<button class="o8-btn">` | `{ type: "click", nodeId }` |
| `StackGuiView` | `stack` | `orientation` (`v`/`h`), `spacing?`, `children` | `<div class="o8-stack o8-v\|o8-h">`（flex + `gap`） | 无 |
| `PaddingGuiView` | `padding` | `padding`, `child` | `<div class="o8-pad">`（`padding: Npx`） | 无 |
| `TextFieldGuiView` | `textField` | `value`, `placeholder?` | `<input type="text" class="o8-input">` | `{ type: "change", nodeId, value: string }` |
| `CheckboxGuiView` | `checkbox` | `label`, `checked` | `<label class="o8-check"><input type="checkbox">...</label>` | `{ type: "change", nodeId, value: bool }` |
| `SelectGuiView` | `select` | `options`, `value` | `<select class="o8-select"><option>...` | `{ type: "change", nodeId, value: string }` |
| `SliderGuiView` | `slider` | `min`, `max`, `value` | `<input type="range" class="o8-slider">` | `{ type: "change", nodeId, value: number }` |
| `ScrollGuiView` | `scroll` | `child` | `<div class="o8-scroll">`（`overflow: auto`） | 无 |
| `TableGuiView` | `table` | `columns`, `rows` | `<table class="o8-table"><thead>...<tbody>...` | 无 |

#### 3. 双向消息帧
- **Host → Browser**：
  - `{ type: "mount", windowId, title, root }`
  - `{ type: "update", windowId, root }`（首版全量树 + 前端按 `nodeId` 就地 DOM 协调，后续可按需扩展为增量 patch，不改外层消息模型）
  - `{ type: "close", windowId }`
  - `{ type: "error", windowId, message }`
- **Browser → Host**：
  - `{ type: "click", windowId, nodeId }`（触发 `GuiButtonRunner.Click`，在异步动作未结束前后端忽略重入，前端可置 `disabled`）
  - `{ type: "change", windowId, nodeId, value }`（写入对应 `GuiBinding`，触发 `GuiSession` 响应式刷新）
  - `{ type: "windowClosed", windowId }`（触发 `GuiSession.Close()`）

### 3.3 形态 1A：本机 Web 宿主（`LocalWebGuiDesktop`）

- **启动与线程模型**：
  - `LocalWebGuiDesktop.Run(title, session)` 仅监听 `127.0.0.1`（默认随机空闲端口，支持显式指定端口），生成一次性随机 `token` 附在 URL 查询参数中校验 WebSocket 握手，防止本机其他网页跨站连接。
  - 在调用线程上建立 `BlockingCollection<Action>` UI 事件循环并执行 `session.Start()`，同步阻塞直到主窗口会话关闭或收到 `Ctrl+C`。
  - `Post(Action)` 将后台线程的状态变更与 `OpenWindow` 回调投递至该队列，在 UI 线程串行执行，**100% 满足 `GuiSession` 与 `IGuiDesktop` 的既有同步与线程契约**。
- **多窗口**：`OpenWindow(title, session)` 在同一 WebSocket 连接上推送新的 `windowId`，浏览器端以可切换标签页或浮动窗口容器呈现，关闭时回传 `windowClosed`。
- **宿主装配与 CLI 切换**：
  - 在 `Old8Lang.Hosting` 中允许宿主按配置选择桌面适配器（默认沿用 `AvaloniaGuiDesktop`，当传入 CLI 参数 `--gui web` / `--gui-port <port>` / `--no-open` 或环境变量 `OLD8_GUI_BACKEND=web` 时注册 `LocalWebGuiDesktop`）。
  - 解释、IL、VM 三后端零改动即可直接运行 Web GUI。

### 3.4 形态 1B：浏览器 WASM 宿主（`WasmWebGuiDesktop` + Playground 预览）

- **非阻塞生命周期扩展**：
  - 在 `Old8Lang.GuiLib` 中为非阻塞宿主补充轻量入口（如 `GuiApplication.StartHosted(IHostedGuiDesktop desktop, string title, Func<GuiView> body)` 返回可等待关闭的 `GuiHostedHandle`），不破坏同步 `GuiApplication.Run`。
  - 在浏览器 WASM Worker 中，当脚本调用 `Gui.Run` 时，由 `WasmWebGuiDesktop` 接管会话并通过 `postMessage` 把 `GuiWebProtocol v1` 帧发往主线程；主线程加载同一份 `o8-gui-dom.js` 在 Playground 右侧「预览」面板渲染真实 DOM，并把点击/输入事件回传 Worker。
  - 点击 Playground 的「停止」按钮或关闭预览窗口时，发送 `windowClosed` 并正常终止会话。

---

## 4. 架构守门与测试策略

- **依赖白名单更新**：同步更新 `tests/Old8Lang.Tests.Integration/Architecture/ArchitectureProjectDependencyTests.cs`：
  - 新增 `libs/Old8Lang.GuiLib.Web/Old8Lang.GuiLib.Web.csproj` 白名单（仅允许引用 `libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj`）。
  - 新增断言：`Old8Lang.Runtime.csproj` 不包含 `Microsoft.CodeAnalysis.*`、`dnlib`、`Jint`、`pythonnet` 包引用。
  - 移除 `Old8Lang.Playground.Core` 对 `Old8Lang.Interpreter` 的白名单依赖。
  - 新增静态扫描断言：`Old8Lang.VirtualMachine` 与 `Old8Lang.Compiler` 源码不得再引用 `VariateManager`。
- **分级测试**：
  - M1 / M2 涉及公共 `Old8Lang.Runtime` 与模块装配，必须通过 `Architecture` 测试与 `python3 tools/dev_check.py --tier full`。
  - M3 在 `Old8Lang.Tests.Libraries` 中对 `GuiWebSerializer`、`WebRenderHost` 做纯单元测试，并用无头 Chrome / WebSocket 客户端验证 `LocalWebGuiDesktop` 端到端交互。
  - M4 / M5 通过 `python3 tools/publish_playground.py`、`python3 tests/Tools/playground_browser_test.py` 与 Integration 测试验证体积、异步、同步 `Result` 修复及 Playground GUI 预览。
