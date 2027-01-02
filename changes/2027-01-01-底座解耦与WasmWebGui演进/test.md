# 测试记录

日期：2027-01-02；工作目录：`/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang`；分支：`master`（未提交、未推送）。

## 1. 里程碑自测摘要

- **M1 底座减负与 Playground.Core 解耦**：Runtime 移除 Roslyn / dnlib / Jint / pythonnet 直接引用并新增 `libs/Old8Lang.Extern.Scripting`；Runtime 新增无后端依赖的 `SourceParser`；Playground.Core 断开 `Interpreter` 引用，8 个标准库模块、选择性导入与元组实例方法在独立 ALC 且未注册解释器后端的隔离环境中通过；Playground 源码模块（`Scope` 等扩展）与文件模块改走统一解析入口。
- **M2 Runtime 契约与 DAP 拆分**：新增 `IRuntimeContext` / `IModuleGlobalStore` / `RuntimeContexts`；VM 与 Compiler 源码静态扫描 `VariateManager` 引用归零；DAP 协议壳迁至 `Old8Lang.Hosting/Debugging/DapServer.cs`，VM 与 Interpreter 双后端接入；补齐 IL 生成代码所需的 `IRuntimeContext` 兼容入口（字典推导式模式绑定 `IlPatternIntrinsics.TryMatch`、DSL 调用 `DslRuntimeBridge.ExecuteForContext`），修复全量 Conformance 中 24 项 IL 编译回归与 2 项 DSL CLI 回归。
- **M3 GuiLib.Web 与本机 Web 宿主**：新增 `libs/Old8Lang.GuiLib.Web`（`GuiWebProtocol v1`、`WebRenderHost`、`o8-gui-dom.js`/`o8-gui.css`）与 `libs/Old8Lang.GuiLib.Web.Local`；CLI 新增 `--gui` / `--gui-port` / `--no-open` 与 `OLD8_GUI_BACKEND`；协议/安全/重连/三模式夹具与无头 Chrome 端到端测试通过。
- **M4 WASM 真异步与 `.o8c` 安全**：
  - `BytecodeFile.ReadFrom(BinaryReader, BytecodeReadOptions)` 增加大小/常量/字符串/递归深度/函数与指令预算上限与完整结构校验；`BytecodeDependencyPreflight` 校验模块白名单；`PlaygroundRunner.RunBytecodeAsync` 与 13 个 `.o8c` 安全/直跑测试通过。
  - `BytecodePreflight` 覆盖 `Functions ∪ Classes/Mixins/Extensions` 全部方法体与表达式预检；放开 `async`/`await`、`Task.Delay`/`FromResult`/`WhenAll`/`WhenAny`、`TaskCompletionSource`、`CaptureAsync`/`Result.CaptureAsync`；继续拒绝异步序列、任务组合、异步生成器、线程/锁/阻塞等待、`Task.Run/StartNew/WaitAll/WaitAny`、`extern`/`native`；异步函数中 `try/finally/return/break/continue` 内的 `await` 通过真异步 VM（含 `ExecuteInstructionAsync` / `ExecuteFinallyBlockAsync` / `HandleExceptionAsync`）挂起执行，`ExecutionContext` 写回（输出重定向、错误处理器栈、时钟覆盖）经实测修复。
  - 新增 `IAsyncTaskScheduler` / `CooperativeAsyncTaskScheduler`、`VirtualMachine.ExecuteAsync` / `ExecuteFrameAsync` / `RunAsyncFunctionTaskAsync`；`VMContext.CurrentVM`、`NativeCallContext`、`VariateManager.CurrentNativeCallManager` 改为 `AsyncLocal`；VM 异步执行状态使用 `AsyncLocal<ThreadExecutionState?>` 保持跨线程池续体栈一致；新增 `DisposePausedFrameResourcesAsync` / `ResetAsyncGeneratorAsync` / `CloseAsyncGeneratorAsync` 并让异步生成器异步枚举路径使用 `CloseAsync`/`DisposeAsync`（异步生成器预检仍按方案保持拒绝）。
  - `PlaygroundExports` 改为 `[JSExport] Task<string> RunAsync` / `RunBytecodeAsync`，新增 `Stop`、`DeliverGuiEvent` 与 `PostGuiFrame`/`PostOutput` JSImport；`worker.js` 异步消息处理、`gui-frame`/`gui-event`/`gui-stop` 与 `stopped` 回执；`PlaygroundRunner` 的 stderr 重定向为 `TextWriter.Null`。
  - 浏览器 Sanity：`async`/`await`、`TaskCompletionSource`、`WhenAll`/`WhenAny`、异常传播、`CaptureAsync` 在 Chrome 语料中全部通过；`errors/rethrow_origin.old8`、`stage_2/b6_time.old8` 在异步输出/时钟上下文中通过。
