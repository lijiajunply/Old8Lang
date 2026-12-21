using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Closures;

/// <summary>
/// T23：if/for/catch 嵌套块内创建的闭包与外部局部共享写入，遮蔽与独立调用不串值。
/// </summary>
public class NestedBlockCaptureCrossModeTests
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
                    Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "nested_block_capture", interpreter)();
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
    public void ClosuresInIfForAndCatchBlocks_ShareWritesAndRespectShadowing_AllModes()
    {
        const string code = """
            func mk(s:int) -> function {
                z <- s
                return () -> {
                    z <- z + 1
                    return z
                }
            }
            func main() -> void {
                x <- "before"
                if true {
                    f <- () -> x
                    x <- "after"
                    PrintLine(f())
                }

                c <- 0
                if true {
                    inc <- () -> {
                        c <- c + 1
                        return c
                    }
                    PrintLine(inc().ToStr())
                    PrintLine(inc().ToStr())
                }
                PrintLine(c.ToStr())

                for i in [1, 2] {
                    v <- i
                    g <- () -> v
                    v <- v * 10
                    PrintLine(g().ToStr())
                }

                y <- "outer"
                try {
                    throw "boom"
                } catch (e) {
                    h <- () -> y
                    y <- "caught"
                    PrintLine(h())
                }
                PrintLine(y)

                m1 <- mk(0)
                m2 <- mk(5)
                PrintLine(m1().ToStr())
                PrintLine(m2().ToStr())
                PrintLine(m1().ToStr())

                x2 <- "outer"
                for x2 in ["loop"] {
                    f2 <- () -> x2
                    PrintLine("shadow:" + f2())
                }
                PrintLine("after:" + x2)
            }
            main()
            """;

        const string expected = """
            after
            1
            2
            2
            10
            20
            caught
            caught
            1
            6
            2
            shadow:loop
            after:outer
            """;
        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            Assert.Equal(expected.Trim(), CaptureOutput(code, mode));
        }
    }
}
