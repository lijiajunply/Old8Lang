# 开发计划

版本 v3（2027-01-02，第 3 轮终审通过；用户已确认并授权在 master 上开发）。按“底座先减负并解除 Playground 对解释器耦合 → 清零 VM/Compiler 的 `VariateManager` → 落地 Web GUI 协议与本机宿主 → 升级 WASM 真异步与 `.o8c` 安全直跑 → 融合 Playground Web GUI 预览”的依赖顺序推进。每个里程碑结束时仓库均处于可构建、可测试、可独立回滚的稳定状态，且所有新建 `.cs` 文件须 ≤ 600 行（`R-LAYOUT-09`）。

## M1 底座减负、脚本外部提供器迁出与 `Playground.Core` 解耦

1. 从 `Old8Lang.Runtime.csproj` 移除未使用的 `Microsoft.CodeAnalysis.Common`、`Microsoft.CodeAnalysis.CSharp` 与全仓未使用的 `dnlib`（同步从 `Directory.Packages.props`、`Old8Lang.Playground.csproj` 移除 `dnlib`）；确认 `Old8Lang.Compiler.csproj` 显式持有自身依赖。
2. 在 `Old8Lang.Runtime/ExternProviders/` 抽象 `IExternProviderRegistry`（含 `IScriptExternInvoker` 与 `ShutdownAll()`），新建 `libs/Old8Lang.Extern.Scripting` 迁入 `JavaScriptProvider`、`PythonProvider`、`JavaScriptFunctionLangValue`、`PythonFunctionLangValue` 以及原 `Old8Lang.VirtualMachine/Bytecode/Interop/ExternFunctionWrapper.cs` 的 Python/JS 执行路径：
   - `ExternFunctionWrapper` 改为通过注入的 `IExternProviderRegistry` 调用脚本外部函数，清除 `Old8Lang.VirtualMachine` 中的 `using Python.Runtime;` 与 `using Jint;`；
   - `CSharpTranspiler.Externs.cs:173` 改为按 `ExternType` 静态判定编译支持性，保持 `SYN-MOD-004-N1` 报错契约不变；
   - `apps/Old8Lang.App/Program.cs:139, 177` 改为调用统一关闭钩子；
   - 在 `Old8Lang.App`、`Tooling.Worker`、`LanguageServer` 与测试组合根通过 `Old8HostBuilder` 显式注册（不挂入 `OfficialModules.RegisterAll()`）；更新 `Tests.Conformance` 引用以支持 `EnvironmentContractTests.cs` 的 `using Jint;`。
3. 在 `Old8Lang.Runtime/Frontend/SourceParser.cs` 实现无后端依赖的统一解析入口（完整保留 `LangInterpreter.BuildCore` 的 6 项运行时步骤与轻量 `ISourceContextProvider`），并前移两项无解释器修复：
   - 在 `FuncLangValue` 增加面向已求值参数的原生直调路径，切换 `VirtualMachine.Helpers.CallDispatch.cs:327, 498` 与 `UnifiedModule.Dot`；
   - 将 `VirtualMachine.Helpers.ReflectionAndTasks.cs:154-163` 改为 `TupleLangValue.FromValues(...)`。
4. 移除 `Old8Lang.Playground.Core` 对 `Old8Lang.Interpreter` 的引用与 `InterpreterBackend.Register()`；从 `Old8Lang.Playground.csproj` 仅删除已移出的 6 项 `<TrimmableAssembly>`（保留 `MQTTnet`、`YamlDotNet`）；同步更新 `Old8Lang.slnx`（39 → 40）与 `ArchitectureProjectDependencyTests`。

- **通过条件**：
  - `Old8Lang.Runtime.csproj` 零重型外部 NuGet 依赖，全仓无 `dnlib`；`Old8Lang.VirtualMachine` 无 `Jint`/`Python.Runtime` 引用；`Old8Lang.Playground.Core` 无 `Interpreter` 引用；
  - 新增不注册 `InterpreterBackend` 的隔离测试（覆盖 6 个标准库模块、选择性导入与元组实例方法）通过；
  - `python3 tools/dev_check.py --tier full`、`python3 tools/publish_playground.py` 与 `python3 tests/Tools/playground_browser_test.py --timeout 180` 全绿，记录 M1 后 `_framework` Brotli 体积基线。
