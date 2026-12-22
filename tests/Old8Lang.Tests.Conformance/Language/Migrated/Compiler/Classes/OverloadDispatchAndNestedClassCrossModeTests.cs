
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 类域两个跨模式不一致的回归：
/// 1. 类内同名方法重载在 VM 中按元数/实参类型选择，与解释器一致；
/// 2. 嵌套类在 IL/VM 中可构造、可访问实例方法，两层嵌套同样成立。
/// </summary>
public class OverloadDispatchAndNestedClassCrossModeTests
{
    [Fact]
    public void OverloadedMethods_SelectedByArityAcrossModes()
    {
        const string code = """
            class Calc {
                func add(a:int, b:int) -> int {
                    return a + b
                }

                func add(a:int, b:int, c:100) -> int {
                    return a + b + c
                }
            }

            c <- Calc()
            PrintLine(c.add(1, 2))
            PrintLine(c.add(1, 2, 3))
            """;

        const string expected = "3\n6\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void OverloadedMethods_SelectedByArgumentTypeAcrossModes()
    {
        const string code = """
            class Calc {
                func tag(v:int) -> string {
                    return "int"
                }

                func tag(v:string) -> string {
                    return "str"
                }
            }

            c <- Calc()
            PrintLine(c.tag(5))
            PrintLine(c.tag("x"))
            """;

        const string expected = "int\nstr\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void NestedClass_StaticFactory_ConstructsAndMethodCallableAcrossModes()
    {
        const string code = """
            class Outer {
                class Inner {
                    public innerValue:int <- 7

                    func Get() -> int {
                        return this.innerValue
                    }
                }

                public static func Make() -> Inner {
                    return Inner()
                }
            }

            i <- Outer.Make()
            PrintLine(i.Get())
            PrintLine(i.innerValue)
            """;

        const string expected = "7\n7\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void NestedClass_InstanceFactory_ConstructsAcrossModes()
    {
        const string code = """
            class Outer {
                class Inner {
                    public v:int <- 5

                    func Get() -> int {
                        return this.v
                    }
                }

                func Make() -> Inner {
                    return Inner()
                }
            }

            o <- Outer()
            i <- o.Make()
            PrintLine(i.Get())
            """;

        const string expected = "5\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void TwoLevelNestedClasses_ConstructedAndMethodCallableAcrossModes()
    {
        const string code = """
            class Outer {
                class Middle {
                    class Inner {
                        public innerValue:int <- 21

                        func Get() -> int {
                            return this.innerValue
                        }
                    }

                    public func Build() -> int {
                        i <- Inner()
                        return i.Get()
                    }
                }

                public func MakeMiddle() -> Middle {
                    return Middle()
                }
            }

            o <- Outer()
            m <- o.MakeMiddle()
            PrintLine(m.Build())
            """;

        const string expected = "21\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    private static string RunInterpreter(string code) => MigratedConformanceBridge.Interpreter(code);

    private static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code);
    }

    private static string RunVm(string code) => MigratedConformanceBridge.Vm(code);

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
}
