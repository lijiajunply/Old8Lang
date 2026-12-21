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

/// <summary>
/// 局部变量管理器，用于在编译过程中管理局部变量、委托、类和字段
/// </summary>
/// <remarks>
/// 该类是编译器生成IL代码时的重要组件，主要负责：
/// - 管理局部变量的创建、访问和移除
/// - 管理委托、类和字段的信息
/// - 提供类型兼容性验证
/// - 支持break和continue标签的管理
/// - 提供调试信息记录和错误报告功能
/// - 支持状态克隆和恢复
/// </remarks>
public class LocalManager
{
    /// <summary>
    /// 当前正在展开的模块绝对路径。用于在编译期发现循环导入并报错，
    /// 而不是沿缓存块互相展开导致进程栈溢出。
    /// </summary>
    public readonly HashSet<string> ModuleImportStack = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 类声明跨语句编译共享的状态：IL 每个语句会新建 CompilerVisitor，
    /// 同名类的模块归属与唯一类型序号必须挂在 LocalManager 上才能延续。
    /// </summary>
    public ClassDeclarationScope ClassDeclarations { get; set; } = new();

    /// <summary>
    /// 局部变量字典，键为变量名，值为LocalBuilder实例
    /// </summary>
    public readonly Dictionary<string, LocalBuilder> LocalVar = [];
    
    /// <summary>
    /// 委托方法字典，键为委托名，值为MethodInfo实例
    /// </summary>
    public readonly Dictionary<string, MethodInfo> DelegateVar = [];
    
    /// <summary>
    /// 类类型字典，键为类名，值为Type实例
    /// </summary>
    public readonly Dictionary<string, Type> ClassVar = [];
    
    /// <summary>
    /// 字段信息字典，键为字段名，值为FieldInfo实例
    /// </summary>
    public readonly Dictionary<string, FieldInfo> FieldVar = [];

    /// <summary>
    /// 局部变量类型字典，键为变量名，值为Type实例
    /// </summary>
    public readonly Dictionary<string, Type> LocalVarTypes = [];

    /// <summary>
    /// 局部变量声明注解：变量名 → 声明时的注解（如 <c>x:int</c> 的 <c>int</c>）。
    /// 后续无注解写入按该注解做运行期空值校验（G1）。
    /// </summary>
    public readonly Dictionary<string, string> LocalVarAnnotations = [];

    /// <summary>
    /// 外层作用域继承进来的声明注解：变量名 → 注解。
    /// </summary>
    /// <remarks>
    /// 只对真正被闭包捕获的外层变量生效（见 <see cref="GetEffectiveLocalAnnotation"/>）；
    /// 内层同名形参/局部变量会遮蔽外层声明，不能套用外层注解。
    /// </remarks>
    public readonly Dictionary<string, string> InheritedLocalVarAnnotations = [];

    /// <summary>
    /// 查询变量写入时应采用的声明注解：本作用域声明优先；
    /// 继承注解只作用于被捕获的外层变量，避免内层同名形参被外层注解误杀。
    /// </summary>
    public string GetEffectiveLocalAnnotation(string name)
    {
        if (IsCatchShadowed(name))
        {
            return "";
        }

        if (LocalVarAnnotations.TryGetValue(name, out var own))
        {
            return own;
        }

        if (CapturedLocals.ContainsKey(name) || SharedCapturedLocals.ContainsKey(name))
        {
            return InheritedLocalVarAnnotations.GetValueOrDefault(name, "");
        }

        return "";
    }

    /// <summary>
    /// 程序级类型推断得到的函数参数类型：函数名 → 按参数序号排列的 CLR 类型。
    /// </summary>
    /// <remarks>
    /// 由 <see cref="Old8Lang.TypeSystem.TypeInferenceEngine"/> 在编译前统一填充，
    /// <c>VisitFuncInit</c> 生成方法签名时读取；显式类型注解始终优先。
    /// </remarks>
    public readonly Dictionary<string, Type?[]> InferredFunctionParamTypes = [];

    /// <summary>
    /// 程序级类型推断得到的函数返回类型：函数名 → CLR 类型。
    /// </summary>
    public readonly Dictionary<string, Type> InferredFunctionReturnTypes = [];

    /// <summary>
    /// 分支汇合处预计算的局部变量槽位类型：变量名 → CLR 类型。
    /// </summary>
    /// <remarks>
    /// 用于在进入 if/match/try 之前就为变量选定足够宽的槽位，
    /// 避免分支内换槽位后旧槽位被后续读取（读到默认值）。
    /// </remarks>
    public readonly Dictionary<string, Type> PrecomputedSlotTypes = [];

    /// <summary>
    /// 变量的逻辑类型（联合类型、可空类型、集合元素类型、流敏感窄化结果等）。
    /// </summary>
    /// <remarks>
    /// IL 物理槽位仍由 <see cref="LocalVarTypes"/> / <see cref="LocalVar"/> 决定，
    /// 逻辑类型只用于表达式类型计算与窄化决策，经 <c>ClrTypeLowering</c> 下沉。
    /// </remarks>
    public readonly Dictionary<string, ITypeInfo> LogicalVarTypes = [];

    /// <summary>
    /// 编译期的流敏感窄化类型（分支内 <c>x is T</c> 等条件的结论）。
    /// </summary>
    /// <remarks>
    /// 只影响当前分支里的类型判断与 IL 发射；写入仍然按槽位类型（通常是 object）存储。
    /// </remarks>
    public readonly Dictionary<string, Type> NarrowedVarTypes = [];

    /// <summary>
    /// 在 catch 块里被赋值的变量名。
    /// </summary>
    /// <remarks>
    /// catch 块通常把捕获到的异常赋给外层变量（<c>caughtError &lt;- e</c>），
    /// 异常值类型（<c>ExceptionWrapper</c>）与变量初始值（常见是空字符串）不一致。
    /// 若按初始值的类型收窄槽位，编译期就会在 catch 处换掉槽位，
    /// 导致成功路径上写入的值在后续读取时丢失（读到未初始化的 null）。
    /// 因此这类变量一律用 <c>object</c> 槽位承载，保持动态语义。
    /// </remarks>
    public readonly HashSet<string> CatchAssignedVariables = [];

    /// <summary>
    /// 本次编译的删除分析结果（全局保守集合）。未出现 `del` 时为空，普通访问不做额外检查。
    /// </summary>
    public DeletionScope DeletionScope { get; init; } = DeletionAnalysis.Current.Value ?? DeletionScope.Empty;

    private readonly Dictionary<string, int> _catchShadowedNames = new(StringComparer.Ordinal);

    public bool IsCatchShadowed(string name) =>
        _catchShadowedNames.ContainsKey(name) ||
        AsyncStateMachineGenerator?.HasVariableAlias(name) == true;

    public void BeginCatchShadow(string name)
    {
        _catchShadowedNames.TryGetValue(name, out var depth);
        _catchShadowedNames[name] = depth + 1;
    }

    public void EndCatchShadow(string name)
    {
        if (!_catchShadowedNames.TryGetValue(name, out var depth)) return;
        if (depth <= 1) _catchShadowedNames.Remove(name);
        else _catchShadowedNames[name] = depth - 1;
    }

    /// <summary>指定名称是否可能被 `del` 删除。</summary>
    public bool MayBeDeleted(string name) =>
        !IsCatchShadowed(name) &&
        DeletionScope.DeletedNames.Count > 0 && DeletionScope.DeletedNames.Contains(name);

    /// <summary>指定名称是否在当前编译单元里被 lock() 登记为锁定绑定（T10）。</summary>
    public bool IsLockedName(string name) => !IsCatchShadowed(name) && LockedNames.Contains(name);

    /// <summary>
    /// 当前函数（本 <see cref="LocalManager"/> 实例）里声明为 `const` 的局部/形参名。
    /// </summary>
    /// <remarks>
    /// `const` 是绑定级标记：函数体内的 `const` 只作用于本函数，不能泄漏到同名函数局部变量。
    /// 声明点在编译到 <c>SetStatement</c> 时登记，之后的同函数写入据此拒绝。
    /// </remarks>
    public readonly HashSet<string> ReadonlyNames = new(StringComparer.Ordinal);