- **回滚点**：第 1 步（清未使用包）、第 2 步（迁出脚本 extern）与第 3–4 步（解耦 Playground）可按子步骤独立回滚。

## M2 清零 VM 与 Compiler 对 `VariateManager` 的直接引用

1. 在 `Old8Lang.Runtime/Contracts/` 引入 `IRuntimeContext` 与 `IModuleGlobalStore`，改造 `IOld8CompiledModule`、`IlExecutionContext` 及 `Old8Lang.Runtime/IlSupport/*` 暴露的编译器桥接入口，为 `LangValueType.Converse` 与 `IInstanceMethod`（通过桥接适配器/默认方法，不重写 290+ 实现）提供 `IRuntimeContext` 路径。
2. 在 `Old8Lang.Runtime/Debugging/` 定义 `IDapSessionBackend` 等调试契约，将通用 DAP 协议壳从 `Old8Lang.VirtualMachine` 抽离至 `Old8Lang.Hosting/Debugging/DapServer.cs`；VM 与 Interpreter 各自实现 `IDapSessionBackend`（迁出 `VmDapServer.Interpreter*.cs` 15 处 `VariateManager`），更新 `DapCommand.cs` 与 `VmDapServerTests.cs`。
3. 清零 `Old8Lang.VirtualMachine` 剩余 17 处 `VariateManager` 引用（`BytecodeCompiler.cs`、`BytecodeVisitor.Generics.FunctionSpecialization.cs`、`VirtualMachine.Helpers.{CallDispatch,ModuleAndObject,ReflectionAndTasks,StaticClasses}.cs`、`VM/Instructions/VirtualMachine.Instructions.ObjectFields.cs`、3 个生成器类、`BytecodeExtensionMethod.cs`），为相关类型注册/模块加载/成员反射提供无解释器直调重载。
4. 清零 `Old8Lang.Compiler` 全部 `VariateManager` 引用（`CSharpTranspiler*.cs`、`RoslynModuleGraph.cs`、`RoslynIlCompiler.cs`、`RoslynPersistedCompiler.cs`），验证 `build-dll` 持久化产物无回归；顺手清理全仓零引用的孤立文件（如 `ScopeLayer.cs`）；在 `ArchitectureProjectDependencyTests` 新增静态扫描守门禁止 VM 与 Compiler 再次引用 `VariateManager`。
   - **明确不做**：不将 `VariateManager`、`FuncLangValue.Execution.cs`、`SuperProxy`、`ObjectPool*`、`AsyncGeneratorStateMachine` 或仍被 Runtime 内部调用的 `LegacyNodeExtensions` 强行迁出 `Old8Lang.Runtime`。

- **通过条件**：`Old8Lang.VirtualMachine` 与 `Old8Lang.Compiler` 源码中 `VariateManager` 引用归零；DAP 双后端测试、`build-dll` 持久化测试、Architecture 守门测试及 `python3 tools/dev_check.py --tier full` 全绿。
- **回滚点**：DAP 抽离（第 2 步）、VM 清理（第 3 步）与 Compiler/`IlSupport` 清理（第 4 步）可分阶段验证与回滚。

## M3 `Old8Lang.GuiLib.Web` 协议与本机 Web 宿主（形态 1A）

1. 新建零外部依赖、零网络栈依赖的 `libs/Old8Lang.GuiLib.Web`（仅引用 `libs/Old8Lang.GuiLib`）：
   - 实现 `GuiWebProtocol v1`（源生成 JSON，全量 10 类 `GuiView`，拆分 `vstack`/`hstack`，补齐 `TextField` IME/聚焦延迟回写、`Slider` `step="any"` 与仅显示钳制、`Select` 未选中态与选项防闪烁、`Scroll` 320px 高度约束、`Table` 滚动包装、`Text` 折行、`Button` `busy` 回执帧）；
   - 实现 `WebRenderHost : IGuiRenderHost`（服务端复用 `GuiChildReconciler.MatchOldIndices` 分配单调唯一 `nodeId` 并管理 `GuiButtonRunner` 生命周期）与内嵌 `o8-gui-dom.js` + `o8-gui.css`（全量 `textContent` 防 XSS）。
