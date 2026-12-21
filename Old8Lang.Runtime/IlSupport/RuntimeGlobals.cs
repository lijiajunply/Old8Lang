using System.Collections.Concurrent;
using System.Reflection.Emit;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// IL 模式运行时全局变量环境。
/// </summary>
/// <remarks>
/// <para>顶层变量默认是 <c>OldLangRun</c> 的局部变量，但具名函数（以及 lambda、类方法）
/// 会被编译成独立的 <see cref="DynamicMethod"/>，无法直接读取这些 <c>LocalBuilder</c>。
/// 当分析发现某个顶层变量会被函数体访问时，它会被提升为「全局槽位」：顶层代码和函数体
/// 都通过本类读写同一份运行期存储，而不是把 <c>LocalBuilder</c> 跨动态方法复用。</para>
/// <para>与 <see cref="RuntimeGlobalWriter"/> 不同，这里使用 <see cref="AsyncLocal{T}"/>：
/// 异步函数 <c>await</c> 后可能在线程池线程恢复，<see cref="ThreadStaticAttribute"/>
/// 会让续体看不到主线程的槽位。槽位字典本身通过引用共享，续体里的写入对主线程可见；
/// 并行执行的编译产物仍靠各自的执行上下文隔离。槽位在编译产物每次执行前重置，
/// 未赋值的槽位读取时按「变量未声明」处理。</para>
/// </remarks>
public static class RuntimeGlobals
{
    private sealed class Slot
    {
        public object? Value;
        public bool HasValue;

        /// <summary>已被 `del` 删除；与「尚未赋值」和「值为 null」区分。</summary>
        public bool Deleted;

        /// <summary>绑定注解已被运行期 `del` 清除；无注解写入不再受注解守卫约束。</summary>
        public bool AnnotationCleared;

        /// <summary>最近一次带注解声明生效的注解；无注解写入按它校验（换类型重声明后随之切换）。</summary>
        public string? ActiveAnnotation;

        /// <summary>当前有效注解是否接受 null；可空注解跳过空值守卫。</summary>
        public bool ActiveAcceptsNull;
    }

    private static readonly AsyncLocal<ConcurrentDictionary<string, Slot>?> Slots = new();

    /// <summary>
    /// 持久化 DLL 模式把顶层变量编译成生成类的静态字段，不创建槽位字典；
    /// 注解清除/激活状态退回到进程级静态存储。持久化产物是独立入口程序，主流程只执行一次。
    /// </summary>
    private static readonly ConcurrentDictionary<string, byte> PersistedClearedAnnotations =
        new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, (string Annotation, bool AcceptsNull)> PersistedActiveAnnotations =
        new(StringComparer.Ordinal);

    private static ConcurrentDictionary<string, Slot>? _slots
    {
        get => Slots.Value;
        set => Slots.Value = value;
    }

    /// <summary>
    /// 捕获当前执行所使用的全局槽位，使 Spawn 创建的 CLR 线程能够访问同一份语言全局变量。
    /// </summary>
    public static object? CaptureContext() => _slots;

    /// <summary>
    /// 在当前 CLR 线程安装先前捕获的全局槽位，并返回该线程原有的上下文。
    /// </summary>
    public static object? InstallContext(object? context)
    {
        var previous = _slots;
        _slots = context as ConcurrentDictionary<string, Slot>;
        return previous;
    }

    private static readonly System.Reflection.MethodInfo GetMethod =
        typeof(RuntimeGlobals).GetMethod(nameof(Get))!;

    private static readonly System.Reflection.MethodInfo SetMethod =
        typeof(RuntimeGlobals).GetMethod(nameof(Set))!;

    private static readonly System.Reflection.MethodInfo DeleteMethod =
        typeof(RuntimeGlobals).GetMethod(nameof(Delete))!;

    private static readonly System.Reflection.MethodInfo MarkAnnotationClearedMethod =
        typeof(RuntimeGlobals).GetMethod(nameof(MarkAnnotationCleared))!;

    private static readonly System.Reflection.MethodInfo MarkAnnotationActiveMethod =
        typeof(RuntimeGlobals).GetMethod(nameof(MarkAnnotationActive))!;

    private static readonly System.Reflection.MethodInfo GetGuardAnnotationMethod =
        typeof(RuntimeGlobals).GetMethod(nameof(GetGuardAnnotation))!;

    /// <summary>
    /// 删除一个全局槽位中的值，保留槽位用于后续恢复。
    /// </summary>
    public static void Delete(string name)
    {
        if (_slots is null || !_slots.TryGetValue(name, out var slot))
        {
            throw new NameError(new SourcePosition(0, 0), name);
        }

        if (slot.Deleted)
        {
            throw new VariableDeletedError(new SourcePosition(0, 0), name);
        }

        slot.Value = null;
        slot.HasValue = false;
        slot.Deleted = true;
        slot.AnnotationCleared = true;
    }

