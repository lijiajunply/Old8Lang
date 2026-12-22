namespace Old8Lang;

/// <summary>
/// 执行期输出汇：默认回退到 <see cref="Console.Out"/> / <see cref="Console.Error"/>，
/// 测试与宿主可在异步执行上下文内绑定独立 <see cref="TextWriter"/>，无需劫持进程级 Console。
/// </summary>
public static class ExecutionOutput
{
    private static readonly AsyncLocal<TextWriter?> OutWriter = new();
    private static readonly AsyncLocal<TextWriter?> ErrorWriter = new();

    public static TextWriter Out => OutWriter.Value ?? Console.Out;
    public static TextWriter Error => ErrorWriter.Value ?? Console.Error;

    public static TextWriter? CurrentOut => OutWriter.Value;
    public static TextWriter? CurrentError => ErrorWriter.Value;

    public static void SetOut(TextWriter? writer) => OutWriter.Value = writer;
    public static void SetError(TextWriter? writer) => ErrorWriter.Value = writer;

    public static IDisposable PushOut(TextWriter? writer)
    {
        var previous = OutWriter.Value;
        OutWriter.Value = writer;
        return new Scope(() => OutWriter.Value = previous);
    }

    public static IDisposable PushError(TextWriter? writer)
    {
        var previous = ErrorWriter.Value;
        ErrorWriter.Value = writer;
        return new Scope(() => ErrorWriter.Value = previous);
    }

    public static void Write(string? text)
    {
        var writer = Out;
        lock (writer) writer.Write(text);
    }

    public static void WriteLine(string? text)
    {
        var writer = Out;
        lock (writer) writer.WriteLine(text);
    }

    public static void WriteLine()
    {
        var writer = Out;
        lock (writer) writer.WriteLine();
    }

    public static void ErrorWriteLine(string? text)
    {
        var writer = Error;
        lock (writer) writer.WriteLine(text);
    }

    public static void ErrorWriteLine()
    {
        var writer = Error;
        lock (writer) writer.WriteLine();
    }

    private sealed class Scope(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
