using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Types;

/// <summary>
/// 泛型函数体内局部变量注解 <c>T</c> 的特化：解释器与 VM 必须像 IL 一样把注解里的
/// 类型参数换成实际类型后再校验赋值（Todo 1642）。
/// </summary>
public class GenericBodyLocalAnnotationSpecializationTests
{
    private const string ExplicitCode = """
        func relay<T>(x:T) -> T {
            y:T <- x
            return y
        }

        v:int <- 9
        PrintLine(relay<int>(v))
        """;

    private const string ImplicitCode = """
        func relay<T>(x:T) -> T {
            y:T <- x
            return y
        }

        PrintLine(relay(9))
        """;

    private const string ListAndLoopCode = """
        func firstOf<T>(items:list<T>) -> T {
            total:T <- items[0]
            i <- 0
            while i < items.Count() {
                total <- items[i]
                i <- i + 1
            }
            return total
        }

        func tailSum<T>(items:list<T>) -> T where T: struct {
            acc:T <- items[0]
            for item in items {
                acc <- acc + item
            }
            return acc
        }

        PrintLine(firstOf<int>({3, 4, 5}))
        PrintLine(tailSum<int>({1, 2, 3}))
        """;

    private const string NullableLocalCode = """
        func maybe<T>(x:T) -> T? {
            y:T? <- x
            return y
        }

        PrintLine(maybe<int>(5))
        """;

    private const string ConstraintViolationCode = """
        func hold<T>(v:T) -> T where T: struct {
            z:T <- v
            return z
        }

        PrintLine(hold<string>("bad"))
        """;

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
        var interp = new LangInterpreter();
        return Capture(() => interp.Build(code).Run(interp.Manager));
    }

    private static string RunIl(string code)
    {
        var interp = new LangInterpreter();
        var raw = Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(interp.Build(code), "test", interp)());
        // IL 的编译横幅与递归特化调试行与执行结果无关，剥离后再比对
        return string.Join('\n', raw.Split('\n').Where(line =>
            !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));
    }

    private static string RunVm(string code)
    {
        var interp = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(interp.Build(code));
        return Capture(() => new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute());
    }

    [Fact]
    public void ExplicitTypeArgument_LocalAnnotationIsSpecialized_AllModes()
    {
        Assert.Equal("9\n", RunInterpreter(ExplicitCode));
        Assert.Equal("9\n", RunIl(ExplicitCode));
        Assert.Equal("9\n", RunVm(ExplicitCode));
    }

    [Fact]
    public void ImplicitTypeInference_LocalAnnotationIsSpecialized_AllModes()
    {
        Assert.Equal("9\n", RunInterpreter(ImplicitCode));
        Assert.Equal("9\n", RunIl(ImplicitCode));
        Assert.Equal("9\n", RunVm(ImplicitCode));
    }

    [Fact]
    public void ListParameterAndLoopVariableAnnotations_AreSpecialized_AllModes()
    {
        Assert.Equal("5\n7\n", RunInterpreter(ListAndLoopCode));
        Assert.Equal("5\n7\n", RunIl(ListAndLoopCode));
        Assert.Equal("5\n7\n", RunVm(ListAndLoopCode));
    }

    [Fact]
    public void NullableLocalAnnotation_IsSpecialized_AllModes()
    {
        Assert.Equal("5\n", RunInterpreter(NullableLocalCode));
        Assert.Equal("5\n", RunIl(NullableLocalCode));
        Assert.Equal("5\n", RunVm(NullableLocalCode));
    }

    [Fact]
    public void StructConstraint_StillRejectedAfterSpecialization_AllModes()
    {
        var interpreterError = Assert.ThrowsAny<Exception>(() => RunInterpreter(ConstraintViolationCode));
        Assert.Contains("struct", interpreterError.Message);

        var ilError = Assert.ThrowsAny<Exception>(() => RunIl(ConstraintViolationCode));
        Assert.Contains("struct", ilError.Message);

        var vmError = Assert.ThrowsAny<Exception>(() => RunVm(ConstraintViolationCode));
        Assert.Contains("struct", vmError.Message);
    }
}
