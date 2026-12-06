using System.Reflection;
using System.Reflection.Emit;

namespace Old8Lang.Compiler;

/// <summary>
/// 单次内存 IL 编译会话：统一拥有本次编译产生的可回收动态程序集（<see cref="AssemblyBuilderAccess.RunAndCollect"/>）
/// 及会话内静态槽位类型（函数值、闭包模板、异步委托分发）。
/// </summary>
/// <remarks>
/// <para>所有静态槽位都定义在本次会话自己的可回收程序集内（而非进程级静态字典），
/// 因此：</para>
/// <list type="bullet">
/// <item>只要会话产生的任意显示类闭包、用户类实例、异步状态机或引用了会话槽位的动态方法仍存活，
/// CLR 会通过其 <c>LoaderAllocator</c> 保持整个会话程序集与槽位表存活，活闭包查找永不失效；</item>
/// <item>当最后一个存活产物释放且无外部根后，整个会话程序集与其中的类型/委托可随 GC 整体卸载。</item>
/// </list>
/// </remarks>
internal sealed class CompilationSession
{
    internal const string DynamicAssemblyName = "Old8LangDynamicAssembly";
    internal const string DynamicModuleName = "Old8LangDynamicModule";
    private const string SlotsTypeName = "__Old8CompilationSessionSlots";

    private static readonly MethodInfo CreateClosureInvokeMethod =
        typeof(Func<int, object?[], Delegate>).GetMethod(nameof(Func<int, object?[], Delegate>.Invoke))!;

    private static readonly MethodInfo InvokeDelegateMethod =
        typeof(Func<string, object?[], object?>).GetMethod(nameof(Func<string, object?[], object?>.Invoke))!;

    private AssemblyBuilder? _assemblyBuilder;
    private ModuleBuilder? _moduleBuilder;

    private Type? _slotsType;
    private FieldInfo? _functionValuesField;
    private FieldInfo? _openBodiesField;
    private FieldInfo? _createClosureField;
    private FieldInfo? _invokeDelegateField;

    private int _nextClosureDisplayId;

    private List<MethodInfo>? _functionValueMethods;
    private Dictionary<MethodInfo, int>? _functionValueIndex;
    private List<CompiledDelegateRegistry.ClosureTemplate>? _closureTemplates;
    private Dictionary<string, DynamicMethod>? _asyncDelegates;

    internal Assembly? DynamicAssembly => _assemblyBuilder;

