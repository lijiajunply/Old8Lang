namespace Old8Lang;

/// <summary>
/// 执行期输入源：默认回退到 <see cref="Console.In"/>，
/// 宿主与测试可在异步执行上下文内绑定独立 <see cref="TextReader"/>，避免全局劫持 <see cref="Console"/>。
/// </summary>
public static class ExecutionInput
{
    private static readonly AsyncLocal<TextReader?> Reader = new();

    public static TextReader In => Reader.Value ?? Console.In;

    public static string? ReadLine() => In.ReadLine();

    public static int Read() => In.Read();

    public static IDisposable Push(TextReader? reader)
    {
        var previous = Reader.Value;
        Reader.Value = reader;
        return new Scope(() => Reader.Value = previous);
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
