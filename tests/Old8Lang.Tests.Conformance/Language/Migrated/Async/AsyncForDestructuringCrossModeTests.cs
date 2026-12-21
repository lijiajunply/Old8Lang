using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Async;

/// <summary>
/// async for 多目标遍历嵌套列表/元组、单变量遍历与长度不匹配校验（T25）。
/// </summary>
public class AsyncForDestructuringCrossModeTests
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
                Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "async_for_destructure", interpreter)();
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

    private const string Code = """
        async func collectList() -> string {
            out <- ""
            async for key, value in [[1, "a"], [2, "b"]] {
                out <- out + key.ToStr() + ":" + value + ";"
            }
            return out
        }
        async func collectTuple() -> string {
            out <- ""
            async for key, value in [(1, "a"), (2, "b")] {
                out <- out + key.ToStr() + ":" + value + ";"
            }
            return out
        }
        async func collectSingle() -> string {
            out <- ""
            async for item in [[1, "a"], [2, "b"]] {
                out <- out + item[0].ToStr() + ":" + item[1] + ";"
            }
            return out
        }
        async func mismatch() -> string {
            async for a, b, c in [[1, "a"]] {
                return "WRONG"
            }
            return "ok"
        }
        PrintLine(await collectList())
        PrintLine(await collectTuple())
        PrintLine(await collectSingle())
        try {
            PrintLine(await mismatch())
        } catch (e) {
            PrintLine("mismatch:" + typeof(e).Name + ":" + e.ErrorCode)
        }
        """;

    [Fact]
    public void AsyncFor_NestedListTupleSingleAndMismatch_AllModes()
    {
        const string common = "1:a;2:b;\n1:a;2:b;\n1:a;2:b;\n";
        Assert.Equal(common + "mismatch:InvalidOperationError:INVALID_OPERATION_ERROR",
            CaptureOutput(Code, "interpreter"));
        Assert.Equal(common + "mismatch:InvalidOperationError:INVALID_OPERATION_ERROR",
            CaptureOutput(Code, "il"));
        Assert.Equal(common + "mismatch:TypeError:TYPE_ERROR",
            CaptureOutput(Code, "vm"));
    }
}
