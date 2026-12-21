using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.AsyncGeneration;
using Old8Lang.Interpreter;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.Compiler.CodeGeneration;

public partial class LocalManager
{
    /// 正在编译直接作为 <c>return</c> 返回值的 lambda 表达式时为 true：
    /// 外层函数将在闭包创建后立即返回，无需为尚未共享的变量新建共享单元。
    /// </summary>
    internal bool IsCompilingReturnExpression { get; set; }

    /// <summary>
    /// 进入控制流语句体的块作用域（if/elif/else/while/for 体）。
    /// </summary>
    /// <remarks>
    /// IL 的局部绑定存在于编译期字典里，不像解释器那样随语句体出栈；
    /// 若不记录进入前的绑定集合，体内首次声明的变量会一直可见到函数结束。
    /// 退出时用 <see cref="PopBlockScope"/> 移除体内新声明的绑定，
    /// 与解释器「语句体内首次声明的变量在语句之后不可见」的块作用域一致。
    /// 对进入前已存在绑定的赋值不在移除范围内，写穿语义保持不变。
    /// </remarks>
    public BlockScopeSnapshot PushBlockScope() =>
        new(LocalVar.Keys, SharedCapturedLocals.Keys, AsyncStateMachineGenerator?.SnapshotVisibleVariables());

    /// <summary>退出控制流语句体的块作用域，移除体内新声明的局部绑定。</summary>
    public void PopBlockScope(BlockScopeSnapshot scope)
    {
        List<string>? declarations = null;
        foreach (var name in LocalVar.Keys)
        {
            if (!scope.BoundNames.Contains(name))
            {
                (declarations ??= []).Add(name);
            }
        }

        if (declarations is not null)
        {
            foreach (var name in declarations)
            {
                CaptureTryElseBinding(name);
                RemoveBlockScopedBinding(name);
            }
        }

        // 块内首次声明并被提升为共享单元的局部只在所属块生命周期内有效，
        // 避免同名变量在相邻分支/下一轮块里串用旧单元。
        foreach (var name in SharedCapturedLocals.Keys.ToList())
        {
            if (!scope.BoundSharedNames.Contains(name))
                SharedCapturedLocals.Remove(name);
        }

        // 异步状态机的提升字段不登记在 LocalVar 里，块结束后要让名字解析重新不可见，
        // 否则体内首次赋值的变量会泄漏到函数作用域（与解释器/VM 的块作用域不一致）。
        if (AsyncStateMachineGenerator is { } stateMachine && scope.AsyncVisibleVariables is { } visibleBefore)
        {
            foreach (var name in stateMachine.RestoreVisibleVariables(visibleBefore))
            {
                CaptureTryElseBinding(name);
                CaptureTryElseAsyncBinding(name);
                RemoveBlockScopedBinding(name);
            }
        }
    }

    private void RemoveBlockScopedBinding(string name)
    {
        LocalVar.Remove(name);
        LocalVarTypes.Remove(name);
        LocalVarAnnotations.Remove(name);
        LogicalVarTypes.Remove(name);
        ReadonlyNames.Remove(name);
    }

    #region try 成功分支（else）分支绑定捕获

    private sealed class TryElseCaptureEntry(TryStatement node, IReadOnlySet<string>? allowed)
    {
        public TryStatement Node { get; } = node;
        public IReadOnlySet<string>? Allowed { get; } = allowed;
        public Dictionary<string, TryElseBinding> Bindings { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, TryElseAsyncBinding> AsyncBindings { get; } = new(StringComparer.Ordinal);

        /// <summary>try 体已编译完：停止继续收集，但绑定保留到 else 编译结束。</summary>
        public bool Sealed { get; set; }
    }

    public sealed record TryElseBinding(
        LocalBuilder Slot,
        Type? PhysicalType,
        string? Annotation,
        ITypeInfo? LogicalType,
        bool IsReadonly);

