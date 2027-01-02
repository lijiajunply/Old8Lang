# 底座解耦、WASM 宿主（方案 A）与 Web GUI（路线 1）设计

版本 v3（2027-01-02，第 3 轮终审通过；用户已确认并授权在 master 上开发）。[需求](spec.md) 是本设计的实施基线。四个新增项目按“底座减负（M1）→ VM/Compiler 去 `VariateManager`（M2）→ Web GUI 协议与本机宿主（M3）→ WASM 异步与 `.o8c` 升级（M4）→ Playground GUI 融合（M5）”依次咬合；所有新增 `.cs` 文件均须满足 `R-LAYOUT-09`（≤ 600 行，超出按职责拆分为 partial 或独立辅助类）。

---

## 1. 底座轻量化与后端解耦

### 1.1 清理 `Old8Lang.Runtime` 重型依赖并收口 `Jint` / `pythonnet`

现状核查结果：
- `Old8Lang.Runtime.csproj` 当前引用 5 个外部包：`Microsoft.CodeAnalysis.Common`、`Microsoft.CodeAnalysis.CSharp`、`dnlib`、`Jint`、`pythonnet`。
- `Microsoft.CodeAnalysis.*` 在 `Old8Lang.Runtime` 源码中无引用（`Old8Lang.Compiler.csproj` 已显式引用 `Microsoft.CodeAnalysis.CSharp`）；`dnlib` 在**全仓源码中无任何引用**（仅出现在 `Old8Lang.Runtime.csproj`、`Directory.Packages.props`、`Old8Lang.Playground.csproj`）。
- `Jint` 与 `pythonnet` 并非仅在 `Old8Lang.Runtime` 中使用，还存在于：
  1. `Old8Lang.VirtualMachine/Bytecode/Interop/ExternFunctionWrapper.cs`（L5–6、L35–37、L134–231 直接 `using Python.Runtime;` 与 `using Jint;`）。
  2. `tests/Old8Lang.Tests.Conformance/Environment/EnvironmentContractTests.cs`（L11、L156 直接 `using Jint;`）。
  3. `apps/Old8Lang.App/Program.cs`（L139、L177 在 `finally` 中直接调用 `PythonProvider.Shutdown()`）。
  4. `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler.Externs.cs`（L173 通过 `ExternProviderFactory.CreateProvider(node.ExternType)` 判断 `SupportsCompilation`，若把 Python/JS 移出默认工厂会抛出 `NotSupportedException` 破坏 `SYN-MOD-004-N1`）。

**改造方案**：
1. **移除未使用包**：从 `Old8Lang.Runtime.csproj` 删除 `Microsoft.CodeAnalysis.Common`、`Microsoft.CodeAnalysis.CSharp`、`dnlib`；同步从 `Directory.Packages.props` 与 `Old8Lang.Playground.csproj` 删除 `dnlib`。
2. **Runtime 侧纯抽象注册表（`Old8Lang.Runtime/ExternProviders/`）**：
   - 保留 `IExternProvider`、`NativeDllProvider`、`CSharpDllProvider`。
   - 新增 `IScriptExternInvoker`（承载 VM 对 `PythonScript`/`PythonModule`/`JavaScript` 的外部调用，入参为 `(ExternType externType, string source, string funcName, object?[] args, string? scriptBaseDirectory)`）与 `IExternProviderRegistry`（提供 `TryCreateProvider(ExternType, out IExternProvider?)`、`TryInvokeScript(...)`、`RegisterProvider(...)`、`RegisterScriptInvoker(...)`、`RegisterShutdownHook(Action)`、`ShutdownAll()`）。
   - `ExternProviderRegistry` 可随 `StandardLibraryCatalog` / `Old8Host` 传递，并在 `Old8Host.InstallAsDefault()` 时设置进程默认实例以兼容无参构造路径（遵循与 `StandardLibraryRegistry`、`DslPluginRegistry` 相同的 `O8A002` 组合根约束）。
3. **新建 `libs/Old8Lang.Extern.Scripting/Old8Lang.Extern.Scripting.csproj`**：
   - 仅引用 `Old8Lang.Runtime` 与 NuGet 包 `Jint`、`pythonnet`。
   - 迁入 `JavaScriptProvider.cs`、`PythonProvider.cs`、`JavaScriptFunctionLangValue.cs`、`PythonFunctionLangValue.cs`，并新增 `ScriptingExternInvoker : IScriptExternInvoker` 承接原 `ExternFunctionWrapper.InvokePythonScript` / `InvokePythonModule` / `InvokeJavaScript` 实现。
   - 暴露组合根注册入口 `ScriptingExterns.Register(IExternProviderRegistry)`，挂接 `PythonProvider.Shutdown` 到 `ShutdownAll()`。
4. **消费侧改造**：
   - `Old8Lang.VirtualMachine/Bytecode/Interop/ExternFunctionWrapper.cs` 删除 `using Python.Runtime;` 与 `using Jint;`，将 Python/JS 分支委托给注入的 `IExternProviderRegistry`（未注册时抛出清晰 `InvalidOperationError`，不拖回重型包）。
   - `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler.Externs.cs:173` 改为直接按 `node.ExternType` 静态判定编译支持性（仅 `CSharpDll` 与 `NativeDll` 支持 IL 编译，其余统一抛出原有 `InvalidOperationError`，保持 `SYN-MOD-004-N1` 契约不变）。
   - `apps/Old8Lang.App/Program.cs:139, 177` 改调 `host.ShutdownExterns()`（内部调用 `IExternProviderRegistry.ShutdownAll()`），移除直接 `PythonProvider.Shutdown()` 调用。
   - **组合根显式注册（不挂入 `OfficialModules.RegisterAll()`）**：在 `apps/Old8Lang.App`、`apps/Old8Lang.Tooling.Worker`、`Old8Lang.LanguageServer` 以及 `Tests.Conformance`、`Tests.Backends`、`Tests.Integration` 的组合根通过 `Old8HostBuilder.UseExternProviders(...)` 显式注册 `Old8Lang.Extern.Scripting`；`CSharpTranspiler.Persisted.cs` 与 `PersistedIlCompiler.cs` 的 16 个 DLL 清单不受影响。
   - `tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj` 显式添加对 `libs/Old8Lang.Extern.Scripting`（及 `Jint` 包，供 `EnvironmentContractTests.cs` 编译）的引用并登记至架构白名单。
