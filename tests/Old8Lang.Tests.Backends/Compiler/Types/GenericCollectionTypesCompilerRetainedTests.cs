using Old8Lang.Interpreter;
using Old8Lang.Error;

namespace Old8Lang.Tests.Compiler.Types;

/// <summary>
/// 泛型集合类型 IL 模式测试
/// 测试 list&lt;T&gt;, array&lt;T&gt;, dict&lt;K,V&gt; 在 IL 模式下的类型检查和 IL 生成
/// </summary>
[Collection("Sequential")]
public class GenericCollectionTypesCompilerRetainedTests
{
    #region 基本泛型列表编译测试

    /// <summary>
    /// 测试基本泛型列表 - list&lt;int&gt;
    /// </summary>

    /// <summary>
    /// 测试多种类型的泛型列表
    /// </summary>

    /// <summary>
    /// 测试空泛型列表
    /// </summary>

    #endregion

    #region 基本泛型数组编译测试

    /// <summary>
    /// 测试基本泛型数组 - array&lt;int&gt;
    /// </summary>

    /// <summary>
    /// 测试数组 Length 属性（IL 模式）
    /// </summary>

    /// <summary>
    /// 测试多种类型的泛型数组
    /// </summary>

    #endregion

    #region 基本泛型字典编译测试

    /// <summary>
    /// 测试基本泛型字典 - dict&lt;string, int&gt;
    /// </summary>

    /// <summary>
    /// 测试多种类型组合的泛型字典
    /// </summary>

    #endregion

    #region 嵌套泛型类型编译测试

    /// <summary>
    /// 测试嵌套泛型列表 - list&lt;list&lt;int&gt;&gt;
    /// </summary>

    /// <summary>
    /// 测试字典值为列表 - dict&lt;string, list&lt;int&gt;&gt;
    /// </summary>

    /// <summary>
    /// 测试列表元素为数组 - list&lt;array&lt;int&gt;&gt;
    /// </summary>

    #endregion

    #region 类型错误检测测试

    /// <summary>
    /// 测试列表类型不匹配错误
    /// </summary>
    [Fact]
    public void Compile_ListTypeMismatch_ThrowsCompilerException()
    {
        // Arrange
        var code = @"
func test() -> int {
    items:list<int> <- {1, ""hello"", 3}
    return items[0]
}
";
        var interpreter = new LangInterpreter();

        // Act & Assert
        var ast = interpreter.Build(code);
        var exception = Assert.Throws<CompilerException>(() =>
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)
        );

        Assert.Contains("列表元素类型不匹配", exception.Message);
        Assert.Contains("期望类型 int", exception.Message);
        Assert.Contains("实际类型 string", exception.Message);
    }

    /// <summary>
    /// 测试数组类型不匹配错误
    /// </summary>
    [Fact]
    public void Compile_ArrayTypeMismatch_ThrowsCompilerException()
    {
        // Arrange
        var code = @"
func test() -> int {
    arr:array<string> <- [1, 2, 3]
    return arr.Length
}
";
        var interpreter = new LangInterpreter();

        // Act & Assert
        var ast = interpreter.Build(code);
        var exception = Assert.Throws<CompilerException>(() =>
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)
        );

        Assert.Contains("数组元素类型不匹配", exception.Message);
        Assert.Contains("期望类型 string", exception.Message);
        Assert.Contains("实际类型 int", exception.Message);
    }

    /// <summary>
    /// 测试字典键类型不匹配错误
    /// </summary>
    [Fact]
    public void Compile_DictionaryKeyTypeMismatch_ThrowsCompilerException()
    {
        // Arrange
        var code = @"
func test() -> int {
    ages:dict<string, int> <- {123: 30, ""Bob"": 25}
    return ages[""Bob""]
}
";
        var interpreter = new LangInterpreter();

        // Act & Assert
        var ast = interpreter.Build(code);
        var exception = Assert.Throws<CompilerException>(() =>
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)
        );

        Assert.Contains("字典键类型不匹配", exception.Message);
        Assert.Contains("期望类型 string", exception.Message);
        Assert.Contains("实际类型 int", exception.Message);
    }

    /// <summary>
    /// 测试字典值类型不匹配错误
    /// </summary>
    [Fact]
    public void Compile_DictionaryValueTypeMismatch_ThrowsCompilerException()
    {
        // Arrange
        var code = @"
func test() -> int {
    ages:dict<string, int> <- {""Alice"": 30, ""Bob"": ""twenty-five""}
    return ages[""Alice""]
}
";
        var interpreter = new LangInterpreter();

        // Act & Assert
        var ast = interpreter.Build(code);
        var exception = Assert.Throws<CompilerException>(() =>
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)
        );

        Assert.Contains("字典值类型不匹配", exception.Message);
        Assert.Contains("期望类型 int", exception.Message);
        Assert.Contains("实际类型 string", exception.Message);
    }

    /// <summary>
    /// 测试嵌套泛型类型不匹配错误
    /// </summary>
    [Fact]
    public void Compile_NestedGenericTypeMismatch_ThrowsCompilerException()
    {
        // Arrange
        var code = @"
func test() -> int {
    matrix:list<list<int>> <- {{1, 2}, {""a"", ""b""}, {5, 6}}
    return matrix[0][0]
}
";
        var interpreter = new LangInterpreter();

        // Act & Assert
        var ast = interpreter.Build(code);
        var exception = Assert.Throws<CompilerException>(() =>
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)
        );

        Assert.Contains("类型不匹配", exception.Message);
    }

    #endregion

    #region 函数中的泛型集合类型

    /// <summary>
    /// 测试函数参数中的泛型集合类型
    /// </summary>

    /// <summary>
    /// 测试函数返回值中的泛型集合类型
    /// </summary>

    #endregion

    #region 向后兼容性测试

    /// <summary>
    /// 测试不带类型注解的集合（向后兼容）
    /// </summary>

    #endregion

    #region 自定义类型泛型测试

    /// <summary>
    /// 测试自定义类型的泛型列表
    /// </summary>

    /// <summary>
    /// 测试自定义类型的泛型数组
    /// </summary>

    /// <summary>
    /// 测试嵌套的自定义类型泛型
    /// </summary>

    /// <summary>
    /// 测试函数参数中的自定义类型泛型
    /// </summary>

    #endregion
}
