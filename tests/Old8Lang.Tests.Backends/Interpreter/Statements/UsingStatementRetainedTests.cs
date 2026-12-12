using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Statements;

/// <summary>
/// using 用户类 dispose 保留：IL 从不调用用户类 dispose（-f/-vm false vs -il true），记录在 changes/Todo.md。
/// </summary>
[Collection("Sequential")]
public class UsingStatementRetainedTests
{
    /// <summary>
    /// 测试 dispose 方法修改实例字段
    /// </summary>
    [Fact]
    public void UsingStatement_DisposeModifiesFields_FieldsUpdatedCorrectly()
    {
        // Arrange
        var code = @"
class FileHandle {
    path <- """"
    isOpen <- true

    func init(path) {
        this.path <- path
    }

    func dispose() {
        if this.isOpen {
            this.isOpen <- false
        }
    }
}

using handle <- FileHandle(""/tmp/test.txt"") {
    // isOpen should be true
}

result <- handle.isOpen";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<BoolLangValue>(result);
        Assert.False(((BoolLangValue)result).Value);
    }
}