5. **精确清理 Playground `<TrimmableAssembly>`**：从 `apps/Old8Lang.Playground/Old8Lang.Playground.csproj` 仅删除已彻底移出 Runtime 的 6 项（`Microsoft.CodeAnalysis`、`Microsoft.CodeAnalysis.CSharp`、`Jint`、`Acornima`、`dnlib`、`Python.Runtime`），**保留** `MQTTnet` 与 `YamlDotNet`（仍由 `Old8LangLib` → `NetLib` 传递带入）。

### 1.2 收口前端解析入口并安全解除 `Playground.Core` 对 `Interpreter` 的引用

现状核查结果：
- `ArchitectureProjectDependencyTests.Syntax_ReferencesOnlyCore_AndNeverRuntime` 强制 `Old8Lang.Syntax` 仅引用 `Old8Lang.Core`，因此包含 `TypeAliasRuntime`、`ComptimeRuntime`、`ContractProgramValidator`、`ResultPrelude`、`TryElseDefiniteAssignmentValidator`、`IlCompilerOptions` 的前端门面**不能**放进 `Old8Lang.Syntax`。
- 断开 `Old8Lang.Playground.Core` 对 `Old8Lang.Interpreter` 的引用并移除 `InterpreterBackend.Register()` 后，VM 在真实浏览器 WASM 中仍有两处会触发 `RuntimeVisitors.CreateInterpreter(...)` 并抛出 `InvalidOperationException: 解释后端尚未注册`：
  1. `VirtualMachine.Helpers.CallDispatch.cs:327, 498` 及 `UnifiedModule.Dot` 调用 `FuncLangValue.Run(...)` → `FuncLangValue.Execution.cs:486` 对已求值参数再次 `expr.Accept(RuntimeVisitors.CreateInterpreter(...))`，影响 Playground 全部 6 个标准库模块与选择性导入调用。
  2. `VirtualMachine.Helpers.ReflectionAndTasks.cs:154-163` 对原生元组实例方法调用执行 `new TupleLangValue(tupleItems); tupleValue.Accept(RuntimeVisitors.CreateInterpreter(...))`。

**改造方案**：
1. **在 `Old8Lang.Runtime/Frontend/SourceParser.cs` 提供统一无后端解析入口**（与现有 `StaticSemanticFrontend.cs` 对齐），配套轻量 `SourceTextContextProvider : ISourceContextProvider`，完整保留 `Old8Lang.Interpreter/LangInterpreter.cs:176-226` 中 `BuildCore` 的全部 6 项运行时步骤：
   - ① `Old8Exception.CurrentSourceContextProvider` 设置及 `moduleScope` 恢复；
   - ② `LangTokenizer.TokenizeWithDirectives` + `LangParser.ParseProgram`；
   - ③ 非模块作用域清理 `TypeAliasRuntime.Clear()`、`ComptimeRuntime.Clear()`（保障 `RepeatedRuns_DoNotShareState`），模块作用域执行 `TypeAliasRuntime.PrepareModuleProgram`；
   - ④ `ContractProgramValidator.ValidateProgram(result, fileName)`；
   - ⑤ `ResultPrelude.Inject(result, tokens, includeResult, includeCaptureAsync)`；
   - ⑥ `TryElseDefiniteAssignmentValidator.Validate(result)` 与 `IlCompilerOptions.ApplyHeaderDirectives(directives)`（通过可选回调支持 `LangInterpreter.DebugHook?.OnSourceLoaded`）。
   - `LangInterpreter.Build` / `BuildModule` 改为薄封装委托给 `SourceParser.Parse`。
2. **前移两项无解释器运行期修复（M1 必做，防真实 WASM 崩溃）**：
   - 在 `FuncLangValue` 新增面向已求值参数的原生直调方法 `InvokeNativeEvaluated(IReadOnlyList<LangValueType> positionalArgs, IReadOnlyList<(string Name, LangValueType Value)>? namedArgs, SourcePosition callPosition, AnyLangValue? obj = null)`（直接转换参数并执行反射/托管委托，零 `CreateInterpreter` 调用）；将 `VirtualMachine.Helpers.CallDispatch.cs:327, 498` 与 `UnifiedModule.Dot`（当实参均为 `LangValueType` 时）切换至该直调路径。
   - 将 `VirtualMachine.Helpers.ReflectionAndTasks.cs:154-163` 改为直接调用现有 `TupleLangValue.FromValues(...)`，移除临时 `VariateManager` 与 `CreateInterpreter`。
3. **解除引用与隔离验证**：
   - `Old8Lang.Playground.Core/PlaygroundRunner.cs` 改用 `SourceParser.Parse(source)` 与 `new BytecodeCompiler(_catalog).Compile(ast)`，移除 `InterpreterBackend.Register()` 及 `Old8Lang.Playground.Core.csproj` 对 `Old8Lang.Interpreter` 的 `<ProjectReference>`。
   - 补充进程/反射隔离单测，验证在**未注册 `InterpreterBackend`** 的条件下，`PlaygroundRunner` 能正常执行全部 6 个标准库模块成员调用、选择性导入与元组实例方法，并将 `playground_browser_test.py` 纳入 M1 硬门禁。

### 1.3 引入 `IRuntimeContext` 与 `IModuleGlobalStore`，清零 VM 与 Compiler 对 `VariateManager` 的引用（M2）

按实际代码核查清单，将 `Old8Lang.VirtualMachine` 全部 13 个文件 / 32 处引用与 `Old8Lang.Compiler` 全部耦合分为 5 类收口：

