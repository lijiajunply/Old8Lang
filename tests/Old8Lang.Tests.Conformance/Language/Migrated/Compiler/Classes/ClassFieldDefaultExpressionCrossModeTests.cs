
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 类字段默认值为非常量表达式时的三模式一致性回归：
/// 引用顶层变量、算术表达式在虚拟机中不能在编译期求值，必须在实例创建时按运行期作用域求值。
/// </summary>
public class ClassFieldDefaultExpressionCrossModeTests
{
    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string RunInterpreter(string code)
    {
        return MigratedConformanceBridge.Interpreter(code);
    }

    private static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code);
    }

    private static string RunVm(string code)
    {
        return MigratedConformanceBridge.Vm(code);
    }

    private static void AssertAllModes(string code, params string[] expectedLines)
    {
        var expected = string.Join('\n', expectedLines) + "\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void FieldDefaultFromTopLevelVariable_AllModes()
    {
        const string code = """
            g <- 5
            class C {
                public x:int <- g
            }
            c <- C()
            PrintLine(c.x)
            """;

        AssertAllModes(code, "5");
    }

    [Fact]
    public void FieldDefaultArithmeticFromTopLevelVariable_AllModes()
    {
        const string code = """
            g <- 5
            class C {
                public x:int <- g * 2 + 1
            }
            c <- C()
            PrintLine(c.x)
            """;

        AssertAllModes(code, "11");
    }

    [Fact]
    public void MultipleInstancesAfterDeclaration_ConsistentValues_AllModes()
    {
        const string code = """
            g <- 5
            class C {
                public x:int <- g
                public y:int <- g * 2 + 1
            }
            a <- C()
            b <- C()
            c <- C()
            PrintLine(a.x)
            PrintLine(b.x)
            PrintLine(c.x)
            PrintLine(a.y)
            PrintLine(c.y)
            """;

        AssertAllModes(code, "5", "5", "5", "11", "11");
    }

    [Fact]
    public void ConstantFieldDefault_StaysCompileTimeConstant_AllModes()
    {
        const string code = """
            class C {
                public n:int <- 42
                public label:string <- "hi"
            }
            c <- C()
            PrintLine(c.n)
            PrintLine(c.label)
            """;

        AssertAllModes(code, "42", "hi");

        // 常量默认值仍走编译期常量池，不应生成延后求值的字段初始化函数
        var compiled = MigratedHostInspection.CompileBytecode(code);
        Assert.DoesNotContain(compiled.Functions, f => f.Name.Contains("<field_default:", StringComparison.Ordinal));
    }
}
