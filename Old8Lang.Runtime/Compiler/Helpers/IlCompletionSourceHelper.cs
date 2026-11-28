using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Compiler.Helpers;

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

    public static void SetResult(TaskCompletionSourceLangValue tcs, object? value)
        => tcs.SetResult(IlValueBridge.Wrap(value));

    public static bool TrySetResult(TaskCompletionSourceLangValue tcs, object? value)
        => tcs.SetResult(IlValueBridge.Wrap(value));

    public static void SetException(TaskCompletionSourceLangValue tcs, object? message)
        => tcs.SetException(new Exception(ToMessage(message)));

    public static bool TrySetException(TaskCompletionSourceLangValue tcs, object? message)
        => tcs.SetException(new Exception(ToMessage(message)));

    public static void SetCanceled(TaskCompletionSourceLangValue tcs)
        => tcs.SetCanceled();

    public static bool TrySetCanceled(TaskCompletionSourceLangValue tcs)
        => tcs.SetCanceled();

    public static void Cancel(CancellationTokenSourceLangValue cts)
        => cts.Cancel();

    public static void CancelAfter(CancellationTokenSourceLangValue cts, int millisecondsDelay)
        => cts.CancelAfter(millisecondsDelay);

    public static void Dispose(CancellationTokenSourceLangValue cts)
        => cts.Dispose();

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