- **M5 Playground 与 Web GUI 融合**：
  - 拆分 `Old8Lang.Modules.Gui`（`Gui` 绑定从 Official 迁出，仅引用 Runtime/Modules.Abstractions/GuiLib），Official 与 Playground 共用；`PersistedIlCompiler.CopyRequiredRuntimeDependencies` 加入 `Old8Lang.Modules.Gui.dll`；项目数 43，白名单与边界测试更新。
  - 新增 `IHostedGuiDesktop` / `GuiApplication.RunHostedAsync`；`NativeCallContext` 增补 `SupportsAsyncHostSuspension` / `HostCancellationToken` / `RegisterPendingHostTask` / `TryTakePendingHostTask`；VM 在指令后真实等待宿主挂起任务；`Gui.Run` 签名保持 `public static void Gui.Run(object? title, object? body)`，命中托管桌面时挂起当前帧。
  - 新增 `WasmWebGuiDesktop`（复用 `GuiWebProtocol v1`、`WebRenderHost` 单调节点与 `GuiButtonRunner`），捕获 VM `ExecutionContext` 供 JS 交互事件派发；Playground 集成右侧「预览（GUI）」面板与同源 `o8-gui-dom.js`/`o8-gui.css`（测试保证与 `GuiLib.Web` 内嵌资源一致），`session.js` 新增 `State.interactive`（首帧 `mount` 暂停 30 秒超时）、优雅停止（`gui-stop`）与 1 秒终止 Worker 兜底。
  - 新增 2 个官方 GUI 示例 `gui-counter.old8` / `gui-form.old8` 与 1 个 `Gui` 模块样例；页面测试覆盖全部 10 类控件、异步按钮 `busy`、多窗口切换/关闭、`Gui.Run` 后置语句、回调 `PrintLine`、交互停止与回调死循环兜底。

## 2. 最终验收命令与结果

- `python3 tools/dev_check.py --tier fast`：布局门禁通过（0 条违规）；新文件均 ≤ 600 行，`R-LAYOUT-07/08/09` 修复完毕。
- `python3 tools/dev_check.py --tier full`：**通过**（第 2 轮审核修复后复跑）。Release / gate=pr 七项目共 **13,498** 项测试全部通过（Parser 1566、Conformance 6525、Runtime 482、Backends 2274、Libraries 328、LanguageServer 1014、Integration 1309；0 失败、0 跳过）；布局与覆盖历史校验通过（缺口 0）；Conformance gate 覆盖 4080/4082 场景（99.95%，2 项 deferred）；`Docs/examples` 三模式运行通过 30、已标注不兼容 3、失败 0；CodeGen 55 文件无漂移；全仓 0 警告。第 1 轮全量曾暴露 24 项 Conformance 与 2 项 Integration DSL CLI 失败，已由 `IlPatternIntrinsics.TryMatch` 与 `DslRuntimeBridge.ExecuteForContext` 修复并复跑全绿；第 2 轮修复后再跑全量无新增失败。
- `python3 tools/publish_playground.py`：成功；`_framework` 预压缩 Brotli 合计 **4,900,475 字节（4.90 MB）**，上限 6,000,000 字节，余量约 1.10 MB。
- `python3 tests/Tools/playground_browser_test.py --timeout 240`：**通过 125/125**（含 8 个标准库模块、全部语料、异步/时钟/重抛回归、页面示例、10 类 GUI 控件与多窗口往返切换、异步按钮、交互停止、关闭最后一个 GUI 窗口后恢复运行超时、回调死循环 1 秒兜底、加载失败重试等）。
- 定向测试：
  - `Old8Lang.Tests.Libraries`：`WasmWebGuiDesktopTests` 7/7、`LocalWebGuiDesktopTests` 6/6、`WebRenderHostTests`、`GuiWebProtocolTests` 等全部通过。
  - `Old8Lang.Tests.Integration`：`PlaygroundGuiTests` 6/6、`PlaygroundAsyncTests`、`PlaygroundPreflightTests`、`PlaygroundPreflightBindingTests`、`PlaygroundBytecodeTests`、`PlaygroundCorpusTests`、`PlaygroundPageAssetsTests`、`PlaygroundInterpreterIsolationTests`、`PlaygroundBoundaryTests`、`ArchitectureProjectDependencyTests`、`WebGuiCliTests`、`WebGuiChromeTests`、`LocalWebGuiIntegrationTests` 全部通过（Release 下 `PlaygroundRecursionTests` 亦通过）。
  - `Old8Lang.Tests.Backends` 定向复跑 DAP、异步、字节码序列化与 Extern 相关用例 436/436 通过；`WebGuiChromeTests` 无头 Chrome 端到端覆盖 IME/聚焦 `pendingValue`、含空格/未选中态 `Select` 与多窗口切换；浏览器回归新增 GUI 关闭后恢复 `State.running` 与超时计时器用例。