2. 新建零外部依赖的 `libs/Old8Lang.GuiLib.Web.Local`（引用 `GuiLib` + `GuiLib.Web`），实现 `LocalWebGuiDesktop : IGuiDesktop`（`TcpListener(IPAddress.Loopback, 0)` + HTTP/1.1 + `WebSocket.CreateFromStream` + 会话级 256-bit Token/Cookie/`Host`/`Origin`/CSP/单帧上限 + 1.5s 刷新重连宽限期 + 多标签接管 + 首帧缓存/首渲染失败禁弹窗 + 出站单写者 `Channel<string>` + 入站校验 + `Ctrl+C` 退订 + `--no-open` 输出至 `stderr`）。
3. 在 `apps/Old8Lang.App` 组合根通过延迟解析包装器 `SwitchingGuiDesktop` 接入 `--gui <avalonia|web>`、`--gui-port <port>`、`--no-open` 与 `OLD8_GUI_BACKEND=web`（遵循 `.old8env`/`o8package.json` 加载时序并从全局剥离参数防泄漏至 `scriptArgs`），更新 `Old8Lang.slnx`（40 → 42）与 `ArchitectureProjectDependencyTests`。
4. 按测试边界编写验证：
   - `Old8Lang.Tests.Libraries`：协议、对账/`nodeId`、`busy` 防重入、`LocalWebGuiDesktop` 网络/安全/重连单测；
   - `Old8Lang.Tests.Integration`：新建覆盖全部 10 类控件、状态刷新、异步按钮、多窗口与错误收口的独立 C# 测试夹具（不裸放 `Docs/examples/`），验证解释/IL/VM 三模式一致性、CLI 参数校验与无头 Chrome 端到端交互。

- **通过条件**：`Tests.Libraries`、`Tests.Integration`（含三模式与无头 Chrome）及 `python3 tools/dev_check.py --tier standard` 全绿；桌面端 `AvaloniaGuiDesktop` 无回归。
- **回滚点**：两个新增程序集均为增量模块，回滚仅需撤回 `Old8Lang.App` 的后端切换接入。

## M4 WASM 方案 A 升级（真异步 VM 与 `.o8c` 安全直跑）

1. **基线核实与 `.o8c` 安全加固**：
   - 核实 `master` 同步 `Result` 语料在 `PlaygroundRunnerTests` 与 Chrome 回归的状态，清理 `changes/Todo.md:19` 失效记录；
   - 在 `BytecodeFile.ReadFrom(BinaryReader, BytecodeReadOptions?)` 加入大小/条目/递归深度/指令预算硬上限，补全 `ValidateStructure()`；
   - 修复 `BytecodePreflight`：全量扫描 `Functions` + `Classes`/`Mixins`/`Extensions` 全部方法体与 `BytecodeFile.Dependencies`，去除反序列化后失效的引用相等假设并保守处理缺失 `LocalVariableNames`，**保留全函数从严扫描契约**；
   - 在 `Old8Lang.Playground.Core` 新增 `RunBytecodeAsync(ReadOnlyMemory<byte> o8cBytes, ...)`。
2. **真异步 VM 执行路径与浏览器调度**：
   - 泛化 `VirtualMachine.Async.cs` 帧挂起状态机，实现 `VirtualMachine.ExecuteAsync` / `ExecuteFrameAsync`（在 `OpCode.Await` 处真实 `await` 且绕过同步 JIT 委托）；
   - 在 `ExecuteFrameAsync` 路径中改造异步生成器推进与资源释放：全程使用 `await ResumeAsyncGeneratorAsync(...)` 与新增的 `DisposePausedFrameResourcesAsync(...)`（`await asyncEnumerator.DisposeAsync()`），严禁回落至同步包装 `ResumeAsyncGenerator` / `DisposePausedFrameResources`；
   - 抽象 `IAsyncTaskScheduler` 并在 WASM 下提供单线程协作任务调度器替换 `Task.Run`；
   - 在 `BytecodePreflight` 精确放开浏览器已支持的异步原语（`async`/`await`、`Task.FromResult`/`Delay`/`WhenAll`/`WhenAny`/`TaskCompletionSource`/`CaptureAsync`，及经异步推进/释放改造验证后的异步生成器），继续严拒多线程与阻塞原语（`Thread.*`/`Spawn`/`Sleep`/`GetCurrentThreadId`/`Task.WaitAll`/`WaitAny`/`ParallelMap`/阻塞通道与锁/未完成任务同步 `.Result`）；
   - 将 `PlaygroundExports` 改为 `[JSExport] Task<string> RunAsync(...)` / `RunBytecodeAsync(...)` 并异步化 `worker.js`。