| 类别 | 准确位置与核查事实 | 解耦方案 |
|---|---|---|
| **1. DAP 协议壳与解释器后端混居** | `Old8Lang.VirtualMachine/Bytecode/Debugger/VmDapServer.Interpreter.cs`（11 处）、`VmDapServer.InterpreterHooksAndFrames.cs`（4 处）——为 `partial class VmDapServer`，直接读写主类 ~20 个私有成员，且 `mode` 在 `launch` 请求到达后才确定 | 在 `Old8Lang.Runtime/Debugging/` 定义 `IDapSessionBackend`、`DapLaunchOptions`、`DapPausedSnapshot`、`DapBreakpointSpec` 与 `PathMapper`；将通用 DAP 协议帧循环与会话壳抽离至 `Old8Lang.Hosting/Debugging/DapServer.cs`（在 `launch` 时按 `mode` 路由后端）；`Old8Lang.VirtualMachine` 仅保留实现 `IDapSessionBackend` 的 `VmDapSessionBackend`（零 `VariateManager`），`Old8Lang.Interpreter` 实现 `InterpreterDapSessionBackend`；`Old8Lang.App/Commands/DapCommand.cs` 与 `VmDapServerTests.cs` 切至 `DapServer` |
| **2. VM 类型注册、模块加载与成员/反射分派** | `BytecodeCompiler.cs`（1 处，L467 `RegisterTypeDefinitions`）、`BytecodeVisitor.Generics.FunctionSpecialization.cs`（1 处）、`VirtualMachine.Helpers.ModuleAndObject.cs`（1 处，L78 `StandardLibraryLoader`）、`VirtualMachine.Helpers.ReflectionAndTasks.cs`（5 处，含 L142/149/172/192 内部调 `CreateInterpreter` 或 `Dot(..., manager)`）、`VirtualMachine.Helpers.StaticClasses.cs`（2 处）、`VM/Instructions/VirtualMachine.Instructions.ObjectFields.cs`（1 处） | 在 `Old8Lang.Runtime/Contracts/IRuntimeContext.cs` 定义轻量契约（`StandardLibraries`、`TypeSystem`、`ExternProviders`、`SourcePath`、`Out`、`Error`、`CancellationToken`），VM 持有复用实例 `VmRuntimeContext`（零每次调用分配）；为 `TypeAnnotationManager`、`StandardLibraryLoader`、`UnifiedModule`、`MockObjectLangValue`、`NativeAnyLangValue` 与 `StaticClass` 辅助提供接收 `IRuntimeContext` 的无解释器直调/加载重载，不再构造临时 `VariateManager` |
| **3. VM 原生函数分派** | `VirtualMachine.Helpers.CallDispatch.cs`（2 处，L327/L498） | 已在 M1 迁至 `FuncLangValue.InvokeNativeEvaluated`，M2 同步传入 `VmRuntimeContext` 彻底清零 `VariateManager` |
| **4. 生成器 `Converse` 与扩展方法签名** | `BytecodeGeneratorLangValue.cs`（1）、`BytecodeAsyncGeneratorLangValue.cs`（1）、`BytecodeAsyncStreamLangValue.cs`（1）、`BytecodeExtensionMethod.cs`（1） | ① `LangValueType.Converse` 新增 `Converse(LangValueType other, IRuntimeContext context)` 虚方法并由默认实现桥接旧重载，VM 三个生成器类仅重写 `IRuntimeContext` 版本；② `IInstanceMethod` 有 ~290+ 实现，**不**做全仓 290+ 文件重写，而在 `Old8Lang.Runtime` 提供 `InstanceMethodContextAdapter` / `IInstanceMethod.Execute(..., IRuntimeContext context, ...)` 默认接口方法桥接旧签名，使 `BytecodeExtensionMethod.cs` 零引用 `VariateManager` |
| **5. Compiler 与 `IlSupport` / 持久化 DLL** | `CSharpTranspiler.cs`（2）、`RoslynModuleGraph.cs`（1）、`CSharpTranspiler.GenericInference.cs`（1）、`CSharpTranspiler.Imports.cs`（1），以及关联的 `CSharpTranspiler.Expressions.cs`、`RoslynIlCompiler.cs`、`CSharpTranspiler.Persisted.cs`、`RoslynPersistedCompiler.cs` 与 `Old8Lang.Runtime/IlSupport/*`（`IlExecutionContext`、`IOld8CompiledModule`、`RuntimeGlobalWriter`、`IlBuiltInBridge`、`IlDynamicIntrinsics`、`IlStandardLibraryIntrinsics`、`IlExtensionBridge`、`DslRuntimeBridge`） | ① 新增 `IModuleGlobalStore`（键值对全局读写契约，`VariateManager` 实现之）；② `IOld8CompiledModule.ExportGlobals(IModuleGlobalStore target)` 与 `IlExecutionContext(IRuntimeContext context, IModuleGlobalStore globals, string? sourcePath)` 改为接口驱动（保留原 `ILangInterpreter` 构造重载向下兼容）；③ `CSharpTranspiler` / `RoslynModuleGraph` 生成代码持有 `IRuntimeContext` + `IModuleGlobalStore` 字段，不再输出 `Old8Lang.Interpreter.VariateManager`；④ `Old8Lang.Runtime/IlSupport/*` 对 `Compiler` 暴露的桥接入口均接受 `IRuntimeContext` / `IModuleGlobalStore`；⑤ `CSharpTranspiler.Persisted.cs` 持久化 DLL 通过 `IOld8CompiledModule` 与轻量引导接口初始化（保留 `build-dll` 现有 16 个 DLL 输出行为，不引入循环依赖） |

### 1.4 边界收敛说明（本专项不整体迁出 `VariateManager`）

经核查，`VariateManager`、`FuncLangValue.Execution.cs`（与 `FuncLangValue.cs` 为同 `partial class` 且含 `virtual Run` 子类重写）、`SuperProxy`（`IRuntimeVisitor<TResult>.VisitSuperProxy` 成员）、`ObjectPool*`（`IntLangValue` 等基础值类型直接依赖）、`AsyncGeneratorStateMachine`（`AsyncGeneratorLangValue` 直接持有）以及 `LegacyNodeExtensions`（仍被 `LangValueType.cs:109`、`AnyLangValue.cs:269`、`StandardLibraryLoader.cs:159` 在 Runtime 内部直接调用）与 `Old8Lang.Runtime` 及 `Old8Lang.Tests.Runtime`（架构守门禁止 `Tests.Runtime` 引用 `Old8Lang.Interpreter`）深度绑定。

因此本专项 M2 明确收口为：**清零 `Old8Lang.VirtualMachine` 与 `Old8Lang.Compiler` 对 `VariateManager`（及解释器 DAP）的全部直接引用**，同时顺手删除经全仓确认零引用的孤立文件（如 `ScopeLayer.cs`）。上述 Runtime 内部历史类型迁出留作后续独立架构重构专项，不在本专项冒进执行。

---

## 2. WASM 宿主模式（方案 A：VM 模式的 Web 分发形态）

### 2.1 分层架构与命名决定

本专项**保持 `Old8Lang.Playground.Core` 项目名与命名空间不变**（避免无收益波及解决方案、架构白名单、边界测试与文档），将其能力扩展为通用 Web/WASM VM 运行时宿主：

