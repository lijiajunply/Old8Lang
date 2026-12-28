using Old8Lang.Compiler.Roslyn.Transpilation;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Backends.Compiler.Roslyn;

public class VariableSlotPlannerTests
{
    [Theory]
    [InlineData("3 % 2", "int")]
    [InlineData("3.5 % 2", "object?")]
    [InlineData("3 * 2.5", "double")]
    [InlineData("3 / 2", "int")]
    [InlineData("\"a\" + \"b\"", "string")]
    [InlineData("3 < 2.5", "bool")]
    public void TopLevelSlot_UsesLoweredScalarType(string expression, string expected)
    {
        var source = $"value <- {expression}";
        var parser = new LangParser.LangParser(LangTokenizer.Tokenize(source), source);
        var plan = VariableSlotPlanner.Plan(parser.ParseProgram());
        Assert.Equal(expected, plan.TopLevel["value"].CSharpType);
    }
}
