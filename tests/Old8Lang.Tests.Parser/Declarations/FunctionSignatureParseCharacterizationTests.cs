using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Declarations;

/// <summary>
/// func 与 async func 声明共用签名解析时的特征测试。
/// 固定函数名、泛型参数、冒号/箭头返回类型、形参校验与弃元错误，供实现收敛前后对照。
/// </summary>
[Collection("Sequential")]
public class FunctionSignatureParseCharacterizationTests
{
    private static IEnumerable<OldStatement> TopLevel(BlockStatement program) =>
        program.ImportStatements.Concat(program.OtherStatements);

    [Fact]
    public void Func_MultiParameterGenericColonReturnType_RecordsSignature()
    {
        const string code = "func combine<T, U>: int(first:T, second:U) { return 1 }";
        var program = ParserTestHost.Parse(code);

        var func = TopLevel(program).OfType<FuncInit>().Single();
        Assert.Equal("combine", func.Syntax.Id!.IdName);
        Assert.Equal(2, func.Syntax.GenericParameters!.Count);
        Assert.Equal(new[] { "first", "second" }, func.Parameters.Select(p => p.IdName));
        Assert.Equal(new[] { "T", "U" }, func.Parameters.Select(p => p.AssumptionType));
        Assert.Equal("int", func.Syntax.Id.AssumptionType);
        Assert.False(func.Syntax.IsAsync);
    }

    [Fact]
    public void Func_ArrowComplexReturnType_RecordsAnnotation()
    {
        const string code = "func names() -> list<int> { return {1} }";
        var program = ParserTestHost.Parse(code);

        var func = TopLevel(program).OfType<FuncInit>().Single();
        Assert.Equal("list<int>", func.Syntax.Id!.AssumptionType);
    }

    [Fact]
    public void AsyncFunc_MultiParameterGenericColonReturnType_RecordsSignature()
    {
        const string code = "async func fetch<T>: string(url:T, retries:int) { return url }";
        var program = ParserTestHost.Parse(code);

        var func = TopLevel(program).OfType<AsyncFuncInit>().Single();
        Assert.Equal("fetch", func.Syntax.Id!.IdName);
        Assert.Single(func.Syntax.GenericParameters!);
        Assert.Equal(new[] { "url", "retries" }, func.Parameters.Select(p => p.IdName));
        Assert.Equal(new[] { "T", "int" }, func.Parameters.Select(p => p.AssumptionType));
        Assert.Equal("string", func.Syntax.Id.AssumptionType);
        Assert.True(func.Syntax.IsAsync);
    }

    [Fact]
    public void AsyncFunc_ArrowPlainIdentifier_RecordsReturnType()
    {
        const string code = "async func tick(a:int) -> string { return \"x\" }";
        var program = ParserTestHost.Parse(code);

        var func = TopLevel(program).OfType<AsyncFuncInit>().Single();
        Assert.Equal("string", func.Syntax.Id!.AssumptionType);
    }

    [Theory]
    [InlineData("func _() { return 1 }")]
    [InlineData("async func _() { return 1 }")]
    public void Func_UnderscoreName_Throws(string code)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("'_' 是弃元，不能作为函数名", error.Message);
        Assert.Equal(1, error.Position.Line);
    }

    [Theory]
    [InlineData("func dup(a, a) { return a }")]
    [InlineData("async func dup(a, a) { return a }")]
    public void Func_DuplicateParameter_ThrowsSameMessage(string code)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("参数名 'a' 重复声明", error.Message);
    }

    [Theory]
    [InlineData("func mix: int() -> string { return 1 }")]
    [InlineData("async func mix: int() -> string { return 1 }")]
    public void Func_DuplicateReturnType_ThrowsSameMessage(string code)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains("函数返回类型重复声明", error.Message);
    }

    [Theory]
    [InlineData("func typed(a:int, b:string) { return a }", 11, 18)]
    [InlineData("async func typed(a:int, b:string) { return a }", 17, 24)]
    public void Func_TypedParameters_KeepPositions(string code, int firstColumn, int secondColumn)
    {
        var program = ParserTestHost.Parse(code);
        var parameters = TopLevel(program)
            .Select(statement => statement switch
            {
                FuncInit func => func.Parameters,
                AsyncFuncInit func => func.Parameters,
                _ => null
            })
            .Single(list => list is not null)!;

        Assert.Equal(2, parameters.Count);
        Assert.Equal(firstColumn, parameters[0].Position.Column);
        Assert.Equal(secondColumn, parameters[1].Position.Column);
    }
}