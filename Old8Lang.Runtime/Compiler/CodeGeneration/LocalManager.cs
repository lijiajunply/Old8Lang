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
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Semantic;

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
public partial class LocalManager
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
