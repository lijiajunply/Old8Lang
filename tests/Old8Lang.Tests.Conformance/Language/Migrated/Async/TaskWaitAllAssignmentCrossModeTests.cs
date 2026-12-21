using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Async;

/// <summary>
/// Task.WaitAll 赋值与语句上下文的三模式回归（T26）。
/// </summary>
public class TaskWaitAllAssignmentCrossModeTests
{
    private static void Execute(string code, string mode)
    {
        switch (mode)
        {
            case "interpreter":
            {
                var interpreter = new LangInterpreter();
                interpreter.Build(code).Run(interpreter.Manager);
                return;
            }
            case "il":
            {
                var interpreter = new LangInterpreter();
                Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "task_waitall", interpreter)();
                return;
            }
            default:
            {
                var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
                new VM(bytecode).Execute();
                return;
            }
        }
    }

    private static string CaptureOutput(string code, string mode)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            Execute(code, mode);
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        var output = writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
        return string.Join("\n", output.Split('\n')
            .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)
                           && !line.StartsWith("[DEBUG]", StringComparison.Ordinal))).Trim();
    }

    [Fact]
    public void WaitAll_EmptySingleMultiAssignmentAndStatement_AllModes()
    {
        const string code = """
            r0 <- Task.WaitAll([])
            PrintLine("empty:" + (r0 == null).ToStr() + ":" + r0.ToStr())
            r1 <- Task.WaitAll([Task.FromResult(1)])
            PrintLine("one:" + (r1 == null).ToStr() + ":" + r1.ToStr())
            r2 <- Task.WaitAll([Task.FromResult(1), Task.FromResult(2)])
            PrintLine("multi:" + (r2 == null).ToStr() + ":" + r2.ToStr())
            func noop() -> void { PrintLine("noop") }
            v <- noop()
            PrintLine("void:" + (v == null).ToStr() + ":" + v.ToStr())
            Task.WaitAll([Task.FromResult(3)])
            PrintLine("stmt")
            try {
                Task.WaitAll([Task.FromException("wait-boom")])
                PrintLine("fault-WRONG")
            } catch (e) {
                PrintLine("fault:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            """;

        const string expected = """
            empty:false:
            one:false:
            multi:false:
            noop
            void:false:
            stmt
            fault:TaskFaultError:RUNTIME_ERROR:Task.WaitAll 等待的任务抛出异常: wait-boom
            """;
        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            Assert.Equal(expected.TrimEnd('\n'), CaptureOutput(code, mode));
        }
    }
}