```text
浏览器页面 / Worker JS（apps/Old8Lang.Playground/wwwroot/{session.js,worker.js}）
        │  [JSExport] Task<string> RunAsync / RunBytecodeAsync / DispatchGuiEvent
        │  [JSImport] postOutput / postGuiFrame / scheduleTimer
        ▼
apps/Old8Lang.Playground（.NET Browser WASM 入口，无 WasmEnableThreads）
        │
        ▼
Old8Lang.Playground.Core（无 Interpreter / Official / GuiLib.Web.Local 引用）
        ├── SourceParser + BytecodeCompiler（源码运行入口）
        ├── BytecodeFile.ReadFrom + BytecodeReadOptions + ValidateStructure（.o8c 安全加载）
        ├── BytecodePreflight（全函数 + 全类/Mixin/扩展方法体 + Dependencies 从严预检）
        ├── CooperativeAsyncTaskScheduler（WASM 单线程协作任务调度器）
        ├── VirtualMachine.ExecuteAsync（可挂起真异步 VM 执行路径）
        └── PlaygroundModules（6+1 标准库 + Old8Lang.Modules.Gui + WasmWebGuiDesktop）
```

### 2.2 双入口执行与 `.o8c` 安全反序列化 / 预检加固

1. **双入口 API**：
   - `Task<PlaygroundResult> RunAsync(string source, string input, Action<string> onOutput, ...)`：源码运行。
   - `Task<PlaygroundResult> RunBytecodeAsync(ReadOnlyMemory<byte> o8cBytes, string input, Action<string> onOutput, ...)`：直接运行预编译 `.o8c`（本地编译命令对齐 `Docs/CLI_GUIDE.md`：`dotnet run --project apps/Old8Lang.App -- -compile scripts/app.old8 app.o8c`）。
2. **`.o8c` 反序列化硬上限与完整结构校验**：
   - 使用实际入口 `Old8Lang.Runtime/Bytecode/BytecodeFile.cs:228` 的 `BytecodeFile.ReadFrom(BinaryReader reader, BytecodeReadOptions? options = null)`。
   - `BytecodeReadOptions.BrowserStrict` 强制限制：文件总大小 ≤ 4 MB、常量池条目上限（如 65,536）、单字符串/字节块上限（1 MB）、嵌套集合反序列化递归深度上限（≤ 64，防 `StackOverflowException`）、函数/类/Mixin/扩展数量上限、单函数及总指令数上限（防 OOM DoS）。
   - 补全 `BytecodeFile.ValidateStructure()`：逐函数校验每条指令的 `OpCode` 已定义、常量池索引不越界、跳转与异常处理表目标索引在 `[0, Instructions.Count]` 合法范围、局部槽位索引在 `[0, LocalCount)`、函数引用索引在 `[0, Functions.Count)`，畸形文件统一转换为 `PlaygroundStatus.Rejected`（错误码 `INVALID_BYTECODE`），绝不崩溃 Worker。
3. **修复反序列化 `.o8c` 的 `BytecodePreflight` 绕过与失真**：
   - 现状中 `ClassMetadata.ReadFrom`、`MixinMetadata.ReadFrom`、`ExtensionMetadata.ReadFrom` 会构造新的 `FunctionMetadata` 实例，与 `BytecodeFile.Functions` 不再引用相等；且 `BytecodePreflight` 仅遍历 `bytecode.Functions` 并依赖 `ReferenceEqualityComparer`。
   - **修复方案**：
     - `BytecodePreflight.Scan(BytecodeFile bytecode)` 枚举并扫描 **`bytecode.Functions` ∪ 所有 `Classes`（`Methods` + `StaticMethods`）∪ `Mixins.Methods` ∪ `Extensions.Methods`** 全部方法体（按规范方法键/对象去重），杜绝恶意 `.o8c` 将 `LoadExtern`/`ImportNative`/`ThreadCreate`/禁用 `LoadModule` 藏匿于类/Mixin/扩展方法体绕过预检。
     - 消除跨表 `ReferenceEqualityComparer` 假设：在 `CollectGlobals` 与 `CollectTypeMetadata` 中改为基于 `(OwnerTypeName, MethodName, FunctionMetadata)` 显式映射关系（或反序列化阶段按函数表索引还原同一引用）。
     - 针对 `.o8c` 未序列化 `LocalVariableNames` 的情况，`ReceiverAnalysis` 对缺失名称的局部槽位保守置为 `ReceiverType.Unknown`，遵循宁严勿漏原则。
     - 新增 `BytecodeDependencyPreflight` 校验 `BytecodeFile.Dependencies`：所有外部模块依赖必须在 `PlaygroundModules.Names` 白名单内，拒绝未允许的标准库、相对文件模块导入与原生导入。

### 2.3 真异步 VM 执行路径与浏览器单线程异步模型

现状根因：
- `apps/Old8Lang.Playground` 为单线程 Browser WASM（未启用 `WasmEnableThreads`）。当前 `VirtualMachine.Execute()`、`ExecuteFrame()`、`ExecuteFrameLoop()` 与 `PlaygroundExports.Run()` 均为同步方法，`OpCode.Await` 与 `TaskLangValue.Await()` 使用同步阻塞 `.GetAwaiter().GetResult()` / `Task.Result`。在单线程 WASM 中，`SynchronizationContext` **无法**让同步 `.GetAwaiter().GetResult()` 挂起等待 JS `setTimeout`/Promise，必然抛出 `PlatformNotSupportedException: Cannot wait on monitors on this runtime`。

**真异步改造方案**：
1. **可挂起异步 VM 执行路径（`VirtualMachine.ExecuteAsync`）**：
   - 泛化 `Old8Lang.VirtualMachine/VM/VirtualMachine.Async.cs` 中已验证可行的 `ResumeAsyncGeneratorAsync` / `AsyncGeneratorStepOutcome.AwaitPending` 帧挂起状态机，新增 `Task ExecuteAsync(CancellationToken cancellationToken = default)` 与 `Task<object?> ExecuteFrameAsync(CallFrame frame, CancellationToken cancellationToken)`。
   - 当以异步模式运行（`IsAsyncExecutionMode == true`，Playground WASM 默认开启）时：
     - 绕过同步 JIT 委托快路径，走可中断字节码分派循环；
     - 遇到 `OpCode.Await` / `OpCode.AwaitUncancellable` 且目标 `Task` / `TaskLangValue` 尚未完成时，不调用 `.GetAwaiter().GetResult()`，而是保存当前帧 `IP`/操作数栈/局部变量并在 C# `async` 状态机中真实 `await task.WaitAsync(waitToken)`，将控制权归还 JS 事件循环；任务完成后恢复栈顶结果并继续执行后续指令；
     - 遇到异步生成器推进（`async for` / `NextAsync`）或生成器提前关闭/重置时，必须全程走真异步 `await ResumeAsyncGeneratorAsync(...)` 与新增的异步清理方法 `DisposePausedFrameResourcesAsync(...)`（使用 `await asyncEnumerator.DisposeAsync()`），**严禁**回落至 `VirtualMachine.Async.cs:43-45` 的同步 `ResumeAsyncGenerator(...)` 或 L496 起含 `.GetAwaiter().GetResult()` 的 `DisposePausedFrameResources(...)`；
     - 遇到原生宿主调用（如 M5 的 `Gui.Run`）通过 `NativeCallContext.RegisterPendingHostTask(Task)` 登记了挂起任务时，在原生调用返回后立即通过 `TryTakePendingHostTask(out var hostTask)` 取出并真实 `await hostTask`，再推进下一条指令。
   - 桌面端既有同步 `Execute()` 路径保持完全不变，零性能退化。
