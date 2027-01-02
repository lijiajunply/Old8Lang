using System.Diagnostics;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Integration.Cli;

/// <summary>W6 运行时体验：Log 会话隔离、VM 异步生成器非阻塞等待与取消清理。</summary>
public class W6ExperienceTests
{
    private static string RunInterpreterAndCapture(string code)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
            return Normalize(writer.ToString());
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunIlAndCapture(string code)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code, "w6-log-il.old8");
            var run = Old8Lang.Compiler.Compiler.Compile(ast, "w6-log-il.old8", interpreter);
            run();
            return Normalize(writer.ToString());
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static (VirtualMachine Vm, string Output) RunVmAndCapture(string code)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            var bytecode = new BytecodeCompiler().Compile(ast);
            var vm = new VirtualMachine(bytecode);
            vm.Execute();
            return (vm, Normalize(writer.ToString()));
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    [Fact]
    public void LogConfig_IsIsolatedPerExecutionSession_InterpreterIlAndVm()
    {
        const string setConfig = """
            import Log
            Log.SetLevel("debug")
            Log.SetFormat("json")
            Log.SetOutput("none")
            PrintLine(Log.GetLevel() + ":" + Log.GetFormat() + ":" + Log.GetOutput())
            """;
        const string readDefault = """
            import Log
            PrintLine(Log.GetLevel() + ":" + Log.GetFormat() + ":" + Log.GetOutput())
            """;

        Assert.Equal("debug:json:none", RunInterpreterAndCapture(setConfig));
        Assert.Equal("info:text:stdout", RunInterpreterAndCapture(readDefault));
        Assert.Equal("debug:json:none", RunInterpreterAndCapture(setConfig));

        Assert.Equal("debug:json:none", RunIlAndCapture(setConfig));
        Assert.Equal("info:text:stdout", RunIlAndCapture(readDefault));
        Assert.Equal("debug:json:none", RunIlAndCapture(setConfig));

        Assert.Equal("debug:json:none", RunVmAndCapture(setConfig).Output);
        Assert.Equal("info:text:stdout", RunVmAndCapture(readDefault).Output);
        Assert.Equal("debug:json:none", RunVmAndCapture(setConfig).Output);
    }

    [Fact]
    public void TestCommand_TopLevelLogConfigVisibleInTests_AllModes()
    {
        var directory = Path.Combine(Path.GetTempPath(), "o8-w6-logtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var file = Path.Combine(directory, "log_test.old8");
            File.WriteAllText(file, """
                import Log
                Log.SetLevel("debug")
                Log.SetFormat("json")
                @test func t1() {
                    Assert.AssertEqual("debug", Log.GetLevel())
                    Assert.AssertEqual("json", Log.GetFormat())
                }
                """);

            foreach (var mode in new[] { "f", "il", "vm" })
            {
                var originalOut = TestOutput.Out;
                using var writer = new StringWriter();
                TestOutput.SetOut(writer);
                try
                {
                    var exitCode = new Old8Lang.App.Commands.TestCommand().Execute(["--mode", mode, file]);
                    var output = Normalize(writer.ToString());
                    Assert.True(exitCode == 0, $"{mode} 模式测试失败: {output}");
                    Assert.Contains("✓ 通过", output);
                }
                finally
                {
                    TestOutput.SetOut(originalOut);
                }
            }
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException)
            {
                // 清理失败不影响断言结果
            }
        }
    }

    [Fact]
    public async Task VmAsyncGenerator_PendingAwaitReturnsIncompleteTaskWithoutBlockingCaller()
    {
        const string code = """
            async func gen() {
                try {
                    await Task.Delay(150)
                    yield 7
                } finally {
                    PrintLine("cleanup")
                }
            }
            g <- gen()
            """;
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var interpreter = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code));
            var vm = new VirtualMachine(bytecode);
            vm.Execute();
            var generator = Assert.IsType<BytecodeAsyncGeneratorLangValue>(
                vm.GetAllGlobalVariables().Single(pair => pair.Key == "g").Value);

            var stopwatch = Stopwatch.StartNew();
            var moveTask = generator.MoveNextAsync();
            stopwatch.Stop();
            Assert.False(moveTask.IsCompleted, "等待中的 await 应立即返回未完成任务，而不是同步阻塞调用线程");
            Assert.True(stopwatch.ElapsedMilliseconds < 100,
                $"MoveNextAsync 在等待开始前耗时过长: {stopwatch.ElapsedMilliseconds}ms");

            Assert.True(await moveTask);
            Assert.Equal(7, Convert.ToInt32(generator.Current!.GetValue()));
            Assert.False(await generator.MoveNextAsync());
            Assert.Contains("cleanup", Normalize(writer.ToString()));
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    [Fact]
    public async Task VmAsyncGenerator_CancellationDuringAwait_PropagatesAndRunsFinally()
    {
        const string code = """
            async func gen() {
                try {
                    await Task.Delay(5000)
                    yield 1
                } finally {
                    PrintLine("cleanup-cancelled")
                }
            }
            g <- gen()
            """;
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var interpreter = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code));
            var vm = new VirtualMachine(bytecode);
            vm.Execute();
            var generator = Assert.IsType<BytecodeAsyncGeneratorLangValue>(
                vm.GetAllGlobalVariables().Single(pair => pair.Key == "g").Value);

            using var cts = new CancellationTokenSource(80);
            var moveTask = generator.MoveNextAsync(cts.Token);
            Assert.False(moveTask.IsCompleted);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => moveTask);

            generator.Close();
            Assert.Contains("cleanup-cancelled", Normalize(writer.ToString()));
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }
}
