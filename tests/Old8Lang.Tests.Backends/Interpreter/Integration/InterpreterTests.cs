using Old8Lang.AST.Statement;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Integration;

public class InterpreterTests
{
    [Fact]
    public void LangInterpreter_Build_ValidCode_ReturnsBlockStatement()
    {
        // Arrange
        var interpreter = new LangInterpreter();
        var code = "a <- 10";
        
        // Act
        var result = interpreter.Build(code);
        
        // Assert
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.IsType<BlockStatement>(result);
    }
    
    [Fact]
    public void LangInterpreter_Build_EmptyCode_ReturnsBlockStatement()
    {
        // Arrange
        var interpreter = new LangInterpreter();
        var code = string.Empty;
        
        // Act
        var result = interpreter.Build(code);
        
        // Assert
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.IsType<BlockStatement>(result);
        Assert.Equal(0, result.Count);
    }
    
    [Fact]
    public void LangInterpreter_Tokenize_ValidCode_ReturnsTokens()
    {
        // Arrange
        var code = "a <- 10";
        
        // Act
        var result = LangInterpreter.Tokenize(code);
        
        // Assert
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.NotEmpty(result);
    }
    
    [Fact]
    public void LangInterpreter_Tokenize_EmptyCode_ReturnsEmptyList()
    {
        // Arrange
        var code = string.Empty;
        
        // Act
        var result = LangInterpreter.Tokenize(code);
        
        // Assert
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Empty(result);
    }
    
    [Fact]
    public void LangInterpreter_GetSourceContext_NoSourceCode_ReturnsEmptyArray()
    {
        // Arrange
        var interpreter = new LangInterpreter();
        var position = new SourcePosition(1, 0);
        
        // Act
        var result = interpreter.GetSourceContext(position);
        
        // Assert
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Empty(result);
    }
    
    [Fact]
    public void LangInterpreter_UseClass_DefaultIsConsoleUse()
    {
        // Arrange
        var interpreter = new LangInterpreter();
        
        // Act
        var result = interpreter.OutputProvider;
        
        // Assert
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.IsType<ConsoleOutputProvider>(result);
    }
    
    [Fact]
    public void LangInterpreter_IsCompileOptimization_DefaultIsFalse()
    {
        // Arrange
        var interpreter = new LangInterpreter();
        
        // Act
        var result = interpreter.IsCompileOptimization;
        
        // Assert
        Assert.Equal(false, result);
    }
    
    [Fact]
    public void LangInterpreter_IsCompileOptimization_CanBeSet()
    {
        // Arrange
        var interpreter = new LangInterpreter();
        
        // Act
        interpreter.IsCompileOptimization = true;
        
        // Assert
        Assert.Equal(true, interpreter.IsCompileOptimization);
    }
}