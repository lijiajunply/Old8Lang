using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 实例方法体内裸名访问静态字段的跨模式测试。
/// </summary>
/// <remarks>
/// 裸名读写应解析到类型级存储：解释器此前把静态成员按值复制进方法作用域，
/// `count &lt;- count + 1` 只改局部副本（两次调用输出 1/1，类字段仍为 0）。
/// 形参同名时按语言惯例遮蔽静态字段（不注入、不回写）。
/// </remarks>
public class StaticFieldBareNameCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "static_bare", interpreter)();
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
    /// 两个实例共享同一静态计数：实例方法内裸名读写写回类型级存储。
    /// </summary>
    [Fact]
    public void BareStaticReadWriteInInstanceMethod_SharedAcrossInstances()
    {
        const string code = """
            class Counter {
                static count:int <- 0
                func bump() -> int {
                    count <- count + 1
                    return count
                }
                func get() -> int {
                    return count
                }
            }
            a <- Counter()
            b <- Counter()
            PrintLine(a.bump())
            PrintLine(b.bump())
            PrintLine(a.get())
            PrintLine(Counter.count)
            """;

        AssertAllModes(code, "1\n2\n2\n2\n");
    }

    /// <summary>
    /// 形参同名时遮蔽静态字段：调用后静态字段保持原值。
    /// </summary>
    [Fact]
    public void ParameterShadowingStaticField_DoesNotWriteBack()
    {
        const string code = """
            class S {
                static count:int <- 7
                func paramShadow(count:int) -> int {
                    return count
                }
            }
            s <- S()
            PrintLine(s.paramShadow(3))
            PrintLine(S.count)
            """;

        AssertAllModes(code, "3\n7\n");
    }

    /// <summary>
    /// 方法体内对裸名的赋值与限定名读到同一存储。
    /// </summary>
    [Fact]
    public void BareAssignment_AndQualifiedRead_ShareStorage()
    {
        const string code = """
            class S {
                static count:int <- 7
                func reset() -> int {
                    count <- 5
                    return count
                }
            }
            s <- S()
            PrintLine(s.reset())
            PrintLine(S.count)
            """;

        AssertAllModes(code, "5\n5\n");
    }
}
