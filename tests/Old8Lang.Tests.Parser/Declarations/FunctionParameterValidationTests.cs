using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Declarations;

/// <summary>
/// 函数形参列表在解析期的统一校验：重复形参名与 params 参数规则。
/// 三种执行模式共用同一解析器，因此错误统一在解析期以 <see cref="SyntaxError"/> 抛出。
/// </summary>
public class FunctionParameterValidationTests
{
    private static Old8Lang.LangParser.LangParser CreateParser(string code)
    {
        return new Old8Lang.LangParser.LangParser(ParserTestHost.Tokenize(code), code);
    }

    [Fact]
    public void DuplicateParameterName_IsRejectedAtParseTime()
    {
        const string code = """
            func bad(a:int, a:int) -> int {
                return a
            }
            """;

        var error = Assert.ThrowsAny<SyntaxError>(() => CreateParser(code).ParseProgram());
        Assert.Contains("'a'", error.Message);
        Assert.Contains("重复", error.Message);
    }

    [Fact]
    public void DuplicateParameterName_InAsyncFunction_IsRejectedAtParseTime()
    {
        const string code = """
            async func bad(item:int, item:string) -> void {
                return
            }
            """;

        var error = Assert.ThrowsAny<SyntaxError>(() => CreateParser(code).ParseProgram());
        Assert.Contains("'item'", error.Message);
        Assert.Contains("重复", error.Message);
    }

    [Fact]
    public void ParamsParameter_NotLast_IsRejectedAtParseTime()
    {
        const string code = """
            func bad(params xs:array<int>, y:int) -> void {
                return
            }
            """;

        var error = Assert.ThrowsAny<SyntaxError>(() => CreateParser(code).ParseProgram());
        Assert.Contains("params", error.Message);
        Assert.Contains("最后一个参数", error.Message);
    }

    [Fact]
    public void ParamsParameter_NonArrayType_IsRejectedAtParseTime()
    {
        const string code = """
            func bad(params xs:int) -> void {
                return
            }
            """;

        var error = Assert.ThrowsAny<SyntaxError>(() => CreateParser(code).ParseProgram());
        Assert.Contains("params", error.Message);
        Assert.Contains("数组类型", error.Message);
    }
}