2. **单线程协作任务调度器（`IAsyncTaskScheduler`）**：
   - 抽象 `IAsyncTaskScheduler` 注入 `VirtualMachine`（桌面默认基于 `Task.Run` 线程池；WASM 使用 `CooperativeAsyncTaskScheduler`）。
   - 在 WASM 中，`StartAsyncFunctionTask`、`OpCode.NewTask`、`CallAsync` 等启动异步任务时，不调用 `Task.Run` 派生线程，而是直接运行异步函数的同步前导段直至首个未完成 `await`（或通过 `Task.Yield()` 投递到 JS 微任务队列），定时等待（`Delay` / `Task.Delay`）直接由 .NET Browser WASM 的 `Task.Delay`（底层桥接 JS `setTimeout`）驱动。
3. **`PlaygroundExports` 与 `worker.js` 异步化**：
   - `PlaygroundExports` 改为 `[JSExport] internal static Task<string> RunAsync(string source, string input)` 与 `[JSExport] internal static Task<string> RunBytecodeAsync(byte[] o8cBytes, string input)`。
   - `worker.js` 消息处理器改为 `async` 并在 `await program.RunAsync(...)` 期间保持事件循环畅通，使主线程可在脚本挂起等待期间继续向 Worker 发送事件（如 M5 的 GUI 交互与停止指令）。
4. **`BytecodePreflight` 契约保持与精确放开清单**：
   - **核实同步 `Result` 现状**：`master` 中 `ResultPrelude.cs:202-215` 已实现 `UsesResultCaptureAsync(tokens)` 按需过滤，`PlaygroundRunnerTests.SynchronousResult_IsNotRejectedAsAsync` 已有覆盖；M4 先实测确认 Integration 与 Chrome 回归通过，并清理 `changes/Todo.md:19` 失效记录。
   - **严格保留全函数从严扫描契约**：不改为入口可达性分析，保留未调用函数/类方法/Mixin/扩展内禁止使用不支持原语的断言。
   - **M4 放开的浏览器异步原语**：`async func` / `async` lambda、`await`、`Task.FromResult`、`Task.Delay` / `Delay`、`Task.WhenAll` / `Task.WhenAny`、`TaskCompletionSource`、`CaptureAsync` / `Result.CaptureAsync`，以及在完成上述真异步推进与 `DisposePausedFrameResourcesAsync` 改造并通过 `async for`（含提前 `break`/关闭）Chrome 验证后放开异步生成器（若该路径暂未闭环则保持异步生成器预检拒绝，绝不暴露同步阻塞崩溃）。
   - **继续在预检与运行期双重拒绝的阻塞/多线程原语**：`Thread.*`、`Spawn`、`Sleep`、`GetCurrentThreadId`、`Task.WaitAll` / `Task.WaitAny`、同步 `.Wait()` / 未完成任务同步 `.Result`、`ParallelMap`、阻塞通道/锁原语（`ChannelReceive`、`Mutex`、`Semaphore`、`Barrier`、`CountdownEvent`、`ReaderWriterLock`）及 `extern`/`native`。

### 2.4 体积与安全守门

- 继续执行 `_framework` 预压缩 Brotli ≤ 6,000,000 字节门禁（当前基线 5.77 MB，仅余 ~230 KB，因此 M1、M4、M5 每个里程碑均实测记录 Brotli 体积）。
- 维持源码 100 KB 上限、`.o8c` 4 MB 上限、输出 1M UTF-16 单元上限、非 GUI 交互脚本 30 秒超时与 `RECURSION_ERROR` 熔断重启机制。

---

## 3. Web GUI（路线 1：原生 HTML DOM 适配器）

### 3.1 分层与四程序集依赖设计

为兼顾 `PlaygroundBoundaryTests` 与 WASM 6 MB 体积门禁，将 Web GUI 与语言绑定拆分为三个职责单一的轻量程序集（桌面端原有 `Old8Lang.GuiLib` 与 `Old8Lang.GuiLib.Avalonia` 保持不变）：

| 程序集 | 项目引用 | 外部包 | 职责 | WASM 是否引入 |
|---|---|---|---|---|
| `Old8Lang.Modules.Gui`（M5 拆分） | `Old8Lang.Runtime`、`Old8Lang.Modules.Abstractions`、`libs/Old8Lang.GuiLib` | 零 | 承接原 `Old8Lang.Modules.Official/GuiBinding.cs` 的 `Gui` 静态类与模块描述；由 `OfficialModules` 与 `PlaygroundModules` 共同引用，确保两边绑定完全一致且不带入 `DatabaseLib`/`NetLib`/`ML`/`SerializationLib`；同步将 `"Old8Lang.Modules.Gui.dll"` 加入 `Old8Lang.Compiler/Persistence/PersistedIlCompiler.cs:115-135` 的 `requiredDlls` 列表，保证 `build-dll` 独立产物正常运行 | 是 |
| `libs/Old8Lang.GuiLib.Web`（M3） | `libs/Old8Lang.GuiLib` | 零 | 纯 `GuiWebProtocol v1` 消息模型（`System.Text.Json` 源生成，零反射膨胀）、`WebRenderHost : IGuiRenderHost`、内嵌前端渲染资源（`o8-gui-dom.js` + `o8-gui.css`）及 M5 的 `WasmWebGuiDesktop`；**零 `HttpListener`/服务端网络栈依赖** | 是 |
| `libs/Old8Lang.GuiLib.Web.Local`（M3） | `libs/Old8Lang.GuiLib`、`libs/Old8Lang.GuiLib.Web` | 零 | 形态 1A `LocalWebGuiDesktop : IGuiDesktop`（`TcpListener(IPAddress.Loopback, 0)` 回环 HTTP/1.1 + `WebSocket.CreateFromStream` + 浏览器启动）；仅由 `apps/Old8Lang.App` 与测试引用 | **否**（架构测试硬禁止） |

