using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 类方法体内按裸名读写 mixin 静态字段的跨模式测试。
/// </summary>
/// <remarks>
/// 裸名读写必须作用于声明该字段的 mixin 的类级存储，与限定名 <c>MixinName.field</c>
/// 共享同一份数据：多实例、多个混入该 mixin 的类都累加同一计数。
/// IL 曾把混入的静态字段复制成实现类自己的一份字段（裸名写只改副本，`MC.count` 仍为 0），
/// VM 的裸名静态字段解析过去只认本类，mixin 静态字段退化成全局变量查找（`NAME_ERROR`）。
/// </remarks>
public class MixinStaticFieldBareNameCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "mixin_static_bare", interpreter)();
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
    /// 类实例方法内裸名累加 mixin 静态字段：多个实例共享，限定名读到同一存储。
    /// </summary>
    [Fact]
    public void BareNameInClassMethod_SharesMixinStorage()
    {
        const string code = """
            mixin MC {
                static count:int <- 0
            }
            class MA with MC {
                func inc() -> int {
                    count <- count + 1
                    return count
                }
                func readQualified() -> int { return MC.count }
            }
            a <- MA()
            b <- MA()
            PrintLine(a.inc())
            PrintLine(b.inc())
            PrintLine(a.readQualified())
            PrintLine(MC.count)
            """;

        AssertAllModes(code, "1\n2\n2\n2\n");
    }

    /// <summary>
    /// mixin 自身实例方法体内的裸名静态字段同样落到 mixin 类级存储。
    /// </summary>
    [Fact]
    public void BareNameInMixinMethod_SharesMixinStorage()
    {
        const string code = """
            mixin MC {
                static count:int <- 0
                func inc() -> int {
                    count <- count + 1
                    return count
                }
            }
            class MA with MC {
            }
            a <- MA()
            PrintLine(a.inc())
            PrintLine(a.inc())
            PrintLine(MC.count)
            """;

        AssertAllModes(code, "1\n2\n2\n");
    }

    /// <summary>
    /// 两个类混入同一 mixin：裸名累加写进同一份类级存储。
    /// </summary>
    [Fact]
    public void MultipleClassesSharingMixin_AccumulateSameStorage()
    {
        const string code = """
            mixin MC {
                static count:int <- 0
            }
            class MA with MC {
                func inc() -> int {
                    count <- count + 1
                    return count
                }
            }
            class MB with MC {
                func inc() -> int {
                    count <- count + 1
                    return count
                }
            }
            a <- MA()
            b <- MB()
            PrintLine(a.inc())
            PrintLine(b.inc())
            PrintLine(MC.count)
            """;

        AssertAllModes(code, "1\n2\n2\n");
    }

    /// <summary>
    /// 形参同名时遮蔽 mixin 静态字段：调用后类级存储保持原值。
    /// </summary>
    [Fact]
    public void ParameterShadowsMixinStaticField_DoesNotWriteBack()
    {
        const string code = """
            mixin MC {
                static count:int <- 7
            }
            class MA with MC {
                func shadow(count:int) -> int {
                    return count
                }
                func read() -> int { return MC.count }
            }
            a <- MA()
            PrintLine(a.shadow(3))
            PrintLine(a.read())
            """;

        AssertAllModes(code, "3\n7\n");
    }

    /// <summary>
    /// 父 mixin 的静态字段在子 mixin 方法与混入类方法体内都可按裸名读取。
    /// </summary>
    [Fact]
    public void ParentMixinStaticField_ReadableByBareName()
    {
        const string code = """
            mixin P {
                static tag:string <- "ptag"
            }
            mixin Q extends P {
                func who2() -> string { return tag }
            }
            class A with Q {
                func who3() -> string { return tag }
            }
            PrintLine(A().who2())
            PrintLine(A().who3())
            PrintLine(P.tag)
            """;

        AssertAllModes(code, "ptag\nptag\nptag\n");
    }
}