- **build-dll 回归**：`build-dll gui-smoke.old8 -o dist/app.dll` 成功，`dist/` 包含 `Old8Lang.Modules.Gui.dll` 与 `Old8Lang.GuiLib.dll`；在临时目录直接 `dotnet dist/app.dll` 输出 `好！`，脱离项目配置运行通过。

## 3. 实现备注与已知限制

- 浏览器内仍拒绝异步生成器、异步序列（`AsAsync`/`Buffer`/`ParallelMap`/`ToListAsync` 等）、任务组合（`Then`/`Retry`/`WithTimeout`/`ContinueWith`）、线程/阻塞/锁原语与 `extern`/`native`；这些在执行前由 `BytecodePreflight` 带行号拒绝，避免运行期平台异常被 `catch` 吞掉。
- 异步生成器的状态机推进仍由同步 `for-in` 迭代协议消费；Web 异步生成器不放开，但底层 `ResumeAsyncGeneratorAsync` 与 `DisposePausedFrameResourcesAsync` 已补齐且异步枚举路径无同步阻塞回落。
- 桌面 `Old8Lang.VM` 同步执行路径保持原行为零退化；异步执行使用 worker VM + `AsyncLocal` 上下文隔离，WASM 下通过 `CooperativeAsyncTaskScheduler` 不走 `Task.Run`。

## 4. 第 1 轮审核意见修复记录（2027-01-02）

