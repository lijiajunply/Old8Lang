namespace Old8Lang.Compiler.Roslyn.Lowering;

/// <summary>核心层形参：原生类型，以及动态实参进入前是否需要按注解校验。</summary>
internal readonly record struct CoreParameter(StaticType Type, bool NeedsValidation);

/// <summary>
/// 一个函数的强类型核心签名。返回类型先按注解假定，证明不了时只降为动态值，不再升回。
/// </summary>
internal sealed class FunctionSignature(string coreName, IReadOnlyList<CoreParameter> parameters, StaticType returnType)
{
    private readonly HashSet<string> _writtenShapes = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _requestedShapes = new(StringComparer.Ordinal);

    public string CoreName { get; } = coreName;
    public IReadOnlyList<CoreParameter> Parameters { get; } = parameters;
    public StaticType ReturnType { get; set; } = returnType;

    /// <summary>最近一次生成函数体时，全部 return 是否都能证明为 <see cref="ReturnType"/>。</summary>
    public bool ReturnProven { get; set; } = true;

    /// <summary>试生成失败（存在编译期错误），不再使用核心层，由通用形态按原有顺序报告。</summary>
    public bool IsRejected { get; set; }

    /// <summary>局部函数在首次使用时才能确定返回类型；顶层函数由统一的不动点求解。</summary>
    public bool IsSettled { get; set; } = true;

    public bool IsSettling { get; set; }

    /// <summary>局部函数登记时的作用域深度，试生成须还原到声明处可见的变量。</summary>
    public int ScopeDepth { get; init; }

    /// <summary>
    /// 定位适配层名称。形状逐参标记：<c>t</c> 已证明的原生实参、<c>o</c> 须校验的动态实参、<c>a</c> 任意值。
    /// </summary>
    public string AdapterName(string shape) => $"__b{shape}{CoreName}";

    public void RequestAdapter(string shape) => _requestedShapes.Add(shape);

    /// <summary>取出已请求但尚未生成的适配层形状。</summary>
    public IReadOnlyList<string> TakePendingShapes()
    {
        var pending = _requestedShapes.Where(_writtenShapes.Add).ToArray();
        return pending;
    }
}
