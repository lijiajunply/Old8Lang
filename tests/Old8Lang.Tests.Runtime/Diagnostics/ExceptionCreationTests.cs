using Old8Lang.AST;using Old8Lang.Error;
using Old8Lang;

namespace Old8Lang.Tests.Error;

[Collection("Sequential")]
public class ExceptionCreationTests
{
    [Fact]
    public void RuntimeError_WithPosition_CanBeCreated()
    {
        // Arrange
        var position = new SourcePosition(1, 10, "test.old8");
        
        // Act
        var exception = new InvalidOperationError(position, "无效操作错误信息");
        
        // Assert
        Assert.NotNull(exception);
        Assert.Contains("INVALID_OPERATION_ERROR", exception.Message);
        Assert.Equal(position, exception.Position);
        Assert.NotNull(exception.Message);
    }
    
    [Fact]
    public void RuntimeError_Message_ContainsErrorCodeAndPosition()
    {
        // Arrange
        var position = new SourcePosition(1, 10, "test.old8");
        
        // Act
        var exception = new InvalidOperationError(position, "无效操作错误信息");
        
        // Assert
        Assert.Contains("INVALID_OPERATION_ERROR", exception.Message);
        Assert.Contains("1", exception.Message);
        Assert.Contains("11", exception.Message); // SourcePosition.Column 为 0 起始，ToString 展示 1 起始列号
        Assert.Contains("test.old8(1:11)", exception.Message);
    }
    
    [Fact]
    public void InvalidOperationError_CanBeCreatedWithAllParameters()
    {
        // Arrange
        var position = new SourcePosition(5, 20);
        var suggestion = "请检查操作是否合法";
        
        // Act
        var exception = new InvalidOperationError(position, "无效操作错误信息", suggestion);
        
        // Assert
        Assert.Contains("INVALID_OPERATION_ERROR", exception.Message);
        Assert.Equal(position, exception.Position);
        Assert.Equal(suggestion, exception.Suggestion);
        Assert.NotNull(exception.Message);
    }
    
    [Fact]
    public void AttributeError_CanBeCreatedWithNode()
    {
        // Arrange
        var mockNode = new MockLangTree();
        
        // Act
        var exception = new AttributeError(mockNode, "nonExistentAttr", "TestType");
        
        // Assert
        Assert.NotNull(exception);
        Assert.Contains("ATTRIBUTE_ERROR", exception.Message);
        Assert.Equal(mockNode, exception.Node);
        Assert.Contains("nonExistentAttr", exception.Message);
        Assert.Contains("TestType", exception.Message);
        Assert.NotNull(exception.Suggestion);
    }
    
    [Fact]
    public void KeyError_CanBeCreatedWithPosition()
    {
        // Arrange
        var position = new SourcePosition(10, 5);
        
        // Act
        var exception = new KeyError(position, "nonExistentKey");
        
        // Assert
        Assert.NotNull(exception);
        Assert.Contains("KEY_ERROR", exception.Message);
        Assert.Equal(position, exception.Position);
        Assert.Contains("nonExistentKey", exception.Message);
        Assert.NotNull(exception.Suggestion);
    }
    
    [Fact]
    public void ZeroDivisionError_CanBeCreatedWithNode()
    {
        // Arrange
        var mockNode = new MockLangTree();
        
        // Act
        var exception = new ZeroDivisionError(mockNode);
        
        // Assert
        Assert.NotNull(exception);
        Assert.Contains("ZERO_DIVISION_ERROR", exception.Message);
        Assert.Equal(mockNode, exception.Node);
        Assert.Contains("除零错误", exception.Message);
        Assert.NotNull(exception.Suggestion);
    }
    
    [Fact]
    public void OutOfMemoryError_CanBeCreatedWithMessage()
    {
        // Arrange
        var mockNode = new MockLangTree();
        
        // Act
        var exception = new OutOfMemoryError(mockNode, "内存不足错误信息");
        
        // Assert
        Assert.NotNull(exception);
        Assert.Contains("OUT_OF_MEMORY_ERROR", exception.Message);
        Assert.Contains("内存溢出", exception.Message);
        Assert.Contains("内存不足错误信息", exception.Message);
        Assert.NotNull(exception.Suggestion);
    }
    
    [Fact]
    public void OverflowError_CanBeCreatedWithOperation()
    {
        // Arrange
        var mockNode = new MockLangTree();
        
        // Act
        var exception = new OverflowError(mockNode, "addition");
        
        // Assert
        Assert.NotNull(exception);
        Assert.Contains("OVERFLOW_ERROR", exception.Message);
        Assert.Contains("数值溢出", exception.Message);
        Assert.Contains("addition", exception.Message);
        Assert.NotNull(exception.Suggestion);
    }
    
    [Fact]
    public void Old8Exception_CurrentSourceContextProvider_CanBeSetAndGet()
    {
        // Arrange
        var provider = new StubSourceContextProvider();
        
        // Act
        Old8Exception.CurrentSourceContextProvider = provider;
        var result = Old8Exception.CurrentSourceContextProvider;
        
        // Assert
        Assert.Equal(provider, result);
    }
    
    [Fact]
    public void Old8Exception_CurrentSourceContextProvider_CanBeResetToNull()
    {
        // Arrange
        var provider = new StubSourceContextProvider();
        Old8Exception.CurrentSourceContextProvider = provider;
        
        // Act
        Old8Exception.CurrentSourceContextProvider = null;
        var result = Old8Exception.CurrentSourceContextProvider;
        
        // Assert
        Assert.Null(result);
    }
    
    [Fact]
    public void SourcePosition_ToString_ReturnsFormattedString()
    {
        // Arrange
        var position = new SourcePosition(10, 25, "test_file.old8");

        // Act
        var result = position.ToString();

        // Assert
        // ToString 面向人阅读，列号统一按 1 起始展示：
        // SourcePosition.Column 保存的是相对行首的 0 起始偏移量（直接来自词法分析器），
        // 展示时 +1 才与错误信息中脱字符所在的实际列一致
        Assert.Equal("test_file.old8(10:26)", result);
    }

    [Fact]
    public void SourcePosition_ToString_UnknownPosition_IsNotShifted()
    {
        // Arrange：位置未知时（0,0）不应显示成 "0:1"
        var position = new SourcePosition();

        // Act & Assert
        Assert.Equal("0:0", position.ToString());
    }
    
    [Fact]
    public void SourcePosition_DefaultValues_AreSetCorrectly()
    {
        // Arrange
        var position = new SourcePosition();
        
        // Act & Assert
        Assert.Equal(0, position.Line);
        Assert.Equal(0, position.Column);
        Assert.Null(position.FileName);
        Assert.Null(position.TokenValue);
    }
    
    [Fact]
    public void SourcePosition_WithLineAndColumn_ReturnsCorrectValues()
    {
        // Arrange
        var position = new SourcePosition(5, 15);
        
        // Act & Assert
        Assert.Equal(5, position.Line);
        Assert.Equal(15, position.Column);
    }
    
    [Fact]
    public void RuntimeError_Message_IncludesSuggestionWhenProvided()
    {
        // Arrange
        var position = new SourcePosition(1, 1);
        var suggestion = "这是一个自定义建议";
        
        // Act
        var exception = new InvalidOperationError(position, "无效操作错误信息", suggestion);
        
        // Assert
        Assert.Contains(suggestion, exception.Message);
    }

    private sealed class StubSourceContextProvider : ISourceContextProvider
    {
        public SourceContextWindow GetSourceContextWindow(SourcePosition position) => SourceContextWindow.Empty;
    }
}
