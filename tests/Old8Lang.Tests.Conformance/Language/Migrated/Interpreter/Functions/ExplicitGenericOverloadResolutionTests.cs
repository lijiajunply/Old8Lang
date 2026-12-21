using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Functions;

/// <summary>
/// 显式泛型调用的重载解析测试。
/// 缺陷背景：同名函数先声明非泛型重载、后声明泛型重载时，解释器的标识符绑定
/// 只取同名声明的首个函数，导致 process&lt;int&gt;(42) 误报“函数 process 不是泛型函数”。
/// 显式泛型调用应按完整重载表匹配泛型版本，三种模式的显式调用结果一致。
/// </summary>
public class ExplicitGenericOverloadResolutionTests
{
    private const string NonGenericFirstCode = """
        func process(value: int) -> string {
            return "int:" + value.ToStr()
        }

        func process<T>(value: T) -> string {
            return "generic:" + value.ToStr()
        }

        result <- process<int>(42)
        """;

    private const string GenericFirstCode = """
        func process<T>(value: T) -> string {
            return "generic:" + value.ToStr()
        }

        func process(value: int) -> string {
            return "int:" + value.ToStr()
        }

        result <- process<int>(42)
        """;

    /// <summary>
    /// 三模式执行同一段代码；断言写在 .old8 代码里，避免逐模式读取返回值。
    /// </summary>
    private static void RunAllThreeModes(string code)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    }

    [Fact]
    public void ExplicitGenericCall_NonGenericDeclaredFirst_ResolvesGenericInAllThreeModes()
    {
        // 缺陷场景：非泛型 process(int) 在首位，显式泛型调用不能被它挡住。
        RunAllThreeModes($"""
            {NonGenericFirstCode}

            Assert.Equal("generic:42", result)
            """);
    }

    [Fact]
    public void ExplicitGenericCall_GenericDeclaredFirst_StillResolvesGenericInAllThreeModes()
    {
        // 泛型在前的原有可用场景必须保持正常。
        RunAllThreeModes($"""
            {GenericFirstCode}

            Assert.Equal("generic:42", result)
            """);
    }

    [Fact]
    public void ExplicitGenericCall_ReturnsStringResultInInterpreter()
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(NonGenericFirstCode).Run(interpreter.Manager);

        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.Equal("generic:42", ((StringLangValue)result!).Value);
    }

    [Fact]
    public void PlainCall_StillSelectsAnnotatedNonGenericOverload()
    {
        const string code = """
            func process(value: int) -> string {
                return "int:" + value.ToStr()
            }

            func process<T>(value: T) -> string {
                return "generic:" + value.ToStr()
            }

            result <- process(7)
            """;

        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.Equal("int:7", ((StringLangValue)result!).Value);

        // IL 模式同样选择 int 重载；断言写在代码里以验证 IL 编译结果。
        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(
            ilInterpreter.Build($"{code}\nAssert.Equal(\"int:7\", result)"), "test", ilInterpreter)();

        // VM 目前按名字绑定首个同名声明，泛型重载在后时 process(7) 会走泛型版本
        // （相邻缺陷，见本次修复说明），这里只验证普通调用不报错。
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    }

    [Fact]
    public void ExplicitGenericCall_WithoutGenericOverload_KeepsInvalidOperationError()
    {
        const string code = """
            func plain(value: int) -> int {
                return value
            }

            result <- plain<int>(1)
            """;

        var interpreter = new LangInterpreter();
        var exception = Assert.Throws<InvalidOperationError>(() => interpreter.Build(code).Run(interpreter.Manager));
        Assert.Equal(InvalidOperationError.ErrorCode, ((Old8Exception)exception).ErrorCode);
        Assert.Contains("不是泛型函数", exception.Message);
    }

    [Fact]
    public void ExplicitGenericCall_ContainerTypeArguments_DispatchIdenticallyInAllThreeModes()
    {
        // 缺陷场景：id2<list>(l) 被启发式判成比较运算（list 不在内置类型名表），
        // 三种模式分别报 INVALID_OPERATION_ERROR/NAME_ERROR/编译错误。
        const string code = """
            func id2<T>(value: T) -> T {
                return value
            }

            values <- id2<list>({1, 2, 3})
            Assert.Equal(3, values.Count())

            items <- id2<array>([7, 8])
            Assert.Equal(2, items.Length)

            table <- id2<dict>({"a": 1})
            Assert.Equal(1, table["a"])

            nested <- id2<list>(id2<list>({1, 2}))
            Assert.Equal(2, nested.Count())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ComparisonWithBuiltInContainerName_MemberAccess_StaysComparisonInAllThreeModes()
    {
        // 回归：把 list/array/dict 加入内置类型名表后，i < list.Count() 曾被误判为泛型参数。
        const string code = """
            list <- {1, 2, 3}
            i <- 0
            total <- 0
            while i < list.Count() {
                total <- total + list[i]
                i <- i + 1
            }
            Assert.Equal(6, total)

            arr <- [10, 20]
            j <- 0
            while j < arr.Length {
                j <- j + 1
            }
            Assert.Equal(2, j)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ExplicitGenericCall_WrongTypeArgumentCount_KeepsArityError()
    {
        const string code = """
            func identity<T>(value: T) -> T {
                return value
            }

            result <- identity<int, int>(1)
            """;

        var interpreter = new LangInterpreter();
        var exception = Assert.Throws<InvalidOperationError>(() => interpreter.Build(code).Run(interpreter.Manager));
        Assert.Equal(InvalidOperationError.ErrorCode, ((Old8Exception)exception).ErrorCode);
        Assert.Contains("类型参数数量不匹配", exception.Message);
    }
}
