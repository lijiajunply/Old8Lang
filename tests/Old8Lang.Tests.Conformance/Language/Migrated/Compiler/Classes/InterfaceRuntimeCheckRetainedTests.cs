using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 接口运行时检查（<c>is</c> / <c>as</c>）的三模式回归用例。
/// </summary>
/// <remarks>
/// IL 模式把 Old8Lang 类编译成 .NET 动态类型，但语言接口不进入 CLR 继承关系，
/// 原先 <c>isinst</c> 恒为 false、<c>as</c> 直接抛「无法将类型转换」；
/// VM 的 <c>as</c> 在转换失败时又把原值当作结果返回。
/// 这里锁定三模式逐行一致的语义：接口实现判定为 true、<c>as</c> 命中返回实例、
/// 未命中返回 null（含父类实现接口的多级场景）。
/// </remarks>
public class InterfaceRuntimeCheckRetainedTests
{
    private const string CompileInfoLine = "[编译信息] 编译成功";

    private static string CaptureOutput(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return Normalize(writer.ToString());
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    // IL 模式可能带编译器提示行；逐行输出只保留语言层 PrintLine 的内容。
    private static string Normalize(string output)
    {
        return string.Join("\n", output
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && line != CompileInfoLine));
    }

    private static string RunInterpreter(string code)
    {
        var interpreter = new LangInterpreter();
        return CaptureOutput(() =>
        {
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
        });
    }

    private static string RunIl(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var compiled = Old8Lang.Compiler.Compiler.Compile(ast, "interface_runtime_check.old8", interpreter);
        return CaptureOutput(compiled);
    }

    private static string RunVm(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var bytecode = new BytecodeCompiler().Compile(ast);
        return CaptureOutput(() => new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute());
    }

    private static void AssertConsistentAcrossModes(string code, string expected)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void IsOperator_InterfaceImplementorTrue_UnrelatedFalse()
    {
        const string code = """
            interface Runnable {
                func Run() -> string
            }

            class Machine implements Runnable {
                func Run() -> string {
                    return "machine"
                }
            }

            class Unrelated {
                func Other() -> string {
                    return "other"
                }
            }

            m <- Machine()
            u <- Unrelated()
            PrintLine((m is Runnable).ToStr())
            PrintLine((u is Runnable).ToStr())
            """;

        AssertConsistentAcrossModes(code, "true\nfalse");
    }

    [Fact]
    public void AsOperator_InterfaceHitReturnsInstance_MissReturnsNull()
    {
        const string code = """
            interface Runnable {
                func Run() -> string
            }

            class Machine implements Runnable {
                func Run() -> string {
                    return "machine"
                }
            }

            class Unrelated {
                func Other() -> string {
                    return "other"
                }
            }

            m <- Machine()
            u <- Unrelated()

            hit <- m as Runnable
            PrintLine((hit == null).ToStr())
            if hit != null {
                PrintLine(hit.Run())
            }

            miss <- u as Runnable
            PrintLine((miss == null).ToStr())
            """;

        AssertConsistentAcrossModes(code, "false\nmachine\ntrue");
    }

    [Fact]
    public void AsOperator_UnrelatedClassTarget_ReturnsNull()
    {
        const string code = """
            class Machine {
                func Run() -> string {
                    return "machine"
                }
            }

            class Other {
                func Tag() -> string {
                    return "other"
                }
            }

            m <- Machine()
            converted <- m as Other
            PrintLine((converted == null).ToStr())
            """;

        AssertConsistentAcrossModes(code, "true");
    }

    [Fact]
    public void InterfaceImplementedByParentClass_VisibleFromChildInstance()
    {
        const string code = """
            interface Runnable {
                func Run() -> string
            }

            class Fancy implements Runnable {
                func Run() -> string {
                    return "fancy"
                }
            }

            class Turbo extends Fancy {
            }

            t <- Turbo()
            PrintLine((t is Runnable).ToStr())
            converted <- t as Runnable
            PrintLine((converted == null).ToStr())
            if converted != null {
                PrintLine(converted.Run())
            }
            """;

        AssertConsistentAcrossModes(code, "true\nfalse\nfancy");
    }

    [Fact]
    public void IsOperator_NonClassValues_ReturnFalseForInterface()
    {
        const string code = """
            interface Runnable {
                func Run() -> string
            }

            class Machine implements Runnable {
                func Run() -> string {
                    return "machine"
                }
            }

            items <- {Machine(), Machine()}
            first <- items[0]
            PrintLine((first is Runnable).ToStr())
            PrintLine((1 is Runnable).ToStr())
            PrintLine(("x" is Runnable).ToStr())

            fromValueType <- 1 as Runnable
            PrintLine((fromValueType == null).ToStr())
            """;

        AssertConsistentAcrossModes(code, "true\nfalse\nfalse\ntrue");
    }
}
