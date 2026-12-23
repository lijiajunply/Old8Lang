using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Tests.Parser.Declarations;

/// <summary>
/// 构造方法识别边界、嵌套函数 return 与表达式体换行边界回归。
/// </summary>
public class ConstructorBoundaryTests
{
    [Fact]
    public void StaticInit_IsParsedAsRegularStaticMethod()
    {
        var program = ParserTestHost.Parse("class Local { static func init():int { return 7 } }");
        var classInit = program.ImportStatements.Concat(program.OtherStatements).OfType<ClassInit>().Single();
        var method = classInit.Body.ImportStatements.Concat(classInit.Body.OtherStatements).OfType<ClassFuncInitStatement>().Single();

        Assert.Equal("init", method.Id.IdName);
        Assert.True(method.Id.HasModifier(AccessModifierType.Static));
        Assert.Equal("int", method.Function.Id?.AssumptionType);
    }

    [Fact]
    public void LocalClassInstanceInit_WithReturnType_IsRejected()
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse("""
            func f() {
                class Inner { func init():int { return 1 } }
            }
            """));
        Assert.Contains("构造方法", error.Message);
        Assert.Equal(2, error.Position.Line);
    }

    [Fact]
    public void ConstructorNestedLambdaReturnExpression_IsAllowed()
    {
        var program = ParserTestHost.Parse("""
            class A {
                f
                func init() {
                    this.f <- (x:int):int -> { return x + 1 }
                }
            }
            """);
        var classInit = program.ImportStatements.Concat(program.OtherStatements).OfType<ClassInit>().Single();
        var init = classInit.Body.ImportStatements.Concat(classInit.Body.OtherStatements)
            .OfType<FuncInit>().Single(func => func.Syntax.Id?.IdName == "init");
        var assignment = init.Syntax.Body!.ImportStatements.Concat(init.Syntax.Body.OtherStatements)
            .OfType<SetStatement>().Single();
        Assert.IsType<LambdaExpression>(assignment.Value);
    }

    [Fact]
    public void ExpressionBody_NextLineStandaloneBlock_IsNotRejected()
    {
        var program = ParserTestHost.Parse("""
            func f():int -> 1
            { PrintLine(f().ToStr()) }
            """);
        var statements = program.ImportStatements.Concat(program.OtherStatements).ToList();
        var func = statements.OfType<FuncInit>().Single();
        Assert.True(func.Syntax.IsExpressionBody);
        var block = statements.OfType<BlockStatement>().Single();
        Assert.Single(block.OtherStatements);
    }

    [Fact]
    public void GuardedWildcardCase_IsAccepted()
    {
        var program = ParserTestHost.Parse("""
            r <- switch 5 { case _ if 5 > 3 -> "big" default -> "small" }
            """);
        var set = program.OtherStatements.OfType<SetStatement>().Single();
        var match = Assert.IsType<MatchExpression>(set.Value);
        Assert.True(match.Cases[0].IsWildcard);
        Assert.NotNull(match.Cases[0].GuardCondition);
    }
}