- **P0-1/P0-2**：`UnifiedModule` 移除按 `LangValueType` 猜测调用分支并新增 `InvokeEvaluated`；VM 反射/任务元组调用透传命名参数与位置；重写 `FuncLangValue.NativeInvocation`，修复缺省参数槽位、实例 `obj` 错位、params 打包、转换异常归口与 catch 顺序，并让 `RunCore` 识别占位符。
- **P0-3**：DAP pre-launch 断点/异常断点请求缓冲并在 launch 后重放；`StopBackend` 原子清理与释放；暂停/等待状态锁内读写；解释器异常暂停与后端断开路径修复；VM 断点变更事件走服务端映射。
- **P0-4**：Web GUI DOM 多窗口标签移到面板外共享 `.o8-window-tabs` 顶栏；`error` 帧使用跨窗口保留的 `.o8-errors` 区域（Playground 在 error/close 后仍可见）；`TextField` 修正 IME 组合/快打 `pendingValue`；`Select` 显式设置 `opt.value`；数值 CSS 补 `Number.isFinite` 守卫；补 `.o8-vstack > .o8-pad > .o8-scroll` 高度限制与空 root 保护。
- **P0-5**：`BytecodePreflight` 覆盖全部 Functions/Classes/Mixins/Extensions 与嵌套函数；拒绝并发/阻塞操作码、`Thread` 静态名（含变量赋值）、`Await/GetValue/GetAwaiter/GetResult`；接收者分析改用显式 `FunctionKey`（第 2 轮复审后已删除，见第 5 节），补齐全局重绑定/捕获/命名参数与展开实参分析。
- **P0-6**：`BytecodeReadScope.CheckCount` 始终拒绝负数；字符串改成预读 7-bit 长度并受 `MaxStringBytes` 限制；各 `ReadFrom` 集合计数接入上限；`ValidateStructure` 覆盖入口点、字段默认值、常量/局部/函数索引、`MakeClosure` 捕获、异常变量槽、`Defer` 目标、默认初始化函数索引、params 参数索引与 `LoadModule` 类型等校验；空字节码文件仅允许 `EntryPointIndex = -1`；预检侧补齐 `StoreGlobal` 的 `Thread` 变量赋值拒绝。
- **P0-7**：`ExecuteFrameLoopAsync` 的 catch 改为循环重派发（finally 抛异常可被外层 catch 捕获）；异步 finally 三条路径处理 `OpCode.Jump` 与 `frame.IP >= finallyStart` 并逐条检查取消；异步调用栈按 `IsAsyncExecutionFrame` 控制 `SupportsAsyncHostSuspension`，同步函数/同步回调内 `Gui.Run` 拒绝且清理孤儿宿主挂起任务；去掉 `AwaitPendingHostTaskAsync` 多余外层 `WaitAsync`。
- **P0-8**：`PlaygroundExports` 在 finally 中 `Interlocked` 原子清零并释放取消源，`Stop` 容忍释放竞态；`worker.js` 在 finally 清零 `currentRun`；`session.js` 跟踪 GUI 窗口集合，窗口归零切回 `State.running` 并重启 30 秒超时，停止中丢弃 `gui-frame`；`main.js` 给 `showGuiFrame` 加 `runSource` 守卫。
- **P1-1/P1-2/P1-3**：Python 初始化/路径探测共享；显式外部提供器注册表不回退默认；冻结目录不可写；`LangValueType.Converse` 统一经 `ConverseCore(IRuntimeContext)`；`RuntimeGlobalWriter` 支持上下文与全局存储分离并新增 `PushContext`；IL 生成代码与 `IlVirtualMachineAdapter`、`IlBuiltInBridge` 使用当前上下文/全局存储；`RuntimeContexts` 补齐 `DslPlugins`/`Path`；`StandardLibraryLoader` 非静态导出不再触发 `CreateInterpreter`；`IlExtensionBridge`/`IlReflectionRegistry` 加锁；删除零引用 `ScopeLayer.cs`。
- **P1-4/P1-5/P1-6**：WebSocket 超限帧改由写循环发送 `Close(MessageTooBig)`；`WebRenderHost` busy 回执锁内校验节点并发送、`CreateMountSnapshot` 锁内序列化、`HandleClick` 复检关闭；`LocalWebGuiDesktop` 头部读超时、拒绝重复 Host、清理阶段排空队列/清空窗口/释放队列、`_running` volatile；`WasmWebGuiDesktop.Post` 锁内检查运行态；`CloseAsyncGeneratorAsync` 走真异步 `AbortSuspendedGeneratorAsync`；`ExecuteAsync` 恢复 `StructuredCancellationToken`；异步任务经 `AsyncTaskScheduler` 派发；worker VM 传播输出、静态字段读写加锁、异步递归深度限制 512 并共享触发标记；CLI `RunCommand` 项目脚本与 `Program` 交互输入接入 `GuiOptions.Parse`（大小写不敏感、InvariantCulture）；`--gui` 优先于环境变量；文档与边界测试、dnlib 扫描与隔离 ALC 断言更新。
- **新增回归测试**：Backends 增 `ConverseRuntimeContextTests`、`RuntimeGlobalWriterContextTests`、`VmDapPreLaunchTests`；Conformance 增 `NativeInvocationCrossModeTests` 与 finally 抛异常用例；Libraries 增 Local HTTP/WS/Post 与 Wasm Post 用例；Integration 增 Playground 异步 finally/异步递归/同步回调 `Gui.Run`、字节码并发操作码/入口点/Thread 赋值、CLI 脚本 `--gui`/优先级与 WebSocket 分片接收辅助修复。

## 5. 第 2 轮审核意见修复记录（2027-01-02）

