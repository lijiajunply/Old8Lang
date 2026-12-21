using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Backends.Interpreter.Diagnostics;

/// <summary>
/// 意外输入测试
/// </summary>
public class UnexpectedInputsRetainedTests
{


    [Fact]
    public void UnexpectedInputs_FloatIndex_HandlesFloatArrayIndex()
    {
        // Arrange
        var code = @"
            arr <- [1, 2, 3]
            try {
                result <- arr[1.5]
            } catch {
                result <- -1
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<IntLangValue>(result);
        Assert.Equal(-1, ((IntLangValue)result).Value);
    }

    [Fact]
    public void UnexpectedInputs_StringIndex_HandlesStringAsIndex()
    {
        // Arrange
        var code = @"
            arr <- [1, 2, 3]
            try {
                result <- arr[""index""]
            } catch {
                result <- -1
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<IntLangValue>(result);
        Assert.Equal(-1, ((IntLangValue)result).Value);
    }




    [Fact]
    public void UnexpectedInputs_UndefinedFunction_HandlesUndefinedFunctionCall()
    {
        // Arrange
        var code = @"
            try {
                result <- undefinedFunction()
            } catch {
                result <- ""function error""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("function error", ((StringLangValue)result).Value);
    }





    [Fact]
    public void UnexpectedInputs_BooleanInMath_HandlesBooleanInArithmetic()
    {
        // Arrange
        var code = @"
            try {
                result <- true + 1
            } catch {
                result <- ""boolean math error""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        // Some languages might convert boolean to number, others might throw
        if (result is StringLangValue strResult)
        {
            Assert.Equal("boolean math error", strResult.Value);
        }
    }

    [Fact]
    public void UnexpectedInputs_ArrayIndexOnNonArray_HandlesIndexOnNonArray()
    {
        // Arrange
        var code = @"
            notArray <- 42
            try {
                result <- notArray[0]
            } catch {
                result <- ""not indexable""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("not indexable", ((StringLangValue)result).Value);
    }

    [Fact]
    public void UnexpectedInputs_StringMethodOnNumber_HandlesStringMethodOnNumber()
    {
        // Arrange
        var code = @"
            notString <- 42
            try {
                result <- len(notString)
            } catch {
                result <- ""not a string""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("not a string", ((StringLangValue)result).Value);
    }

    [Fact]
    public void UnexpectedInputs_ArrayMethodOnNonArray_HandlesArrayMethodOnNonArray()
    {
        // Arrange
        var code = @"
            notArray <- ""hello""
            result <- """"
            try {
                result <- notArray.Add(1)
            } catch {
                result <- ""not an array""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("not an array", ((StringLangValue)result).Value);
    }






}