3. **验证与体积门禁**：编写 `.o8c` 畸形/绕过拒绝测试、`.o8c` 直跑与异步语料测试，跑通 `publish_playground.py`（核验 `_framework` Brotli ≤ 6,000,000 字节）与 `playground_browser_test.py`。

- **通过条件**：`.o8c` 安全校验与直跑测试、异步执行与阻塞原语拒绝测试、Chrome 端到端测试及 6 MB 体积门禁全绿。
- **回滚点**：`.o8c` 入口与异步执行模式彼此独立，可通过 `PlaygroundRunner` 开关分步回滚，不影响同步基线。

## M5 Playground 与 Web GUI 融合（形态 1B）与最终交付

1. 拆分轻量语言绑定程序集 `Old8Lang.Modules.Gui`（迁入 `GuiBinding.cs`，仅引用 `Runtime`、`Modules.Abstractions`、`GuiLib`），由 `OfficialModules` 与 `PlaygroundModules` 共同引用；同步将 `"Old8Lang.Modules.Gui.dll"` 加入 `Old8Lang.Compiler/Persistence/PersistedIlCompiler.cs` 的 `CopyRequiredRuntimeDependencies` 列表（`requiredDlls`）以保障 `build-dll` 独立产物运行；同步更新 `Old8Lang.slnx`（42 → 43）、`ArchitectureProjectDependencyTests` 与 `PlaygroundBoundaryTests`（放行 `GuiLib`/`GuiLib.Web`/`Modules.Gui`，继续禁止 `GuiLib.Web.Local`/`GuiLib.Avalonia`/`Modules.Official` 等）。
2. 在 `Old8Lang.GuiLib` 新增 `IHostedGuiDesktop` 与 `GuiApplication.RunHostedAsync(...)`；在 `Old8Lang.Runtime/Runtime/NativeCallContext.cs` 新增宿主异步挂起任务槽位（`SupportsAsyncHostSuspension` / `RegisterPendingHostTask` / `TryTakePendingHostTask`）；在 `Old8Lang.GuiLib.Web` 实现 `WasmWebGuiDesktop`（通过 Worker `postMessage` 复用 `GuiWebProtocol v1`）；保持 `public static void Gui.Run(object? title, object? body)` 签名不变，命中 `IHostedGuiDesktop` 时通过 `RegisterPendingHostTask` 交由 `VirtualMachine.ExecuteFrameAsync` 真实 `await`（完整保留脚本顺序语义、输出/异常作用域与回调重入）。
3. 在 `apps/Old8Lang.Playground` 集成同一份 `o8-gui-dom.js` / `o8-gui.css` 与右侧「预览（GUI）」面板，扩展 `session.js` `State.interactive` 状态机（首帧 `mount` 后暂停 30 秒超时，「停止」按钮优雅关闭会话并带 1 秒强杀兜底），在 `apps/Old8Lang.Playground/wwwroot/examples/` 新增至少 2 个官方 GUI 交互示例。
4. 同步更新 `Docs/ARCHITECTURE.md`、`AGENTS.md`（若提及项目计数）、`Docs/PLAYGROUND.md`、`Docs/CLI_GUIDE.md`、`Docs/CHANGELOG.md`（仅记录用户可见 API/CLI 变化），执行全量验收并将实测结果（含 `_framework` Brotli 体积）写入 `test.md`。

- **通过条件**：Playground 可直接运行并交互预览 10 类控件、异步按钮、多窗口与 `Gui.Run` 后置语句；`build-dll` 持久化产物回归、`python3 tools/dev_check.py --tier full`、`python3 tools/publish_playground.py`（≤ 6,000,000 字节）与 `python3 tests/Tools/playground_browser_test.py --timeout 180` 全绿。

## 验证命令

- 局部迭代：`python3 tools/dev_check.py --tier small --project <项目> --filter <名>`
- 跨端与架构边界：`python3 tools/dev_check.py`（默认 `--tier standard`）
- 公共 Runtime 变更与里程碑合入：`python3 tools/dev_check.py --tier full`
- Playground 发布与浏览器回归：`python3 tools/publish_playground.py && python3 tests/Tools/playground_browser_test.py --timeout 180`
