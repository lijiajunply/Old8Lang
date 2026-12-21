using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Classes;

/// <summary>
/// 静态方法链式调用与静态集合字段的跨模式测试（Todo 1542）。
/// 缺陷背景：类体尚未创建时 IL 反射枚举方法抛 NotSupportedException；
/// 解释器静态方法在隔离管理器执行，看不到调用者作用域的实参。
/// </summary>
public class StaticMemberChainedCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "static_chained", interpreter)();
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
    /// 静态方法体内再调用同类静态方法（<c>Calculator.multiply(x, x)</c>），
    /// 实参来自外层静态方法的形参。
    /// </summary>
    [Fact]
    public void StaticMethod_ChainedCalls_MatchesAcrossModes()
    {
        const string code = """
            class Calculator {
                public static func add(a:int, b:int) -> int {
                    return a + b
                }

                public static func multiply(a:int, b:int) -> int {
                    return a * b
                }

                public static func square(x:int) -> int {
                    return Calculator.multiply(x, x)
                }
            }

            PrintLine(Calculator.square(Calculator.add(3, 2)))
            """;

        AssertAllModes(code, "25\n");
    }

    /// <summary>
    /// 静态集合字段由静态初始化方法建立后，链式经由同类静态方法访问。
    /// </summary>
    [Fact]
    public void StaticListField_InitializedByStaticMethod_MatchesAcrossModes()
    {
        const string code = """
            class Registry {
                private static items:list<string>?
                private static initialized:bool <- false

                private static func ensureInitialized() -> void {
                    if Registry.initialized == false {
                        Registry.items <- {}
                        Registry.initialized <- true
                    }
                }

                public static func register(item:string) -> void {
                    Registry.ensureInitialized()
                    Registry.items.Add(item)
                }

                public static func getCount() -> int {
                    Registry.ensureInitialized()
                    return Registry.items.Count()
                }
            }

            Registry.register("Item1")
            Registry.register("Item2")
            Registry.register("Item3")
            PrintLine(Registry.getCount())
            """;

        AssertAllModes(code, "3\n");
    }

    /// <summary>
    /// 静态方法体内调用另一类的静态方法，实参是当前静态方法的形参。
    /// </summary>
    [Fact]
    public void StaticCallWithCallerParameter_MatchesAcrossModes()
    {
        const string code = """
            class Calculator {
                public static func add(a:int, b:int) -> int {
                    return a + b
                }
            }

            class Holder {
                public static func compute(x:int) -> int {
                    return Calculator.add(x, 10)
                }
            }

            PrintLine(Holder.compute(5))
            """;

        AssertAllModes(code, "15\n");
    }

    /// <summary>
    /// 实例方法内调用静态方法，实参同时包含实例字段与形参。
    /// </summary>
    [Fact]
    public void StaticCallFromInstanceMethod_WithThisArgument_MatchesAcrossModes()
    {
        const string code = """
            class Calc {
                public static func add(a:int, b:int) -> int {
                    return a + b
                }
            }

            class Box {
                public v:int <- 3
                public func calc(x:int) -> int {
                    return Calc.add(this.v, x)
                }
            }

            b <- Box()
            PrintLine(b.calc(4))
            """;

        AssertAllModes(code, "7\n");
    }
}
