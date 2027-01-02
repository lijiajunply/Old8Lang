namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Integration;

/// <summary>
/// 模块原生方法在解释器/VM/IL 下的调用回归：嵌套调用、列表/字典/ Lambda 实参与命名参数跳过前序可选参数。
/// </summary>
public class NativeInvocationCrossModeTests
{
    [Fact]
    public void ModuleNativeCalls_NestedCollectionsLambdaAndNamedOptionalArguments()
    {
        const string code = """
            import "Scope"
            import "Csv"
            import "TemplateEngine"

            items <- [1, 2].Map((x) -> Csv.ParseCsvLine(x.ToStr() + ";ok", delimiter: ';')[1])
            PrintLine("x".Let((s) -> s + "y"))
            PrintLine(items[0] + "," + items[1])
            PrintLine(Csv.ParseCsvLine("a,:b,c:", quoteChar: ':')[1])
            PrintLine(Csv.ParseCsvContent("a;b\n1;2", hasHeader: false, delimiter: ';')[1][1])
            PrintLine(TemplateEngine.RenderHtml("{{name}}", {"name": "Ada"}))
            """;

        Assert.Equal("xy\nok,ok\nb,c\n2\nAda\n", MigratedConformanceBridge.VerifyAllModesAgree(code));
    }
}