### 3.2 统一视图树 JSON 与事件协议（`GuiWebProtocol v1`）

#### 1. 服务端对账与单调唯一 `nodeId`
- `GuiViewValidator` 仅保证同级兄弟 `KeyId` 唯一而非全局唯一，且 `GuiChildReconciler` 要求 `KeyId` + 控件类型同时匹配。
- 因此由服务端 `WebRenderHost` 持有当前窗口的节点树表，每次 `Mount`/`Update` 在每层容器内直接调用 `GuiChildReconciler.MatchOldIndices(oldChildren, newChildren)` 进行对账：
  - 匹配成功 → 复用既有服务端单调递增 `nodeId`（如 `"n1"`、`"n2"`）及对应 `GuiButtonRunner` / 绑定引用；
  - 新建节点 → 分配全新全局单调 `nodeId`；
  - 未匹配的旧节点 → 立即移除事件路由并释放 `GuiButtonRunner`。
- 前端只按 `nodeId` + `kind` 复用 DOM，彻底避免跨子树 `KeyId` 冲突或跨类型就地复用。

#### 2. 全量 10 类 `GuiView` 语义对齐映射

| `GuiView` 类型 | 协议 `kind` | 关键属性 | 原生 HTML DOM 与语义规则 | 回传事件 |
|---|---|---|---|---|
| `TextGuiView` | `text` | `text`, `fontSize?` | `<span class="o8-text">`；样式设 `white-space: pre-wrap; word-break: break-word;` 保留换行与长文本折行；一律用 `textContent` 防 XSS | 无 |
| `ButtonGuiView` | `button` | `label`, `busy` | `<button class="o8-btn">`；`ButtonGuiView` 无 `disabled` 属性，由服务端 `GuiButtonRunner` 忽略异步动作期间的重入点击；仅当服务端在异步回调开始/结束发送 `{ type: "busy", windowId, nodeId, busy: true\|false }` 回执帧时切换按钮忙碌态，**禁止**前端单方面置 `disabled=true` 等 `update`（避免不修改 `GuiState` 的异步回调导致按钮永久卡死） | `{ type: "click", windowId, nodeId }` |
| `StackGuiView`（竖向） | `vstack` | `spacing?`, `children` | `<div class="o8-vstack">`（`display: flex; flex-direction: column; gap`）；与 `hstack` 严格区分 `kind`（对齐 `GuiChildReconciler.GetKind`），不可跨类型复用 | 无 |
| `StackGuiView`（横向） | `hstack` | `spacing?`, `children` | `<div class="o8-hstack">`（`display: flex; flex-direction: row; gap`） | 无 |
| `PaddingGuiView` | `padding` | `padding`, `child` | `<div class="o8-pad">`（`padding: Npx`） | 无 |
| `TextFieldGuiView` | `textField` | `value`, `placeholder?` | `<input type="text" class="o8-input">`；监听 `input` + `compositionstart`/`compositionend`（中文 IME 组合期间暂缓上报，结束时补发）；聚焦期间收到与本地值不同的外部 `update` 时先暂存 `pendingValue`，待 `blur` 后再对齐（对齐 `Avalonia/Controls/BasicNodes.cs:71-84`）并规避 RTT 回显跳光标 | `{ type: "change", windowId, nodeId, value: string }` |
| `CheckboxGuiView` | `checkbox` | `label`, `checked` | `<label class="o8-check"><input type="checkbox"><span class="o8-check-label"></span></label>` | `{ type: "change", windowId, nodeId, value: bool }` |
| `SelectGuiView` | `select` | `options`, `value` | `<select class="o8-select">`；当 `value` 不在 `options` 中时显式设 `selectedIndex = -1`（保持未选中且**不**回写修改状态）；仅当 `options` 数组内容实际变化时才重建 `<option>`，避免打断展开中的原生下拉框 | `{ type: "change", windowId, nodeId, value: string }` |
| `SliderGuiView` | `slider` | `min`, `max`, `value` | `<input type="range" class="o8-slider" step="any">`（必须设 `step="any"` 支持小数滑块如 `Slider(0, 1, 0.5)`）；越界 `value` 仅在前端做显示钳制，**禁止**因钳制向后端回写 `change` 修改状态 | `{ type: "change", windowId, nodeId, value: number }` |
| `ScrollGuiView` | `scroll` | `child` | `<div class="o8-scroll">`（`overflow: auto`；位于 `vstack` 内时默认 `max-height: 320px`，对齐 `BoundedHeightHost` 语义） | 无 |
| `TableGuiView` | `table` | `columns`, `rows` | `<div class="o8-table-wrap"><table class="o8-table"><thead>...<tbody>...</table></div>`（外包滚动容器；注明 v1 为中小数据量全量渲染，无虚拟化） | 无 |

#### 3. 双向消息帧
- **Host → Browser**：
  - `{ type: "mount", windowId, title, root }`
  - `{ type: "update", windowId, root }`
  - `{ type: "busy", windowId, nodeId, busy }`（按钮异步回调开始/结束状态回执）
  - `{ type: "close", windowId }`
  - `{ type: "error", windowId, message }`
- **Browser → Host**：
  - `{ type: "click", windowId, nodeId }`
  - `{ type: "change", windowId, nodeId, value }`
  - `{ type: "windowClosed", windowId }`

### 3.3 形态 1A：本机 Web 宿主（`LocalWebGuiDesktop`）

1. **传输层与端口分配（避开 `HttpListener` 端口 `0` 陷阱）**：
   - 使用 `TcpListener(IPAddress.Loopback, requestedPort)`（`requestedPort == 0` 时由操作系统原子分配空闲端口，杜绝 .NET `HttpListener` 不支持 `http://127.0.0.1:0/` 及 Windows URL ACL 权限问题），在之上实现最小 HTTP/1.1 静态页服务（`/`、`/o8-gui-dom.js`、`/o8-gui.css`）与标准 RFC 6455 握手升级 `WebSocket.CreateFromStream`（`/ws`）。
