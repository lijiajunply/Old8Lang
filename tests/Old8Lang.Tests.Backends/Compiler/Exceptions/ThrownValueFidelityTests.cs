using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Exceptions;

/// <summary>
/// IL 模式抛出的原始值保真：数组/列表/字典/复杂对象按原值传递并被 catch 原样取回，
/// throw null 在 IL 中转为可捕获的异常；解释器会包成 ErrorLangValue，故留作后端机制验证。
/// </summary>
public class ThrownValueFidelityTests
{
    [Fact]
    public void ThrowArray_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            result <- {}
            try {
                throw [1, 2, 3, ""error""]
            } catch (e) {
                result <- e
            }
            Assert.Equal([1, 2, 3, ""error""], result)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void ThrowList_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            result <- {}
            try {
                throw {1, 2, 3, ""list error""}
            } catch (e) {
                result <- e
            }
            Assert.Equal({1, 2, 3, ""list error""}, result)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void ThrowDictionary_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            result <- {}
            try {
                throw {""error"": ""division by zero"", ""code"": 500}
            } catch (e) {
                result <- e
            }
            Assert.Equal({""error"": ""division by zero"", ""code"": 500}, result)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void ThrowNull_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            result <- ""not null""
            try {
                throw null
            } catch (e) {
                result <- ""caught null""
            }
            Assert.Equal(""caught null"", result)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void ThrowComplexObject_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            // 创建一个复杂对象作为异常
            error_obj <- {
                ""type"": ""ValidationError"",
                ""message"": ""Invalid input"",
                ""code"": 400,
                ""details"": {""field"": ""email"", ""issue"": ""invalid format""}
            }
            
            result <- {}
            try {
                throw error_obj
            } catch (e) {
                result <- e
            }
            
            Assert.Equal(""ValidationError"", result[""type""])
            Assert.Equal(""Invalid input"", result[""message""])
            Assert.Equal(400, result[""code""])
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void NestedExceptionWithDifferentTypes_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            result <- {}
            
            try {
                try {
                    try {
                        throw 42  // 数字异常
                    } catch (e) {
                        result.Add(""level3: "" + e.ToStr())
                        throw ""level3 error""  // 转换为字符串异常
                    }
                } catch (e) {
                    result.Add(""level2: "" + e)
                    throw [""error"", ""array"", e]  // 转换为数组异常
                }
            } catch (e) {
                result.Add(""level1: "" + e.ToStr())
            }
            
            Assert.Equal(3, result.Count())
            Assert.Equal(""level3: 42"", result[0])
            Assert.Equal(""level2: level3 error"", result[1])
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }
}
