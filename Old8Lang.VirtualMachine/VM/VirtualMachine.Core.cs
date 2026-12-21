using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Dsl;
using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机 - 执行字节码指令
/// </summary>
public partial class VirtualMachine : IVirtualMachine
{
    private sealed class ThreadExecutionState
    {
        public readonly VmStack Stack = new();
        public readonly Stack<CallFrame> CallStack = new();
        public readonly Stack<ExceptionHandler> ExceptionHandlers = new();
    }

    // 主线程直接命中普通实例字段，跨线程按需落入字典（零 ThreadLocal<T> Finalizer 与槽位表泄漏）
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly ThreadExecutionState _ownerState = new();
    private ConcurrentDictionary<int, ThreadExecutionState>? _otherThreadStates;

    // 帧与小型局部变量槽位池：跨 VM 实例按线程静态复用（零 ThreadLocal<T> 分配与泄漏）
    private const int ThreadLocalLocalsBucketSize = 16;
    [ThreadStatic]
    private static Stack<CallFrame>? s_threadFramePool;
    [ThreadStatic]
    private static Stack<VmValue[]>? s_threadLocalsPool;

    // 线程安全的全局变量表：名字 -> 槽位。
    // 槽位解析结果会被指令缓存（见 GlobalSlot），热路径不再按名字查表。
    private readonly ConcurrentDictionary<string, GlobalSlot> _globals;
    private readonly GlobalTableState _globalsState;
    private readonly int _globalsOwnerId;
    private static int _nextGlobalsOwnerId;
    private readonly BytecodeFile _bytecodeFile;
    private readonly Dictionary<string, FunctionMetadata> _functionByName;
    private readonly Dictionary<string, ClassMetadata> _classByName;
    private readonly ConcurrentDictionary<ClassMetadata, ClassInstanceLayout> _classLayoutCache = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<(string ModuleName, string SymbolName), object> _moduleSymbolCache;

    private ThreadExecutionState GetThreadState()
    {
        int currentId = Environment.CurrentManagedThreadId;
        if (currentId == _ownerThreadId)
        {
            return _ownerState;
        }

        var map = _otherThreadStates;
        if (map == null)
        {
            var created = new ConcurrentDictionary<int, ThreadExecutionState>();
            map = Interlocked.CompareExchange(ref _otherThreadStates, created, null) ?? created;
        }

        return map.GetOrAdd(currentId, static _ => new ThreadExecutionState());
    }

    // 便捷属性，获取当前线程的栈
    private VmStack Stack => GetThreadState().Stack;
    private Stack<CallFrame> CallStack => GetThreadState().CallStack;
    private Stack<ExceptionHandler> ExceptionHandlers => GetThreadState().ExceptionHandlers;

    // Task 管理
    private readonly Dictionary<int, TaskLangValue> _tasks = new();

    // Generator 管理
    private readonly Dictionary<int, GeneratorState> _generators = new();
    private int _nextGeneratorId = 1;

    // AsyncGenerator 管理
    private readonly Dictionary<int, AsyncGeneratorState> _asyncGenerators = new();
    private int _nextAsyncGeneratorId = 1;

    // 模块系统
    private readonly ModuleRegistry _moduleRegistry;
    // 本文件顶层从其它模块导入的变量：导入名 -> (提供方模块名, 提供方符号名)。
    // 模块加载时据此把导入名绑定到提供方模块的共享单元，使导入方函数写入即写提供方存储（Todo 2456）。
    private readonly Dictionary<string, (string ModuleName, string SymbolName)> _importedGlobalAliases =
        new(StringComparer.Ordinal);
    // 本模块字节码里的导入原文 -> 规范模块身份（绝对路径或标准库名）。
    private readonly Dictionary<string, string> _moduleIdentityByRawName =
        new(StringComparer.Ordinal);
    private readonly ModuleLoader _moduleLoader;
    private readonly string? _baseDirectory;
    private readonly StandardLibraryCatalog _standardLibraries;
    private readonly DslPluginDirectory _dslPlugins;

    /// <summary>
    /// 此虚拟机执行模块导入时使用的标准库目录。
    /// </summary>
    public StandardLibraryCatalog StandardLibraries => _standardLibraries;

    /// <summary>
    /// 此虚拟机执行 DSL 原文块时使用的插件目录。
    /// </summary>
    public DslPluginDirectory DslPlugins => _dslPlugins;

    /// <summary>实例级输出流；设置后在 Execute/ExecuteFunction 期间绑定到 ExecutionOutput。</summary>
    public TextWriter? Output { get; set; }

    /// <remarks>
    /// 未提供模块目录时使用进程默认目录，这是 CLI 与既有测试的兼容路径；
    /// 嵌入式宿主应通过宿主组合根创建虚拟机，或显式传入目录。
    /// DSL 插件目录没有进程默认值：未显式传入时为空目录，求值 DSL 会报告插件缺失。
    /// </remarks>
    public VirtualMachine(
        BytecodeFile bytecodeFile,
        string? baseDirectory = null,
        StandardLibraryCatalog? standardLibraries = null,
        DslPluginDirectory? dslPlugins = null)
        : this(bytecodeFile, baseDirectory, null, null, 0, null, null, null, null,
            standardLibraries ?? StandardLibraryRegistry.DefaultCatalog,
            dslPlugins ?? DslPluginDirectory.Empty,
            initializeRuntimeMetadata: true)
    {
    }

    private VirtualMachine(
        BytecodeFile bytecodeFile,
        string? baseDirectory,
        ConcurrentDictionary<string, GlobalSlot>? sharedGlobals,
        GlobalTableState? sharedGlobalsState,
        int sharedGlobalsOwnerId,
        Dictionary<string, FunctionMetadata>? sharedFunctionByName,
        Dictionary<string, ClassMetadata>? sharedClassByName,
        ConcurrentDictionary<(string ModuleName, string SymbolName), object>? sharedModuleSymbolCache,
        ModuleRegistry? sharedModuleRegistry,
        StandardLibraryCatalog standardLibraries,
        DslPluginDirectory dslPlugins,
        bool initializeRuntimeMetadata)
    {
        _bytecodeFile = bytecodeFile ?? throw new ArgumentNullException(nameof(bytecodeFile));
        _baseDirectory = baseDirectory ?? Directory.GetCurrentDirectory();
        _standardLibraries = standardLibraries;
        _dslPlugins = dslPlugins ?? DslPluginDirectory.Empty;
        _moduleLoader = new ModuleLoader(_baseDirectory, _standardLibraries, _bytecodeFile.SourceFilePath);
        _globals = sharedGlobals ?? new ConcurrentDictionary<string, GlobalSlot>(StringComparer.Ordinal);
        _globalsState = sharedGlobalsState ?? new GlobalTableState();
        _globalsOwnerId = sharedGlobals != null
            ? sharedGlobalsOwnerId
            : Interlocked.Increment(ref _nextGlobalsOwnerId);
        _functionByName = sharedFunctionByName ?? new Dictionary<string, FunctionMetadata>(StringComparer.Ordinal);
        _classByName = sharedClassByName ?? new Dictionary<string, ClassMetadata>(StringComparer.Ordinal);
        _moduleSymbolCache = sharedModuleSymbolCache ?? new ConcurrentDictionary<(string ModuleName, string SymbolName), object>();
        _moduleRegistry = sharedModuleRegistry ?? new ModuleRegistry();

        // 初始化全局函数注册表
        GlobalFunctionInitializer.EnsureInitialized();

        // 初始化实例方法注册表
        InstanceMethodInitializer.EnsureInitialized();

        if (initializeRuntimeMetadata)
        {
            // 顶层变量声明不再预先在全局表里创建 null 槽位：先读后赋值必须与解释器一致，
            // 在读取点报运行期 NAME_ERROR（「名称 'x' 未定义」）。预置 null 槽位会把
            // 「从未赋值」伪装成合法空值（只有 `x <- null` 这类显式赋值才是合法 null）。
            // 槽位改为首次写入（StoreGlobal / SetGlobalValue）时按需创建；读取未登记的名字
            // 由 ResolveGlobalSlot / ResolveGlobalVmValue 统一抛 NameError。
            foreach (var function in _bytecodeFile.Functions)
            {
                _functionByName.TryAdd(function.Name, function);
            }

            foreach (var classMetadata in _bytecodeFile.Classes)
            {
                GetOrCreateGlobalSlot(classMetadata.Name).Value = classMetadata;
                _classByName.TryAdd(classMetadata.Name, classMetadata);

                foreach (var staticField in classMetadata.StaticFields)
                {
                    if (staticField.IsDefaultNull)
                    {
                        classMetadata.StaticFieldValues[staticField.Name] = null;
                    }
                    else if (staticField.DefaultValueIndex >= 0 && staticField.DefaultValueIndex < _bytecodeFile.ConstantPool.Count)
                    {
                        var defaultValue = _bytecodeFile.ConstantPool.GetConstant(staticField.DefaultValueIndex);
                        classMetadata.StaticFieldValues[staticField.Name] = defaultValue;
                    }
                    else
                    {
                        classMetadata.StaticFieldValues[staticField.Name] = null;
                    }
                }
            }

            RegisterExtensionMethods();
        }
    }

