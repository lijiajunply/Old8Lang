using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// Mixin 静态成员与 MRO 的跨模式测试。
/// </summary>
/// <remarks>
/// 覆盖三类此前只在部分后端成立的语义：
/// 1. mixin 静态字段/静态方法（类名限定访问，含静态方法体内 `count &lt;- count + 1`）；
/// 2. `with A, B` 的后者优先（MRO）与类自身方法覆盖 mixin 方法；
/// 3. 父 mixin 的实例方法与静态字段仍可通过限定名访问。
/// 静态字段按类名限定（<c>Counter.count</c>）访问：这是三种模式一致共享同一份存储的唯一形式。
/// </remarks>
public class MixinStaticAndMroCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "mixin_cross", interpreter)();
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
    /// mixin 静态字段 + 静态方法：静态方法体内 `count &lt;- count + 1` 必须读写类型级存储。
    /// IL 曾因静态字段走实例路径（ldarg.0 + ldfld/stfld）生成无效程序。
    /// </summary>
    [Fact]
    public void MixinStaticFieldAndMethod_MatchesAcrossModes()
    {
        const string code = """
            mixin Counter {
                static count:int <- 0
                static func bump() -> int {
                    count <- count + 1
                    return count
                }
            }
            PrintLine(Counter.bump())
            PrintLine(Counter.bump())
            PrintLine(Counter.count)
            """;

        AssertAllModes(code, "1\n2\n2\n");
    }

    /// <summary>
    /// `with A, B`：后混入的 B 优先；`mixin C with A, B` 的优先级传递到实现类。
    /// </summary>
    [Fact]
    public void MixinMro_LastMixinWins_MatchesAcrossModes()
    {
        const string nested = """
            mixin A {
                func who() -> string { return "A" }
            }
            mixin B {
                func who() -> string { return "B" }
            }
            mixin C with A, B {
            }
            class X with C {
            }
            PrintLine(X().who())
            """;

        AssertAllModes(nested, "B\n");

        const string direct = """
            mixin A {
                func who() -> string { return "A" }
            }
            mixin B {
                func who() -> string { return "B" }
            }
            class X with A, B {
            }
            PrintLine(X().who())
            """;

        AssertAllModes(direct, "B\n");
    }

    /// <summary>
    /// 类自身方法与 mixin 同名时，类方法优先。
    /// </summary>
    [Fact]
    public void ClassMethodOverridesMixin_MatchesAcrossModes()
    {
        const string code = """
            mixin M {
                func hello() -> string { return "mixin" }
            }
            class C with M {
                func hello() -> string { return "class" }
            }
            PrintLine(C().hello())
            """;

        AssertAllModes(code, "class\n");
    }

    /// <summary>
    /// 父 mixin 的实例方法仍可调用，父 mixin 的静态字段可用限定名读取。
    /// </summary>
    [Fact]
    public void ParentMixinMethodAndStatic_RemainAvailable_MatchesAcrossModes()
    {
        const string code = """
            mixin P {
                func who() -> string { return "P" }
                static tag:string <- "ptag"
            }
            mixin Q extends P {
                func who2() -> string { return "Q:" + P.tag }
            }
            class A with Q {
            }
            PrintLine(A().who())
            PrintLine(A().who2())
            """;

        AssertAllModes(code, "P\nQ:ptag\n");
    }

    /// <summary>
    /// 两个类共享同一 mixin 静态计数：实例方法内用限定名读写 mixin 的静态字段。
    /// </summary>
    [Fact]
    public void SharedMixinStaticAcrossClasses_MatchesAcrossModes()
    {
        const string code = """
            mixin Counter {
                static count:int <- 0
                static func bump() -> int {
                    count <- count + 1
                    return count
                }
                func inc() -> int {
                    Counter.count <- Counter.count + 1
                    return Counter.count
                }
            }
            class A with Counter {
            }
            class B with Counter {
            }
            PrintLine(A().inc())
            PrintLine(B().inc())
            PrintLine(Counter.count)
            PrintLine(Counter.bump())
            """;

        AssertAllModes(code, "1\n2\n2\n3\n");
    }
}
