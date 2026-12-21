using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 显式 <c>this.method()</c> 在类方法体内改字段时的跨模式回归。
/// 缺陷背景：解释器走嵌套 ExecuteMethod，返回后调用方同步字段时
/// 用旧局部值覆盖了被调方法写回的字段值。
/// </summary>
public class ExplicitThisMethodCallCrossModeTests
{
    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunInterpreter(string code) => Capture(() =>
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    });

    private static string RunIl(string code)
    {
        var output = Capture(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "explicit_this", interpreter)();
        });

        const string compileBanner = "[编译信息] 编译成功";
        var bannerIndex = output.IndexOf(compileBanner, StringComparison.Ordinal);
        return bannerIndex < 0
            ? output
            : output[(bannerIndex + compileBanner.Length)..].TrimStart('\n', '\r', ' ');
    }

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    private static void AssertAllModes(string code, string expected)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    /// <summary>
    /// 批次 30 探针 m3：显式 <c>this.inc()</c> 改本类字段后，
    /// 调用方读到的 after 与顶层读到的 final 都是新值。
    /// </summary>
    [Fact]
    public void ExplicitThisCall_MutatesCallerField_MatchesAcrossModes()
    {
        const string code = """
            class A {
                x <- 1
                func inc() -> void { x <- x + 1 }
                func run() -> void {
                    this.inc()
                    PrintLine("after=" + x.ToString())
                }
            }
            a <- A()
            a.run()
            PrintLine("final=" + a.x.ToString())
            """;

        AssertAllModes(code, "after=2\nfinal=2\n");
    }

    /// <summary>
    /// 显式 <c>this.add(n)</c> 的返回值参与后续计算，字段累加可见。
    /// </summary>
    [Fact]
    public void ExplicitThisCall_ReturnValueAndFieldAccumulation_MatchesAcrossModes()
    {
        const string code = """
            class Acc {
                total <- 0
                func add(n:int) -> int {
                    total <- total + n
                    return total
                }
                func twice(n:int) -> int {
                    first <- this.add(n)
                    second <- this.add(n)
                    return first * 10 + second
                }
            }
            a <- Acc()
            PrintLine(a.twice(3))
            PrintLine(a.total)
            """;

        AssertAllModes(code, "36\n6\n");
    }

    /// <summary>
    /// 递归的显式 <c>this.method()</c> 调用。
    /// </summary>
    [Fact]
    public void ExplicitThisCall_Recursive_MatchesAcrossModes()
    {
        const string code = """
            class R {
                func down(n:int) -> int {
                    if n == 0 {
                        return 0
                    }
                    return this.down(n - 1) + 1
                }
            }
            r <- R()
            PrintLine(r.down(3))
            """;

        AssertAllModes(code, "3\n");
    }
}
