using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;
using System.Collections;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// IL 模式顶层变量回写。
/// 编译产物执行结束后，把顶层局部变量的最终值写回解释器的 <see cref="VariateManager"/>，
/// 使宿主（REPL、测试、调试器）能像解释模式一样读取程序结果。
/// </summary>
/// <remarks>
/// <para>IL 模式的顶层变量是模块类的静态字段（由 Roslyn 编译的 C# 源码承载），
/// 而函数体是独立的动态方法，二者都不能直接访问解释器作用域。</para>
/// <para>这里用 <see cref="AsyncLocal{T}"/> 保存当前执行上下文上的管理器：
/// 包装后的 <c>Action</c> 在执行前设置它，生成的 IL 在返回前调用 <see cref="Write"/>。
/// 异步函数 <c>await</c> 后可能在线程池线程恢复，<see cref="ThreadStaticAttribute"/>
/// 会让续体看不到主线程的管理器；并行执行的编译产物仍靠各自的执行上下文隔离。</para>
/// </remarks>
public static class RuntimeGlobalWriter
{
    private static readonly AsyncLocal<VariateManager?> Manager = new();
    private static readonly AsyncLocal<Dictionary<object, LangValueType>?> ConvertedCollections = new();
    private static readonly AsyncLocal<System.Reflection.Assembly?> SessionAssembly = new();

    /// <summary>
    /// 当前执行上下文中正在运行的解释器管理器；IL 产物里的反射类内置函数需要它。
    /// </summary>
    public static VariateManager? CurrentManager => Manager.Value;

    internal static System.Reflection.Assembly? CurrentSessionAssembly
    {
        get => SessionAssembly.Value;
        set => SessionAssembly.Value = value;
    }

    /// <summary>
    /// 设置当前执行上下文用于接收顶层变量的管理器。
    /// </summary>
    public static void SetManager(VariateManager manager)
    {
        Manager.Value = manager;
        ConvertedCollections.Value = new Dictionary<object, LangValueType>(ReferenceEqualityComparer.Instance);
    }

    /// <summary>
    /// 捕获当前回写目标，供 Spawn 创建的 CLR 线程在完成时刷新共享全局变量。
    /// </summary>
    public static object? CaptureContext() => Manager.Value;

    /// <summary>
    /// 在当前执行上下文安装回写目标，并返回原有的目标。
    /// </summary>
    public static object? InstallContext(object? context)
    {
        var previous = Manager.Value;
        var target = context as VariateManager;
        if (ReferenceEquals(previous, target))
        {
            return previous;
        }

        Manager.Value = target;
        ConvertedCollections.Value = target is null
            ? null
            : new Dictionary<object, LangValueType>(ReferenceEqualityComparer.Instance);
        return previous;
    }

    /// <summary>
    /// 把一个顶层变量的值写回管理器。
    /// </summary>
    /// <param name="name">变量名</param>
    /// <param name="value">已装箱的运行时值（可能是原生 int/string/...，也可能已是 LangValueType）</param>
    public static void Write(string name, object? value)
    {
        var manager = Manager.Value;
        if (manager is null)
        {
            return;
        }

        Write(manager, name, value);
    }

    /// <summary>
    /// 把一个顶层变量的值直接写回指定管理器（不依赖当前异步上下文安装的 Manager）。
    /// 持久化产物与直接调用 <c>ExportGlobals(target)</c> 的宿主使用此入口。
    /// </summary>
    public static void Write(VariateManager target, string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(target);
        var converted = ReferenceEquals(Manager.Value, target)
            ? ConvertedCollections.Value
            : null;
        converted ??= new Dictionary<object, LangValueType>(ReferenceEqualityComparer.Instance);
        // 已经是语言值的必须原样保留：ObjToValue 对 LangValueType 没有专门分支，
        // 会把它包成 NativeAnyLangValue，导致宿主侧 (IntLangValue) 强转失败。
        target.Set(new LangId(name), ConvertValue(value, converted));
    }

    /// <summary>
    /// <c>int</c> 槽位的写回，不经装箱。不与 <see cref="Write(VariateManager, string, object)"/> 重载：
    /// <c>char</c> 会隐式转换为 <c>int</c> 而丢失类型。
    /// </summary>
    public static void WriteInt(VariateManager target, string name, int value)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Set(new LangId(name), IntLangValue.Create(value));
    }

    private static LangValueType ConvertValue(object? value, Dictionary<object, LangValueType>? converted)
    {
        switch (value)
        {
            case LangValueType languageValue: return languageValue;
            case null: return LangValueType.ObjToValue(null);
            // 与 ObjToValue 的标量分支相同；直接转换可跳过其中逐项的反射判断。
            case int number: return IntLangValue.Create(number);
            case double number: return DoubleLangValue.Create(number);
            case bool flag: return BoolLangValue.Create(flag);
            case string text: return StringLangValue.Create(text);
            case char character: return CharLangValue.Create(character);
        }

        // 惰性序列不能在这里枚举：回写只持久化变量值，枚举会把投影/筛选副作用再执行一遍，
        // 单次来源（生成器）还会在程序结束时误报"已被消费"。包成原生对象保留同一实例。
        // 异步序列同理：阻塞枚举会启动数据流并等待任务，破坏回写的即时性。
        if (value is NativeLazySequenceValue lazySequence)
            return new NativeAnyLangValue(lazySequence);
        if (value is NativeAsyncSequenceValue asyncSequence)
            return new NativeAnyLangValue(asyncSequence);

        if (converted is null)
            return LangValueType.ObjToValue(value);
        if (converted.TryGetValue(value, out var existing))
            return existing;

        if (value is Array { Rank: 1 } array && array.GetLowerBound(0) == 0)
        {
            var result = new ArrayLangValue(new LangValueType[array.Length]);
            converted.Add(value, result);
            for (var i = 0; i < array.Length; i++)
                result.RunResult[i] = ConvertValue(array.GetValue(i), converted);
            return result;
        }

        if (value is IDictionary dictionary)
        {
            var result = new DictionaryLangValue();
            converted.Add(value, result);
            foreach (DictionaryEntry entry in dictionary)
                result.Set(ConvertValue(entry.Key, converted), ConvertValue(entry.Value, converted));
            return result;
        }

        if (value is IList list)
        {
            var result = new ListLangValue(new List<LangValueType>());
            converted.Add(value, result);
            foreach (var item in list)
                result.Values.Add(ConvertValue(item, converted));
            return result;
        }

        return LangValueType.ObjToValue(value);
    }
}