    internal ModuleBuilder GetOrCreateDynamicModule()
    {
        if (_moduleBuilder is not null)
        {
            return _moduleBuilder;
        }

        var assemblyName = new AssemblyName(DynamicAssemblyName);
        _assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
            assemblyName,
            AssemblyBuilderAccess.RunAndCollect);
        _moduleBuilder = _assemblyBuilder.DefineDynamicModule(DynamicModuleName);
        return _moduleBuilder;
    }

    internal int NextClosureDisplayId() => Interlocked.Increment(ref _nextClosureDisplayId);

    internal void EmitLoadFunctionValue(ILGenerator il, MethodInfo method)
    {
        EnsureSlotsType();
        _functionValueMethods ??= [];
        _functionValueIndex ??= new Dictionary<MethodInfo, int>(ReferenceEqualityComparer.Instance);

        if (!_functionValueIndex.TryGetValue(method, out var slotIndex))
        {
            slotIndex = _functionValueMethods.Count;
            _functionValueMethods.Add(method);
            _functionValueIndex[method] = slotIndex;
        }

        il.Emit(OpCodes.Ldsfld, _functionValuesField!);
        il.Emit(OpCodes.Ldc_I4, slotIndex);
        il.Emit(OpCodes.Ldelem_Ref);
    }

    internal CompiledDelegateRegistry.ClosureTemplate RegisterClosureTemplate(DynamicMethod method)
    {
        EnsureSlotsType();
        _closureTemplates ??= [];
        var slotIndex = _closureTemplates.Count;
        var template = CompiledDelegateRegistry.CreateClosureTemplate(slotIndex, method);
        _closureTemplates.Add(template);
        return template;
    }

    internal void EmitLoadOpenBody(ILGenerator il, int slotIndex)
    {
        EnsureSlotsType();
        il.Emit(OpCodes.Ldsfld, _openBodiesField!);
        il.Emit(OpCodes.Ldc_I4, slotIndex);
        il.Emit(OpCodes.Ldelem_Ref);
    }

    internal void EmitCreateClosurePrefix(ILGenerator il, int slotIndex)
    {
        EnsureSlotsType();
        il.Emit(OpCodes.Ldsfld, _createClosureField!);
        il.Emit(OpCodes.Ldc_I4, slotIndex);
    }

    internal void EmitCreateClosureInvoke(ILGenerator il)
    {
        il.Emit(OpCodes.Callvirt, CreateClosureInvokeMethod);
    }

    internal void RegisterAsyncDelegate(string key, DynamicMethod method)
    {
        EnsureSlotsType();
        _asyncDelegates ??= new Dictionary<string, DynamicMethod>(StringComparer.Ordinal);
        _asyncDelegates[key] = method;
    }

    internal void EmitInvokeAsyncDelegate(
        ILGenerator il,
        string key,
        DynamicMethod method,
        LocalBuilder argsArrayLocal)
    {
        EnsureSlotsType();
        _asyncDelegates ??= new Dictionary<string, DynamicMethod>(StringComparer.Ordinal);
        _asyncDelegates.TryAdd(key, method);

        il.Emit(OpCodes.Ldsfld, _invokeDelegateField!);
        il.Emit(OpCodes.Ldstr, key);
        il.Emit(OpCodes.Ldloc, argsArrayLocal);
        il.Emit(OpCodes.Callvirt, InvokeDelegateMethod);
    }

    /// <summary>
    /// 在本次编译的全部 IL 发射完成后固化会话槽位表。
    /// 写入槽位字段的仅是最终委托数组/查找闭包，不保留对 <see cref="CompilationSession"/> 或编译期状态的反向引用。
    /// </summary>
    internal void FinalizeSlots()
    {
        if (_slotsType is null)
        {
            return;
        }

        if (_functionValueMethods is { Count: > 0 })
        {
            var functionValues = new Delegate[_functionValueMethods.Count];
            for (var i = 0; i < _functionValueMethods.Count; i++)
            {
                functionValues[i] = CompiledDelegateRegistry.CreateMethodDelegate(_functionValueMethods[i]);
            }

            _functionValuesField!.SetValue(null, functionValues);
        }

        if (_closureTemplates is { Count: > 0 })
        {
            var openBodies = new Delegate[_closureTemplates.Count];
            var needsFallbackFactory = false;
            for (var i = 0; i < _closureTemplates.Count; i++)
            {
                if (_closureTemplates[i].OpenBody is { } openBody)
                {
                    openBodies[i] = openBody;
                }
                else
                {
                    needsFallbackFactory = true;
                }
            }

            _openBodiesField!.SetValue(null, openBodies);

            if (needsFallbackFactory)
            {
                var templatesSnapshot = _closureTemplates.ToArray();
                Func<int, object?[], Delegate> createClosure = (id, capturedValues) =>
                {
                    if ((uint)id >= (uint)templatesSnapshot.Length)
                    {
                        throw new InvalidOperationException($"闭包模板 '{id}' 未注册");
                    }

                    var entry = templatesSnapshot[id];
                    return entry.Method.CreateDelegate(entry.DelegateType, capturedValues);
                };
                _createClosureField!.SetValue(null, createClosure);
            }
        }

        if (_asyncDelegates is { Count: > 0 })
        {
            var delegates = new Dictionary<string, Delegate>(_asyncDelegates.Count, StringComparer.Ordinal);
            foreach (var (key, method) in _asyncDelegates)
            {
                delegates[key] = CompiledDelegateRegistry.CreateMethodDelegate(method);
            }

            Func<string, object?[], object?> invokeDelegate = (key, args) =>
            {
                if (!delegates.TryGetValue(key, out var del))
                {
                    throw new InvalidOperationException($"Delegate '{key}' not registered");
                }

                return del.DynamicInvoke(args);
            };
            _invokeDelegateField!.SetValue(null, invokeDelegate);
        }
    }

    private void EnsureSlotsType()
    {
        if (_slotsType is not null)
        {
            return;
        }

        var module = GetOrCreateDynamicModule();
        var typeBuilder = module.DefineType(
            SlotsTypeName,
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            typeof(object));

        typeBuilder.DefineField("FunctionValues", typeof(Delegate[]), FieldAttributes.Public | FieldAttributes.Static);
        typeBuilder.DefineField("OpenBodies", typeof(Delegate[]), FieldAttributes.Public | FieldAttributes.Static);
        typeBuilder.DefineField("CreateClosure", typeof(Func<int, object?[], Delegate>), FieldAttributes.Public | FieldAttributes.Static);
        typeBuilder.DefineField("InvokeDelegate", typeof(Func<string, object?[], object?>), FieldAttributes.Public | FieldAttributes.Static);

        _slotsType = typeBuilder.CreateType()!;
        _functionValuesField = _slotsType.GetField("FunctionValues")!;
        _openBodiesField = _slotsType.GetField("OpenBodies")!;
        _createClosureField = _slotsType.GetField("CreateClosure")!;
        _invokeDelegateField = _slotsType.GetField("InvokeDelegate")!;
    }
}