2. **安全模型**：
   - 启动时用 `RandomNumberGenerator.GetBytes(32)` 生成**会话级** 256-bit 随机 Token（非一次性，支持 `GET /` → `GET /ws` 与 `F5` 刷新），全部比对采用 `CryptographicOperations.FixedTimeEquals`。
   - 首次访问 `http://127.0.0.1:<port>/?token=<hex>` 校验通过后签发 `Set-Cookie: o8_gui_session=<token>; HttpOnly; SameSite=Strict; Path=/`，页面加载后立即执行 `history.replaceState(null, "", "/")` 抹去 URL 中的 Token。
   - 严格校验 HTTP `Host`（仅接受 `127.0.0.1:<port>` / `localhost:<port>`）与 WebSocket `Origin`（防 DNS 重绑定与 CSWSH）；HTTP 响应附加 `Content-Security-Policy: default-src 'self'; connect-src 'self' ws://127.0.0.1:<port> ws://localhost:<port>; script-src 'self'; style-src 'self'`；前端禁用 `innerHTML`（全量 `textContent` 防 XSS）；入站 WebSocket 单帧大小硬限制 ≤ 1 MB。
3. **刷新 vs 关闭与多标签策略**：
   - 不依赖不可靠的 `beforeunload` 发 WS 消息。当唯一活跃 WebSocket 断开时启动 **1.5 秒重连宽限期**：
     - 宽限期内新连接通过认证接入 → 重放所有活动窗口的最新 `mount` 快照（完整支持 `F5` 刷新）；
     - 宽限期超时仍无连接 → 视为用户关闭标签页，向 UI 线程投递关闭主 `GuiSession`。
   - 多标签冲突策略：新连接接管为唯一活跃连接，服务端以自定义关闭码 `4000`（"replaced by newer tab"）关闭旧连接并向新连接重放所有活动窗口快照。
4. **线程模型、首帧缓存、出站单写者与入站校验**：
   - `LocalWebGuiDesktop.Run(title, session)` 先在 UI 线程上准备快照缓存并执行 `session.Start()`：若首次渲染抛错，**禁止**打开浏览器，立即关闭 `TcpListener` 并原样抛出异常；首渲染成功后缓存该窗口 `mount` 快照、启动监听并按 `--no-open` 决定弹出浏览器或向 `stderr` 打印访问 URL（绝不写 `stdout` 污染脚本输出）。
   - 浏览器 WebSocket 建连后，按窗口打开顺序冲刷全部已缓存窗口的最新 `mount` 快照；多窗口在同一 WebSocket 上通过 `windowId` 以标签页/面板切换展示。
   - UI 线程运行 `BlockingCollection<Action>` 事件循环；`Post(Action)` 在桌面退出后按 `IGuiDesktop` 契约静默丢弃；出站消息经单写者 `Channel<string>` 串行调用 `WebSocket.SendAsync`，杜绝并发发送与阻塞 UI 线程。
   - 注册 `Console.CancelKeyPress` 将退出投递回 UI 线程，并在 `finally` 中严格退订事件防泄漏。
   - 入站 JSON 帧做严格类型/存在性/有限数校验（未知 `windowId`/`nodeId`、`Checkbox` 非布尔值、`Slider` 非有限数 `NaN`/`Infinity` 直接忽略并记录诊断，防止畸形帧击穿 `GuiSession`）。
5. **宿主装配与 CLI 时序（解决 `Program.cs` 先于 `.old8env` 加载的问题）**：
   - 后端装配留在 `apps/Old8Lang.App` 组合根（`Old8Lang.Hosting` 不引用 `AvaloniaGuiDesktop` 或 `LocalWebGuiDesktop`）。
   - 在 `apps/Old8Lang.App` 注册延迟解析的 `SwitchingGuiDesktop : IGuiDesktop` 包装器：在首次 `Gui.Run` 执行时按优先级解析最终桌面实例——**CLI 显式 `--gui <avalonia|web>` > 环境变量 `OLD8_GUI_BACKEND`（此时 `ProjectEnvironmentScope.Apply` 已加载 `.old8env` / `o8package.json`）> 默认 `avalonia`**。
   - 在 `Program.cs` 全局选项解析阶段统一剥离 `--gui`、`--gui-port`、`--no-open`（防止泄漏进 `scriptArgs`），对缺失取值、未知后端名或越界端口（非 `1..65535`）立即打印错误并返回退出码 `1`。

### 3.4 形态 1B：浏览器 WASM 宿主（`WasmWebGuiDesktop` + Playground 预览）

建立在 M4 真异步 `VirtualMachine.ExecuteAsync` 之上，保持 `Gui.Run` 语言侧同步签名与脚本顺序语义不变：

1. **托管异步生命周期扩展（`libs/Old8Lang.GuiLib`）**：
   - 新增 `IHostedGuiDesktop : IGuiDesktop`，定义 `Task RunHostedAsync(string title, GuiSession mainSession, CancellationToken cancellationToken)`。
   - 在 `GuiApplication` 新增 `Task RunHostedAsync(IHostedGuiDesktop desktop, string title, Func<GuiView> body, CancellationToken cancellationToken)`：复用与同步 `Run` 完全一致的 `Running` 表、`CreateSession`、`OnSessionClosed`、`finally { application.CloseAll(); Running.Remove(desktop); }` 与首错重抛逻辑，唯一区别是异步等待 `mainSession` 结束对应的 `TaskCompletionSource` 而非阻塞 OS 线程。
2. **语言绑定与 VM 挂起协作（`Old8Lang.Runtime/Runtime/NativeCallContext.cs` + `Old8Lang.Modules.Gui` + `Old8Lang.VirtualMachine`）**：
   - **严格保持 `GuiBinding.cs:136` 的 C# 签名 `public static void Run(object? title, object? body)` 不变**（不破坏语言侧签名与 IL 静态返回类型/`VoidLangValue` 语义）。
   - 在 `Old8Lang.Runtime/Runtime/NativeCallContext.cs` 增补宿主异步挂起槽位：
     - `public virtual bool SupportsAsyncHostSuspension => false;`
     - `public virtual CancellationToken HostCancellationToken => CancellationToken.None;`
     - `public virtual void RegisterPendingHostTask(Task task)`（默认在非异步执行上下文调用时抛出明确的 `GuiException` / `InvalidOperationException`，避免同步路径静默漏等）
     - `public virtual bool TryTakePendingHostTask(out Task? task)`
   - `Gui.Run` 检查 `GuiDesktopRegistry.GetRequired(context.StandardLibraries)`：
     - 若为普通同步 `IGuiDesktop`（Avalonia / `LocalWebGuiDesktop` / `HeadlessGuiDesktop`），照旧执行同步 `GuiApplication.Run(...)`；
     - 若为 `IHostedGuiDesktop`（浏览器 WASM），要求 `context.SupportsAsyncHostSuspension` 为真，调用 `context.RegisterPendingHostTask(GuiApplication.RunHostedAsync(hosted, windowTitle, () => InvokeBody("Gui.Run", bound), context.HostCancellationToken))` 后正常返回 `void`；`VirtualMachine.ExecuteFrameAsync` 在原生调用返回后立即通过 `TryTakePendingHostTask` 取出并真实 `await` 该 `Task`，挂起当前帧直至用户关闭 GUI 预览窗口、点击「停止」按钮或 GUI 抛出未处理错误。
   - **关键收益**：
     1. `GuiApplication.RunHostedAsync` 的 `finally { CloseAll(); }` 仅在会话真正结束时运行；
     2. `Gui.Run(...)` 之后的 Old8Lang 语句严格在 GUI 关闭后才继续执行，语义与桌面/1A 100% 一致；
     3. `PlaygroundRunner.ExecuteAsync` 与 `VirtualMachine.ExecuteAsync` 在整个 GUI 交互期间维持 `BatchingOutputWriter`、`ExecutionOutput`、`ExecutionInput`、`LangErrorRuntime.BeginHostScope()` 与 `NativeCallContext` 存活，按钮回调里的 `PrintLine` 和异常定位开箱即用；
     4. `worker.js` 不会在首帧挂载后提前发送 `done`，持续停留在 JS 事件循环中接收并派发主线程发来的交互事件。
