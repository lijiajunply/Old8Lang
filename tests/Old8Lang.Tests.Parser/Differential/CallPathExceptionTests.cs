using System.Runtime.ExceptionServices;
using Old8Lang.Error;
using Old8Lang.LangParser;
using LangParserClass = Old8Lang.LangParser.LangParser;

namespace Old8Lang.Tests.Parser.Differential;

/// <summary>
/// 3B/3C 的定向指标：合法调用不触发异常回退，非法调用只抛一次原始异常。
/// FirstChanceException 会把同一异常的 rethrow 也计入事件，这里按对象去重统计真实抛出次数。
/// 计数状态全部为局部变量，并按线程过滤，避免并行测试与静态状态的干扰。
/// </summary>
public class CallPathExceptionTests
{
    [Theory]
    [InlineData("PrintLine(42)")]
    [InlineData("PrintLine(x + 1)")]
    public void RepeatedValidCalls_DoNotThrowInternalExceptions(string statement)
    {
        var (events, _) = CountFirstChanceExceptions(string.Join('\n', Enumerable.Repeat(statement, 1000)));
        Assert.Equal(0, events);
    }

    [Theory]
    [InlineData("foo(,)")]
    [InlineData("foo(1,)")]
    public void InvalidCalls_ThrowOnceWithoutSwallowedReparse(string statement)
    {
        var (_, unique) = CountFirstChanceExceptions(statement);
        Assert.Equal(1, unique);
    }

    private static (int Events, int Unique) CountFirstChanceExceptions(string source)
    {
        var (tokens, headers, _) = LangTokenizer.TokenizeWithDirectivesAndDocs(source);

        try
        {
            _ = new LangParserClass(tokens, headers, source, fileName: null).ParseProgram();
        }
        catch (Old8Exception)
        {
            // 预热轮允许失败，不计入异常次数。
        }

        var events = 0;
        var unique = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        var collecting = false;
        var testThreadId = Environment.CurrentManagedThreadId;
        EventHandler<FirstChanceExceptionEventArgs> handler = (_, args) =>
        {
            // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
            if (!collecting || Environment.CurrentManagedThreadId != testThreadId)
            {
                return;
            }

            events++;
            unique.Add(args.Exception);
        };

        AppDomain.CurrentDomain.FirstChanceException += handler;
        try
        {
            collecting = true;
            try
            {
                _ = new LangParserClass(tokens, headers, source, fileName: null).ParseProgram();
            }
            catch (Old8Exception caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
        }
        finally
        {
            collecting = false;
            AppDomain.CurrentDomain.FirstChanceException -= handler;
        }

        return (events, unique.Count);
    }
}