- **P0-1**：`BytecodePreflight` 删除有损 `FunctionKey`，`_allFunctions` 与 `_entryStacks`/`_successors`/`_normalSuccessors`/`_exceptionSuccessors`/`_reachable`/`_methodOwnerClass`/`_captures` 全部改为按 `FunctionMetadata` 引用区分；`CollectGlobals()` 基于 `_bytecode.Functions`，`AnalyzeReceivers` 同步使用引用键，避免同名同形函数互相覆盖分析结果。新增 `.o8c` 回归 `DuplicateSignatureDecoy_DoesNotHideBlockingCallInMaliciousBody` 与 `DuplicateSignatureFunctions_AllBodiesAreScanned`。
- **P1-2**：`LocalWebGuiDesktop` 新增 `TryPost(Action)` 与 `_acceptingPosts`；清理顺序改为 `_running=false`、`CompleteAdding()`、排空队列后 `_acceptingPosts=false`；HTTP WebSocket 握手在 `TryPost` 失败时 `Close(1001, "session ended")`；`InvalidFrameCount` 改 `Interlocked` 原子读写。
- **P1-3**：异步 finally 的 `ExecuteFinallyBlockAsync` / `ExecuteFinallyBlockDuringDispatchAsync` / `ExecuteFinallysForJumpAsync` 透传共享 `executedFinallys`，修复 Jump 跳出时外层 finally 重复执行。
- **P1-4**：异步帧循环与 finally 的 catch / finally 清理孤儿 `_pendingHostTask`；`CloseAsyncGeneratorAsync` 缺少 `_asyncExecutionState` 时临时绑定新 `ThreadExecutionState` 并在 finally 恢复，避免跨线程 await 栈错位。
- **P1-5**：`VirtualMachine.Helpers.CallDispatch.cs` 两处 `InvokeNativeEvaluated` 补传 `runtimeContext: RuntimeContext`，避免原生调用丢失当前执行上下文。
- **P1-6**：`IlBuiltInBridge` 两处改用 `RuntimeGlobalWriter.PushContext(effectiveContext, effectiveContext as IModuleGlobalStore ?? RuntimeGlobalWriter.CurrentGlobals)` 并 `Dispose`；`InterpreterDapSessionBackend.RunInterpreterLoop` 对非致命异常无条件捕获，`AbortRequested` 时走中止退出路径。
- **P1-7**：`SwitchingGuiDesktop` 新增 `ApplyScriptDefaults`，CLI 显式选项优先于项目脚本选项，再回退环境变量与默认值；`RunCommand` 项目脚本改走该入口。新增 `CliGuiOptions_OverrideProjectScriptGuiDefaults` 与 `DoubleDash_GuiOptionsAfterSeparator_ArePassedToScript` 回归。
- **P2 代码与测试**：`BytecodeFile.Validation` 补齐 Call/CallNative/CallAsync/CallAsyncGenerator/CallSpread/CallMethod/CallSuperMethod/CallDynamic/NewArray/NewList/NewDict/NewTuple 负计数与操作数形状校验；`BytecodeReadScope.ReadString` 拒绝第 5 字节超过 `0x07` 的 varint；`PythonProvider` 用 `volatile _initialized` 在 `BeginAllowThreads()` 后置位、Shutdown 后清零；`ScriptingExternInvoker` 支持 `py:` 前缀与空目录 `.` 回退；`session.js:sendGuiEvent` 检查 `#stopping`；`o8-gui-dom.js` blur 清理 `dataset.composing` 并同步 Playground 副本；删除 `CallFrame` 重复赋值；更新 `PlaygroundBoundaryTests`/`PlaygroundModules` 注释。测试补齐：`WebGuiChromeTests` 增加 TextField IME/聚焦 `pendingValue`、Select 含空格与未选中态及多窗口往返切换断言；`page.js` 增加多窗口往返切换；`harness.js` 增加关闭最后一个 GUI 窗口后恢复 `State.running` 与超时计时器用例；`LocalWebGuiDesktopTests`/`LocalWebGuiIntegrationTests` WebSocket 接收辅助改为循环读取 `EndOfMessage`。
- **第 2 轮复测结果**：`dotnet build Old8Lang.slnx -c Release` 0 警告 0 错误；定向测试（Integration Playground/Gui 424 项、Libraries Local/Wasm 13 项、Backends 定向 436 项、4 项新增用例复验）通过；`dev_check.py --tier fast` 布局通过；`dev_check.py --tier full` 13,498 项全过（Integration 1309）；`publish_playground.py` 成功（Brotli 4,900,475 字节）；浏览器回归 125/125 通过。

## 6. 交付后界面调整（2027-01-02）

- **本地 `--gui web` 单窗口展示**：`LocalWebGuiDesktop` 页面在 `#o8-root` 上标记 `data-single-window="true"`；`o8-gui-dom.js` 的 `createRenderer` 支持 `{ singleWindow: true }`，自动启动时读取该标记。单窗口模式不创建顶部多窗口标签栏、窗口标题栏/标题文字、关闭按钮以及 `.o8-window`/`.o8-window-active` 外层窗口容器，当前窗口根节点直接作为无边框、无内边距的普通 `div` 挂到 `#o8-root` 下（非活动窗口用 `hidden` 隐藏）；多个 `Gui.OpenWindow` 窗口仍保留状态与回退逻辑但同一时刻只展示一个。`Playground` 预览仍保持原有多窗口标签栏与关闭按钮用于调试。Playground 副本 `o8-gui-dom.js` 已同步，`CLI_GUIDE.md` 补充说明。
- **验证**：Release 构建 0 警告 0 错误；`WebGuiChromeTests`/`LocalWebGuiIntegrationTests` 8/8 通过（Chrome 用例校验 `.o8-window`/`.o8-window-active`/`.o8-window-body` 及标签栏/标题/关闭按钮元素均为 0，窗口内容层无边框、无内边距，打开子窗口后仅活动窗口可见，关闭页面后脚本继续输出）；`LocalWebGuiDesktopTests`/`WasmWebGuiDesktopTests` 13/13 通过；Integration Playground + WebGuiCli 417/417 通过；`publish_playground.py` 成功；浏览器回归 125/125 通过；布局门禁通过。

