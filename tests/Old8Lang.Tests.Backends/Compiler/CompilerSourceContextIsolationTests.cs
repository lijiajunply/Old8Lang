using System.Collections.Concurrent;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler;

/// <summary>
/// 并发编译时 <see cref="Old8Exception.CurrentSourceContextProvider"/> 的异步流隔离回归：
/// 每个编译任务只能看到自己的源码上下文窗口，不得串入其他并发任务的源码。
/// </summary>
public class CompilerSourceContextIsolationTests
{
    [Fact]
    public async Task ConcurrentCompilations_IsolateSourceContextWindows()
    {
        var failures = new ConcurrentBag<string>();
        var tasks = Enumerable.Range(0, 4).Select(worker => Task.Run(async () =>
        {
            for (var iteration = 0; iteration < 12; iteration++)
            {
                var marker = $"unique_context_{worker}_{iteration}";
                var fileName = $"{marker}.old8";
                var code = $"{marker}:NonExistentType <- 1\nPrintLine(\"never\")\n";
                try
                {
                    var interpreter = new LangInterpreter();
                    var ast = interpreter.Build(code, fileName);
                    var compiled = Old8Lang.Compiler.Compiler.Compile(ast, fileName, interpreter);
                    compiled();
                    failures.Add($"{marker}: 期望 TypeError，但执行成功");
                }
                catch (Old8Exception error)
                {
                    var hasOwnMarker = error.SourceContext is not null &&
                                        error.SourceContext.Any(line => line.Contains(marker, StringComparison.Ordinal));
                    if (!error.Message.Contains("NonExistentType", StringComparison.Ordinal))
                    {
                        failures.Add($"{marker}: 错误消息缺少类型名: {error.Message}");
                    }

                    if (!hasOwnMarker)
                    {
                        var actual = error.SourceContext is null ? "<null>" : string.Join(" | ", error.SourceContext);
                        failures.Add($"{marker}: 源码上下文串扰: {actual}");
                    }
                }

                await Task.Yield();
            }
        })).ToArray();

        await Task.WhenAll(tasks);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task CurrentSourceContextProvider_FlowsAcrossAwaitAndIsolatesConcurrentTasks()
    {
        var failures = new ConcurrentBag<string>();
        var tasks = Enumerable.Range(0, 8).Select(index => Task.Run(async () =>
        {
            var marker = $"async_context_{index}";
            var previous = Old8Exception.CurrentSourceContextProvider;
            Old8Exception.CurrentSourceContextProvider = new MarkerSourceContextProvider(marker);
            try
            {
                await Task.Run(() => 0);
                await Task.Yield();
                var error = new Old8Exception("TYPE_ERROR", "isolation-probe", new SourcePosition(1, 1));
                var hasOwnMarker = error.SourceContext is not null &&
                                   error.SourceContext.Any(line => line.Contains(marker, StringComparison.Ordinal));
                if (!hasOwnMarker)
                {
                    var actual = error.SourceContext is null ? "<null>" : string.Join(" | ", error.SourceContext);
                    failures.Add($"{marker}: 异步流转后上下文丢失或串扰: {actual}");
                }
            }
            finally
            {
                Old8Exception.CurrentSourceContextProvider = previous;
            }
        })).ToArray();

        await Task.WhenAll(tasks);
        Assert.Empty(failures);
    }

    private sealed class MarkerSourceContextProvider(string marker) : ISourceContextProvider
    {
        public SourceContextWindow GetSourceContextWindow(SourcePosition position) =>
            new([$"{marker}:window"], position.Line);
    }
}
