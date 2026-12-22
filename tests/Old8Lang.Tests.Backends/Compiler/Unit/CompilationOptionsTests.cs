using Old8Lang.Compiler;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Unit;

/// <summary>
/// 实例级 <see cref="CompilationOptions"/> 隔离回归：并行编译不共享日志/诊断输出开关。
/// </summary>
public class CompilationOptionsTests
{
    [Fact]
    public async Task Compile_WithPerCallOptions_ParallelCallsStayIsolated()
    {
        const string code = "x <- 1 + 2";

        var quietTasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            var writer = new StringWriter();
            var interpreter = new LangInterpreter();
            var action = Old8Lang.Compiler.Compiler.Compile(
                interpreter.Build(code),
                "quiet.old8",
                interpreter,
                new CompilationOptions(
                    VerifyIl: false,
                    DebugOutput: false,
                    LogLevel: CompilerLogLevel.Error,
                    DiagnosticWriter: writer));
            action();
            return writer.ToString();
        })).ToArray();

        var verboseTasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            var writer = new StringWriter();
            var interpreter = new LangInterpreter();
            var action = Old8Lang.Compiler.Compiler.Compile(
                interpreter.Build(code),
                "verbose.old8",
                interpreter,
                new CompilationOptions(
                    VerifyIl: false,
                    DebugOutput: true,
                    LogLevel: CompilerLogLevel.Debug,
                    DiagnosticWriter: writer));
            action();
            return writer.ToString();
        })).ToArray();

        var quietOutputs = await Task.WhenAll(quietTasks);
        var verboseOutputs = await Task.WhenAll(verboseTasks);

        Assert.All(quietOutputs, output => Assert.Equal(string.Empty, output));
        Assert.All(verboseOutputs, output => Assert.Contains("IL代码生成完成", output));
    }
}