    /// <summary>
    /// 标记全局绑定的注解已被运行期 `del` 清除；无注解写入不再受注解空值守卫约束。
    /// </summary>
    public static void MarkAnnotationCleared(string name)
    {
        if (_slots is not null && _slots.TryGetValue(name, out var slot))
        {
            slot.AnnotationCleared = true;
            return;
        }

        PersistedClearedAnnotations[name] = 0;
    }

    /// <summary>
    /// 带注解的显式声明重新启用注解守卫，并记录该声明生效的注解与可空性，
    /// 供后续无注解写入按「当前有效注解」校验（换类型重声明后不再沿用旧注解）。
    /// </summary>
    public static void MarkAnnotationActive(string name, string annotation, bool acceptsNull)
    {
        if (_slots is not null && _slots.TryGetValue(name, out var slot))
        {
            slot.AnnotationCleared = false;
            slot.ActiveAnnotation = annotation;
            slot.ActiveAcceptsNull = acceptsNull;
            return;
        }

        PersistedClearedAnnotations.TryRemove(name, out _);
        PersistedActiveAnnotations[name] = (annotation, acceptsNull);
    }

    /// <summary>
    /// 查询全局绑定的注解是否已被运行期 `del` 清除（死分支里的 `del` 不执行，因此不清除）。
    /// </summary>
    public static bool IsAnnotationCleared(string name)
    {
        if (_slots is not null && _slots.TryGetValue(name, out var slot))
        {
            return slot.AnnotationCleared;
        }

        return PersistedClearedAnnotations.ContainsKey(name);
    }

    /// <summary>
    /// 解析一次无注解写入应使用的空值守卫注解：返回 <c>null</c> 表示跳过守卫。
    /// 优先使用运行期最近一次带注解声明的有效注解；尚未执行过带注解声明时退回编译期注解。
    /// </summary>
    public static string? GetGuardAnnotation(string name, string fallbackAnnotation, bool fallbackAcceptsNull)
    {
        if (_slots is not null && _slots.TryGetValue(name, out var slot))
        {
            if (slot.AnnotationCleared)
            {
                return null;
            }

            if (slot.ActiveAnnotation is not null)
            {
                return slot.ActiveAcceptsNull ? null : slot.ActiveAnnotation;
            }

            return fallbackAcceptsNull ? null : fallbackAnnotation;
        }

        if (PersistedClearedAnnotations.ContainsKey(name))
        {
            return null;
        }

        if (PersistedActiveAnnotations.TryGetValue(name, out var active))
        {
            return active.AcceptsNull ? null : active.Annotation;
        }

        return fallbackAcceptsNull ? null : fallbackAnnotation;
    }

    /// <summary>
    /// 重置持久化 DLL 模式的注解运行期状态；生成的入口方法在每次执行前调用。
    /// </summary>
    public static void ResetPersistedAnnotationState()
    {
        PersistedClearedAnnotations.Clear();
        PersistedActiveAnnotations.Clear();
    }

    /// <summary>
    /// 为一次执行准备全局槽位。每次执行编译产物前调用，清空上一次的值。
    /// </summary>
    /// <param name="slotTypes">需要创建的槽位（名称 → 静态类型）</param>
    public static void Initialize(IReadOnlyDictionary<string, Type> slotTypes)
    {
        var slots = new ConcurrentDictionary<string, Slot>(StringComparer.Ordinal);
        foreach (var name in slotTypes.Keys)
        {
            slots[name] = new Slot();
        }

        _slots = slots;
        ResetPersistedAnnotationState();
    }

    /// <summary>
    /// 读取一个全局变量的值；尚未赋值时抛出名称错误，已删除时抛出删除错误。
    /// </summary>
    public static object? Get(string name)
    {
        if (_slots is not null && _slots.TryGetValue(name, out var slot))
        {
            if (slot.HasValue)
            {
                return slot.Value;
            }

            if (slot.Deleted)
            {
                throw new VariableDeletedError(new SourcePosition(0, 0), name);
            }
        }

        throw new NameError(new SourcePosition(0, 0), name);
    }

    /// <summary>
    /// 写入一个全局变量的值；赋值会恢复已删除的绑定。
    /// </summary>
    public static void Set(string name, object? value)
    {
        _slots ??= new ConcurrentDictionary<string, Slot>(StringComparer.Ordinal);
        var slot = _slots.GetOrAdd(name, static _ => new Slot());

        slot.Value = value;
        slot.HasValue = true;
        slot.Deleted = false;
    }

    /// <summary>
    /// 当前线程已赋值的全部全局槽位快照（名称 → 原生值）。
    /// 供「IL 装饰器转发到解释器」等需要在两种表示之间同步的场景使用。
    /// </summary>
    public static IReadOnlyDictionary<string, object?> Snapshot()
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (_slots is null)
        {
            return result;
        }

        foreach (var (name, slot) in _slots)
        {
            if (slot.HasValue)
            {
                result[name] = slot.Value;
            }
        }

