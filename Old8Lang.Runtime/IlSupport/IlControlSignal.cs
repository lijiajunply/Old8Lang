using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

public enum IlControlKind
{
    Return,
    Break,
    Continue
}

/// <summary>
/// Roslyn 转译后端的 finally 控制流信号：C# 禁止在 finally 中直接 return/break/continue，
/// 以异常信号越过 finally 后在方法或循环边界统一转换。
/// </summary>
public sealed class IlControlSignalException : Exception
{
    private IlControlSignalException(IlControlKind kind, object? value) : base(kind.ToString())
    {
        Kind = kind;
        Value = value;
    }

    public IlControlKind Kind { get; }
    public object? Value { get; }

    public static Exception Return(object? value) => new IlControlSignalException(IlControlKind.Return, value);
    public static Exception Break() => new IlControlSignalException(IlControlKind.Break, null);
    public static Exception Continue() => new IlControlSignalException(IlControlKind.Continue, null);

    public static void ThrowAllClosed(SourcePosition position) =>
        throw new ChannelClosedError(
            new NullLangValue(position),
            "select 语句中所有 Channel 已关闭，无法进行任何操作");
}