    /// <summary>
    /// 外层函数里声明为 `const`、并被本闭包捕获的绑定名。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="InheritedLocalVarAnnotations"/> 同口径：只有真正被捕获的同名绑定
    /// 才继承只读标记，内层同名形参/局部变量照常可写。
    /// </remarks>
    public readonly HashSet<string> InheritedReadonlyNames = new(StringComparer.Ordinal);

    /// <summary>把当前函数的一次 `const` 声明登记为只读绑定。</summary>
    public void MarkReadonlyName(string name) => ReadonlyNames.Add(name);

    /// <summary>
    /// 指定名称在当前函数上下文里是否声明为只读（const）。
    /// </summary>
    /// <remarks>
    /// 三个来源按「最近绑定」判定：
    /// 1. 本函数声明的 `const`；
    /// 2. 被本闭包捕获的外层 `const`；
    /// 3. 顶层（全局槽位）`const`——仅当本作用域没有同名局部/形参/捕获（否则是遮蔽）。
    /// </remarks>
    public bool IsReadonlyName(string name)
    {
        if (IsCatchShadowed(name))
        {
            return false;
        }

        if (ReadonlyNames.Contains(name))
        {
            return true;
        }

        if (InheritedReadonlyNames.Contains(name) &&
            (CapturedLocals.ContainsKey(name) || SharedCapturedLocals.ContainsKey(name)))
        {
            return true;
        }

        return !HasLocalBinding(name) &&
               Globals is { } globals &&
               globals.IsGlobal(name) &&
               DeletionScope.ReadonlyNames.Contains(name);
    }

    /// <summary>
    /// 当前编译单元里调用过 <c>lock(name)</c> 的绑定名（T10）。
    /// </summary>
    /// <remarks>
    /// IL 模式在编译期检查删除目标，锁定保护同样在编译期生效：
    /// 同一编译单元里登记过的锁定绑定，其 `del` 会在编译期报错。
    /// </remarks>
    public readonly HashSet<string> LockedNames = [];

    /// <summary>
    /// 当前作用域链里是否已有名为 <paramref name="name"/> 的普通绑定（局部、形参、捕获或状态机字段）。
    /// </summary>
    /// <remarks>
    /// 顶层全局槽位不计入：顶层的 `_ &lt;- ...` 本身就是弃元，不会被提升为绑定。
    /// </remarks>
    public bool HasLocalBinding(string name) =>
        IsCatchShadowed(name) ||
        SharedCapturedLocals.ContainsKey(name) ||
        CapturedLocals.ContainsKey(name) ||
        LocalVar.ContainsKey(name) ||
        ArgumentIndices.ContainsKey(name) ||
        AsyncStateMachineGenerator?.GetVariableType(name) is not null;

    /// <summary>
    /// 类型化局部变量/形参的删除有效性标志位：false 表示已删除。
    /// </summary>
    /// <remarks>
    /// 仅对可能被删除的名称按需创建；对象槽（闭包环境、共享单元、全局槽）改用删除标记单例，
    /// 不使用标志位。
    /// </remarks>
    public readonly Dictionary<string, LocalBuilder> DeletionValidityFlags = [];

    /// <summary>
    /// 注解是否已被运行期 `del` 清除的标志位：true 表示后续写入按全新绑定处理，不再套用声明注解。
    /// </summary>
    /// <remarks>
    /// 由 `del` 站点置 true、带注解的显式声明置 false。守卫按标志位决定是否跳过空值校验，
    /// 因此死分支里的 `del` 不会在编译期关闭后续写入的校验。
    /// </remarks>
    public readonly Dictionary<string, LocalBuilder> AnnotationClearedFlags = [];

    public bool TryGetAnnotationClearedFlag(string name, [NotNullWhen(true)] out LocalBuilder? flag)
    {
        if (IsCatchShadowed(name))
        {
            flag = null;
            return false;
        }

        return AnnotationClearedFlags.TryGetValue(name, out flag) && flag is not null;
    }

    public LocalBuilder GetOrCreateAnnotationClearedFlag(ILGenerator il, string name)
    {
        if (AnnotationClearedFlags.TryGetValue(name, out var existing))
        {
            return existing;
        }

        var flag = il.DeclareLocal(typeof(bool));
        AnnotationClearedFlags[name] = flag;
        return flag;
    }

