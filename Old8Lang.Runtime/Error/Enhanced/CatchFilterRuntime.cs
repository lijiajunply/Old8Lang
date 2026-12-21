using Old8Lang.AST.Expression.Value;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Error.Enhanced;

/// <summary>
/// catch where 过滤器的共享判定：严格布尔真与可捕获失败的分类。
/// </summary>
public static class CatchFilterRuntime
{
    public const string FilterCatchMarker = "<catch-filter>";

    public static bool IsAccepted(object? value) => value switch
    {
        BoolLangValue boolean => boolean.Value,
        bool boolean => boolean,
        _ => false
    };

    public static bool IsCatchableFailure(Exception exception)
    {
        if (LangErrorRuntime.IsInternalControlSignal(exception))
        {
            return false;
        }

        return exception is Old8Exception or LangThrownException;
    }
}