3. **Worker 与主线程交互协议（`worker.js` + `session.js` + `o8-gui-dom.js`）**：
   - Worker → 主线程：新增 `{ type: "gui-frame", id, frame }`（承载 `GuiWebProtocol v1` 的 `mount`/`update`/`busy`/`close`/`error`）。
   - 主线程 → Worker：新增 `{ type: "gui-event", id, frame }`（`click`/`change`/`windowClosed`）与 `{ type: "gui-stop", id }`（点击 Playground「停止」按钮时优雅取消 `CancellationToken` 并关闭会话；若回调死循环超过 1 秒未响应再降级 `worker.terminate()`）。
   - `session.js` 状态机新增 `State.interactive`：收到当前运行的首条 `gui-frame`（`mount`）时从 `State.running` 切入 `State.interactive`，**暂停 30 秒 `runMilliseconds` 硬杀计时器**，并切出右侧「预览（GUI）」面板调用同一份 `o8-gui-dom.js` 渲染原生 DOM；会话结束收到 `done` 后恢复 `State.ready`。

---

## 4. 架构守门、项目数演进与测试矩阵

### 4.1 解决方案项目数与白名单演进

现有 `Old8Lang.slnx` 共 **39** 个项目（由 `ArchitectureProjectDependencyTests.cs:339` `Assert.Equal(39, solutionProjects.Length)` 硬守门）。每个新增项目的里程碑必须同步更新 `Old8Lang.slnx`、`ArchitectureProjectDependencyTests.cs`、`Docs/ARCHITECTURE.md` 与 `AGENTS.md`（若引用项目总数）：

| 里程碑 | 新增项目 | 累计项目数 | 关键守门变更 |
|---|---|---|---|
| **M1** | `libs/Old8Lang.Extern.Scripting` | **40** | `Runtime` 包断言禁用 Roslyn/`dnlib`/`Jint`/`pythonnet`；移除 `Playground.Core` → `Interpreter` 白名单；`Tests.Conformance` 允许引用 `Extern.Scripting` |
| **M2** | 无 | **40** | 新增源码静态扫描断言：`Old8Lang.VirtualMachine` 与 `Old8Lang.Compiler` 零 `VariateManager` 引用 |
| **M3** | `libs/Old8Lang.GuiLib.Web`、`libs/Old8Lang.GuiLib.Web.Local` | **42** | `GuiLib.Web` 仅引用 `GuiLib`；`GuiLib.Web.Local` 仅引用 `GuiLib` + `GuiLib.Web`；`Old8Lang.App` 与 `Tests.Libraries`/`Tests.Integration` 按边界登记 |
| **M4** | 无 | **42** | 维持 `PlaygroundBoundaryTests` 与 6 MB Brotli 门禁 |
| **M5** | `Old8Lang.Modules.Gui` | **43** | `Modules.Gui` 仅引用 `Runtime` + `Modules.Abstractions` + `GuiLib`；`OfficialModules` 与 `Playground.Core` 共同引用 `Modules.Gui`；`PersistedIlCompiler.CopyRequiredRuntimeDependencies` 新增 `"Old8Lang.Modules.Gui.dll"`；`Playground.Core` 引用 `GuiLib.Web`；更新 `PlaygroundBoundaryTests` 放行 `GuiLib`/`GuiLib.Web`/`Modules.Gui`，继续硬禁止 `GuiLib.Web.Local`/`GuiLib.Avalonia`/`Modules.Official`/`Compiler`/`Hosting`/`NetLib`/`DatabaseLib`/`MachineLearningLib`/`SerializationLib` |

### 4.2 测试落点边界（遵守 `TestProjects_MatchExactReferenceBoundaries`）

- **`Old8Lang.Tests.Libraries`**（禁止引用任何执行后端）：
  - `GuiWebProtocol v1` 序列化/反序列化、10 类控件输出、`WebRenderHost` 对账/`nodeId` 唯一性/按钮防重入与 `busy` 回执、`LocalWebGuiDesktop` 端口分配/Token/Host/Origin/重连宽限期/畸形帧防御等纯库级测试。
- **`Old8Lang.Tests.Integration`**（允许引用全后端、App 与 Playground.Core）：
  - M1 无 `InterpreterBackend` 隔离执行测试（6 个标准库模块 + 选择性导入 + 元组实例方法）；
  - M3 独立 Gui 测试夹具（覆盖 10 类控件、状态刷新、异步按钮、多窗口与错误收口，不裸放 `Docs/examples/`），验证 `LocalWebGuiDesktop` 在解释/IL/VM 三模式一致性、CLI `--gui`/`--gui-port`/`--no-open`/`OLD8_GUI_BACKEND` 参数校验与无头 Chrome 端到端交互；
  - M4 `.o8c` 畸形/恶意文件拒绝、跨类/Mixin/扩展预检、`RunBytecodeAsync` 与浏览器异步执行测试；
  - M5 Playground GUI 托管生命周期（含 `Gui.Run` 后置语句、回调 `PrintLine`、停止取消）与 Chrome 端到端测试。
- **`Old8Lang.Tests.Backends`**：
  - M2 `DapServer`（VM 与 Interpreter 双后端路由）、IL 持久化 `build-dll` 与 VM 异步帧挂起状态机测试。
