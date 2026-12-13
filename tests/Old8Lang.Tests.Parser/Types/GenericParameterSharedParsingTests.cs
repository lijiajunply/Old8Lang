using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Types;

/// <summary>
/// 类、接口、函数共用泛型参数解析时的特征测试。
/// 覆盖多参数、嵌套泛型、可空标记、约束合并、缺冒号与未知参数，
/// 固定 AST 结构、错误消息与错误位置，供解析实现收敛前后对照。
/// </summary>
[Collection("Sequential")]
public class GenericParameterSharedParsingTests
{
    private static GenericParameter[] ParametersOf(OldStatement statement)
    {
        var parameters = statement switch
        {
            ClassInit classInit => classInit.Syntax.GenericParameters,
            FuncInit funcInit => funcInit.Syntax.GenericParameters,
            ExtensionDeclaration extension => extension.TargetGenericParameters,
            _ => throw new InvalidOperationException($"未预期的语句类型 {statement.GetType().Name}")
        };
        Assert.NotNull(parameters);
        return parameters.ToArray();
    }

    private static void AssertPosition(GenericParameter parameter, int expectedLine, int expectedColumn)
    {
        Assert.Equal(expectedLine, parameter.Position.Line);
        Assert.Equal(expectedColumn, parameter.Position.Column);
    }