    private VirtualMachine CreateWorkerVirtualMachine()
    {
        // 在派生 worker 虚拟机之前开启全局槽位并发无撕裂保护，确保后续跨线程读写 VmValue 安全。
        _globalsState.IsConcurrent = true;
        return new VirtualMachine(
            _bytecodeFile,
            _baseDirectory,
            _globals,
            _globalsState,
            _globalsOwnerId,
            _functionByName,
            _classByName,
            _moduleSymbolCache,
            _moduleRegistry,
            _standardLibraries,
            _dslPlugins,
            initializeRuntimeMetadata: false);
    }

    private readonly Dictionary<(Type TargetType, string MethodName), BytecodeExtensionMethod> _vmExtensionMethods = new();

    // 用户类扩展：VM 里的用户类实例是 BytecodeObjectInstance，没有可解析的 .NET Type，
    // 因此按语言类名登记，调用时按实例 ClassName 沿继承链查找。
    private readonly Dictionary<(string ClassName, string MethodName), BytecodeExtensionMethod> _vmClassExtensionMethods = new();

    /// <summary>
    /// 注册扩展方法到虚拟机私有的扩展方法表
    /// </summary>
    /// <remarks>
    /// 这里**不能**再写入全局 <see cref="InstanceMethodRegistry"/>：
    /// <see cref="BytecodeExtensionMethod"/> 只实现了 VM 的执行入口（<c>ExecuteInVM</c>），
    /// 它的 <c>Execute</c>/<c>GenerateIl</c> 都会直接抛 <see cref="NotSupportedException"/>，
    /// 并且它不属于 <c>IsExtensionMethod</c>，会被重载解析当成"内置方法"优先命中。
    /// 一旦写入全局注册表，同进程后续的解释器 / IL 运行在声明同名扩展方法时就会解析到这个
    /// 只属于 VM 的包装器，把「带约束的泛型扩展」报成 INVALID_OPERATION_ERROR
    /// （BytecodeExtensionMethod 不支持解释模式）或 IL 编译失败。
    /// 虚拟机自身的调用统一走 <see cref="TryGetVmExtensionMethod"/> 查询本表。
    /// </remarks>
    private void RegisterExtensionMethods()
    {
        foreach (var extension in _bytecodeFile.Extensions)
        {
            // 解析目标类型
            var targetType = ResolveTargetType(extension.TargetTypeName);
            if (targetType == null && !_classByName.ContainsKey(extension.TargetTypeName))
            {
                // 如果无法解析类型，跳过此扩展方法
                continue;
            }

            // 为每个扩展方法创建包装器并登记到 VM 私有表
            foreach (var method in extension.Methods)
            {
                if (targetType == null)
                {
                    var classExtensionMethod = new BytecodeExtensionMethod(
                        typeof(BytecodeObjectInstance),
                        method,
                        this,
                        extension.TargetGenericParameters
                    );

                    foreach (var name in classExtensionMethod.Names)
                    {
                        _vmClassExtensionMethods[(extension.TargetTypeName, name)] = classExtensionMethod;
                    }

                    continue;
                }

                var extensionMethod = new BytecodeExtensionMethod(
                    targetType,
                    method,
                    this,
                    extension.TargetGenericParameters
                );

                foreach (var name in extensionMethod.Names)
                {
                    _vmExtensionMethods[(targetType, name)] = extensionMethod;
                }
            }
        }
    }

    private BytecodeExtensionMethod? TryGetVmClassExtensionMethod(BytecodeObjectInstance instance, string methodName)
    {
        if (_vmClassExtensionMethods.Count == 0)
        {
            return null;
        }

        var className = instance.ClassName;
        if (Old8Lang.Execution.UnionRuntime.TryGetUnionParts(instance, out var declarationName, out _, out _, out _) &&
            !string.IsNullOrWhiteSpace(declarationName))
        {
            className = declarationName;
        }
        for (var depth = 0; !string.IsNullOrEmpty(className) && depth < 64; depth++)
        {
            if (_vmClassExtensionMethods.TryGetValue((className, methodName), out var method))
            {
                return method;
            }

            if (!_classByName.TryGetValue(className, out var metadata))
            {
                return null;
            }

            className = metadata.BaseClassName;
        }

        return null;
    }

    private BytecodeExtensionMethod? TryGetVmExtensionMethod(Type objType, string methodName)
    {
        if (_vmExtensionMethods.Count == 0)
        {
            return null;
        }

        if (_vmExtensionMethods.TryGetValue((objType, methodName), out var direct))
        {
            return direct;
        }

        var equivalentType = VMTypeMapper.GetEquivalentLangType(objType);
        if (_vmExtensionMethods.TryGetValue((equivalentType, methodName), out var equivalent))
        {
            return equivalent;
        }

        foreach (var ((registeredType, registeredName), method) in _vmExtensionMethods)
        {
            if (registeredName == methodName &&
                (registeredType.IsAssignableFrom(objType) || registeredType.IsAssignableFrom(equivalentType)))
            {
                return method;
            }
        }

        return null;
    }

    /// <summary>
    /// 解析目标类型名称到 .NET Type
    /// </summary>
    private static Type? ResolveTargetType(string typeName)
    {
        // 内置类型映射到 Old8Lang 的包装类型
        return typeName.ToLower() switch
        {
            "string" => typeof(string),
            "int" => typeof(IntLangValue),
            "double" => typeof(DoubleLangValue),
            "bool" => typeof(BoolLangValue),
            "char" => typeof(CharLangValue),
            "byte" => typeof(byte),
            "short" => typeof(short),
            "decimal" => typeof(decimal),
            "object" => typeof(object),
            "list" => typeof(ListLangValue),
            "array" => typeof(ArrayLangValue),
            "dict" or "dictionary" => typeof(DictionaryLangValue),
            _ => Type.GetType(typeName) // 尝试通过完全限定名解析
        };
    }

    /// <summary>
    /// 执行字节码
    /// </summary>
    public void Execute()
    {
        using var outputScope = Output is null ? null : Old8Lang.Runtime.ExecutionOutput.PushOut(Output);
        // 模块初始化会创建临时 VirtualMachine 并在外层 VM 调用栈内执行，
        // 因此只需保存并恢复前一个上下文，不能在这里把外层 VM 清成 null。
        var previousVM = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        using var errorScope = Old8Lang.Error.Enhanced.LangErrorRuntime.BeginHostScope();
        using var nativeCallContextScope = Old8Lang.Runtime.NativeCallContext.Push(new VmNativeCallContext(this));

        try
        {
            // 从入口点开始执行
            if (_bytecodeFile.EntryPointIndex < 0 || _bytecodeFile.EntryPointIndex >= _bytecodeFile.Functions.Count)
            {
                throw new Exception("无效的入口点索引");
            }

            var entryFunction = _bytecodeFile.Functions[_bytecodeFile.EntryPointIndex];
            CallFunction(entryFunction, []);
        }
        finally
        {
            VMContext.CurrentVM = previousVM;
        }
    }

    /// <summary>
    /// 展开当前 VM 调用帧（外层到内层）供错误记录采集；
    /// 入口函数与空名帧不计入语言可见调用栈。
    /// </summary>
    private List<Old8Lang.Error.CallStackFrame> SnapshotActiveCallStack()
    {
        var frames = CallStack.ToArray();
        var result = new List<Old8Lang.Error.CallStackFrame>(frames.Length);
        for (var i = frames.Length - 1; i >= 0; i--)
        {
            var function = frames[i].Function;
            if (function.Name is "<main>" or "")
                continue;
            result.Add(new Old8Lang.Error.CallStackFrame(function.Name, function.DeclarationPosition)
            {
                IsAsync = function.IsAsync,
            });
        }

        return result;
    }

    /// <summary>
    /// 获取全局变量的值
    /// </summary>
    public object? GetGlobalVariable(string name)
    {
        return TryGetGlobalValue(name, out var value) ? value : null;
    }

    /// <summary>
    /// 获取所有全局变量
    /// </summary>
    public IEnumerable<KeyValuePair<string, object?>> GetAllGlobalVariables()
    {
        foreach (var pair in _globals)
        {
            yield return new KeyValuePair<string, object?>(pair.Key, pair.Value.Value);
        }
    }

    /// <summary>
    /// 枚举字节码文件里声明的接口元数据。
    /// </summary>
    public IEnumerable<InterfaceMetadata> GetInterfaces() => _bytecodeFile.Interfaces;

    /// <summary>
    /// 枚举字节码文件里声明的 mixin 元数据。
    /// </summary>
    public IEnumerable<MixinMetadata> GetMixins() => _bytecodeFile.Mixins;

    /// <summary>
    /// 按名字解析全局变量槽位（冷路径；热路径走指令上的 <see cref="Instruction.CachedGlobalSlot"/>）。
    /// </summary>
    private GlobalSlot GetOrCreateGlobalSlot(string name)
    {
        return _globals.GetOrAdd(
            name,
            static (_, state) => new GlobalSlot(state.OwnerId, state.TableState, VmValue.Null),
            (OwnerId: _globalsOwnerId, TableState: _globalsState));
    }

    /// <summary>
    /// 按名字读取类型化全局变量（零装箱）。
    /// </summary>
    private bool TryGetGlobalVmValue(string name, out VmValue value)
    {
        if (_globals.TryGetValue(name, out var slot))
        {
            value = slot.GetValue();
            return true;
        }

        value = VmValue.Null;
        return false;
    }

    /// <summary>
    /// 按名字写入类型化全局变量（零装箱）。
    /// </summary>
    private void SetGlobalVmValue(string name, VmValue value)
    {
        GetOrCreateGlobalSlot(name).SetValue(value);
    }

