using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Error.Enhanced;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Dsl;
using System.Collections.Concurrent;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机 - 执行字节码指令
/// </summary>
public partial class VirtualMachine : IVirtualMachine
{
    internal CancellationToken StructuredCancellationToken { get; set; }

    private sealed class ThreadExecutionState
    {
        public readonly VmStack Stack = new();
        public readonly Stack<CallFrame> CallStack = new();
        public readonly Stack<ExceptionHandler> ExceptionHandlers = new();
        public RecursionUnwindContext? RecursionUnwind;
        public int RecursionCleanupDepth;
        public int GeneratorDisposalDepth;
        public Queue<int>? PendingGeneratorDisposals;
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

    public Runtime.NativeCallContext NativeCalls => field ??= new VmNativeCallContext(this);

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
            initializeRuntimeMetadata: true,
            VmJitPolicy.Default)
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
        bool initializeRuntimeMetadata,
        VmJitPolicy jitPolicy, object? sessionKey = null)
    {
        _sessionKey = sessionKey ?? this;
        _jitPolicy = jitPolicy;
        _jitAllowed = jitPolicy.AllowsCompiledCode;
        _tiers = _jitAllowed && jitPolicy.Mode == VmJitMode.Adaptive
            ? new FunctionTierTable(jitPolicy.MaxTrackedFunctions)
            : null;
        // 即时编译的委托由多个虚拟机共享，不能带上只属于本虚拟机的画像代码。
        _callSites = _tiers is not null && jitPolicy.ProfileCallSites
            ? new CallSiteProfileTable(jitPolicy.MaxTrackedCallSites)
            : null;
        _bytecodeFile = bytecodeFile ?? throw new ArgumentNullException(nameof(bytecodeFile));
        _sharedTier1 = _tiers is not null && jitPolicy.SharesTier1 ? SharedTier1Cache.For(bytecodeFile) : null;
        _baseDirectory = baseDirectory ?? Directory.GetCurrentDirectory();
        _standardLibraries = standardLibraries;
        _dslPlugins = dslPlugins ?? DslPluginDirectory.Empty;
        _moduleLoader = new ModuleLoader(_baseDirectory, _standardLibraries, _bytecodeFile.SourceFilePath,
            _bytecodeFile.PreprocessorSymbols.ToHashSet(StringComparer.Ordinal));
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

                classMetadata.StaticFieldsInitialized = false;
                foreach (var staticField in classMetadata.StaticFields)
                {
                    if (staticField.DefaultValueIndex == BytecodeCompiler.DeferredFieldInitializerMarker)
                    {
                        classMetadata.StaticFieldValues[staticField.Name] = null;
                    }
                    else if (staticField.IsDefaultNull)
                    {
                        classMetadata.StaticFieldValues[staticField.Name] = null;
                    }
                    else if (staticField.DefaultValueIndex >= 0 && staticField.DefaultValueIndex < _bytecodeFile.ConstantPool.Count)
                    {
                        var defaultValue = _bytecodeFile.ConstantPool.GetConstant(staticField.DefaultValueIndex);
                        classMetadata.StaticFieldValues[staticField.Name] =
                            ValidateFieldInitializerValue(staticField, defaultValue, classMetadata.Name,
                                classMetadata.GenericTypeMapping, classMetadata.DeclarationPosition);
                    }
                    else
                    {
                        classMetadata.StaticFieldValues[staticField.Name] = null;
                    }
                }
            }

        }

        // worker VM 与主 VM 共享字节码文件，但扩展方法包装器要绑定到各自主机实例；
        // 即使跳过运行期元数据初始化，也必须为当前 VM 实例登记扩展方法。
        RegisterExtensionMethods();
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
            initializeRuntimeMetadata: false,
            _jitPolicy, _sessionKey);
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
        if (Execution.UnionRuntime.TryGetUnionParts(instance, out var declarationName, out _, out _, out _) &&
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
        return typeName.ToLowerInvariant() switch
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
        using var outputScope = Output is null ? null : ExecutionOutput.PushOut(Output);
        // 模块初始化会创建临时 VirtualMachine 并在外层 VM 调用栈内执行，
        // 因此只需保存并恢复前一个上下文，不能在这里把外层 VM 清成 null。
        var previousVM = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        using var errorScope = LangErrorRuntime.BeginHostScope();
        using var nativeCallContextScope = Runtime.NativeCallContext.Push(NativeCalls);

        try
        {
            if (_bytecodeFile.TypeAliases is { Count: > 0 } aliases)
                Old8Lang.TypeSystem.TypeAliasRuntime.ImportAliases(aliases);

            // 从入口点开始执行
            if (_bytecodeFile.EntryPointIndex < 0 || _bytecodeFile.EntryPointIndex >= _bytecodeFile.Functions.Count)
            {
                throw new Exception("无效的入口点索引");
            }

            var entryFunction = _bytecodeFile.Functions[_bytecodeFile.EntryPointIndex];
            CallFunction(entryFunction, []);
        }
        catch (LangThrownException thrown) when (previousVM is null && IsRawPayload(thrown))
        {
            // 异步函数抛出的原始值到达程序入口仍未捕获：宿主按语言错误接收，与 IL 入口一致。
            throw new Old8Exception(RuntimeError.ErrorCode, thrown.Message,
                thrown.Diagnostic?.Record?.Position ?? new SourcePosition(), innerException: thrown);
        }
        finally
        {
            VMContext.CurrentVM = previousVM;
        }
    }

    private static bool IsRawPayload(LangThrownException thrown) =>
        thrown.HasNativePayload && BusinessErrorRuntime.GetState(thrown.NativePayload) is null;

    /// <summary>
    /// 展开当前 VM 调用帧（外层到内层）供错误记录采集；
    /// 入口函数与空名帧不计入语言可见调用栈。
    /// </summary>
    private List<CallStackFrame> SnapshotActiveCallStack()
    {
        var frames = CallStack.ToArray();
        var result = new List<CallStackFrame>(frames.Length);
        for (var i = frames.Length - 1; i >= 0; i--)
        {
            var function = frames[i].Function;
            if (function.Name is "<main>" or "")
                continue;
            result.Add(new CallStackFrame(function.Name, function.DeclarationPosition)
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

    /// <summary>带源码位置地回退写入全局槽位（闭包环境未捕获该名字时使用）。</summary>
    private void SetGlobalVmValueAt(string name, VmValue value, Instruction instruction, bool fromNested)
    {
        var slot = GetOrCreateGlobalSlot(name);
        slot.SetValue(value);
        slot.LastStoreLine = instruction.LineNumber ?? 0;
        slot.LastStoreColumn = instruction.ColumnNumber ?? 0;
        slot.LastStoreFromNested = fromNested;
    }

    /// <summary>是否为顶层主函数帧（函数与类方法体等非 &lt;main&gt; 帧的全局写入属于嵌套写回）。</summary>
    private static bool IsMainExecutionFrame(CallFrame? frame) =>
        frame?.Function is null ||
        string.Equals(frame.Function.Name, "<main>", StringComparison.Ordinal);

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

}
