using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// IL 模式下 <see cref="TaskCompletionSourceLangValue"/> 与 <see cref="CancellationTokenSourceLangValue"/> 的运行期辅助方法。
/// </summary>
public static class IlCompletionSourceHelper
{
    public static TaskCompletionSourceLangValue CreateTaskCompletionSource()
        => new(new SourcePosition());

    public static CancellationTokenSourceLangValue CreateCancellationTokenSource()
        => new(new SourcePosition());

    public static CancellationTokenSourceLangValue CreateCancellationTokenSourceWithDelay(int millisecondsDelay)
        => new(new SourcePosition(), millisecondsDelay);

    // 无返回值的方法统一返回 VoidLangValue：IL 调用点在栈上恰好留下一个语言值，
    // 调用结果被捕获或继续使用时才不会被 CLR 判为无效程序。
    public static VoidLangValue SetResult(TaskCompletionSourceLangValue tcs, object? value)
    {
        tcs.SetResult(IlValueBridge.Wrap(value));
        return VoidLangValue.Instance;
    }

    public static bool TrySetResult(TaskCompletionSourceLangValue tcs, object? value)
        => tcs.SetResult(IlValueBridge.Wrap(value));

    public static VoidLangValue SetException(TaskCompletionSourceLangValue tcs, object? message)
    {
        tcs.SetException(new Exception(ToMessage(message)));
        return VoidLangValue.Instance;
    }

    public static bool TrySetException(TaskCompletionSourceLangValue tcs, object? message)
        => tcs.SetException(new Exception(ToMessage(message)));

    public static VoidLangValue SetCanceled(TaskCompletionSourceLangValue tcs)
    {
        tcs.SetCanceled();
        return VoidLangValue.Instance;
    }

    public static bool TrySetCanceled(TaskCompletionSourceLangValue tcs)
        => tcs.SetCanceled();

    public static VoidLangValue Cancel(CancellationTokenSourceLangValue cts)
    {
        cts.Cancel();
        return VoidLangValue.Instance;
    }

    public static VoidLangValue CancelAfter(CancellationTokenSourceLangValue cts, int millisecondsDelay)
    {
        cts.CancelAfter(millisecondsDelay);
        return VoidLangValue.Instance;
    }

    public static VoidLangValue Dispose(CancellationTokenSourceLangValue cts)
    {
        cts.Dispose();
        return VoidLangValue.Instance;
    }

    public static CancellationToken ToCancellationToken(object? value)
    {
        if (value is CancellationToken token)
        {
            return token;
        }

        if (value is CancellationTokenLangValue tokenLangValue && tokenLangValue.GetValue() is CancellationToken inner)
        {
            return inner;
        }

        return CancellationToken.None;
    }

    private static string ToMessage(object? value)
    {
        if (value is LangValueType lv)
        {
            return lv is StringLangValue sv ? sv.Value : lv.ToDisplayString();
        }

        return value?.ToString() ?? "";
    }
}
