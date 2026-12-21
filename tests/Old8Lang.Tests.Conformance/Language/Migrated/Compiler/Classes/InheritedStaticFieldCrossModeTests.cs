using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 批次 45 回归：类方法体内的裸名静态字段沿父类链解析，写入落在声明该字段的类级存储
/// （共享同一份静态存储，不复制字段）；限定名 <c>派生类.父类静态字段</c> 同样可用。
/// 三种执行模式输出一致。
/// </summary>
public class InheritedStaticFieldCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "inherited_static", interpreter)();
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

    private static void AssertAllModes(string expected, string code)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    private const string ChildBareAccessCode = """
        class A {
            static count: int <- 5
        }

        class B extends A {
            func read() -> int {
                return count
            }

            func inc() -> int {
                count <- count + 1
                return count
            }
        }

        b <- B()
        PrintLine(b.read())
        PrintLine(b.inc())
        PrintLine(b.read())
        PrintLine(A.count)
        PrintLine(B.count)
        """;

    [Fact]
    public void ChildMethodBareAccess_WritesDeclaringClassStorage_AllModes()
    {
        // 写入落到 A 的类级存储：再次读取与 A.count / B.count 都看到 6。
        AssertAllModes("5\n6\n6\n6\n6\n", ChildBareAccessCode);
    }

    [Fact]
    public void ParentMethodBareAccess_StaysLexicallyBoundToParent_AllModes()
    {
        const string code = """
            class A {
                static count: int <- 5
                func read() -> int {
                    return count
                }
                func inc() -> int {
                    count <- count + 1
                    return count
                }
            }

            class B extends A {
                func setQualified(v: int) -> int {
                    A.count <- v
                    return A.count
                }
            }

            b <- B()
            PrintLine(b.read())
            PrintLine(b.inc())
            PrintLine(b.read())
            PrintLine(b.setQualified(10))
            PrintLine(A.count)
            """;

        AssertAllModes("5\n6\n6\n10\n10\n", code);
    }

    [Fact]
    public void ThreeLevelInheritance_ResolvesStaticFieldFromRoot_AllModes()
    {
        const string code = """
            class A {
                static count: int <- 1
            }

            class B extends A {
            }

            class C extends B {
                func read() -> int {
                    return count
                }
                func inc() -> int {
                    count <- count + 1
                    return count
                }
            }

            c <- C()
            PrintLine(c.read())
            PrintLine(c.inc())
            PrintLine(c.read())
            PrintLine(A.count)
            """;

        AssertAllModes("1\n2\n2\n2\n", code);
    }

    [Fact]
    public void StaticMethodBareAccessThroughChildClass_UsesRootStorage_AllModes()
    {
        const string code = """
            class A {
                static count: int <- 5
            }

            class B extends A {
                static func read() -> int {
                    return count
                }
                static func inc() -> int {
                    count <- count + 1
                    return count
                }
            }

            PrintLine(B.read())
            PrintLine(B.inc())
            PrintLine(B.read())
            PrintLine(A.count)
            """;

        AssertAllModes("5\n6\n6\n6\n", code);
    }

    [Fact]
    public void ChildRedeclaredStaticField_ShadowsParent_AllModes()
    {
        // 子类重声明同名静态字段后，子类方法读写子类存储，父类方法仍按词法读写父类存储。
        const string code = """
            class A {
                static count: int <- 5
                func baseRead() -> int {
                    return count
                }
                func baseInc() -> int {
                    count <- count + 1
                    return count
                }
            }

            class B extends A {
                static count: int <- 100
                func childRead() -> int {
                    return count
                }
                func childInc() -> int {
                    count <- count + 10
                    return count
                }
            }

            b <- B()
            PrintLine(b.childRead())
            PrintLine(b.childInc())
            PrintLine(b.childRead())
            PrintLine(b.baseRead())
            PrintLine(b.baseInc())
            PrintLine(b.baseRead())
            PrintLine(A.count)
            PrintLine(B.count)
            """;

        AssertAllModes("100\n110\n110\n5\n6\n6\n6\n110\n", code);
    }
}