    /// <summary>删除绑定后调用：运行期已执行 `del`，注解对后续写入失效。</summary>
    public void EmitMarkAnnotationCleared(ILGenerator il, string name)
    {
        var flag = GetOrCreateAnnotationClearedFlag(il, name);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stloc, flag);
    }

    /// <summary>带注解的显式声明后调用：重新启用声明注解。</summary>
    public void EmitMarkAnnotationActive(ILGenerator il, string name)
    {
        if (!AnnotationClearedFlags.TryGetValue(name, out var flag))
        {
            return;
        }

        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, flag);
    }

    public LocalBuilder GetOrCreateDeletionValidityFlag(ILGenerator il, string name)
    {
        if (DeletionValidityFlags.TryGetValue(name, out var existing))
        {
            return existing;
        }

        var flag = il.DeclareLocal(typeof(bool));
        DeletionValidityFlags[name] = flag;
        return flag;
    }

    /// <summary>取已有有效性标志位；从未发射过写入检查的名称没有标志位。</summary>
    public bool TryGetDeletionValidityFlag(string name, [NotNullWhen(true)] out LocalBuilder? flag) =>
        DeletionValidityFlags.TryGetValue(name, out flag) && flag is not null;

    /// <summary>写入绑定后调用：把有效性标志位置为 true（未标记删除的名称不发射指令）。</summary>
    public void EmitMarkDeletionFlagValid(ILGenerator il, string name)
    {
        if (!MayBeDeleted(name))
        {
            return;
        }

        // 状态机提升变量跨挂起点保存状态，必须用字段而不是局部标志位。
        if (AsyncStateMachineGenerator is { } stateMachine && stateMachine.IsDeletionTracked(name))
        {
            stateMachine.EmitMarkDeletionValid(il, name);
            return;
        }

        var flag = GetOrCreateDeletionValidityFlag(il, name);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stloc, flag);
    }

    /// <summary>
    /// 读取类型化局部变量/形参前调用：标志位已知时检查，为 false 抛出删除错误。
    /// </summary>
    public void EmitCheckDeletionFlag(ILGenerator il, string name)
    {
        if (!MayBeDeleted(name))
        {
            return;
        }

        if (AsyncStateMachineGenerator is { } stateMachine && stateMachine.IsDeletionTracked(name))
        {
            stateMachine.EmitCheckDeletionValid(il, name);
            return;
        }

        if (!DeletionValidityFlags.TryGetValue(name, out var flag))
        {
            return;
        }

        var validLabel = il.DefineLabel();
        il.Emit(OpCodes.Ldloc, flag);
        il.Emit(OpCodes.Brtrue, validLabel);
        DeletedBindingRuntime.EmitThrowDeleted(il, name);
        il.MarkLabel(validLabel);
    }

    /// <summary>删除类型化局部变量：清空旧值并置无效。</summary>
    public void EmitDeleteLocalValue(ILGenerator il, string name, LocalBuilder slot)
    {
        il.Emit(OpCodes.Ldloca, slot);
        il.Emit(OpCodes.Initobj, slot.LocalType);
        var flag = GetOrCreateDeletionValidityFlag(il, name);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, flag);
    }

    /// <summary>删除形参：参数槽位清为默认值并置无效。</summary>
    public void EmitDeleteArgumentValue(ILGenerator il, string name, Type argumentType, int argumentIndex)
    {
        var temp = il.DeclareLocal(argumentType);
        il.Emit(OpCodes.Ldloca, temp);
        il.Emit(OpCodes.Initobj, argumentType);
        il.Emit(OpCodes.Ldloc, temp);
        il.Emit(OpCodes.Starg, argumentIndex);
        var flag = GetOrCreateDeletionValidityFlag(il, name);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, flag);
    }

    /// <summary>
    /// 闭包捕获槽位读取（感知删除标记）：对象槽命中删除标记时抛出语言错误。
    /// </summary>
    internal void EmitLoadCapturedLocalGuarded(ILGenerator il, string name, CapturedLocal captured)
    {
        if (!MayBeDeleted(name))
        {
            EmitLoadCapturedLocal(il, captured);
            return;
        }

        if (captured.DirectField is { } directField)
        {
            if (directField.FieldType != typeof(object))
            {
                throw new InvalidOperationException(
                    $"可删除的捕获变量 '{name}' 不能使用类型化直存字段");
            }

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, directField);
            DeletedBindingRuntime.EmitEnsureNotDeleted(il, name);
            CoerceLoadedObject(il, captured.Type);
            return;
        }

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

        il.Emit(OpCodes.Ldelem_Ref);
        DeletedBindingRuntime.EmitEnsureNotDeleted(il, name);
        CoerceLoadedObject(il, captured.Type);
    }

    /// <summary>
    /// 共享捕获单元读取（感知删除标记）。
    /// </summary>
    internal void EmitLoadSharedCapturedLocalGuarded(ILGenerator il, string name, SharedCapturedLocal shared)
    {
        if (!MayBeDeleted(name))
        {
            EmitLoadSharedCapturedLocal(il, shared);
            return;
        }

        EmitLoadSharedCaptureCellRef(il, shared);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldelem_Ref);
        DeletedBindingRuntime.EmitEnsureNotDeleted(il, name);
        CoerceLoadedObject(il, shared.Type);
    }

    private void CoerceLoadedObject(ILGenerator il, Type targetType)
    {
        if (targetType.IsValueType)
        {
            il.Emit(OpCodes.Unbox_Any, targetType);
        }
        else if (targetType != typeof(object) && CanUseTypeToken(targetType, IsPersistedAssemblyMode))
        {
            il.Emit(OpCodes.Castclass, targetType);
        }
    }

    /// <summary>
    /// 顶层变量的全局槽位信息。函数体、lambda 等子作用域共享同一个实例。
    /// </summary>
    public GlobalVariableScope? Globals { get; init; }

    /// <summary>
    /// 当前管理器是否对应该次编译的顶层方法（<c>OldLangRun</c>）。
    /// 顶层管理器把被函数引用的变量存放在全局槽位中；函数管理器只读取这些槽位。
    /// </summary>
    public bool IsTopLevelScope { get; init; }

    /// <summary>
    /// 当前 lambda 的闭包变量。键为变量名，值为其在闭包数组中的槽位与静态类型。
    /// </summary>
    public readonly Dictionary<string, CapturedLocal> CapturedLocals = [];

    // 持久化实例方法先把显示类的环境数组加载到此槽位；动态方法直接使用 arg0。
    internal LocalBuilder? CapturedEnvironmentLocal { get; set; }

    /// <summary>
    /// 已升级为共享捕获单元（<c>object[1]</c>）的外层局部变量与形参。
    /// 同一函数内创建的多个闭包共享同一物理单元，保证跨闭包与外层直接读写的实时可见性。
    /// </summary>
    internal readonly Dictionary<string, SharedCapturedLocal> SharedCapturedLocals = [];

    /// <summary>
    /// 当前函数体块语句：嵌套具名函数在提升阶段判断所引用的名字是否属于本函数稍后才建立的局部。
    /// 仅在函数/方法/lambda 体编译的 <see cref="LocalManager"/> 上设置。
    /// </summary>
    internal BlockStatement? OwnBody { get; set; }

    /// <summary>
    /// 当前语句嵌套的块深度：函数体顶层为 1，if/loop/try 等内部为 2+。
    /// </summary>
    internal int BlockDepth { get; set; }

    /// <summary>
    /// 当前函数体的闭包捕获共享单元计划（按声明身份标记，在声明所属生命周期分配单元）。
    /// 由 IL 编译器在进入函数体时填充，非 IL 后端保持 null。
    /// </summary>
    internal object? CapturePlan { get; set; }

    /// <summary>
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

    /// <summary>
    /// 正在内联导入模块体。模块内定义按解释器语义允许「后定义覆盖先定义」，
    /// 普通同文件重名仍走 TryAdd 首定义保留，由静态检查报重名错误。
    /// </summary>
    public bool IsImportingModule { get; set; }

    /// <summary>
    /// 每个文件模块首次内联时导出的符号快照（按模块绝对路径）。
    /// 重复导入命中缓存时模块体不再发射，选择性别名只能从这个快照取该模块自己的定义，
    /// 否则会拿到被后续模块覆盖后的同名符号。
    /// </summary>
    public Dictionary<string, FileModuleExports> FileModuleExports { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 模块别名到该模块自身导出快照的映射（<c>import "mod" as m</c>）。
    /// 模块体内联后同名符号会被后导入的模块覆盖，成员访问必须按别名查到自己的快照，
    /// 才能区分两个模块导出的同名函数/变量。
    /// </summary>
    public Dictionary<string, FileModuleExports> ModuleAliasExports { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 同一块内已登记、尚未生成类型的类声明（类名 → 声明节点）。
    /// 顶层语句按源码顺序编译，子类写在父类之前时父类还不在 <see cref="ClassVar"/> 里；
    /// 这里先登记全部类声明，<c>VisitClassInit</c> 解析父链时再按需物化父类。
    /// </summary>
    public Dictionary<string, OldStatement> PendingClassDeclarations { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 正在生成的类声明节点（含按前向声明物化的父类）。用于发现 A extends B、B extends A 的循环继承，
    /// 避免物化父类时无限递归导致栈溢出。
    /// </summary>
    /// <remarks>
    /// 按节点引用而不是类名判定：泛型类带静态成员时还会生成同名的「静态外壳」声明，
    /// 按类名会把外壳的重入误判成循环继承，导致外壳被撤销登记。
    /// </remarks>
    public HashSet<OldStatement> MaterializingClasses { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// 当前正在构建的类的构造函数（如果存在）
    /// </summary>
    public ConstructorBuilder? CurrentConstructorBuilder { get; set; }

    /// <summary>
    /// 当前正在构建的类的init方法（如果存在）
    /// </summary>
    public MethodBuilder? CurrentInitMethodBuilder { get; set; }

    /// <summary>
    /// 当前所在的类环境类型
    /// </summary>
    public Type? InClassEnv { get; init; }
    
    /// <summary>
    /// 当前源代码文件路径
    /// </summary>
    public string FilePath { get; set; } = "";
    
    /// <summary>
    /// 关联的解释器实例
    /// </summary>
    public ILangInterpreter? Interpreter { get; init; }
    
    /// <summary>
    /// 动态程序集
    /// </summary>
    public AssemblyBuilder? DynamicAssembly { get; set; }
    
    /// <summary>
    /// 动态模块
    /// </summary>
    public ModuleBuilder? DynamicModule { get; set; }

    /// <summary>
    /// 当前内存编译会话对象（由 Compiler 后端注入），统一拥有本次编译的可回收程序集与会话槽位。
    /// </summary>
    internal object? CompilationSession { get; init; }

    /// <summary>
    /// 当前编译会话的延迟动态模块提供器，供 Runtime 与 Compiler 共享同一可回收程序集。
    /// </summary>
    internal Func<ModuleBuilder>? SessionModuleProvider { get; init; }

    /// <summary>
    /// 获取当前编译单元的动态模块：持久化模式直接复用已配置的模块，
    /// 内存模式优先复用所属编译会话的可回收模块。
    /// </summary>
    [MemberNotNull(nameof(DynamicModule))]
    internal ModuleBuilder EnsureDynamicModule()
    {
        if (DynamicModule is not null)
        {
            return DynamicModule;
        }

        if (SessionModuleProvider is not null)
        {
            var module = SessionModuleProvider();
            DynamicModule = module;
            DynamicAssembly ??= module.Assembly as AssemblyBuilder;
            return module;
        }

        var assemblyName = new AssemblyName("Old8LangDynamicAssembly");
        DynamicAssembly = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.RunAndCollect);
        DynamicModule = DynamicAssembly.DefineDynamicModule("Old8LangDynamicModule");
        return DynamicModule;
    }

    /// <summary>
    /// 反向目标类型推断栈：当 Lambda 作为已知委托类型的实参或右值编译时，
    /// 由外层压入期望的参数 CLR 类型数组，供无注解 Lambda 参数继承。
    /// </summary>
    public Stack<Type[]?> ExpectedLambdaParamTypes { get; } = new();

    /// <summary>
    /// 与 <see cref="ExpectedLambdaParamTypes"/> 同步压入的源类型参数信息（如 list&lt;User&gt;）。
    /// IL 的 CLR 类型会擦除集合元素类型，Lambda 形参需保留调用点推断出的源类型做后续泛型推断。
    /// </summary>
    public Stack<IReadOnlyList<ITypeInfo?>?> ExpectedLambdaParamTypeInfos { get; } = new();

    /// <summary>
    /// 是否处于持久化 CLI DLL 编译模式（PersistedAssemblyBuilder）。
    /// 启用时，顶层函数、全局变量、闭包与状态机均发射到持久程序集，脱离内存 DynamicMethod / RuntimeGlobals。
    /// </summary>
    public bool IsPersistedAssemblyMode { get; set; }

    /// <summary>
    /// 持久化模式下的顶层程序静态类 TypeBuilder（承载顶层函数、入口方法与全局静态字段）。
    /// </summary>
    public TypeBuilder? PersistedTypeBuilder { get; set; }

    /// <summary>
    /// 持久化模式下的顶层跨函数全局变量静态字段映射（变量名 → static FieldBuilder）。
    /// </summary>
    public Dictionary<string, FieldBuilder> PersistedGlobalFields { get; set; } = new();

    /// <summary>
    /// 持久化模式下的已定义顶层静态方法映射（DelegateVar 键 → static MethodBuilder）。
    /// </summary>
    public Dictionary<string, MethodBuilder> PersistedStaticMethods { get; set; } = new();

    /// <summary>
    /// 当前编译单元已编译的全部动态/静态方法列表（供 --disasm-all 与诊断统计使用）。
    /// </summary>
    public List<MethodInfo> CompiledMethods { get; set; } = [];

    /// <summary>
    /// 异步状态机生成器
    /// </summary>
    public IAsyncStateMachineGenerator? AsyncStateMachineGenerator { get; set; }

    /// <summary>
    /// IL 代码生成缓存
    /// </summary>
    private ILGenerationCache? _ilGenerationCache;

    /// <summary>
    /// 获取 IL 生成缓存（延迟初始化）
    /// </summary>
    public ILGenerationCache ILCache
    {
        get
        {
            _ilGenerationCache ??= new ILGenerationCache();
            return _ilGenerationCache;
        }
    }

    /// <summary>
    /// break语句的目标标签
    /// </summary>
    public Label? BreakLabel { get; set; }
    
    /// <summary>
    /// continue语句的目标标签
    /// </summary>
    public Label? ContinueLabel { get; set; }

    /// <summary>
    /// 标记是否在finally块中生成IL代码
    /// </summary>
    public bool IsInFinallyBlock { get; set; }

    /// <summary>
    /// 语言 finally 的完成状态上下文（T19）：CLR finally 处理器内不能直接 ret/leave
    /// 出处理器，语言 return/break/continue 改写完成标志并跳到 finally 体末尾，
    /// 由合法的 endfinally 与外层出口统一派发。
    /// </summary>
    public sealed class FinallyCompletionContext
    {
        /// <summary>return 完成标志（非 0 表示 finally 体内执行了 return）。</summary>
        public required LocalBuilder ReturnFlag { get; init; }

        /// <summary>循环控制完成标志：0 无、2 break、3 continue。</summary>
        public required LocalBuilder LoopKind { get; init; }

        /// <summary>finally 体内控制转移的结束标签。</summary>
        public required Label EndLabel { get; init; }

        /// <summary>进入 finally 体时的外层 break 目标；与之相等说明 break 要跳出处理器。</summary>
        public Label? OuterBreakTarget { get; init; }

        /// <summary>进入 finally 体时的外层 continue 目标。</summary>
        public Label? OuterContinueTarget { get; init; }
    }

    /// <summary>
    /// 当前正在生成的 CLR finally 处理器上下文栈（最内层在栈顶）。
    /// </summary>
    public Stack<FinallyCompletionContext> FinallyCompletionStack { get; } = new();

    /// <summary>
    /// finally 处理器内嵌套 try 构造的结束标签栈（最内层在栈顶）：
    /// 处理器里的 return/break/continue 若要离开内层 try，必须先 leave 到该构造的
    /// 结束标签，再由构造后的续传检查继续向 finally 末尾传递，不能直接跨区域 br。
    /// </summary>
    public Stack<Label> FinallyExitLabels { get; } = new();

    /// <summary>
    /// 当前是否正在生成受保护区域（try 块或 catch 块）内的代码。
    /// </summary>
    /// <remarks>
    /// 从 try/catch 内部跳出必须用 <c>leave</c> 而不是 <c>br</c>：
    /// <c>br</c> 不允许跨越受保护区域边界，会生成无法验证的 IL。
    /// </remarks>
    public bool IsInProtectedRegion { get; set; }

    /// <summary>
    /// 函数返回值的局部变量（用于defer支持）
    /// </summary>
    /// <remarks>
    /// 当函数使用defer时，return语句会将返回值存储到这个局部变量
    /// 而不是直接返回，以便在finally块中执行defer
    /// </remarks>
    public LocalBuilder? ReturnValueLocal { get; set; }

    /// <summary>
    /// 当前函数或方法声明的语言层返回类型注解（如 <c>int?</c>），
    /// 用于在 CLR 返回类型被擦除为 <c>object</c> 时保留运行期返回校验。
    /// </summary>
    public string? ReturnTypeAnnotation { get; set; }

    /// <summary>
    /// 函数结束标签（用于defer支持）
    /// </summary>
    /// <remarks>
    /// 当函数使用defer时，return语句会跳转到这个标签
    /// 而不是直接ret，以便在finally块中执行defer
    /// </remarks>
    public Label? ReturnLabel { get; set; }

    /// <summary>
    /// 本次调用的延迟动作栈局部变量（仅在函数体内出现 defer 时分配）。
    /// </summary>
    /// <remarks>
    /// 与解释模式一致：defer 属于函数作用域，注册发生在语句执行处（循环内每轮各注册一次），
    /// 执行发生在函数出口（含异常展开），按 LIFO 顺序。
    /// </remarks>
    public LocalBuilder? DeferredStackLocal { get; set; }

    /// <summary>
    /// 确保延迟动作栈局部变量已分配并在运行期完成初始化（幂等，可在分支/循环内重复发射）。
    /// </summary>
    public void EmitEnsureDeferredStack(ILGenerator ilGenerator)
    {
        DeferredStackLocal ??= ilGenerator.DeclareLocal(typeof(DeferredStack));

        var alreadyInitialized = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, DeferredStackLocal);
        ilGenerator.Emit(OpCodes.Brtrue, alreadyInitialized);
        ilGenerator.Emit(OpCodes.Newobj, typeof(DeferredStack).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, DeferredStackLocal);
        ilGenerator.MarkLabel(alreadyInitialized);
    }

    /// <summary>
    /// 在函数出口（finally）执行全部 defer（按后进先出顺序）。
    /// </summary>
    /// <param name="ilGenerator">IL指令生成器</param>
    public void GenerateDeferIL(ILGenerator ilGenerator)
    {
        if (DeferredStackLocal is null)
        {
            return;
        }

        var noDefers = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, DeferredStackLocal);
        ilGenerator.Emit(OpCodes.Brfalse, noDefers);
        ilGenerator.Emit(OpCodes.Ldloc, DeferredStackLocal);
        ilGenerator.Emit(OpCodes.Callvirt, typeof(DeferredStack).GetMethod(nameof(DeferredStack.RunAll))!);
        ilGenerator.MarkLabel(noDefers);
    }

    /// <summary>
    /// 是否启用严格类型检查
    /// </summary>
    /// <remarks>
    /// 当设置为 false (默认值) 时，编译器允许变量类型改变（动态类型行为）。
    /// 当设置为 true 时，编译器强制要求变量类型在整个生命周期内保持不变（静态类型行为）。
    /// </remarks>
    public bool StrictTypeChecking { get; set; } = false;

    /// <summary>
    /// 记录调试信息
    /// </summary>
    /// <param name="message">调试信息内容</param>
    /// <param name="position">源代码位置</param>
    public void LogDebug(string message, SourcePosition position)
    {
        Console.WriteLine($"[DEBUG] {FilePath}:{position.Line}:{position.Column} - {message}");
    }

    /// <summary>
    /// 报告编译错误
    /// </summary>
    /// <param name="message">错误信息</param>
    /// <param name="position">源代码位置</param>
    /// <exception cref="CompilerException">编译异常</exception>
    public void ReportError(string message, SourcePosition position)
    {
        // 构建详细的错误信息
        var errorBuilder = new StringBuilder();
        
        // 错误位置信息
        errorBuilder.AppendLine($"错误位置: {FilePath}:{position.Line}:{position.Column}");
        errorBuilder.AppendLine(new string('-', 60));
        
        // 错误详情
        errorBuilder.AppendLine($"错误信息: {message}");
        errorBuilder.AppendLine(new string('-', 60));
        
        // 通用 IL 模式提示
        errorBuilder.AppendLine("IL 模式下的类型检查规则：");
        errorBuilder.AppendLine("1. 所有函数必须显式声明返回类型");
        errorBuilder.AppendLine("2. 所有函数参数必须有类型注解或默认值");
        errorBuilder.AppendLine("3. 变量赋值必须保持类型一致");
        errorBuilder.AppendLine("4. 函数调用的参数类型必须与声明匹配");
        errorBuilder.AppendLine("5. 支持的类型：int, double, string, bool, char, void, list<T>, array<T>, dictionary<K,V>");
        errorBuilder.AppendLine(new string('-', 60));
        
        // 通用修复建议
        errorBuilder.AppendLine("通用修复建议：");
        errorBuilder.AppendLine("- 确保所有变量声明都有类型注解");
        errorBuilder.AppendLine("- 检查赋值语句的类型一致性");
        errorBuilder.AppendLine("- 验证函数调用的参数类型");
        errorBuilder.AppendLine("- 确保函数返回类型与return语句匹配");
        errorBuilder.AppendLine(new string('-', 60));
        
        var errorMessage = errorBuilder.ToString();
        throw new CompilerException(errorMessage, position);
    }

    /// <summary>
    /// 验证类型兼容性
    /// </summary>
    /// <param name="expected">预期类型</param>
    /// <param name="actual">实际类型</param>
    /// <param name="position">源代码位置</param>
    /// <returns>如果类型兼容返回true，否则报告错误</returns>
    public bool ValidateType(Type? expected, Type? actual, SourcePosition position)
    {
        if (expected is null || actual is null)
        {
            ReportError("类型无效: 预期类型或实际类型为null", position);
            return false;
        }

        // 类型完全匹配
        if (expected == actual)
            return true;

        // 如果不是严格类型检查模式，允许任何类型改变（动态类型行为）
        if (!StrictTypeChecking)
            return true;

        // 严格模式下进行详细的类型兼容性检查

        // 可赋值类型检查
        if (expected.IsAssignableFrom(actual))
            return true;

        // 基本类型转换检查
        if (IsBasicTypeConversionAllowed(expected, actual))
            return true;

        // 集合类型兼容性检查
        if (IsCollectionTypeCompatible(expected, actual))
            return true;

        ReportError($"类型不兼容: 预期 {expected.Name}, 实际 {actual.Name}", position);
        return false;
    }

    /// <summary>
    /// 检查基本类型转换是否允许
    /// </summary>
    /// <param name="expected">预期类型</param>
    /// <param name="actual">实际类型</param>
    /// <returns>如果基本类型转换允许返回true，否则返回false</returns>
    private bool IsBasicTypeConversionAllowed(Type expected, Type actual)
    {
        // 允许int到double的转换
        if (expected == typeof(double) && actual == typeof(int))
            return true;
        // 允许char到int的转换
        if (expected == typeof(int) && actual == typeof(char))
            return true;
        // 允许char到double的转换
        if (expected == typeof(double) && actual == typeof(char))
            return true;
        // 允许bool到其他类型的转换
        if (actual == typeof(bool) && (expected == typeof(int) || expected == typeof(double)))
            return true;
        return false;
    }

    /// <summary>
    /// 检查集合类型是否兼容
    /// </summary>
    /// <param name="expected">预期类型</param>
    /// <param name="actual">实际类型</param>
    /// <returns>如果集合类型兼容返回true，否则返回false</returns>
    private bool IsCollectionTypeCompatible(Type expected, Type actual)
    {
        // 检查是否为泛型集合
        if (!expected.IsGenericType || !actual.IsGenericType)
            return false;

        // 检查集合类型是否相同（如List<>和List<>）
        if (expected.GetGenericTypeDefinition() != actual.GetGenericTypeDefinition())
            return false;

        // 检查泛型参数是否兼容
        var expectedArgs = expected.GetGenericArguments();
        var actualArgs = actual.GetGenericArguments();

        if (expectedArgs.Length != actualArgs.Length)
            return false;

        // 检查每个泛型参数是否兼容
        for (int i = 0; i < expectedArgs.Length; i++)
        {
            if (expectedArgs[i] != actualArgs[i] && !expectedArgs[i].IsAssignableFrom(actualArgs[i]))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 验证变量是否有类型注解
    /// </summary>
    /// <param name="varName">变量名</param>
    /// <param name="position">源代码位置</param>
    /// <returns>如果变量有类型注解返回true，否则报告错误</returns>
    public bool ValidateVarHasTypeAnnotation(string varName, SourcePosition position)
    {
        if (!LocalVarTypes.ContainsKey(varName))
        {
            ReportError($"变量 '{varName}' 缺少类型注解（IL 模式要求所有变量必须显式声明类型）", position);
            return false;
        }
        return true;
    }

    /// <summary>
    /// 获取变量类型
    /// </summary>
    /// <param name="varName">变量名</param>
    /// <param name="position">源代码位置</param>
    /// <returns>变量类型，如果变量不存在则报告错误</returns>
    public Type GetVarType(string varName, SourcePosition position)
    {
        if (LocalVarTypes.TryGetValue(varName, out var type))
            return type;
        
        ReportError($"变量 '{varName}' 未声明或缺少类型注解", position);
        return typeof(object); // 不会执行到这里，因为前面已经抛出异常
    }

    /// <summary>
    /// 验证赋值类型兼容性
    /// </summary>
    /// <param name="varName">变量名</param>
    /// <param name="valueType">值类型</param>
    /// <param name="position">源代码位置</param>
    /// <returns>如果赋值类型兼容返回true，否则报告错误</returns>
    public bool ValidateAssignmentType(string varName, Type valueType, SourcePosition position)
    {
        var varType = GetVarType(varName, position);
        return ValidateType(varType, valueType, position);
    }

    /// <summary>
    /// 创建一个新的LocalManager实例，复制当前实例的FilePath和Interpreter属性
    /// </summary>
    /// <returns>新的LocalManager实例</returns>
    public LocalManager New()
    {
        return new LocalManager()
        {
            FilePath = FilePath,
            Interpreter = Interpreter,
            Globals = Globals,
            CompilationSession = CompilationSession,
            SessionModuleProvider = SessionModuleProvider
        };
    }

    /// <summary>
    /// 把外层作用域的声明注解带入内层作用域（闭包体、子块），
    /// 使内层写回外层带注解变量时仍按原注解拒绝 null（G1）。
    /// </summary>
    public void InheritLocalVarAnnotations(LocalManager parent)
    {
        foreach (var (name, annotation) in parent.LocalVarAnnotations)
        {
            InheritedLocalVarAnnotations[name] = annotation;
        }

        foreach (var (name, annotation) in parent.InheritedLocalVarAnnotations)
        {
            InheritedLocalVarAnnotations.TryAdd(name, annotation);
        }

        // 外层 const 随捕获进入内层函数：闭包写回外层 const 仍需拒绝（同名遮蔽由查询侧过滤）。
        foreach (var name in parent.ReadonlyNames)
        {
            InheritedReadonlyNames.Add(name);
        }

        foreach (var name in parent.InheritedReadonlyNames)
        {
            InheritedReadonlyNames.Add(name);
        }
    }

    private static void CopyEntries<TKey, TValue>(Dictionary<TKey, TValue> source, Dictionary<TKey, TValue> target)
        where TKey : notnull
    {
        foreach (var (key, value) in source)
        {
            target[key] = value;
        }
    }

    private static void CopySet<T>(HashSet<T> source, HashSet<T> target)
    {
        foreach (var item in source)
        {
            target.Add(item);
        }
    }

    private static void ReplaceEntries<TKey, TValue>(Dictionary<TKey, TValue> source, Dictionary<TKey, TValue> target)
        where TKey : notnull
    {
        target.Clear();
        CopyEntries(source, target);
    }

    /// <summary>
    /// 克隆当前LocalManager实例
    /// </summary>
    /// <returns>克隆后的LocalManager实例</returns>
    /// <remarks>
    /// 克隆过程会复制所有字典和属性，但不会复制InClassEnv，因为它是init-only属性
    /// </remarks>
    public LocalManager Clone()
    {
        var cloned = new LocalManager
        {
            FilePath = FilePath,
            Interpreter = Interpreter,
            InClassEnv = InClassEnv,
            BreakLabel = BreakLabel,
            ContinueLabel = ContinueLabel,
            DynamicAssembly = DynamicAssembly,
            DynamicModule = DynamicModule,
            CompilationSession = CompilationSession,
            SessionModuleProvider = SessionModuleProvider,
            Globals = Globals,
            IsTopLevelScope = IsTopLevelScope,
            BuildingClassMethods = BuildingClassMethods,
            ClassMethodDefaults = ClassMethodDefaults,
            CapturedEnvironmentLocal = CapturedEnvironmentLocal,
            IsInDynamicMethod = IsInDynamicMethod,
            DeletionScope = DeletionScope,
            ClassDeclarations = ClassDeclarations
        };

        CopyEntries(LocalVar, cloned.LocalVar);
        CopyEntries(DelegateVar, cloned.DelegateVar);
        CopyEntries(CapturedLocals, cloned.CapturedLocals);
        CopyEntries(SharedCapturedLocals, cloned.SharedCapturedLocals);
        // 绑定注解随捕获进入内层函数：闭包写回仍按外层声明注解拒绝 null（G1）。
        CopyEntries(LocalVarAnnotations, cloned.LocalVarAnnotations);
        CopyEntries(InheritedLocalVarAnnotations, cloned.InheritedLocalVarAnnotations);
        CopySet(ReadonlyNames, cloned.ReadonlyNames);
        CopySet(InheritedReadonlyNames, cloned.InheritedReadonlyNames);
        CopyEntries(AnnotationClearedFlags, cloned.AnnotationClearedFlags);
        CopyEntries(DeletionValidityFlags, cloned.DeletionValidityFlags);
        CopySet(LockedNames, cloned.LockedNames);
        CopyEntries(LocalDelegateReturnTypes, cloned.LocalDelegateReturnTypes);
        CopyEntries(LocalDelegateTypes, cloned.LocalDelegateTypes);
        CopyEntries(ClassVar, cloned.ClassVar);
        CopyEntries(FieldVar, cloned.FieldVar);
        CopyEntries(FuncParameters, cloned.FuncParameters);
        CopyEntries(ArgumentIndices, cloned.ArgumentIndices);
        CopyEntries(GlobalStaticClasses, cloned.GlobalStaticClasses);
        // 程序级类型推断结果只读，子作用域直接共享，避免重复推断。
        CopyEntries(InferredFunctionParamTypes, cloned.InferredFunctionParamTypes);
        CopyEntries(InferredFunctionReturnTypes, cloned.InferredFunctionReturnTypes);
        CopyEntries(PrecomputedSlotTypes, cloned.PrecomputedSlotTypes);
        CopyEntries(LogicalVarTypes, cloned.LogicalVarTypes);
        CopyEntries(NarrowedVarTypes, cloned.NarrowedVarTypes);
        return cloned;
    }

    /// <summary>
    /// 从克隆实例中恢复当前LocalManager的状态
    /// </summary>
    /// <param name="cloned">克隆的LocalManager实例</param>
    /// <remarks>
    /// 恢复过程会替换当前实例的所有字典和属性，但不会修改InClassEnv，因为它是init-only属性
    /// </remarks>
    public void Restore(LocalManager cloned)
    {
        CapturedEnvironmentLocal = cloned.CapturedEnvironmentLocal;
        ReplaceEntries(cloned.LocalVar, LocalVar);
        ReplaceEntries(cloned.DelegateVar, DelegateVar);
        ReplaceEntries(cloned.CapturedLocals, CapturedLocals);
        ReplaceEntries(cloned.SharedCapturedLocals, SharedCapturedLocals);
        ReplaceEntries(cloned.DeletionValidityFlags, DeletionValidityFlags);
        ReplaceEntries(cloned.LocalDelegateReturnTypes, LocalDelegateReturnTypes);
        ReplaceEntries(cloned.LocalDelegateTypes, LocalDelegateTypes);
        ReplaceEntries(cloned.ClassVar, ClassVar);
        ReplaceEntries(cloned.FieldVar, FieldVar);
        // 恢复其他属性（注意：InClassEnv是init-only属性，不能修改）
        FilePath = cloned.FilePath;
        BreakLabel = cloned.BreakLabel;
        ContinueLabel = cloned.ContinueLabel;
        ReplaceEntries(cloned.GlobalStaticClasses, GlobalStaticClasses);
        ReplaceEntries(cloned.InferredFunctionParamTypes, InferredFunctionParamTypes);
        ReplaceEntries(cloned.InferredFunctionReturnTypes, InferredFunctionReturnTypes);
        ReplaceEntries(cloned.PrecomputedSlotTypes, PrecomputedSlotTypes);
        ReplaceEntries(cloned.LogicalVarTypes, LogicalVarTypes);
        ReplaceEntries(cloned.NarrowedVarTypes, NarrowedVarTypes);
    }

    /// <summary>
    /// 获取指定名称的局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    /// <returns>LocalBuilder实例，如果变量不存在则返回null</returns>
    public LocalBuilder? GetLocalVar(string name)
    {
        return LocalVar.GetValueOrDefault(name);
    }

    /// <summary>
    /// 获取 lambda 闭包变量的槽位描述。
    /// </summary>
    public bool TryGetCapturedLocal(string name, [NotNullWhen(true)] out CapturedLocal? captured)
    {
        return CapturedLocals.TryGetValue(name, out captured) && captured is not null;
    }

    /// <summary>
    /// 添加局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    /// <param name="index">LocalBuilder实例</param>
    public void AddLocalVar(string name, LocalBuilder index)
    {
        LocalVar[name] = index;
    }

    /// <summary>
    /// 移除指定名称的局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    public void RemoveLocalVar(string name)
    {
        LocalVar.Remove(name);
    }

    /// <summary>
    /// 检查是否存在指定名称的局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    /// <returns>如果变量存在则返回true，否则返回false</returns>
    public bool IsHasVar(string name) => LocalVar.ContainsKey(name);

    /// <summary>
    /// 获取局部变量的数量
    /// </summary>
    /// <returns>局部变量的数量</returns>
    public int GetCount() => LocalVar.Count;

    /// <summary>
    /// 获取或创建局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    /// <param name="type">变量类型</param>
    /// <returns>LocalBuilder实例</returns>
    public LocalBuilder GetOrCreateLocalVar(string name, Type type)
    {
        if (LocalVar.TryGetValue(name, out var localVar))
        {
            return localVar;
        }
        
        // 创建新的局部变量
        throw new InvalidOperationException("GetOrCreateLocalVar方法需要ILGenerator实例来创建新的局部变量");
    }

    /// <summary>
    /// 获取或创建局部变量（带ILGenerator实例）
    /// </summary>
    /// <param name="ilGenerator">ILGenerator实例</param>
    /// <param name="name">变量名</param>
    /// <param name="type">变量类型</param>
    /// <returns>LocalBuilder实例</returns>
    public LocalBuilder GetOrCreateLocalVar(ILGenerator ilGenerator, string name, Type type)
    {
        if (LocalVar.TryGetValue(name, out var localVar))
        {
            return localVar;
        }

        // 创建新的局部变量
        localVar = ilGenerator.DeclareLocal(type);
        LocalVar[name] = localVar;
        return localVar;
    }

    /// <summary>
    /// 尝试推断变量的类型
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <returns>推断出的类型，如果无法推断则返回null</returns>
    public Type? TryInferVariableType(string variableName)
    {
        // 首先检查 LocalVarTypes 中是否已有类型记录
        if (LocalVarTypes.TryGetValue(variableName, out var type))
        {
            return type;
        }

        // 检查是否为函数参数
        foreach (var (funcKey, paramList) in FuncParameters)
        {
            var param = paramList.FirstOrDefault(p => p.IdName == variableName);
            if (param is not null)
            {
                return param.Accept(new TypeInferenceVisitor(this));
            }
        }

        // 检查是否为字段
        if (FieldVar.TryGetValue(variableName, out var fieldInfo))
        {
            return fieldInfo.FieldType;
        }

        return null;
    }

    /// <summary>
    /// 记录推断出的变量类型
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <param name="inferredType">推断出的类型</param>
    public void RecordInferredType(string variableName, Type inferredType)
    {
        if (!LocalVarTypes.ContainsKey(variableName))
        {
            LocalVarTypes[variableName] = inferredType;

            if (TypeInferenceConfig.Instance.DebugOutput)
            {
                Console.WriteLine($"  ✓ 记录推断类型: {variableName} = {inferredType.Name}");
            }
        }
    }

    /// <summary>
    /// 批量记录推断出的类型
    /// </summary>
    /// <param name="inferredTypes">变量名到类型的映射</param>
    public void RecordInferredTypes(Dictionary<string, Type> inferredTypes)
    {
        foreach (var (varName, type) in inferredTypes)
        {
            RecordInferredType(varName, type);
        }
    }

    /// <summary>
    /// 加载变量值到栈顶（抽象了局部变量和异步状态机字段的差异）
    /// </summary>
    public void LoadVariable(ILGenerator il, string name, SourcePosition position)
    {
        if (AsyncStateMachineGenerator != null)
        {
            AsyncStateMachineGenerator.EmitCheckDeletionValid(il, name);
            AsyncStateMachineGenerator.LoadVariable(il, name);
            return;
        }

        if (LocalVar.TryGetValue(name, out var local))
        {
            il.Emit(OpCodes.Ldloc, local);
        }
        else
        {
            // 如果没找到，可能是编译错误，或者逻辑错误
            // 这里抛出异常，由调用者捕获或直接导致编译失败
            ReportError($"变量 '{name}' 未声明", position);
        }
    }

    /// <summary>
    /// 将栈顶值存储到变量（抽象了局部变量和异步状态机字段的差异）
    /// </summary>
    public void StoreVariable(ILGenerator il, string name, SourcePosition position)
    {
        if (AsyncStateMachineGenerator != null)
        {
            AsyncStateMachineGenerator.StoreVariable(il, name);
            AsyncStateMachineGenerator.EmitMarkDeletionValid(il, name);
            return;
        }

        if (LocalVar.TryGetValue(name, out var local))
        {
            il.Emit(OpCodes.Stloc, local);
        }
        else
        {
            ReportError($"变量 '{name}' 未声明", position);
        }
    }

    /// <summary>
    /// 定义新变量（抽象了局部变量和异步状态机字段的差异）
    /// </summary>
    public void DefineVariable(ILGenerator il, string name, Type type)
    {
        if (AsyncStateMachineGenerator != null)
        {
            AsyncStateMachineGenerator.DefineVariable(name, type);
            // 若字段已存在，必须保留字段实际类型，不能被后续动态类型（如 object）覆盖
            LocalVarTypes[name] = AsyncStateMachineGenerator.GetVariableType(name) ?? type;
        }
        else
        {
            if (!LocalVar.ContainsKey(name))
            {
                var local = il.DeclareLocal(type);
                LocalVar[name] = local;
                // 记录类型，以便后续推断
                LocalVarTypes[name] = type;
            }
        }
    }

    /// <summary>
    /// 获取变量的类型（优先使用已推断的类型）
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <returns>变量类型，如果不存在则返回null</returns>
    public Type? GetVarType(string variableName)
    {
        return TryInferVariableType(variableName);
    }

    /// <summary>
    /// 在正在构建的类型中登记一个方法签名，供同类的后续/前向 <c>this.method()</c> 直接发 <c>callvirt</c> / <c>call</c>。
    /// </summary>
    public void RegisterBuildingClassMethod(TypeBuilder typeBuilder, PendingClassMethod method)
    {
        if (!BuildingClassMethods.TryGetValue(typeBuilder, out var list))
        {
            list = [];
            BuildingClassMethods[typeBuilder] = list;
        }

        list.Add(method);
    }

    /// <summary>
    /// 在正在构建的 <see cref="TypeBuilder"/>（含其继承链）上按名称、实参个数/命名参数与类型解析方法。
    /// 避免在 <c>CreateType()</c> 前调用 <see cref="TypeBuilder.GetMethod"/> 或 <see cref="MethodBuilder.GetParameters"/>。
    /// </summary>
    public bool TryResolveBuildingMethod(
        TypeBuilder typeBuilder,
        string methodName,
        int positionalArgCount,
        IReadOnlyList<string>? namedArgNames,
        IReadOnlyList<Type>? positionalArgTypes,
        out PendingClassMethod? pendingMethod,
        out MethodInfo? completedBaseMethod)
    {
        pendingMethod = null;
        completedBaseMethod = null;

        var totalArgs = positionalArgCount + (namedArgNames?.Count ?? 0);
        var hasNamed = namedArgNames is { Count: > 0 };

        // 1. 沿 TypeBuilder 继承链查找预登记方法
        Type? current = typeBuilder;
        while (current is TypeBuilder currentTb)
        {
            if (BuildingClassMethods.TryGetValue(currentTb, out var methods))
            {
                var candidates = new List<PendingClassMethod>();
                foreach (var method in methods)
                {
                    if (method.Name == methodName && method.ParameterTypes.Length == totalArgs)
                    {
                        candidates.Add(method);
                    }
                }

                if (candidates.Count > 0)
                {
                    pendingMethod = SelectBestPendingCandidate(candidates, namedArgNames, hasNamed, positionalArgTypes);
                    if (pendingMethod is not null)
                    {
                        return true;
                    }
                }
            }

            current = currentTb.BaseType;
        }

        // 2. 在已完成的基类上查找可访问方法（排除 System.Object 兜底以免截走语言 ToStr 等特判）
        if (current is not null && current != typeof(object))
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static;
            var baseCandidates = new List<MethodInfo>();
            foreach (var candidate in current.GetMethods(flags))
            {
                if (candidate.Name == methodName &&
                    (candidate.IsPublic || candidate.IsFamily || candidate.IsFamilyOrAssembly) &&
                    candidate.GetParameters().Length == totalArgs)
                {
                    baseCandidates.Add(candidate);
                }
            }

            if (baseCandidates.Count > 0)
            {
                completedBaseMethod = SelectBestCompletedCandidate(baseCandidates, namedArgNames, hasNamed, positionalArgTypes);
                if (completedBaseMethod is not null)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 登记类方法的默认值表达式（与形参一一对应，无默认值为 null）。
    /// </summary>
    public void RegisterClassMethodDefaults(Type classType, ClassMethodDefaults defaults)
    {
        if (!ClassMethodDefaults.TryGetValue(classType, out var list))
        {
            list = [];
            ClassMethodDefaults[classType] = list;
        }

        list.Add(defaults);
    }

    /// <summary>
    /// 把 <see cref="TypeBuilder"/> 键下的默认值登记转移到 <c>CreateType()</c> 得到的完成类型。
    /// </summary>
    public void CommitClassMethodDefaults(TypeBuilder typeBuilder, Type completedType)
    {
        if (ReferenceEquals(typeBuilder, completedType) ||
            !ClassMethodDefaults.Remove(typeBuilder, out var defaults))
        {
            return;
        }

        ClassMethodDefaults[completedType] = defaults;
    }

    /// <summary>
    /// 查找指定类型与参数个数的方法默认值登记。
    /// </summary>
    public bool TryGetClassMethodDefaults(Type classType, string methodName, int parameterCount,
        out LangExpression?[] defaults)
    {
        defaults = [];
        if (!ClassMethodDefaults.TryGetValue(classType, out var list))
        {
            // 持久化模式会把 Compile 期的 TypeBuilder 烘焙成同名 RuntimeType，
            // 调用点见到的是新实例；键不一致时按类型名回退。
            list = ClassMethodDefaults
                .FirstOrDefault(pair => pair.Key.Name == classType.Name)
                .Value;
            if (list is null)
            {
                return false;
            }
        }

        var entry = list.FirstOrDefault(item =>
            item.Name == methodName && item.Defaults.Length == parameterCount);
        if (entry is null)
        {
            return false;
        }

        defaults = entry.Defaults;
        return true;
    }

    private static PendingClassMethod? SelectBestPendingCandidate(
        List<PendingClassMethod> candidates,
        IReadOnlyList<string>? namedArgNames,
        bool hasNamed,
        IReadOnlyList<Type>? positionalArgTypes)
    {
        if (hasNamed)
        {
            foreach (var candidate in candidates)
            {
                var allMatch = true;
                foreach (var name in namedArgNames!)
                {
                    if (Array.IndexOf(candidate.ParameterNames, name) < 0)
                    {
                        allMatch = false;
                        break;
                    }
                }

                if (allMatch)
                {
                    return candidate;
                }
            }

            return candidates[0];
        }

        if (positionalArgTypes is { Count: > 0 })
        {
            var exact = FindPendingCandidate(candidates,
                candidate => TypesMatchExactly(candidate.ParameterTypes, positionalArgTypes));
            if (exact is not null) return exact;

            var compatible = FindPendingCandidate(candidates,
                candidate => TypesMatchCompatibly(candidate.ParameterTypes, positionalArgTypes));
            if (compatible is not null) return compatible;
        }

        return candidates[0];
    }

    private static PendingClassMethod? FindPendingCandidate(
        List<PendingClassMethod> candidates,
        Func<PendingClassMethod, bool> predicate)
    {
        foreach (var candidate in candidates)
        {
            if (predicate(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static MethodInfo? SelectBestCompletedCandidate(
        List<MethodInfo> candidates,
        IReadOnlyList<string>? namedArgNames,
        bool hasNamed,
        IReadOnlyList<Type>? positionalArgTypes)
    {
        if (hasNamed)
        {
            foreach (var candidate in candidates)
            {
                var parameters = candidate.GetParameters();
                var allMatch = true;
                foreach (var name in namedArgNames!)
                {
                    var found = false;
                    foreach (var parameter in parameters)
                    {
                        if (parameter.Name == name)
                        {
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                    {
                        allMatch = false;
                        break;
                    }
                }

                if (allMatch)
                {
                    return candidate;
                }
            }

            return candidates[0];
        }

        if (positionalArgTypes is { Count: > 0 })
        {
            foreach (var candidate in candidates)
            {
                var parameterTypes = candidate.GetParameters();
                var types = new Type[parameterTypes.Length];
                for (var i = 0; i < parameterTypes.Length; i++)
                {
                    types[i] = parameterTypes[i].ParameterType;
                }

                if (TypesMatchExactly(types, positionalArgTypes))
                {
                    return candidate;
                }
            }

            foreach (var candidate in candidates)
            {
                var parameterTypes = candidate.GetParameters();
                var types = new Type[parameterTypes.Length];
                for (var i = 0; i < parameterTypes.Length; i++)
                {
                    types[i] = parameterTypes[i].ParameterType;
                }

                if (TypesMatchCompatibly(types, positionalArgTypes))
                {
                    return candidate;
                }
            }
        }

        return candidates[0];
    }

    private static bool TypesMatchExactly(Type[] paramTypes, IReadOnlyList<Type> argTypes)
    {
        if (paramTypes.Length != argTypes.Count) return false;
        for (var i = 0; i < paramTypes.Length; i++)
        {
            if (paramTypes[i] != argTypes[i]) return false;
        }
        return true;
    }

    private static bool TypesMatchCompatibly(Type[] paramTypes, IReadOnlyList<Type> argTypes)
    {
        if (paramTypes.Length != argTypes.Count) return false;
        for (var i = 0; i < paramTypes.Length; i++)
        {
            var paramType = paramTypes[i];
            var argType = argTypes[i];
            if (paramType == argType || paramType == typeof(object) || argType == typeof(object))
            {
                continue;
            }

            if (paramType == typeof(double) && argType == typeof(int))
            {
                continue;
            }

            if (paramType is not TypeBuilder && argType is not TypeBuilder && paramType.IsAssignableFrom(argType))
            {
                continue;
            }

            return false;
        }
        return true;
    }
}

/// <summary>
/// 正在构建的类（<see cref="TypeBuilder"/>）中预登记的方法签名。
/// </summary>
public sealed record PendingClassMethod(
    MethodBuilder Method,
    string Name,
    Type[] ParameterTypes,
    string[] ParameterNames,
    Type ReturnType,
    bool IsStatic);

/// <summary>
/// 已完成类方法的默认值表达式登记：<see cref="Defaults"/> 与形参一一对应，无默认值为 null。
/// </summary>
public sealed record ClassMethodDefaults(string Name, LangExpression?[] Defaults, bool IsStatic);

/// <summary>
/// 类声明跨语句编译共享的状态：IL 每个语句会新建 CompilerVisitor，
/// 同名类的模块归属与唯一类型序号必须挂在 LocalManager 上才能延续。
/// </summary>
public sealed class ClassDeclarationScope
{
    public Dictionary<Type, string> TypeOrigins { get; } = new();
    public Dictionary<string, HashSet<string>> DeclarationsByModule { get; } = new(StringComparer.Ordinal);
    public HashSet<string> UsedTypeNames { get; } = new(StringComparer.Ordinal);
    public int DuplicateTypeSerial { get; set; }
}

/// <summary>
/// 文件模块首次内联后导出的符号：供重复导入时的选择性别名按该模块自己的定义绑定。
/// </summary>
public sealed class FileModuleExports
{
    public Dictionary<string, MethodInfo> Delegates { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<LangId>> Parameters { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, Type> Classes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, FuncLangValue> GenericFunctions { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, AST.Expression.AnyValues.TypeTemplate> GenericClasses { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 模块顶层变量的槽位（变量名 → 局部槽位）。普通导入与解释器/VM 一样把这些名字
    /// 提升到导入方作用域；这份快照供选择性导入（值拷贝到别名键）与模块别名成员访问
    /// （<c>m.name</c>）在后来者覆盖同名符号后仍取回本模块的值。
    /// </summary>
    public Dictionary<string, LocalBuilder> Variables { get; } = new(StringComparer.Ordinal);

    /// <summary>模块顶层变量的槽位类型，与 <see cref="Variables"/> 一一对应。</summary>
    public Dictionary<string, Type> VariableTypes { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 该模块作用域里可读的模块变量 → 提供方模块的隔离全局槽位名
    /// （模块自己声明的在前，其次是它 import 进来的变量）。
    /// </summary>
    /// <remarks>
    /// 导入方在自己的函数体里读这些变量时，必须绑定到提供方模块的槽位（同一份存储），
    /// 而不是内联时建立的裸名局部槽——后者只存在于导入方方法体内，独立
    /// <c>DynamicMethod</c> 里的函数体访问不到。
    /// </remarks>
    public Dictionary<string, string> VariableSlots { get; } = new(StringComparer.Ordinal);
}
