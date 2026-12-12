using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Functions;

/// <summary>
/// IL 模式下顶层直线代码创建 lambda 后，被共享捕获的变量改写成新类型（int → double）的回归测试。
/// </summary>
/// <remarks>
/// 创建 lambda 时，顶层已有局部变量会被打包进共享闭包环境数组；此后对该变量的赋值
/// 只更新环境数组，但槽位类型仍停留在创建时的 int，后续读取会对装箱的 double
/// 执行 unbox.any int32，抛 InvalidCastException。对应
/// <c>tests/TestFiles/Backends/Compiler/25_type_annotation_restrictions_test.old8</c>。
/// </remarks>
public class SharedCaptureRetypeAssignmentTests
{
    [Fact]
    public void SameVariable_AssignedIntThenTypedLambdaDouble_KeepsDouble()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("""
            func add(x:int, y:int) {
                return x + y
            }
            a:int <- 123
            result <- add(456, 789)
            lambdaFunc <- (x:int, y:double) -> x + y
            result <- lambdaFunc(10, 20.5)
            PrintLine("lambdaFunc(10, 20.5) -> " + result)
            """);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        compiledAction();

        Assert.Equal(123, ((IntLangValue)interpreter.Manager.GetValue(new LangId("a"))!).Value);
        var value = interpreter.Manager.GetValue(new LangId("result"));
        var doubleValue = Assert.IsType<DoubleLangValue>(value);
        Assert.Equal(30.5, doubleValue.Value, 5);
    }
}
