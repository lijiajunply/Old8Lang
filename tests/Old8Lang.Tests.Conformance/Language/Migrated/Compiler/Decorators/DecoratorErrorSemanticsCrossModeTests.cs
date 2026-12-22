using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Decorators;

/// <summary>
/// 装饰器错误语义三模式一致性（Todo 1626）。
/// </summary>
/// <remarks>
/// 约定：装饰器返回值不是函数统一报 TYPE_ERROR；装饰器返回的包装函数形参与原函数
/// 不匹配统一报 ARGUMENT_ERROR（VM 不再静默忽略多余实参、返回错值）；未定义装饰器
/// 统一报 NAME_ERROR，但触发阶段保留差异（解释器/VM 运行期、IL 编译期）。
/// 解释器与 VM 的装饰器在运行期应用，因此这些错误可被 try/catch 捕获；IL 在编译期
/// 应用装饰器，同一错误码表现为编译错误，无法进入 try/catch。
/// </remarks>
public class DecoratorErrorSemanticsCrossModeTests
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

    private const string NonFunctionDecoratorCode = """
        // 装饰器返回 int：不得当成函数绑定
        func badDecorator(f:object) -> object {
            return 123
        }

        @badDecorator
        func test(x:int) -> int {
            return x
        }

        PrintLine(test(5))
        """;

    private const string WrongSignatureCode = """
        // 包装函数形参比原函数少：调用 test(5) 必须报参数错误，不能静默返回 42
        func decorator(f:object) -> object {
            wrapper <- () -> {
                return 42
            }
            return wrapper
        }

        @decorator
        func test(x:int) -> int {
            return x
        }

        PrintLine(test(5))
        """;

    private const string UndefinedDecoratorCode = """
        @nonexistent
        func test(x:int) -> int {
            return x
        }

        PrintLine(test(5))
        """;

    private const string VoidDecoratorCode = """
        // 装饰 void 函数：包装函数体里裸调用 f(x)，闭包必须捕获形参 f
        counter:int <- 0

        func decorator(f:object) -> object {
            wrapper <- (x:int) -> {
                counter <- counter + 1
                f(x)
            }
            return wrapper
        }

        @decorator
        func increment(x:int) -> void {
            counter <- counter + x
        }

        increment(5)
        PrintLine(counter)
        """;

    private const string NormalDecoratorCode = """
        func twice(f:object) -> object {
            return (x:int) -> f(x) * 2
        }

        @twice
        func getValue(x:int) -> int {
            return x
        }

        PrintLine(getValue(5))
        """;

    [Fact]
    public void NonFunctionDecorator_ReportsTypeError_AllModes()
    {
        Assert.Throws<TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, NonFunctionDecoratorCode));

        Assert.Throws<TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, NonFunctionDecoratorCode, "test"));

        Assert.Throws<TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, NonFunctionDecoratorCode));
    }

    [Fact]
    public void WrapperSignatureMismatch_ReportsArgumentError_AllModes()
    {
        Assert.Throws<ArgumentError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, WrongSignatureCode));

        Assert.Throws<ArgumentError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, WrongSignatureCode, "test"));

        Assert.Throws<ArgumentError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, WrongSignatureCode));
    }

    [Fact]
    public void UndefinedDecorator_ReportsNameError_AllModes()
    {
        Assert.Throws<NameError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, UndefinedDecoratorCode));

        Assert.Throws<NameError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, UndefinedDecoratorCode, "test"));

        Assert.Throws<NameError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, UndefinedDecoratorCode));
    }

    [Fact]
    public void DecoratedVoidFunction_RunsInAllModes()
    {
        const string expected = "6\n";
        Assert.Equal(expected, RunInterpreter(VoidDecoratorCode));
        Assert.Equal(expected, RunIl(VoidDecoratorCode));
        Assert.Equal(expected, RunVm(VoidDecoratorCode));
    }

    [Fact]
    public void NormalDecorator_RunsInAllModes()
    {
        const string expected = "10\n";
        Assert.Equal(expected, RunInterpreter(NormalDecoratorCode));
        Assert.Equal(expected, RunIl(NormalDecoratorCode));
        Assert.Equal(expected, RunVm(NormalDecoratorCode));
    }

    [Fact]
    public void ArgumentError_IsCatchable_InterpreterAndVmOnly()
    {
        const string code = """
            func decorator(f:object) -> object {
                wrapper <- () -> {
                    return 42
                }
                return wrapper
            }

            @decorator
            func test(x:int) -> int {
                return x
            }

            try {
                PrintLine(test(5))
            } catch (e) {
                PrintLine("caught-argument")
            }
            """;

        Assert.Equal("caught-argument\n", RunInterpreter(code));
        Assert.Equal("caught-argument\n", RunVm(code));

        // IL 在编译期应用装饰器，同一错误码不可被 try/catch 捕获。
        Assert.Throws<ArgumentError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "test"));
    }

    [Fact]
    public void TypeError_IsCatchable_InterpreterAndVmOnly()
    {
        const string code = """
            func badDecorator(f:object) -> object {
                return 123
            }

            @badDecorator
            func test(x:int) -> int {
                return x
            }

            try {
                PrintLine(test(5))
            } catch (e) {
                PrintLine("caught-type")
            }
            """;

        Assert.Equal("caught-type\n", RunInterpreter(code));
        Assert.Equal("caught-type\n", RunVm(code));

        Assert.Throws<TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "test"));
    }
}
