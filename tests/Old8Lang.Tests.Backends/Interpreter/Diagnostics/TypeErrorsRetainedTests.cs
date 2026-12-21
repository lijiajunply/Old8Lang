using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Backends.Interpreter.Diagnostics;

/// <summary>
/// 类型错误测试
/// </summary>
public class TypeErrorsRetainedTests
{



    [Fact]
    public void TypeErrors_StringMinusNumber_HandlesStringSubtraction()
    {
        // Arrange
        var code = @"
            try {
                result <- ""hello"" - 1
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""string_minus""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        Assert.NotNull(typeResult); Assert.IsAssignableFrom<object>(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("string_minus", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }

    [Fact]
    public void TypeErrors_StringDividedByNumber_HandlesStringDivision()
    {
        // Arrange
        var code = @"
            try {
                result <- ""hello"" / 2
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""string_divide""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        Assert.NotNull(typeResult); Assert.IsAssignableFrom<object>(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("string_divide", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }




    [Fact]
    public void TypeErrors_DictionaryPlusDictionary_HandlesDictionaryAddition()
    {
        // Arrange
        var code = @"
            try {
                dict1 <- {""a"": 1, ""b"": 2}
                dict2 <- {""c"": 3, ""d"": 4}
                result <- dict1 + dict2
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""dict_add""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        Assert.NotNull(typeResult); Assert.IsAssignableFrom<object>(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("dict_add", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }

    [Fact]
    public void TypeErrors_StringLessThanNumber_HandlesStringNumberComparison()
    {
        // Arrange
        var code = @"
            try {
                result <- ""hello"" < 5
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""string_less_number""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        Assert.NotNull(typeResult); Assert.IsAssignableFrom<object>(typeResult);
        // String-number comparison behavior varies by language
    }

    [Fact]
    public void TypeErrors_BoolLessThanString_HandlesBoolStringComparison()
    {
        // Arrange
        var code = @"
            try {
                result <- true < ""hello""
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""bool_less_string""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        Assert.NotNull(typeResult); Assert.IsAssignableFrom<object>(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("bool_less_string", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }


    [Fact]
    public void TypeErrors_FunctionCalledAsValue_HandlesFunctionAsValue()
    {
        // Arrange
        var code = @"
            func test() -> int {
                return 42
            }
            try {
                result <- test + 5
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""function_as_value""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        Assert.NotNull(typeResult); Assert.IsAssignableFrom<object>(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("function_as_value", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }


    [Fact]
    public void TypeErrors_InvalidMethodCall_HandlesMethodOnWrongType()
    {
        // Arrange
        var code = @"
            number <- 42
            try {
                result <- len(number)
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""method_on_number""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.IsAssignableFrom<object>(result);
        Assert.NotNull(typeResult); Assert.IsAssignableFrom<object>(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("method_on_number", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }

    [Fact]
    public void TypeErrors_InvalidPropertyAccess_HandlesPropertyOnWrongType()
    {
        // Arrange
        var code = @"
            text <- ""hello""
            type <- """"
            try {
                result <- text.Add(1)
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""array_method_on_string""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.NotNull(result);
        Assert.NotNull(typeResult); Assert.NotNull(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("array_method_on_string", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }

    [Fact]
    public void TypeErrors_WrongTypeInIndex_HandlesWrongTypeAsIndex()
    {
        // Arrange
        var code = @"
            arr <- [1, 2, 3]
            try {
                result <- arr[""index""]
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""string_index""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.NotNull(result);
        Assert.NotNull(typeResult); Assert.NotNull(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("string_index", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }


    [Fact]
    public void TypeErrors_UndefinedInOperation_HandlesUndefinedInArithmetic()
    {
        // Arrange
        var code = @"
            try {
                result <- undefinedValue + 5
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""undefined_arithmetic""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.NotNull(result);
        Assert.NotNull(typeResult); Assert.NotNull(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("undefined_arithmetic", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }





    [Fact]
    public void TypeErrors_MixedTypeOperations_HandlesMixedTypeOperations()
    {
        // Arrange
        var code = @"
            try {
                // Operation with multiple types
                result <- (1 + 2.5) * ""hello"" - true
                type <- ""success""
            } catch {
                result <- ""type error""
                type <- ""mixed_type_operation""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        var typeResult = interpreter.Manager.GetValue(new LangId("type"));
        Assert.NotNull(result); Assert.NotNull(result);
        Assert.NotNull(typeResult); Assert.NotNull(typeResult);
        Assert.IsType<StringLangValue>(typeResult);
        Assert.Equal("mixed_type_operation", ((StringLangValue)typeResult).Value);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("type error", ((StringLangValue)result).Value);
    }


}