        return result;
    }

    /// <summary>
    /// 尝试读取一个全局变量，未初始化的槽位返回 false。
    /// </summary>
    public static bool TryGet(string name, out object? value)
    {
        if (_slots is not null && _slots.TryGetValue(name, out var slot) && slot.HasValue)
        {
            value = slot.Value;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// 把槽位中已赋值的全局变量写回解释器管理器（用于编译产物执行结束后的回写）。
    /// </summary>
    public static void WriteBack(string name)
    {
        if (TryGet(name, out var value))
        {
            RuntimeGlobalWriter.Write(name, value);
        }
    }

    /// <summary>
    /// 把当前执行上下文中的全部全局槽位写回宿主变量管理器。
    /// Spawn 的子线程完成时调用，避免顶层方法先结束而留下过期的集合快照。
    /// </summary>
    public static void WriteBackAll()
    {
        if (_slots is null)
        {
            return;
        }

        foreach (var name in _slots.Keys)
        {
            WriteBack(name);
        }
    }

    /// <summary>
    /// 生成「删除全局变量」的 IL。
    /// </summary>
    public static void EmitDelete(ILGenerator ilGenerator, string name)
    {
        ilGenerator.Emit(OpCodes.Ldstr, name);
        ilGenerator.Emit(OpCodes.Call, DeleteMethod);
    }

    /// <summary>
    /// 生成「标记全局注解已清除」的 IL。
    /// </summary>
    public static void EmitMarkAnnotationCleared(ILGenerator ilGenerator, string name)
    {
        ilGenerator.Emit(OpCodes.Ldstr, name);
        ilGenerator.Emit(OpCodes.Call, MarkAnnotationClearedMethod);
    }

    /// <summary>
    /// 生成「重新启用全局注解守卫」的 IL，并携带该声明生效的注解与可空性。
    /// </summary>
    public static void EmitMarkAnnotationActive(
        ILGenerator ilGenerator, string name, string annotation, bool acceptsNull)
    {
        ilGenerator.Emit(OpCodes.Ldstr, name);
        ilGenerator.Emit(OpCodes.Ldstr, annotation);
        ilGenerator.Emit(acceptsNull ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        ilGenerator.Emit(OpCodes.Call, MarkAnnotationActiveMethod);
    }

    /// <summary>
    /// 生成「解析当前有效守卫注解」的 IL：返回注解字符串表示需要守卫，返回 null 表示跳过。
    /// </summary>
    public static void EmitLoadGuardAnnotation(
        ILGenerator ilGenerator, string name, string fallbackAnnotation, bool fallbackAcceptsNull)
    {
        ilGenerator.Emit(OpCodes.Ldstr, name);
        ilGenerator.Emit(OpCodes.Ldstr, fallbackAnnotation);
        ilGenerator.Emit(fallbackAcceptsNull ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        ilGenerator.Emit(OpCodes.Call, GetGuardAnnotationMethod);
    }

    /// <summary>
    /// 生成「读取全局变量」的 IL：返回装箱的 object，再按槽位静态类型拆箱/转换。
    /// </summary>
    public static void EmitLoad(ILGenerator ilGenerator, string name, Type slotType)
    {
        ilGenerator.Emit(OpCodes.Ldstr, name);
        ilGenerator.Emit(OpCodes.Call, GetMethod);

        if (slotType == typeof(object) || slotType == typeof(void))
        {
            return;
        }

        ilGenerator.Emit(slotType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, slotType);
    }

    /// <summary>
    /// 生成「写入全局变量」的 IL。栈顶是已计算好的值（静态类型为 <paramref name="valueType"/>）。
    /// </summary>
    public static void EmitStore(ILGenerator ilGenerator, string name, Type slotType, Type valueType)
    {
        if (slotType == typeof(void))
        {
            slotType = typeof(object);
        }

        // 把值转换成槽位的静态类型，再装箱交给运行期存储。
        if (valueType != slotType)
        {
            if (valueType == typeof(object) && slotType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, slotType);
                valueType = slotType;
            }
            else if (slotType == typeof(double) && valueType == typeof(int))
            {
                ilGenerator.Emit(OpCodes.Conv_R8);
                valueType = slotType;
            }
        }

        if (slotType.IsValueType)
        {
            if (valueType != slotType && !valueType.IsValueType)
            {
                // 理论上前面已处理 object → 值类型；这里保证栈上类型与 Box 指令一致。
                ilGenerator.Emit(OpCodes.Unbox_Any, slotType);
            }
            else if (valueType != slotType)
            {
                // 两个不同的值类型没有隐式转换：按实际类型装箱后拆成槽位类型，
                // 无法转换时由运行期抛出类型错误，而不是生成无效 IL。
                ilGenerator.Emit(OpCodes.Box, valueType);
                ilGenerator.Emit(OpCodes.Unbox_Any, slotType);
            }

            ilGenerator.Emit(OpCodes.Box, slotType);
        }
        else if (valueType.IsValueType)
        {
            // 槽位是引用类型（含 object），把值类型装箱。
            ilGenerator.Emit(OpCodes.Box, valueType);
        }

        // Set(string, object) 需要把名称压在值下面，因此先把值存进临时槽。
        var valueLocal = ilGenerator.DeclareLocal(typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, valueLocal);
        ilGenerator.Emit(OpCodes.Ldstr, name);
        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        ilGenerator.Emit(OpCodes.Call, SetMethod);
    }
}
