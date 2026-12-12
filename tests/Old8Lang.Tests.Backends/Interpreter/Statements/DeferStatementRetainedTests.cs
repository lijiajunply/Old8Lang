using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Statements;

/// <summary>
/// 循环内 defer 保留：IL 会丢失循环中的 defer，属已知跨模式差异（changes/Todo.md）。
/// </summary>
[Collection("Sequential")]
public class DeferStatementRetainedTests
{
    /// <summary>
    /// 测试循环中的 defer（每次循环都会注册 defer）
    /// </summary>
    [Fact]
    public void DeferStatement_InLoop_RegistersMultipleTimes()
    {
        // Arrange
        var code = @"
count <- 0
func test() -> void {
    for i <- 0, i < 3, i++ {
        defer count <- count + 1
    }
}
test()
";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("count"));
        Assert.NotNull(result);
        Assert.IsType<IntLangValue>(result);
        // 循环3次，每次注册1个defer，函数结束时执行3次
        Assert.Equal(3, ((IntLangValue)result).Value);
    }
}
