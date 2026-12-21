using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 泛型方法/泛型函数缺少返回类型注解时的跨模式回归。
/// 缺陷背景：泛型类特化与泛型函数特化把「无 <c>-&gt; T</c> 注解」解析成 void，
/// 方法体内 return 的值被丢弃，IL 调用点还把结果当成无返回值表达式拒绝，
/// 而解释器与虚拟机正常返回值。
/// </summary>
public class GenericMethodInferredReturnCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "generic_inferred_return", interpreter)();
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
    /// 类级泛型方法无返回注解：<c>h.twice()</c> 在三种模式下都返回 2。
    /// </summary>
    [Fact]
    public void GenericClassMethod_WithoutReturnAnnotation_MatchesAcrossModes()
    {
        const string code = """
            class Holder<T> {
                func twice() {
                    return 2
                }
            }
            h <- Holder<int>()
            PrintLine(h.twice())
            """;

        AssertAllModes(code, "2\n");
    }

    /// <summary>
    /// 类级泛型方法带 <c>-&gt; int</c> 注解：行为保持不变。
    /// </summary>
    [Fact]
    public void GenericClassMethod_WithReturnAnnotation_MatchesAcrossModes()
    {
        const string code = """
            class Holder<T> {
                func twice() -> int {
                    return 2
                }
            }
            h <- Holder<int>()
            PrintLine(h.twice())
            """;

        AssertAllModes(code, "2\n");
    }

    /// <summary>
    /// 无注解的泛型类方法返回 <c>T</c> 字段：声明为 int 特化的类型参与后续算术。
    /// 同时覆盖有注解与无注解两种读取形态。
    /// </summary>
    [Fact]
    public void GenericClassMethod_ReturnsTypeParameterField_MatchesAcrossModes()
    {
        const string code = """
            class Box<T> {
                value <- null
                func init(v: T) {
                    this.value <- v
                }
                func get() -> T {
                    return this.value
                }
                func echo() {
                    return this.value
                }
            }
            b <- Box<int>(7)
            PrintLine(b.get())
            PrintLine(b.echo() + 1)
            """;

        AssertAllModes(code, "7\n8\n");
    }

    /// <summary>
    /// 泛型类静态方法无返回注解：返回值可用于后续计算。
    /// </summary>
    [Fact]
    public void GenericClassStaticMethod_WithoutReturnAnnotation_MatchesAcrossModes()
    {
        const string code = """
            class Counter<T> {
                static count <- 0
                static func bump() {
                    Counter<T>.count <- Counter<T>.count + 1
                    return Counter<T>.count
                }
            }
            PrintLine(Counter.bump())
            PrintLine(Counter.bump())
            """;

        AssertAllModes(code, "1\n2\n");
    }

    /// <summary>
    /// 方法级泛型（泛型函数）无返回注解：返回类型按函数体推断。
    /// </summary>
    [Fact]
    public void GenericFunction_WithoutReturnAnnotation_MatchesAcrossModes()
    {
        const string code = """
            func twice<T>() {
                return 2
            }
            func identity<T>(x: T) {
                return x
            }
            PrintLine(twice<int>())
            PrintLine(identity<string>("hi"))
            PrintLine(identity<int>(5) + 1)
            """;

        AssertAllModes(code, "2\nhi\n6\n");
    }

    /// <summary>
    /// 方法级泛型（泛型函数）带返回注解：行为保持不变。
    /// </summary>
    [Fact]
    public void GenericFunction_WithReturnAnnotation_MatchesAcrossModes()
    {
        const string code = """
            func twice<T>() -> int {
                return 2
            }
            func identity<T>(x: T) -> T {
                return x
            }
            PrintLine(twice<int>())
            PrintLine(identity<string>("hi"))
            """;

        AssertAllModes(code, "2\nhi\n");
    }
}
