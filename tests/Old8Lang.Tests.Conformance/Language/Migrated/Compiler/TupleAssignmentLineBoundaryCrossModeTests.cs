using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// T35：连续元组解构与跨行调用边界的三模式执行回归。
/// </summary>
public class TupleAssignmentLineBoundaryCrossModeTests
{
    private static string CaptureOutput(string code, string mode)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            switch (mode)
            {
                case "interpreter":
                {
                    var interpreter = new LangInterpreter();
                    interpreter.Build(code).Run(interpreter.Manager);
                    break;
                }
                case "il":
                {
                    var interpreter = new LangInterpreter();
                    Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "tuple_line_boundary", interpreter)();
                    break;
                }
                default:
                {
                    var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
                    new VM(bytecode).Execute();
                    break;
                }
            }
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
    public void ConsecutiveTupleDestructuringAndCrossLineCalls_AllModes()
    {
        const string code = """
            func combine(a, b) -> int {
                return a + b
            }
            payload <- (1, 2)
            (a, b) <- payload
            // comment between statements
            (c, d) <- (3, 4)
            sum <- combine(
                a,
                combine(10, 20)
            )
            PrintLine("vals:" + a.ToStr() + ":" + b.ToStr() + ":" + c.ToStr() + ":" + d.ToStr() + ":" + sum.ToStr())
            """;

        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            Assert.Equal("vals:1:2:3:4:31", CaptureOutput(code, mode));
        }
    }
}