    /// <summary>
    /// 异步状态机里被块作用域隐藏的提升字段：槽位在状态机内部，
    /// 只能按名字重新暴露，不能像局部变量一样并回 LocalVar。
    /// </summary>
    public sealed record TryElseAsyncBinding(
        Type? PhysicalType,
        string? Annotation,
        ITypeInfo? LogicalType,
        bool IsReadonly);

    private readonly List<TryElseCaptureEntry> _tryElseCaptures = [];

    private static readonly IReadOnlyDictionary<string, TryElseBinding> EmptyTryElseBindings =
        new Dictionary<string, TryElseBinding>(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, TryElseAsyncBinding> EmptyTryElseAsyncBindings =
        new Dictionary<string, TryElseAsyncBinding>(StringComparer.Ordinal);

    /// <summary>
    /// 开始捕获 try 体内被块作用域移除的局部绑定。只收集确定赋值分析允许在 else 读取的名字；
    /// 未经过分析的节点退回捕获全部移除项。
    /// </summary>
    public void BeginTryElseCapture(TryStatement node)
    {
        foreach (var existing in _tryElseCaptures)
        {
            if (ReferenceEquals(existing.Node, node))
                return;
        }

        IReadOnlySet<string>? allowed = null;
        if (TryElseDefiniteAssignmentValidator.TryGetElseVisibleNames(node, out var names))
            allowed = names;

        _tryElseCaptures.Add(new TryElseCaptureEntry(node, allowed));
    }

    public void EndTryElseCapture(TryStatement node)
    {
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_tryElseCaptures[i].Node, node))
                continue;
            _tryElseCaptures[i].Sealed = true;
            return;
        }
    }

    public void RemoveTryElseCapture(TryStatement node)
    {
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_tryElseCaptures[i].Node, node))
                continue;
            _tryElseCaptures.RemoveAt(i);
            return;
        }
    }

    public IReadOnlyDictionary<string, TryElseBinding> GetTryElseBindings(TryStatement node)
    {
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_tryElseCaptures[i].Node, node))
                return _tryElseCaptures[i].Bindings;
        }

        return EmptyTryElseBindings;
    }

    public IReadOnlyDictionary<string, TryElseAsyncBinding> GetTryElseAsyncBindings(TryStatement node)
    {
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_tryElseCaptures[i].Node, node))
                return _tryElseCaptures[i].AsyncBindings;
        }

        return EmptyTryElseAsyncBindings;
    }

    /// <summary>把捕获的绑定并回当前块作用域，供 else 读取；由调用方在 else 结束后弹出作用域。</summary>
    public void BindTryElseBindings(TryStatement node)
    {
        foreach (var (name, binding) in GetTryElseBindings(node))
        {
            if (LocalVar.ContainsKey(name))
                continue;

            LocalVar[name] = binding.Slot;
            if (binding.PhysicalType is not null)
                LocalVarTypes[name] = binding.PhysicalType;
            if (binding.Annotation is not null)
                LocalVarAnnotations[name] = binding.Annotation;
            if (binding.LogicalType is not null)
                LogicalVarTypes[name] = binding.LogicalType;
            if (binding.IsReadonly)
                ReadonlyNames.Add(name);
        }
    }

    private void CaptureTryElseBinding(string name)
    {
        if (_tryElseCaptures.Count == 0)
            return;

        var entry = _tryElseCaptures[^1];
        if (entry.Sealed)
            return;
        if (entry.Allowed is { } allowed && !allowed.Contains(name))
            return;
        if (!LocalVar.TryGetValue(name, out var slot))
            return;

        entry.Bindings[name] = new TryElseBinding(
            slot,
            LocalVarTypes.GetValueOrDefault(name),
            LocalVarAnnotations.GetValueOrDefault(name),
            LogicalVarTypes.GetValueOrDefault(name),
            ReadonlyNames.Contains(name));
    }

    /// <summary>
    /// 捕获异步状态机里被块作用域隐藏的提升字段名（字段本身仍留在状态机上）。
    /// </summary>
    private void CaptureTryElseAsyncBinding(string name)
    {
        if (_tryElseCaptures.Count == 0)
            return;

        var entry = _tryElseCaptures[^1];
        if (entry.Sealed)
            return;
        if (entry.Allowed is { } allowed && !allowed.Contains(name))
            return;
        if (AsyncStateMachineGenerator is null || LocalVar.ContainsKey(name))
            return;

        entry.AsyncBindings[name] = new TryElseAsyncBinding(
            LocalVarTypes.GetValueOrDefault(name),
            LocalVarAnnotations.GetValueOrDefault(name),
            LogicalVarTypes.GetValueOrDefault(name),
            ReadonlyNames.Contains(name));
    }

    /// <summary>
    /// 在 else 作用域里重新暴露 try 体创建、已被块作用域隐藏的异步提升字段。
    /// </summary>
    public void BindTryElseAsyncBindings(ILGenerator il, TryStatement node)
    {
        if (AsyncStateMachineGenerator is null)
            return;

        foreach (var (name, binding) in GetTryElseAsyncBindings(node))
        {
            DefineVariable(il, name, binding.PhysicalType ?? typeof(object));
            if (binding.Annotation is not null)
                LocalVarAnnotations[name] = binding.Annotation;
            if (binding.LogicalType is not null)
                LogicalVarTypes[name] = binding.LogicalType;
            if (binding.IsReadonly)
                ReadonlyNames.Add(name);
        }
    }

    #endregion

    /// <summary>
    /// 块作用域快照：进入语句体前已绑定的局部名集合。
    /// </summary>
    public sealed class BlockScopeSnapshot
    {
        internal BlockScopeSnapshot(
            IEnumerable<string> boundNames,
            IEnumerable<string> boundSharedNames,
            HashSet<string>? asyncVisibleVariables = null)
        {
            BoundNames = new HashSet<string>(boundNames, StringComparer.Ordinal);
            BoundSharedNames = new HashSet<string>(boundSharedNames, StringComparer.Ordinal);
            AsyncVisibleVariables = asyncVisibleVariables;
        }

        internal HashSet<string> BoundNames { get; }

        internal HashSet<string> BoundSharedNames { get; }

        /// <summary>进入块之前异步状态机里可见的提升变量；非异步编译为 null。</summary>
        internal HashSet<string>? AsyncVisibleVariables { get; }
    }

    /// <summary>
    /// 判断指定类型是否可安全用于 IL <c>castclass</c> 及反射字段/属性查询。
    /// 持久化模式下 <see cref="TypeBuilder.CreateType()"/> 返回的仍是 <see cref="TypeBuilder"/>，
    /// 一旦 <see cref="TypeBuilder.IsCreated"/> 为 true 即可正常使用类型令牌与成员反射。
    /// </summary>
    internal static bool CanUseTypeToken(Type type, bool isPersistedAssemblyMode)
    {
        if (type is not TypeBuilder typeBuilder)
        {
            return true;
        }

        return isPersistedAssemblyMode && typeBuilder.IsCreated();
    }

    internal void EmitLoadCapturedEnvironment(ILGenerator il)
    {
        if (CapturedEnvironmentLocal is { } environment)
            il.Emit(OpCodes.Ldloc, environment);
        else
            il.Emit(OpCodes.Ldarg_0);
    }

    internal void EmitLoadCapturedCellRef(ILGenerator il, CapturedLocal captured)
    {
        EmitLoadCapturedEnvironment(il);
        il.Emit(OpCodes.Ldc_I4, captured.Index);
        il.Emit(OpCodes.Ldelem_Ref);
        il.Emit(OpCodes.Castclass, typeof(object[]));
    }

    /// <summary>
    /// 在写入目标闭包槽位之前压入目标数组与下标（普通环境压 <c>env, Index</c>；共享单元压 <c>cell, 0</c>）。
    /// </summary>
    internal void EmitLoadCapturedStoreTarget(ILGenerator il, CapturedLocal captured)
    {
        if (captured.IsCell)
        {
            EmitLoadCapturedCellRef(il, captured);
            il.Emit(OpCodes.Ldc_I4_0);
        }
        else
        {
            EmitLoadCapturedEnvironment(il);
            il.Emit(OpCodes.Ldc_I4, captured.Index);
        }
    }

    internal void EmitLoadCapturedLocal(ILGenerator il, CapturedLocal captured)
    {
        if (captured.DirectField is { } directField)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, directField);
            return;
        }

        EmitLoadCapturedEnvironment(il);
        il.Emit(OpCodes.Ldc_I4, captured.Index);
        il.Emit(OpCodes.Ldelem_Ref);
        if (captured.IsCell)
        {
            il.Emit(OpCodes.Castclass, typeof(object[]));
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelem_Ref);
        }

        if (captured.Type.IsValueType)
        {
            il.Emit(OpCodes.Unbox_Any, captured.Type);
        }
        else if (captured.Type != typeof(object) && CanUseTypeToken(captured.Type, IsPersistedAssemblyMode))
        {
            il.Emit(OpCodes.Castclass, captured.Type);
        }
    }

    internal void EmitLoadSharedCaptureCell(ILGenerator il, SharedCapturedLocal shared)
    {
        EmitLoadSharedCaptureCellRef(il, shared);
    }

    private static void EmitLoadSharedCaptureCellRef(ILGenerator il, SharedCapturedLocal shared)
    {
        if (shared.CellField is { } cellField)
        {
            // 异步状态机：单元本身是状态机字段，ldarg.0 指向当前 MoveNext 实例。
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, cellField);
            return;
        }

        il.Emit(OpCodes.Ldloc, shared.CellLocal!);
    }

    internal void EmitLoadSharedCapturedLocal(ILGenerator il, SharedCapturedLocal shared)
    {
        EmitLoadSharedCaptureCellRef(il, shared);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldelem_Ref);
        if (shared.Type.IsValueType)
        {
            il.Emit(OpCodes.Unbox_Any, shared.Type);
        }
        else if (shared.Type != typeof(object) && CanUseTypeToken(shared.Type, IsPersistedAssemblyMode))
        {
            il.Emit(OpCodes.Castclass, shared.Type);
        }
    }

    internal bool TryGetSharedCapturedLocal(string name, [NotNullWhen(true)] out SharedCapturedLocal? captured)
    {
        return SharedCapturedLocals.TryGetValue(name, out captured) && captured is not null;
    }

    /// <summary>
    /// 临时摘下同名的共享捕获单元与闭包捕获映射，供结构模式绑定遮蔽期间的名字解析使用。
    /// 只移除名称映射，物理捕获单元/闭包环境保持原样，恢复时原样放回。
    /// </summary>
    internal (SharedCapturedLocal? Shared, CapturedLocal? Captured) DetachCapturedLocal(string name)
    {
        SharedCapturedLocals.TryGetValue(name, out var shared);
        CapturedLocals.TryGetValue(name, out var captured);
        if (shared is not null) SharedCapturedLocals.Remove(name);
        if (captured is not null) CapturedLocals.Remove(name);
        return (shared, captured);
    }

    /// <summary>恢复 <see cref="DetachCapturedLocal"/> 摘下的同名捕获映射。</summary>
    internal void RestoreCapturedLocal(string name, SharedCapturedLocal? shared, CapturedLocal? captured)
    {
        if (shared is not null) SharedCapturedLocals[name] = shared;
        if (captured is not null) CapturedLocals[name] = captured;
    }


    /// <summary>
    /// 保存局部委托变量的返回类型，使调用点无需依赖运行时反射推断类型。
    /// </summary>
    public readonly Dictionary<string, Type> LocalDelegateReturnTypes = [];

    /// <summary>
    /// 保存局部委托变量的强类型委托签名（如 <c>Func&lt;int, int&gt;</c>），
    /// 供调用点发射零装箱 <c>isinst + callvirt Invoke</c> 快路径，重绑定不匹配时安全回退。
    /// </summary>
    public readonly Dictionary<string, Type> LocalDelegateTypes = [];

    /// <summary>
    /// 存储函数的参数列表信息（用于支持默认参数）
    /// </summary>
    public readonly Dictionary<string, List<LangId>> FuncParameters = [];

    /// <summary>
    /// 当前函数参数索引映射（用于直接参数访问优化）
    /// 键为参数名，值为参数索引
    /// </summary>
    public readonly Dictionary<string, int> ArgumentIndices = [];

    /// <summary>
    /// 泛型函数特化方法缓存
    /// 键为 "函数名$类型参数1_类型参数2"，值为特化后的MethodInfo
    /// </summary>
    public Dictionary<string, MethodInfo> GenericSpecializations { get; init; } = [];

    /// <summary>
    /// 泛型函数定义缓存，键为函数名，值为FuncLangValue
    /// 用于在运行时创建特化版本
    /// </summary>
    public readonly Dictionary<string, FuncLangValue> GenericFunctions = [];

    /// <summary>
    /// 泛型类定义缓存，键为类名，值为TypeTemplate
    /// 用于在运行时创建特化版本
    /// </summary>
    public readonly Dictionary<string, AST.Expression.AnyValues.TypeTemplate> GenericClasses = [];

    /// <summary>
    /// 泛型类特化类型缓存
    /// 键为 "类名$类型参数1_类型参数2"，值为特化后的Type
    /// </summary>
    public Dictionary<string, Type> GenericClassSpecializations { get; init; } = [];

    /// <summary>正在生成的泛型类的构造函数。</summary>
    public Dictionary<Type, ConstructorInfo> GenericClassConstructors { get; init; } = [];

    /// <summary>正在生成的泛型类的初始化方法。</summary>
    public Dictionary<Type, MethodInfo> GenericClassInitializers { get; init; } = [];

    /// <summary>
    /// 正在构建的类（<see cref="TypeBuilder"/>）预登记的方法签名表，供类内 <c>this.method()</c>
    /// 在 <c>CreateType()</c> 之前直接发射 <c>callvirt</c> / <c>call</c> 与精确返回类型。
    /// </summary>
    public Dictionary<TypeBuilder, List<PendingClassMethod>> BuildingClassMethods { get; init; } = [];

    /// <summary>
    /// 已完成类方法的默认值表达式表（类型 → 登记项），供类方法调用省略带默认值的实参时补全。
    /// 类定义期间以 <see cref="TypeBuilder"/> 为键，<c>CreateType()</c> 后由编译器转移到完成类型。
    /// </summary>
    public Dictionary<Type, List<ClassMethodDefaults>> ClassMethodDefaults { get; init; } = [];

    /// <summary>
    /// 当前是否正在向独立的 <see cref="DynamicMethod"/>（如闭包 lambda）发射 IL。
    /// <see cref="DynamicMethod"/> 无法直接引用尚未完成的 <see cref="MethodBuilder"/>。
    /// </summary>
    public bool IsInDynamicMethod { get; init; }

    /// <summary>
    /// 当前泛型类型解析器，用于在特化方法生成时解析泛型参数
    /// </summary>
    public GenericTypeResolver? CurrentGenericTypeResolver { get; set; }

    /// <summary>
    /// 全局静态类实例字典，键为类名，值为静态类实例
    /// </summary>
    public readonly Dictionary<string, LangValueType> GlobalStaticClasses = [];

    /// <summary>
    /// 模块别名（import "module" as alias）。IL 模式下没有模块对象，
    /// 别名的成员访问会被展开为模块内联后的同名符号。
    /// </summary>
    public readonly HashSet<string> ModuleAliases = [];

} 