    private static SyntaxError AssertSyntaxError(string code, string expectedMessage, int expectedLine, int expectedColumn)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Contains(expectedMessage, error.Message);
        Assert.Equal(expectedLine, error.Position.Line);
        Assert.Equal(expectedColumn, error.Position.Column);
        return error;
    }

    #region 多参数

    [Fact]
    public void Parse_Class_MultipleTypeParameters_PreservesOrderAndPositions()
    {
        const string code = "class Pair<K, V> { x:K }";
        var program = ParserTestHost.Parse(code);
        var parameters = ParametersOf(program.ImportStatements[0]);

        Assert.Equal(["K", "V"], parameters.Select(p => p.Name));
        Assert.All(parameters, p => Assert.False(p.HasConstraints));
        Assert.All(parameters, p => Assert.False(p.IsNullable));
        AssertPosition(parameters[0], 1, 11);
        AssertPosition(parameters[1], 1, 14);
    }

    [Fact]
    public void Parse_Interface_MultipleTypeParameters_ParsesInlineConstraints()
    {
        const string code = "interface IMapper<TSource, TTarget: IEntity> { func map(x:TSource) -> TTarget }";
        var program = ParserTestHost.Parse(code);

        var classInit = Assert.IsType<ClassInit>(program.ImportStatements[0]);
        Assert.True(classInit.Syntax.IsInterface);
        var parameters = ParametersOf(classInit);

        Assert.Equal(["TSource", "TTarget"], parameters.Select(p => p.Name));
        Assert.False(parameters[0].HasConstraints);
        Assert.Equal(["IEntity"], parameters[1].TypeNameConstraints);
        AssertPosition(parameters[0], 1, 18);
        AssertPosition(parameters[1], 1, 27);
    }

    [Fact]
    public void Parse_Function_MultipleTypeParameters_PreservesOrderAndPositions()
    {
        const string code = "func zip<T, U>(a:T, b:U) -> T { return a }";
        var program = ParserTestHost.Parse(code);
        var parameters = ParametersOf(program.ImportStatements[0]);

        Assert.Equal(["T", "U"], parameters.Select(p => p.Name));
        AssertPosition(parameters[0], 1, 9);
        AssertPosition(parameters[1], 1, 12);
    }

    #endregion

    #region 嵌套泛型

    [Fact]
    public void Parse_Class_NestedGenericMemberTypes_KeepsTypeParameterList()
    {
        const string code = "class Matrix<T> { data:List<List<T>> }";
        var program = ParserTestHost.Parse(code);
        var parameters = ParametersOf(program.ImportStatements[0]);

        Assert.Equal(["T"], parameters.Select(p => p.Name));
        AssertPosition(parameters[0], 1, 13);
    }

    [Fact]
    public void Parse_Function_NestedGenericAnnotations_KeepsTypeParameterList()
    {
        const string code =
            "func flatten<T>(x:List<List<T>>) -> Dictionary<string, List<T>> { return null }";
        var program = ParserTestHost.Parse(code);
        var parameters = ParametersOf(program.ImportStatements[0]);

        Assert.Equal(["T"], parameters.Select(p => p.Name));
        AssertPosition(parameters[0], 1, 13);
    }

    [Fact]
    public void Parse_Class_NestedGenericConstraint_IsRejectedAtInnerAngleBracket()
    {
        const string code = "class C<T: IComparable<T>> { x:T }";
        AssertSyntaxError(code, "GreaterThan", 1, 22);
    }

    #endregion

    #region 可空标记

    [Fact]
    public void Parse_Class_NullableTypeParameter_SetsFlag()
    {
        const string code = "class Box<T?> { x:T }";
        var program = ParserTestHost.Parse(code);
        var parameters = ParametersOf(program.ImportStatements[0]);

        Assert.Equal("T", Assert.Single(parameters).Name);
        Assert.True(parameters[0].IsNullable);
        Assert.False(parameters[0].HasConstraints);
        AssertPosition(parameters[0], 1, 10);
    }

    [Fact]
    public void Parse_Interface_NullableTypeParameter_SetsFlag()
    {
        const string code = "interface IBox<T?> { func get() -> T }";
        var program = ParserTestHost.Parse(code);
        var parameters = ParametersOf(program.ImportStatements[0]);

        Assert.True(Assert.Single(parameters).IsNullable);
        AssertPosition(parameters[0], 1, 15);
    }

    [Fact]
    public void Parse_Function_NullableTypeParameterWithClassConstraint_SetsBoth()
    {
        const string code = "func f<T?: class>(x:T) -> T { return x }";
        var program = ParserTestHost.Parse(code);
        var parameter = Assert.Single(ParametersOf(program.ImportStatements[0]));

        Assert.True(parameter.IsNullable);
        Assert.True(parameter.HasClassConstraint);
        AssertPosition(parameter, 1, 7);
    }

    #endregion

    #region 约束合并

    [Fact]
    public void Parse_Class_WhereClauseMergesInlineConstraints()
    {
        const string code =
            "class Cache<K: IComparable, V> where K: ICloneable & class, V: new() { x:K }";
        var program = ParserTestHost.Parse(code);
        var parameters = ParametersOf(program.ImportStatements[0]);

        Assert.Equal(["K", "V"], parameters.Select(p => p.Name));
        Assert.Equal(
            [GenericConstraintKind.TypeName, GenericConstraintKind.TypeName, GenericConstraintKind.Class],
            parameters[0].StructuredConstraints!.Select(c => c.Kind));
        Assert.Equal(["IComparable", "ICloneable"], parameters[0].TypeNameConstraints);
        Assert.Equal([GenericConstraintKind.New], parameters[1].StructuredConstraints!.Select(c => c.Kind));
    }

    [Fact]
    public void Parse_Class_WhereClausePreservesNullableAndParameterPosition()
    {
        const string code = "class Cache<T?: IComparable> where T: ICloneable { x:T }";
        var program = ParserTestHost.Parse(code);
        var parameter = Assert.Single(ParametersOf(program.ImportStatements[0]));

        Assert.True(parameter.IsNullable);
        Assert.Equal(["IComparable", "ICloneable"], parameter.TypeNameConstraints);
        AssertPosition(parameter, 1, 12);
    }

    [Fact]
    public void Parse_Function_WhereClauseMergesInlineConstraints()
    {
        const string code =
            "func store<K: IComparable>(x:K) -> K where K: class & new() { return x }";
        var program = ParserTestHost.Parse(code);
        var parameter = Assert.Single(ParametersOf(program.ImportStatements[0]));

        Assert.Equal(
            [GenericConstraintKind.TypeName, GenericConstraintKind.Class, GenericConstraintKind.New],
            parameter.StructuredConstraints!.Select(c => c.Kind));
        Assert.Equal("IComparable", parameter.TypeNameConstraints.Single());
    }

    [Fact]
    public void Parse_Extension_WhereClauseMergesTargetTypeConstraints()
    {
        const string code =
            "extension Box<T: IComparable> where T: ICloneable { func get() -> T { return null } }";
        var program = ParserTestHost.Parse(code);
        var parameter = Assert.Single(ParametersOf(program[0]));

        Assert.Equal(["IComparable", "ICloneable"], parameter.TypeNameConstraints);
        AssertPosition(parameter, 1, 14);
    }

    #endregion

    #region 缺冒号

    [Fact]
    public void Parse_Class_WhereClauseMissingColon_ReportsColonExpectation()
    {
        const string code = "class C<T> where T IComparable { x:T }";
        AssertSyntaxError(code, "缺少冒号", 1, 19);
    }

    [Fact]
    public void Parse_Function_WhereClauseMissingColon_ReportsColonExpectation()
    {
        const string code = "func f<T>(x:T) -> T where T IComparable { return x }";
        AssertSyntaxError(code, "期望 ':'", 1, 28);
    }

    [Fact]
    public void Parse_Class_InlineConstraintMissingColon_ReportsClosingBracket()
    {
        const string code = "class C<T IComparable> { x:T }";
        AssertSyntaxError(code, "GreaterThan", 1, 10);
    }

    [Fact]
    public void Parse_Function_InlineConstraintMissingColon_ReportsClosingBracket()
    {
        const string code = "func f<T IComparable>(x:T) -> T { return x }";
        AssertSyntaxError(code, "GreaterThan", 1, 9);
    }

    [Fact]
    public void Parse_Interface_InlineConstraintMissingColon_ReportsClosingBracket()
    {
        const string code = "interface I<T IComparable> { func f(x:T) }";
        AssertSyntaxError(code, "GreaterThan", 1, 14);
    }

    #endregion

    #region 未知参数

    [Fact]
    public void Parse_Class_WhereClauseUnknownTypeParameter_ReportsName()
    {
        const string code = "class C<T> where U: IComparable { x:T }";
        AssertSyntaxError(code, "未定义的类型参数 'U'", 1, 18);
    }

    [Fact]
    public void Parse_Function_WhereClauseUnknownTypeParameter_ReportsName()
    {
        const string code = "func f<T>(x:T) -> T where U: IComparable { return x }";
        AssertSyntaxError(code, "未定义的类型参数 'U'", 1, 27);
    }

    [Fact]
    public void Parse_Class_WhereClauseWithoutGenericParameters_ReportsClassRule()
    {
        const string code = "class C where T: IComparable { x:int }";
        AssertSyntaxError(code, "where 子句只能用于泛型类", 1, 8);
    }

    [Fact]
    public void Parse_Function_WhereClauseWithoutGenericParameters_ReportsFunctionRule()
    {
        const string code = "func f() -> int where T: IComparable { return 1 }";
        AssertSyntaxError(code, "where 子句只能用于泛型函数", 1, 16);
    }

    #endregion

    #region 未闭合泛型参数列表

    [Fact]
    public void Parse_Class_UnterminatedGenericParameterList_ReportsEof()
    {
        const string code = "class Box<T,";
        AssertSyntaxError(code, "意外的文件结束符，期望 '>'", 1, 12);
    }

    [Fact]
    public void Parse_Function_UnterminatedGenericParameterList_ReportsEof()
    {
        const string code = "func f<T,";
        AssertSyntaxError(code, "意外的文件结束符，期望 '>'", 1, 9);
    }

    #endregion
}