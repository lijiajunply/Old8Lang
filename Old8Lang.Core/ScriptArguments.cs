namespace Old8Lang;

/// <summary>
/// 当前执行会话的脚本运行期实参（CLI 在脚本文件后传入的额外参数）。
/// 默认空列表；CLI 执行文件时以异步上下文作用域压入，避免不同执行会话互相污染。
/// </summary>
public static class ScriptArguments
{
    private static readonly AsyncLocal<IReadOnlyList<string>?> CurrentArgs = new();

    public static IReadOnlyList<string> Current => CurrentArgs.Value ?? [];

    public static IDisposable Push(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var previous = CurrentArgs.Value;
        CurrentArgs.Value = arguments.Count == 0 ? null : arguments.ToArray();
        return new Scope(() => CurrentArgs.Value = previous);
    }

    public static void Set(IReadOnlyList<string>? arguments) =>
        CurrentArgs.Value = arguments is { Count: > 0 } ? arguments.ToArray() : null;

    private sealed class Scope(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
