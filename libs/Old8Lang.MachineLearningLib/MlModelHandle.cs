using Microsoft.ML;

namespace Old8Lang.MachineLearningLib;

/// <summary>
/// 训练产物句柄：把 ML.NET 的 <see cref="ITransformer"/> 以不透明宿主对象的形式交给语言侧。
/// </summary>
/// <remarks>
/// ML.NET 的 <c>TransformerChain</c> 同时实现 <see cref="IEnumerable{T}"/>，如果绑定方法直接返回
/// <see cref="ITransformer"/>，语言运行时会把它当成集合逐项展开（语言侧看到的是列表），
/// 于是 Evaluate / SaveModel 再也拿不到模型本体。句柄不实现任何集合接口，
/// 语言侧得到的是一个不透明对象：只能观察类型名，或原样传回本模块的 Evaluate / SaveModel。
/// </remarks>
public sealed class MlModelHandle(ITransformer model)
{
    /// <summary>
    /// 被包装的 ML.NET 模型
    /// </summary>
    public ITransformer Model { get; } = model ?? throw new ArgumentNullException(nameof(model));

    public override string ToString() => "MlModelHandle";
}