    /// <summary>
    /// 按名字读取全局变量（冷路径边界视图）。
    /// </summary>
    private bool TryGetGlobalValue(string name, out object? value)
    {
        if (_globals.TryGetValue(name, out var slot))
        {
            value = slot.Value;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// 按名字写入全局变量（冷路径边界视图；热路径直接写缓存槽位）。
    /// </summary>
    private void SetGlobalValue(string name, object? value)
    {
        GetOrCreateGlobalSlot(name).SetValue(VmValue.FromObject(value));
    }

    /// <summary>
    /// 把当前全局表转成模块存储：普通名字复制当前值；本文件顶层从其它模块
    /// 导入的变量改为绑定提供方模块的共享单元，使模块函数对它的写入回落到提供方存储（Todo 2456）。
    /// </summary>
    private ModuleGlobals BuildModuleGlobals()
    {
        var table = new ModuleGlobals();
        foreach (var pair in _globals)
        {
            if (_importedGlobalAliases.Count != 0 &&
                _importedGlobalAliases.TryGetValue(pair.Key, out var alias))
            {
                var provider = _moduleRegistry.GetModule(alias.ModuleName);
                if (provider != null && provider.Globals.TryGetCell(alias.SymbolName, out var cell))
                {
                    table.BindCell(pair.Key, cell!);
                    continue;
                }
            }

            table.SetValue(pair.Key, pair.Value.Value);
        }

        return table;
    }

    /// <summary>
    /// 从常量池获取常量
    /// </summary>
    public object? GetConstant(int index)
    {
        if (index < 0 || index >= _bytecodeFile.ConstantPool.Count)
        {
            return null;
        }
        return _bytecodeFile.ConstantPool.GetConstant(index);
    }

    /// <summary>
    /// 从线程本地池租借 CallFrame（如池为空则新建），并用指定参数初始化
    /// </summary>
    private static CallFrame RentCallFrame(FunctionMetadata function, VmValue[] locals, int localCount, bool usesPooledLocals)
    {
        var pool = s_threadFramePool;
        if (pool is { Count: > 0 })
        {
            var frame = pool.Pop();
            frame.ReinitializeFromPool(function, locals, localCount, usesPooledLocals);
            return frame;
        }

        return new CallFrame(function, locals, localCount, usesPooledLocals);
    }

    /// <summary>
    /// 将 CallFrame 归还到线程本地池（上限 32 个，超出则丢弃）
    /// </summary>
    private static void ReturnCallFrame(CallFrame frame)
    {
        frame.ClearForPool();
        var pool = s_threadFramePool ??= new Stack<CallFrame>(32);
        if (pool.Count < 32)
        {
            pool.Push(frame);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static VmValue[] RentLocalsBuffer(int localCount)
    {
        if (localCount <= 0)
        {
            return Array.Empty<VmValue>();
        }

        if (localCount <= ThreadLocalLocalsBucketSize)
        {
            var pool = s_threadLocalsPool;
            if (pool is { Count: > 0 })
            {
                return pool.Pop();
            }

            return new VmValue[ThreadLocalLocalsBucketSize];
        }

        var buffer = ArrayPool<VmValue>.Shared.Rent(localCount);
        Array.Clear(buffer, 0, localCount);
        return buffer;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReturnLocalsBuffer(CallFrame frame)
    {
        if (!frame.UsesPooledLocals || frame.LocalCount <= 0)
        {
            return;
        }

        Array.Clear(frame.Locals, 0, frame.LocalCount);
        if (frame.Locals.Length == ThreadLocalLocalsBucketSize)
        {
            var pool = s_threadLocalsPool ??= new Stack<VmValue[]>(32);
            if (pool.Count < 32)
            {
                pool.Push(frame.Locals);
            }
            return;
        }

        ArrayPool<VmValue>.Shared.Return(frame.Locals, clearArray: false);
    }

    private void ExecuteFrameLoop(CallFrame frame, VmStack? cachedStack = null)
    {
        var function = frame.Function;
        var instructionArray = function.GetInstructionArray();
        var instructionCount = instructionArray.Length;
        // 求值栈是 ThreadLocal 属性，逐指令访问要走一次线程本地查找。
        // 同一次 ExecuteFrameLoop 内当前线程与常量池不会变化，把它们提到循环外，
        // 同时将 try/catch 外提到热 while 循环之外、使用 Instruction[] 与局部寄存器 ip，
        // 让 RyuJIT 在热循环内保持寄存器分配并消除逐指令的堆字段写入与 List 索引器开销。
        var stack = cachedStack ?? Stack;
        var locals = frame.Locals;
        var definingFile = frame.DefiningFile ?? ResolveFunctionBytecodeFile(function, frame.ConstantPool);
        var constantPool = frame.ConstantPool ?? definingFile.ConstantPool;
        var closureEnv = frame.ClosureEnvironment is { IsEmpty: false } env ? env : null;
        while (frame.IP < instructionCount)
        {
            int ip = frame.IP;
            try
            {
                while ((uint)ip < (uint)instructionCount)
                {
                    var instruction = instructionArray[ip++];

                    if (_toolingEnabled)
                    {
                        frame.IP = ip;
                        ProbeInstruction(instruction, frame);
                        ip = frame.IP;
                    }

                    // 极热指令内联分发：省掉 ExecuteInstruction 的一层 switch 与一次方法调用。
                    // 语义与各分派方法完全一致，未覆盖的指令仍走 ExecuteInstruction。
                    switch (instruction.OpCode)
                {
                    case OpCode.LoadConst:
                        stack.Push(constantPool.GetConstantValue(instruction.IntOperand));
                        continue;

                    case OpCode.LoadLocal:
                    {
                        var localValue = locals[instruction.IntOperand];
                        stack.Push(localValue.Kind == VmValueKind.UpValue ? localValue.AsUpValue.Value : localValue);
                        continue;
                    }

                    case OpCode.StoreLocal:
                    {
                        int localIndex = instruction.IntOperand;
                        var localValue = stack.Pop();
                        if (locals[localIndex].Kind == VmValueKind.UpValue)
                        {
                            locals[localIndex].AsUpValue.Value = localValue;
                        }
                        else
                        {
                            locals[localIndex] = localValue;
                        }

                        continue;
                    }

                    case OpCode.RefreshLocalBinding:
                    {
                        int localIndex = instruction.IntOperand;
                        if (locals[localIndex].Kind == VmValueKind.UpValue)
                        {
                            locals[localIndex] = VmValue.FromUpValue(new UpValueCell(locals[localIndex].AsUpValue.Value));
                        }

                        continue;
                    }

                    case OpCode.LoadGlobal:
                    {
                        var varName = (string)instruction.Operand!;
                        // 闭包环境优先：捕获了同名变量的帧必须读闭包里的值，不能走槽位缓存。
                        if (closureEnv != null)
                        {
                            int hint = instruction.CachedClosureSlotIndex;
                            if (hint >= 0 && closureEnv.TryGetLocalVmValueByHint(hint, varName, out var hintedVal))
                            {
                                stack.Push(hintedVal);
                                continue;
                            }

                            if (closureEnv.TryGetLocalIndex(varName, out var foundIdx))
                            {
                                instruction.CachedClosureSlotIndex = foundIdx;
                                stack.Push(closureEnv.GetLocalVmValue(foundIdx));
                                continue;
                            }

                            stack.Push(ResolveGlobalVmValue(closureEnv, varName, instruction));
                            continue;
                        }

                        var slot = instruction.CachedGlobalSlot;
                        if (slot == null || slot.Owner != _globalsOwnerId)
                        {
                            if (!_globals.ContainsKey(varName) &&
                                TryResolveDefiningFileClass(frame, varName, out var localClass))
                            {
                                stack.PushObject(localClass);
                                continue;
                            }

                            slot = ResolveGlobalSlot(varName, instruction);
                            instruction.CachedGlobalSlot = slot;
                        }

                        stack.Push(slot.GetValue());
                        continue;
                    }

                    case OpCode.StoreGlobal:
                    {
                        var varName = (string)instruction.Operand!;
                        var globalValue = stack.Pop();
                        if (closureEnv == null)
                        {
                            var slot = instruction.CachedGlobalSlot;
                            if (slot == null || slot.Owner != _globalsOwnerId)
                            {
                                slot = GetOrCreateGlobalSlot(varName);
                                instruction.CachedGlobalSlot = slot;
                            }

                            slot.SetValue(globalValue);
                            // 本文件顶层重新赋值后，原先的模块导入别名不再成立
                            ClearImportedGlobalAlias(varName);
                            continue;
                        }

                        int hint = instruction.CachedClosureSlotIndex;
                        if (hint >= 0 && closureEnv.TrySetLocalVmValueByHint(hint, varName, globalValue))
                        {
                            continue;
                        }

                        if (closureEnv.TryGetLocalIndex(varName, out var foundIdx))
                        {
                            instruction.CachedClosureSlotIndex = foundIdx;
                            closureEnv.GetLocalCell(foundIdx).Value = globalValue;
                            continue;
                        }

                        // 被父级闭包捕获的名字写进共享单元；否则写全局表。
                        if (!closureEnv.TrySetVmValue(varName, globalValue))
                        {
                            SetGlobalVmValue(varName, globalValue);
                        }

                        continue;
                    }

                    case OpCode.LoadNull:
                        stack.PushNull();
                        continue;

                    case OpCode.LoadTrue:
                        stack.PushBool(true);
                        continue;

                    case OpCode.LoadFalse:
                        stack.PushBool(false);
                        continue;

                    case OpCode.Pop:
                        stack.PopDiscard();
                        continue;

                    case OpCode.Dup:
                        stack.Dup();
                        continue;

                    case OpCode.Add:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            long sum = (long)a.AsInt + b.AsInt;
                            stack.Push((int)sum == sum ? VmValue.FromInt((int)sum) : VmValue.FromLong(sum));
                        }
                        else
                        {
                            stack.Push(Add(a, b));
                        }
                        continue;
                    }

                    case OpCode.Sub:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.Push(Sub(a, b));
                        continue;
                    }

                    case OpCode.Mul:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.Push(Mul(a, b));
                        continue;
                    }

                    case OpCode.Mod:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.Push(Mod(a, b));
                        continue;
                    }

                    case OpCode.Div:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.Push(Div(a, b));
                        continue;
                    }

                    case OpCode.Neg:
                    {
                        var a = stack.Pop();
                        stack.Push(Neg(a));
                        continue;
                    }

                    case OpCode.IncLocal:
                    {
                        int localIdx = instruction.IntOperand;
                        var cur = locals[localIdx];
                        if (cur.Kind == VmValueKind.Int && cur.AsInt != int.MaxValue)
                        {
                            locals[localIdx] = VmValue.FromInt(cur.AsInt + 1);
                        }
                        else if (cur.Kind == VmValueKind.UpValue)
                        {
                            var uv = cur.AsUpValue;
                            var uvVal = uv.Value;
                            uv.Value = uvVal.Kind == VmValueKind.Int && uvVal.AsInt != int.MaxValue
                                ? VmValue.FromInt(uvVal.AsInt + 1)
                                : Add(uvVal, VmValue.FromInt(1));
                        }
                        else
                        {
                            locals[localIdx] = Add(cur, VmValue.FromInt(1));
                        }
                        continue;
                    }

                    case OpCode.DecLocal:
                    {
                        int localIdx = instruction.IntOperand;
                        var cur = locals[localIdx];
                        if (cur.Kind == VmValueKind.Int && cur.AsInt != int.MinValue)
                        {
                            locals[localIdx] = VmValue.FromInt(cur.AsInt - 1);
                        }
                        else if (cur.Kind == VmValueKind.UpValue)
                        {
                            var uv = cur.AsUpValue;
                            var uvVal = uv.Value;
                            uv.Value = uvVal.Kind == VmValueKind.Int && uvVal.AsInt != int.MinValue
                                ? VmValue.FromInt(uvVal.AsInt - 1)
                                : Sub(uvVal, VmValue.FromInt(1));
                        }
                        else
                        {
                            locals[localIdx] = Sub(cur, VmValue.FromInt(1));
                        }
                        continue;
                    }

                    case OpCode.AddLocalConst:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var lv = locals[(packed >> 16) & 0xFFFF];
                        if (lv.Kind == VmValueKind.UpValue) lv = lv.AsUpValue.Value;
                        var cv = constantPool.GetConstantValue(packed & 0xFFFF);
                        stack.Push(Add(lv, cv));
                        continue;
                    }

                    case OpCode.SubLocalConst:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var lv = locals[(packed >> 16) & 0xFFFF];
                        if (lv.Kind == VmValueKind.UpValue) lv = lv.AsUpValue.Value;
                        var cv = constantPool.GetConstantValue(packed & 0xFFFF);
                        stack.Push(Sub(lv, cv));
                        continue;
                    }

                    case OpCode.AddLocals:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var la = locals[(packed >> 16) & 0xFFFF];
                        if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                        var lb = locals[packed & 0xFFFF];
                        if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                        stack.Push(Add(la, lb));
                        continue;
                    }

                    case OpCode.SubLocals:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var la = locals[(packed >> 16) & 0xFFFF];
                        if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                        var lb = locals[packed & 0xFFFF];
                        if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                        stack.Push(Sub(la, lb));
                        continue;
                    }

                    case OpCode.MulLocals:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var la = locals[(packed >> 16) & 0xFFFF];
                        if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                        var lb = locals[packed & 0xFFFF];
                        if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                        stack.Push(Mul(la, lb));
                        continue;
                    }

                    case OpCode.LoadLocalAddStore:
                    {
                        int packed = instruction.IntOperand;
                        int dst = (packed >> 16) & 0xFFFF;
                        int src = packed & 0xFFFF;
                        var dstVal = locals[dst];
                        var srcVal = locals[src];
                        if (dstVal.Kind == VmValueKind.Int && srcVal.Kind == VmValueKind.Int)
                        {
                            long sum = (long)dstVal.AsInt + srcVal.AsInt;
                            locals[dst] = (int)sum == sum ? VmValue.FromInt((int)sum) : VmValue.FromLong(sum);
                            continue;
                        }
                        if (srcVal.Kind == VmValueKind.UpValue) srcVal = srcVal.AsUpValue.Value;
                        if (dstVal.Kind == VmValueKind.UpValue)
                        {
                            dstVal.AsUpValue.Value = Add(dstVal.AsUpValue.Value, srcVal);
                        }
                        else
                        {
                            locals[dst] = Add(dstVal, srcVal);
                        }
                        continue;
                    }

                    case OpCode.AddLocalConstStore:
                    {
                        int packed = instruction.IntOperand;
                        int dst = (packed >> 16) & 0xFFFF;
                        var cv = constantPool.GetConstantValue(packed & 0xFFFF);
                        var dstVal = locals[dst];
                        if (dstVal.Kind == VmValueKind.Int && cv.Kind == VmValueKind.Int)
                        {
                            long sum = (long)dstVal.AsInt + cv.AsInt;
                            locals[dst] = (int)sum == sum ? VmValue.FromInt((int)sum) : VmValue.FromLong(sum);
                            continue;
                        }
                        if (dstVal.Kind == VmValueKind.UpValue)
                        {
                            dstVal.AsUpValue.Value = Add(dstVal.AsUpValue.Value, cv);
                        }
                        else
                        {
                            locals[dst] = Add(dstVal, cv);
                        }
                        continue;
                    }

                    case OpCode.BranchIfNotEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt != b.AsInt) ip = instruction.IntOperand;
                        }
                        else if (!Equals(a, b))
                        {
                            ip = instruction.IntOperand;
                        }
                        continue;
                    }

                    case OpCode.BranchIfEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt == b.AsInt) ip = instruction.IntOperand;
                        }
                        else if (Equals(a, b))
                        {
                            ip = instruction.IntOperand;
                        }
                        continue;
                    }

                    case OpCode.BranchIfGreaterEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt >= b.AsInt) ip = instruction.IntOperand;
                        }
                        else if (!Less(a, b))
                        {
                            ip = instruction.IntOperand;
                        }
                        continue;
                    }

                    case OpCode.BranchIfGreater:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt > b.AsInt) ip = instruction.IntOperand;
                        }
                        else if (!LessEqual(a, b))
                        {
                            ip = instruction.IntOperand;
                        }
                        continue;
                    }

                    case OpCode.BranchIfLessEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt <= b.AsInt) ip = instruction.IntOperand;
                        }
                        else if (!Greater(a, b))
                        {
                            ip = instruction.IntOperand;
                        }
                        continue;
                    }

                    case OpCode.BranchIfLess:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt < b.AsInt) ip = instruction.IntOperand;
                        }
                        else if (!GreaterEqual(a, b))
                        {
                            ip = instruction.IntOperand;
                        }
                        continue;
                    }

                    case OpCode.Equal:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(Equals(a, b));
                        continue;
                    }

                    case OpCode.NotEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(!Equals(a, b));
                        continue;
                    }

                    case OpCode.Less:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(Less(a, b));
                        continue;
                    }

                    case OpCode.LessEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(LessEqual(a, b));
                        continue;
                    }

                    case OpCode.Greater:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(Greater(a, b));
                        continue;
                    }

                    case OpCode.GreaterEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(GreaterEqual(a, b));
                        continue;
                    }

                    case OpCode.Jump:
                    {
                        int jumpTarget = instruction.IntOperand;
                        // break/continue 被编译成 Jump：跳出 try/catch 区域前必须派发同级 finally
                        if (function.ExceptionTable.Count > 0 && (uint)(ip - 1) < (uint)instructionCount)
                        {
                            var finallyCache = GetJumpFinallyUnwindCache(function, instruction, ip - 1);
                            if (finallyCache.Entries.Length > 0 && JumpLeavesFinallyRegion(finallyCache, jumpTarget))
                            {
                                frame.IP = ip;
                                var outcome = ExecuteFinallysForJump(
                                    frame, function, finallyCache, ref jumpTarget, out var pending);
                                if (outcome == JumpUnwindOutcome.Return)
                                {
                                    if (pending.HasValue)
                                    {
                                        stack.Push(pending.Value);
                                    }

                                    frame.LeftReturnValue = pending.HasValue;
                                    frame.IP = instructionCount;
                                    ip = frame.IP;
                                    continue;
                                }

                                if (outcome == JumpUnwindOutcome.Transferred)
                                {
                                    // finally 内的 throw 已被本帧 catch 捕获，frame.IP 已指向 catch 块
                                    ip = frame.IP;
                                    continue;
                                }
                            }
                        }

                        ip = jumpTarget;
                        continue;
                    }

                    case OpCode.JumpIfFalse:
                    {
                        if (!ToBool(stack.Pop()))
                        {
                            ip = instruction.IntOperand;
                        }

                        continue;
                    }

                    case OpCode.JumpIfFalseStrict:
                    {
                        // if / elif 等语言级条件：非布尔值抛 TYPE_ERROR
                        if (!ToStrictConditionBool(stack.Pop(), GetPosition(instruction)))
                        {
                            ip = instruction.IntOperand;
                        }

                        continue;
                    }

                    case OpCode.JumpIfTrue:
                    {
                        if (ToBool(stack.Pop()))
                        {
                            ip = instruction.IntOperand;
                        }

                        continue;
                    }

                    case OpCode.Throw:
                    {
                        frame.IP = ip;
                        var exceptionValue = stack.Pop();
                        NoteThrowPosition(exceptionValue, instruction);
                        MaybePauseOnException(exceptionValue, frame, instruction);
                        if (TryHandleExceptionInline(exceptionValue, frame, function))
                        {
                            // 已交给本帧 catch，探测阶段执行过的 finally 不再由慢路径消费
                            frame.InlineExecutedFinallyStarts = null;
                            ip = frame.IP;
                            continue;
                        }

                        throw new VmException(exceptionValue.ToObject());
                    }

                    case OpCode.Return:
                    {
                        // 返回值已在栈上；声明了非 void 返回类型时走预解析的快速类型检查。
                        if (function.TryGetFastReturnTypeKind(out var retKind))
                        {
                            var returnValue = stack.Count > 0 ? stack.Peek() : VmValue.Null;
                            bool matched = retKind != FunctionMetadata.FastParameterTypeKind.Other &&
                                           FastTypeMatches(retKind, returnValue);
                            if (!matched && !CheckTypeMatchInContext(function.ReturnType, returnValue,
                                    instruction.SourceFile, definingFile))
                            {
                                var actualType = GetValueTypeName(returnValue);
                                throw new TypeError(
                                    GetPosition(instruction),
                                    function.ReturnType,
                                    actualType,
                                    $"函数 '{function.Name}' 返回值类型不匹配"
                                );
                            }
                        }

                        // 热路径不逐指令回写 frame.IP，异常表仍按 ip 定位，先同步再展开 finally。
                        // 待返回值先弹出由 pending 携带：finally 内 return/throw 不会把值残留在共享栈上。
                        frame.IP = ip;
                        var pending = new PendingReturnState { HasValue = true, Value = stack.Pop() };
                        if (function.ExceptionTable.Count > 0 &&
                            !ExecuteFinallyBlocksForReturn(frame, function, ref pending))
                        {
                            // finally 内 throw 已被本帧 catch 捕获，继续在 catch 处执行
                            ip = frame.IP;
                            continue;
                        }

                        if (pending.HasValue)
                        {
                            stack.Push(pending.Value);
                        }

                        frame.LeftReturnValue = pending.HasValue;
                        frame.IP = instructionCount;
                        return;
                    }

                    case OpCode.ReturnVoid:
                    {
                        frame.IP = ip;
                        var pending = new PendingReturnState { HasValue = false, Value = VmValue.Null };
                        if (function.ExceptionTable.Count > 0 &&
                            !ExecuteFinallyBlocksForReturn(frame, function, ref pending))
                        {
                            ip = frame.IP;
                            continue;
                        }

                        if (pending.HasValue)
                        {
                            stack.Push(pending.Value);
                        }

                        frame.LeftReturnValue = pending.HasValue;
                        frame.IP = instructionCount;
                        return;
                    }

                    case OpCode.LoadThis:
                    {
                        // lambda 的 Arguments[0] 是第一个形参；实例必须先查捕获环境。
                        if (frame.ClosureEnvironment is { } thisEnv &&
                            thisEnv.TryGetVmValue("this", out var capturedThisValue) &&
                            !capturedThisValue.IsNull)
                        {
                            stack.Push(capturedThisValue);
                            continue;
                        }

                        if (frame.Arguments is { Length: > 0 } argsArr && argsArr[0] != null)
                        {
                            stack.PushObject(argsArr[0]);
                            continue;
                        }
                        if (locals.Length > 0)
                        {
                            var thisVal = locals[0];
                            if (thisVal.Kind == VmValueKind.UpValue) thisVal = thisVal.AsUpValue.Value;
                            if (!thisVal.IsNull)
                            {
                                stack.Push(thisVal);
                                continue;
                            }
                        }
                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.GetField:
                    {
                        if (instruction.InlineCache is FieldAccessInlineCache fieldCache &&
                            stack.Count > 0 &&
                            stack.Peek().Kind == VmValueKind.Object &&
                            stack.Peek().ObjectRef is BytecodeObjectInstance bObj &&
                            bObj.Metadata is { } bMeta)
                        {
                            var entry = fieldCache.Lookup(bMeta, _globalsOwnerId);
                            if (entry is { IsStatic: false, Access: AccessModifier.Public })
                            {
                                if (entry.SlotIndex >= 0 && bObj.SlotCount > 0 && !bObj.HasFieldsDictionary)
                                {
                                    stack.PopDiscard();
                                    stack.Push(bObj.GetSlotUnchecked(entry.SlotIndex));
                                    continue;
                                }

                                string fieldName = (string)instruction.Operand!;
                                if (bObj.TryGetFieldVmValue(fieldName, out var fieldVal))
                                {
                                    stack.PopDiscard();
                                    stack.Push(fieldVal);
                                    continue;
                                }
                            }
                        }

                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.SetField:
                    {
                        if (instruction.InlineCache is FieldAccessInlineCache setFieldCache &&
                            stack.Count >= 2 &&
                            stack.PeekAt(1).Kind == VmValueKind.Object &&
                            stack.PeekAt(1).ObjectRef is BytecodeObjectInstance sbObj &&
                            sbObj.Metadata is { } sbMeta)
                        {
                            var entry = setFieldCache.Lookup(sbMeta, _globalsOwnerId);
                            if (entry is { IsStatic: false, Access: AccessModifier.Public } &&
                                entry.FastTypeKind != FunctionMetadata.FastParameterTypeKind.Other)
                            {
                                var valToSet = stack.Peek();
                                if (entry.FastTypeKind == FunctionMetadata.FastParameterTypeKind.None ||
                                    FastTypeMatches(entry.FastTypeKind, valToSet))
                                {
                                    if (entry.SlotIndex >= 0 && sbObj.SlotCount > 0)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        if (!sbObj.HasFieldsDictionary)
                                        {
                                            sbObj.SetSlotUnchecked(entry.SlotIndex, valToSet);
                                        }
                                        else
                                        {
                                            sbObj.SetFieldSlotValue(entry.SlotIndex, (string)instruction.Operand!, valToSet);
                                        }
                                        continue;
                                    }

                                    string fieldName = (string)instruction.Operand!;
                                    if (sbObj.TrySetFieldVmValue(fieldName, valToSet))
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        continue;
                                    }
                                }
                            }
                        }

                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.IsType:
                    {
                        var targetTypeName = (string)instruction.Operand!;
                        var valToCheck = stack.Pop();
                        stack.PushBool(CheckTypeMatchInContext(targetTypeName, valToCheck,
                            instruction.SourceFile, definingFile));
                        continue;
                    }

                    case OpCode.NewObject:
                    {
                        if (instruction.InlineCache is NewObjectInlineCache newObjCache &&
                            newObjCache.OwnerId == _globalsOwnerId)
                        {
                            var createdInstance = AllocateObjectInstanceFromLayout(newObjCache.Class, newObjCache.Layout);
                            frame.BeginObjectInitialization(ip - 1, createdInstance);
                            stack.PushRef(createdInstance);
                            continue;
                        }

                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.MakeClosure:
                    {
                        if (instruction.InlineCache is MakeClosureTemplateCache template &&
                            template.OwnerId == _globalsOwnerId)
                        {
                            var captureOperands = template.LocalCaptureOperands;
                            ClosureEnvironment cachedClosureEnv;
                            if (captureOperands.Length == 0)
                            {
                                cachedClosureEnv = frame.ClosureEnvironment == null
                                    ? ClosureEnvironment.Empty
                                    : new ClosureEnvironment([], [], null, frame.ClosureEnvironment);
                            }
                            else if (captureOperands.Length == 1)
                            {
                                var singleCell = UpValueCell.Box(ref locals[captureOperands[0]]);
                                cachedClosureEnv = new ClosureEnvironment(
                                    template.LocalCapturedNames,
                                    singleCell,
                                    frame.ClosureEnvironment);
                            }
                            else
                            {
                                var cells = new UpValueCell[captureOperands.Length];
                                for (int i = 0; i < captureOperands.Length; i++)
                                {
                                    cells[i] = UpValueCell.Box(ref locals[captureOperands[i]]);
                                }

                                cachedClosureEnv = new ClosureEnvironment(
                                    template.LocalCapturedNames,
                                    cells,
                                    template.FrozenIndex,
                                    frame.ClosureEnvironment);
                            }

                            stack.PushRef(new ClosureValue(template.Function, cachedClosureEnv, constantPool));
                            continue;
                        }

                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        continue;
                    }

                    case OpCode.Call:
                    {
                        frame.IP = ip;
                        if (closureEnv == null &&
                            instruction.InlineCache is GlobalCallInlineCache callCache &&
                            callCache.OwnerId == _globalsOwnerId)
                        {
                            var targetVal = callCache.Slot.GetValue();
                            if (targetVal.Kind == VmValueKind.Object)
                            {
                                if (targetVal.ObjectRef is FunctionMetadata cachedFn &&
                                    !cachedFn.IsAsync &&
                                    !cachedFn.IsGenerator &&
                                    cachedFn.TryGetPositionalFastCallTypeKinds(callCache.ArgCount, out var fnKinds))
                                {
                                    TryInvokeResolvedFunctionPositionalFastFromStack(
                                        cachedFn, callCache.ArgCount, fnKinds, null, null, instruction,
                                        stack: stack);
                                    continue;
                                }

                                if (targetVal.ObjectRef is ClosureValue cachedCl &&
                                    !cachedCl.Function.IsAsync &&
                                    !cachedCl.Function.IsGenerator &&
                                    cachedCl.Function.TryGetPositionalFastCallTypeKinds(callCache.ArgCount, out var clKinds))
                                {
                                    TryInvokeResolvedFunctionPositionalFastFromStack(
                                        cachedCl.Function, callCache.ArgCount, clKinds,
                                        cachedCl.CapturedVariables, cachedCl.ConstantPool, instruction,
                                        stack: stack);
                                    continue;
                                }
                            }
                        }

                        if (closureEnv == null &&
                            instruction.InlineCache is ClassConstructorInlineCache ctorCache &&
                            ctorCache.OwnerId == _globalsOwnerId &&
                            ctorCache.Class.IsBusinessExceptionClass == false)
                        {
                            InvokeClassConstructorFastFromStack(ctorCache, instruction, stack);
                            continue;
                        }

                        ExecuteCallInstruction(instruction, frame);
                        ip = frame.IP;
                        continue;
                    }

                    case OpCode.CallDynamic:
                    {
                        frame.IP = ip;
                        int dynArgCount = instruction.IntOperand;
                        if (stack.Count > dynArgCount)
                        {
                            var peekFunc = stack.PeekAt(dynArgCount);
                            if (peekFunc.Kind == VmValueKind.Object)
                            {
                                if (peekFunc.ObjectRef is ClosureValue fastClosure &&
                                    !fastClosure.Function.IsGenerator &&
                                    !fastClosure.Function.IsAsync &&
                                    CanSkipNormalizeForPositionalCall(fastClosure.Function, dynArgCount))
                                {
                                    var funcMeta = fastClosure.Function;
                                    var fastLocals = RentLocalsBuffer(funcMeta.LocalCount);
                                    var fastFrame = RentCallFrame(funcMeta, fastLocals, funcMeta.LocalCount, usesPooledLocals: funcMeta.LocalCount > 0);
                                    var fastPool = ResolveConstantPool(funcMeta, fastClosure.ConstantPool);
                                    fastFrame.ClosureEnvironment = fastClosure.CapturedVariables;
                                    fastFrame.ConstantPool = fastPool;
                                    fastFrame.DefiningFile = ResolveFunctionBytecodeFile(funcMeta, fastPool);

                                    for (int i = dynArgCount - 1; i >= 0; i--)
                                    {
                                        var argVal = stack.Pop();
                                        if (i < funcMeta.LocalCount)
                                        {
                                            fastFrame.Locals[i] = argVal;
                                        }
                                    }

                                    stack.PopDiscard();
                                    ExecuteFrame(fastFrame, stack);
                                    continue;
                                }

                                if (peekFunc.ObjectRef is FunctionMetadata fastFunc &&
                                    !fastFunc.IsGenerator &&
                                    !fastFunc.IsAsync &&
                                    CanSkipNormalizeForPositionalCall(fastFunc, dynArgCount))
                                {
                                    var fastLocals = RentLocalsBuffer(fastFunc.LocalCount);
                                    var fastFrame = RentCallFrame(fastFunc, fastLocals, fastFunc.LocalCount, usesPooledLocals: fastFunc.LocalCount > 0);
                                    var fastPool = ResolveConstantPool(fastFunc, null);
                                    fastFrame.ConstantPool = fastPool;
                                    fastFrame.DefiningFile = ResolveFunctionBytecodeFile(fastFunc, fastPool);

                                    for (int i = dynArgCount - 1; i >= 0; i--)
                                    {
                                        var argVal = stack.Pop();
                                        if (i < fastFunc.LocalCount)
                                        {
                                            fastFrame.Locals[i] = argVal;
                                        }
                                    }

                                    stack.PopDiscard();
                                    ExecuteFrame(fastFrame, stack);
                                    continue;
                                }
                            }
                        }

                        ExecuteCallDynamicInstruction(instruction);
                        ip = frame.IP;
                        continue;
                    }

                    case OpCode.CallMethod:
                    {
                        frame.IP = ip;
                        if (instruction.Operand is object[] callOperands && callOperands.Length == 2)
                        {
                            int argCount = (int)callOperands[0];
                            if (stack.Count >= argCount)
                            {
                                var receiverVal = stack.PeekAt(argCount - 1);
                                if (receiverVal.Kind == VmValueKind.Object)
                                {
                                    var receiverObj = receiverVal.ObjectRef;
                                    if (receiverObj is BytecodeObjectInstance cachedObj &&
                                        instruction.InlineCache is MethodCallInlineCache methodCache &&
                                        cachedObj.Metadata is { } cachedClassMeta)
                                    {
                                        var cachedEntry = LookupMethodCallInlineCache(methodCache, cachedClassMeta);
                                        if (cachedEntry is { CanFastPositional: true } &&
                                            cachedEntry.ExpectedArgCount == argCount &&
                                            TryInvokeResolvedFunctionPositionalFastFromStack(
                                                cachedEntry.Method.Function,
                                                argCount,
                                                cachedEntry.FastParamKinds!,
                                                null,
                                                cachedEntry.ModuleConstantPool,
                                                instruction,
                                                skipReceiverTypeCheck: true,
                                                stack: stack,
                                                moduleGlobals: cachedEntry.DefiningModule?.Globals))
                                        {
                                            continue;
                                        }
                                    }
                                    else if (receiverObj is List<object?> listObj)
                                    {
                                        var mName = (string)callOperands[1];
                                        if (argCount == 2 && (mName == "Add" || mName == "add"))
                                        {
                                            var itemVal = stack.Pop();
                                            stack.PopDiscard();
                                            var item = itemVal.ToObject();
                                            // 与解释器 ListLangValue.Add 的锁语义保持一致：并发模式下
                                            // List<T> 的 _size 读改写在多线程 Add 时会丢失元素。
                                            if (_globalsState.IsConcurrent)
                                            {
                                                lock (listObj)
                                                {
                                                    listObj.Add(item);
                                                }
                                            }
                                            else
                                            {
                                                listObj.Add(item);
                                            }

                                            stack.Push(itemVal);
                                            continue;
                                        }

                                        if (argCount == 1 && (mName == "Count" || mName == "Length"))
                                        {
                                            stack.PopDiscard();
                                            stack.PushInt(listObj.Count);
                                            continue;
                                        }

                                        if (argCount == 1 && mName == "IsEmpty")
                                        {
                                            stack.PopDiscard();
                                            stack.PushBool(listObj.Count == 0);
                                            continue;
                                        }
                                    }
                                    else if (receiverObj is string strObj)
                                    {
                                        var mName = (string)callOperands[1];
                                        if (argCount == 1 && mName == "Length")
                                        {
                                            stack.PopDiscard();
                                            stack.PushInt(strObj.Length);
                                            continue;
                                        }
                                    }
                                    else if (receiverObj is Dictionary<object, object?> dictObj)
                                    {
                                        var mName = (string)callOperands[1];
                                        if (argCount == 1 && (mName == "Count" || mName == "Length"))
                                        {
                                            stack.PopDiscard();
                                            stack.PushInt(dictObj.Count);
                                            continue;
                                        }

                                        if (argCount == 2 && mName == "ContainsKey")
                                        {
                                            var keyObj = stack.PopObject();
                                            stack.PopDiscard();
                                            stack.PushBool(keyObj != null && dictObj.ContainsKey(keyObj));
                                            continue;
                                        }
                                    }
                                }
                            }
                        }

                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.GetIndex:
                    {
                        if (stack.Count >= 2)
                        {
                            var idxVal = stack.Peek();
                            var colVal = stack.PeekAt(1);
                            if (colVal.Kind == VmValueKind.Object)
                            {
                                var colObj = colVal.ObjectRef;
                                if (colObj is List<object?> list && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += list.Count;
                                    if ((uint)idx < (uint)list.Count)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PushObject(list[idx]);
                                        continue;
                                    }
                                }
                                else if (colObj is object?[] arr && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += arr.Length;
                                    if ((uint)idx < (uint)arr.Length)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PushObject(arr[idx]);
                                        continue;
                                    }
                                }
                                else if (colObj is Dictionary<object, object?> dict)
                                {
                                    var keyObj = idxVal.ToObject();
                                    if (keyObj != null && dict.TryGetValue(keyObj, out var dictVal))
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PushObject(dictVal);
                                        continue;
                                    }
                                }
                                else if (colObj is string str && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += str.Length;
                                    if ((uint)idx < (uint)str.Length)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PushChar(str[idx]);
                                        continue;
                                    }
                                }
                            }
                        }

                        frame.IP = ip;
                        ExecuteContainerOperation(instruction);
                        ip = frame.IP;
                        continue;
                    }

                    case OpCode.SetIndex:
                    {
                        if (stack.Count >= 3)
                        {
                            var valToSet = stack.Peek();
                            var idxVal = stack.PeekAt(1);
                            var colVal = stack.PeekAt(2);
                            if (colVal.Kind == VmValueKind.Object)
                            {
                                var colObj = colVal.ObjectRef;
                                if (colObj is List<object?> list && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += list.Count;
                                    if ((uint)idx < (uint)list.Count)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        var item = valToSet.ToObject();
                                        // 与 Add 快路径一致：并发模式下 List<T> 下标写入
                                        // 与扩容/清空交错会破坏内部数组。
                                        if (_globalsState.IsConcurrent)
                                        {
                                            lock (list)
                                            {
                                                list[idx] = item;
                                            }
                                        }
                                        else
                                        {
                                            list[idx] = item;
                                        }

                                        continue;
                                    }
                                }
                                else if (colObj is object?[] arr && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += arr.Length;
                                    if ((uint)idx < (uint)arr.Length)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        arr[idx] = valToSet.ToObject();
                                        continue;
                                    }
                                }
                                else if (colObj is Dictionary<object, object?> dict)
                                {
                                    var keyObj = idxVal.ToObject();
                                    if (keyObj != null)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        var item = valToSet.ToObject();
                                        if (_globalsState.IsConcurrent)
                                        {
                                            lock (dict)
                                            {
                                                dict[keyObj] = item;
                                            }
                                        }
                                        else
                                        {
                                            dict[keyObj] = item;
                                        }

                                        continue;
                                    }
                                }
                            }
                        }

                        frame.IP = ip;
                        ExecuteContainerOperation(instruction);
                        ip = frame.IP;
                        continue;
                    }

                    default:
                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }
                }

                frame.IP = ip;
            }
            catch (Exception ex)
            {
                if (frame.InlineFinallyExceptionIP is { } inlineExceptionIP)
                {
                    frame.InlineFinallyExceptionIP = null;
                    frame.IP = inlineExceptionIP;
                }
                else
                {
                    frame.IP = ip;
                }
                var instructionIndex = Math.Clamp(ip - 1, 0, instructionCount - 1);
                var instruction = instructionArray[instructionIndex];
                // 整数除/模零在 C# 侧是原生异常（无位置信息），换成语言错误并带上源码位置
                var replacedException = false;
                if (ex is DivideByZeroException)
                {
                    ex = new ZeroDivisionError(GetPosition(instruction));
                    replacedException = true;
                }

                // 异常发生时，先执行所有 defer 块
                if (frame.HasDeferredInstructions)
                {
                    ExecuteDefers(frame);
                }

                // 求值栈下溢：底层只会抛出 "Stack empty." 这类信息，完全不指向真实原因。
                // 典型成因是把没有返回值的调用当作值使用（例如 "r <- f()" 而 f 无返回值），
                // 此时调用没有向栈上压入任何值，后续消费该值的指令就会读到空栈。
                // 这里补上失败的指令与所在函数，便于定位。
                if (ex is InvalidOperationException { Message: "Stack empty." })
                {
                    throw new StateError(GetPosition(instruction),
                        $"求值栈为空：指令 {instruction.OpCode} 需要从栈上取值，但栈是空的" +
                        $"（所在函数 '{function.Name}'，指令位置 {instructionIndex}）。" +
                        "常见原因是把没有返回值的调用当作值使用（例如 `r <- f()` 而 f 没有 return），" +
                        "或某个表达式没有产出值，请检查该处调用是否有返回值。");
                }

                // 异常处理：查找异常表中匹配的处理器
                if (!HandleException(ex, frame, function))
                {
                    // 如果没有找到匹配的处理器，重新抛出异常
                    if (replacedException)
                    {
                        throw ex;
                    }
                    throw;
                }
            }
        }
    }

    private void ExecuteFrame(CallFrame frame, VmStack? cachedStack = null)
    {
        // 每个语言函数帧隔离处理器上下文：被调函数看不到调用方的活跃 catch 处理器，
        // 帧内压入的处理器在退出时回收；无活跃处理器时该作用域零分配。
        using var functionScope = LangErrorRuntime.BeginFunctionScope();
        var stack = cachedStack ?? Stack;
        var callStack = CallStack;
        // 根调用（本线程 VM 调用栈为空）注册惰性帧来源：错误记录构建调用栈时才展开当前帧栈，
        // 避免逐调用登记共享调用栈（热路径曾因此产生每帧约 300B 的分配）。
        using var rootFrameProvider = callStack.Count == 0
            ? Old8Exception.PushExternalFrameProvider(SnapshotActiveCallStack)
            : null;
        callStack.Push(frame);
        // 记录帧入口的求值栈深度：调用方在压入本次调用实参之前已存在的操作数位于该深度之下。
        // 异常被本帧 catch 捕获时按此截断，丢弃异常发生前压入的临时值（见 HandleException）。
        frame.OperandStackBase = stack.Count;
        frame.ErrorHandlerDepthBase = LangErrorRuntime.GetHandlerDepth();
        if (_toolingEnabled)
        {
            OnFrameEnter(frame);
        }
        var contractFunction = frame.Function;
        var hasContracts = contractFunction.Contract is not null || contractFunction.OwnerContract is not null;
        var completedNormally = false;
        try
        {
            if (hasContracts)
                RunFunctionEntryContracts(frame);
            bool executedCompiled = false;
            if (!_toolingEnabled && !_globalsState.IsConcurrent &&
                Environment.CurrentManagedThreadId == _ownerThreadId)
            {
                var instructionArray = frame.Function.GetInstructionArray();
                if (TryGetCompiledFunction(frame.Function, instructionArray, out var compiled))
                {
                    var compiledDefiningFile = frame.DefiningFile ??
                                               ResolveFunctionBytecodeFile(frame.Function, frame.ConstantPool);
                    var compiledConstantPool = frame.ConstantPool ?? compiledDefiningFile.ConstantPool;
                    bool hasValue = compiled!.Body(
                        compiled,
                        this,
                        frame.Locals,
                        frame.ClosureEnvironment,
                        compiledConstantPool,
                        compiledDefiningFile,
                        out var compiledReturnValue);
                    if (hasValue)
                    {
                        stack.Push(compiledReturnValue);
                    }

                    frame.LeftReturnValue = hasValue;
                    frame.IP = frame.Function.Instructions.Count;
                    executedCompiled = true;
                }
            }

            if (!executedCompiled)
            {
                ExecuteFrameLoop(frame, stack);
            }

            if (!frame.LeftReturnValue)
            {
                stack.PushRef(VoidLangValue.Instance);
            }

            completedNormally = true;
        }
        finally
        {
            frame.AbortAllObjectInitializations();
            try
            {
                if (frame.HasDeferredInstructions)
                {
                    ExecuteDefers(frame);
                }

                if (completedNormally && hasContracts)
                {
                    RunFunctionExitContracts(frame, stack);
                }
            }
            finally
            {
                LangErrorRuntime.TrimHandlers(frame.ErrorHandlerDepthBase);
                if (_toolingEnabled)
                {
                    OnFrameExit(frame);
                }
                callStack.Pop();
                ReturnLocalsBuffer(frame);
                ReturnCallFrame(frame);
            }
        }
    }

    /// <summary>
    /// 调用函数
    /// </summary>
    private void CallFunction(
        FunctionMetadata function,
        object?[] arguments,
        ConstantPool? constantPool = null,
        ModuleGlobals? moduleGlobals = null)
    {
        var processedArguments = NormalizeArguments(function, arguments, new SourcePosition());
        var locals = RentLocalsBuffer(function.LocalCount);

        var frame = RentCallFrame(function, locals, function.LocalCount, usesPooledLocals: function.LocalCount > 0);
        var resolvedPool = ResolveConstantPool(function, constantPool);
        frame.Arguments = processedArguments;
        frame.ConstantPool = resolvedPool;
        frame.DefiningFile = ResolveFunctionBytecodeFile(function, resolvedPool);
        if (moduleGlobals is not null)
            frame.ClosureEnvironment = AttachModuleGlobalsEnvironment(null, moduleGlobals);

        // 将参数复制到局部变量槽(前N个局部变量是参数)
        for (int i = 0; i < processedArguments.Length && i < function.LocalCount; i++)
        {
            frame.Locals[i] = VmValue.FromObject(processedArguments[i]);
        }

        ExecuteFrame(frame);
    }

    /// <summary>
    /// 公共方法：执行指定的函数（用于扩展方法等场景）
    /// </summary>
    public object? ExecuteFunction(FunctionMetadata function, object?[] arguments)
    {
        // 保存当前栈状态
        var stackSnapshot = Stack.Count;

        try
        {
            // 调用函数
            CallFunction(function, arguments);

            // 如果栈上有返回值，弹出并返回
            if (Stack.Count > stackSnapshot)
            {
                return Stack.PopObject();
            }

            return null;
        }
        catch
        {
            // 恢复栈状态
            while (Stack.Count > stackSnapshot)
            {
                Stack.PopDiscard();
            }
            throw;
        }
    }

    /// <summary>
    /// 把定义模块的全局存储挂到方法调用帧的闭包环境中：
    /// 局部捕获/形参与接收者字段沿用原有优先级，模块顶层变量按模块共享单元读取与写回。
    /// </summary>
    private static ClosureEnvironment? AttachModuleGlobalsEnvironment(
        ClosureEnvironment? existing,
        ModuleGlobals? moduleGlobals)
    {
        if (moduleGlobals is null)
            return existing;

        var moduleEnv = moduleGlobals.CreateFunctionEnvironment();
        if (existing is null || existing.IsEmpty)
            return moduleEnv;

        return existing.WithFallbackParent(moduleEnv);
    }

    private LoadedModule? FindLoadedModuleForFile(BytecodeFile? file)
    {
        if (file is null || ReferenceEquals(file, _bytecodeFile))
            return null;

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module is not null && ReferenceEquals(module.BytecodeFile, file))
                return module;
        }

        return null;
    }

    /// <summary>
    /// 调用闭包函数（带捕获变量）
    /// </summary>
    private void CallClosureFunction(FunctionMetadata function, object?[] arguments, ClosureEnvironment capturedVariables, ConstantPool? constantPool = null)
    {
        var processedArguments = NormalizeArguments(function, arguments, new SourcePosition());
        var locals = RentLocalsBuffer(function.LocalCount);

        var frame = RentCallFrame(function, locals, function.LocalCount, usesPooledLocals: function.LocalCount > 0);
        var resolvedPool = ResolveConstantPool(function, constantPool);
        frame.Arguments = processedArguments;
        frame.ClosureEnvironment = capturedVariables;
        frame.ConstantPool = resolvedPool;
        frame.DefiningFile = ResolveFunctionBytecodeFile(function, resolvedPool);

        // 将参数复制到局部变量槽(前N个局部变量是参数)
        for (int i = 0; i < processedArguments.Length && i < function.LocalCount; i++)
        {
            frame.Locals[i] = VmValue.FromObject(processedArguments[i]);
        }

        ExecuteFrame(frame);
    }

    private object?[] NormalizeArguments(FunctionMetadata function, object?[] arguments, SourcePosition position)
    {
        int paramsIndex = function.ParamsParameterIndex;
        int totalParamCount = function.Parameters.Count;
        if (paramsIndex >= totalParamCount)
        {
            return arguments;
        }

        // 无 params 参数：多余实参一律拒绝（与解释器 / IL 的 ARGUMENT_ERROR 一致），
        // 参数不足时补默认值。
        if (paramsIndex < 0)
        {
            if (arguments.Length > totalParamCount)
            {
                throw new ArgumentError(position,
                    $"函数 '{function.Name}' 期望最多 {totalParamCount} 个参数，但实际提供了 {arguments.Length} 个参数");
            }

            if (arguments.Length >= totalParamCount)
            {
                return arguments;
            }

            var normalized = new object?[totalParamCount];
            Array.Copy(arguments, normalized, arguments.Length);
            for (int i = arguments.Length; i < totalParamCount; i++)
            {
                if (i < function.DefaultValues.Count && function.DefaultValues[i] != null)
                {
                    normalized[i] = function.DefaultValues[i];
                }
                else
                {
                    throw new ArgumentError(position, $"函数 {function.Name} 的参数 '{function.Parameters[i]}' 未提供值且没有默认值");
                }
            }

            return normalized;
        }

        int regularParamCount = paramsIndex;
        if (arguments.Length < regularParamCount)
        {
            throw new ArgumentError(position, $"函数 '{function.Name}' 至少需要 {regularParamCount} 个参数，但实际提供了 {arguments.Length} 个参数");
        }

        // 参数数量与声明一致时，视为可能已归一化（兼容旧调用路径）
        if (arguments.Length == totalParamCount)
        {
            return arguments;
        }

        var normalizedArgs = new object?[totalParamCount];
        for (int i = 0; i < regularParamCount; i++)
        {
            normalizedArgs[i] = arguments[i];
        }

        for (int i = regularParamCount; i < totalParamCount; i++)
        {
            if (i == paramsIndex)
            {
                int paramsArgCount = Math.Max(0, arguments.Length - regularParamCount);
                var paramsArray = new object?[paramsArgCount];
                if (paramsArgCount > 0)
                {
                    Array.Copy(arguments, regularParamCount, paramsArray, 0, paramsArgCount);
                }

                normalizedArgs[i] = paramsArray;
                continue;
            }

            if (i < function.DefaultValues.Count && function.DefaultValues[i] != null)
            {
                normalizedArgs[i] = function.DefaultValues[i];
                continue;
            }

            throw new ArgumentError(position, $"函数 {function.Name} 的参数 '{function.Parameters[i]}' 未提供值且没有默认值");
        }

        return normalizedArgs;
    }

    /// <summary>
    /// 调用函数对象（用于 spawn 等场景）
    /// </summary>
    /// <param name="funcObj">函数对象（ClosureValue 或 FunctionMetadata 或函数索引）</param>
    /// <param name="arguments">函数参数</param>
    /// <returns>函数的返回值（如果有）</returns>
    public object? CallFunctionObject(object? funcObj, object?[] arguments)
    {
        // 保存当前虚拟机上下文（可能已经被设置）
        var previousVM = VMContext.CurrentVM;

        // 设置当前虚拟机上下文（对于新线程或嵌套调用）
        VMContext.CurrentVM = this;

        // 记录调用前的栈与帧基线：调用只消费本次调用产生的值，
        // 不能弹出调用者仍留在操作数栈上的值，异常时也不能把残留留给下一次调用。
        var stackBaseline = Stack.Count;
        var frameBaseline = CallStack.Count;

        try
        {
            if (funcObj is ClosureValue closure)
            {
                // 闭包：调用闭包的函数，传递捕获的变量与定义模块常量池
                CallClosureFunction(closure.Function, arguments, closure.CapturedVariables,
                    ResolveConstantPool(closure.Function, closure.ConstantPool));
            }
            else if (funcObj is FunctionMetadata function)
            {
                // 函数元数据：直接调用
                CallFunction(function, arguments, ResolveConstantPool(function, null));
            }
            else if (funcObj is int funcIndex)
            {
                // 函数索引：从字节码文件中获取函数
                if (funcIndex >= 0 && funcIndex < _bytecodeFile.Functions.Count)
                {
                    var func = _bytecodeFile.Functions[funcIndex];
                    CallFunction(func, arguments, _bytecodeFile.ConstantPool);
                }
                else
                {
                    throw new Exception($"无效的函数索引: {funcIndex}");
                }
            }
            else
            {
                throw new Exception($"无效的函数对象类型: {DescribeValueType(funcObj)}");
            }

            if (Stack.Count < stackBaseline)
            {
                throw new InvalidOperationException(
                    "虚拟机调用函数后操作数栈低于调用前基线，无法安全恢复调用者状态。");
            }

            if (Stack.Count == stackBaseline)
            {
                return null;
            }

            // 返回本次调用产生的栈顶值，并丢弃本次调用可能残留的临时值
            var result = Stack.PopObject();
            while (Stack.Count > stackBaseline)
            {
                Stack.PopDiscard();
            }
            return result;
        }
        catch (Exception ex)
        {
            // ExecuteFrame 的 finally 已归还本次调用的帧；防御性清理未归位的残留
            while (CallStack.Count > frameBaseline)
            {
                var frame = CallStack.Pop();
                ReturnLocalsBuffer(frame);
                ReturnCallFrame(frame);
            }

            while (Stack.Count > stackBaseline)
            {
                Stack.PopDiscard();
            }

            if (Stack.Count < stackBaseline)
            {
                throw new InvalidOperationException(
                    "虚拟机调用函数异常后操作数栈低于调用前基线，无法安全恢复调用者状态。", ex);
            }

            throw;
        }
        finally
        {
            // 恢复之前的虚拟机上下文（而不是清理）
            VMContext.CurrentVM = previousVM;
        }
    }

    /// <summary>
    /// 解析函数元数据所属字节码文件的常量池：优先使用闭包自身携带的常量池，
    /// 其次按主字节码文件、已加载模块的顺序匹配定义模块。
    /// </summary>
    private ConstantPool? ResolveConstantPool(FunctionMetadata function, ConstantPool? preferred)
    {
        if (preferred is not null)
        {
            return preferred;
        }

        if (_bytecodeFile.Functions.Contains(function))
        {
            return _bytecodeFile.ConstantPool;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module is not null && module.BytecodeFile.Functions.Contains(function))
            {
                return module.BytecodeFile.ConstantPool;
            }
        }

        return null;
    }

    /// <summary>
    /// 解析函数元数据所属的字节码文件：先按函数在函数表中的归属匹配，
    /// 再按常量池引用匹配定义模块；均未命中时回落到主字节码文件。
    /// </summary>
    private BytecodeFile ResolveFunctionBytecodeFile(FunctionMetadata function, ConstantPool? constantPool)
    {
        if (_bytecodeFile.Functions.Contains(function))
        {
            return _bytecodeFile;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module is not null && module.BytecodeFile.Functions.Contains(function))
            {
                return module.BytecodeFile;
            }
        }

        if (constantPool is not null)
        {
            foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
            {
                var module = _moduleRegistry.GetModule(moduleName);
                if (module is not null && ReferenceEquals(module.BytecodeFile.ConstantPool, constantPool))
                {
                    return module.BytecodeFile;
                }
            }
        }

        return _bytecodeFile;
    }

    public void EnableConcurrentGlobals()
    {
        _globalsState.IsConcurrent = true;
    }

    public object? ExecuteFunctionObjectInWorker(object? funcObj, object?[] arguments)
    {
        var workerVm = CreateWorkerVirtualMachine();
        return workerVm.CallFunctionObject(funcObj, arguments);
    }
}
