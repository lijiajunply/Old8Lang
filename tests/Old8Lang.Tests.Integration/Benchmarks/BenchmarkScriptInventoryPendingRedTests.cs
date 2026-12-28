using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;
using Xunit.Abstractions;
using Parser = Old8Lang.LangParser.LangParser;

namespace Old8Lang.Tests.Integration.Benchmarks;

/// <summary>Future real RED: these assert parse success; they do not approve any known generator failure.</summary>
public class BenchmarkScriptInventoryPendingRedTests(ITestOutputHelper output)
{
    private static readonly Lazy<BenchmarkSourceModel> Source = new(() => BenchmarkSourceModel.LoadRepository(ResourceLocator.RepositoryRoot));
    private static readonly Lazy<RuntimeScriptValues> Values = new(() => new(Source.Value.EmitSourceAssembly(), null));

    [Theory]
    [InlineData("LegacyAdvancedPerformanceBenchmark", "GenerateComplexExpressionCode")]
    [InlineData("ParserCoreBenchmark", "GenerateExpressionIntensiveCode")]
    public void OriginalLogicalOperatorGenerators_MustParse(string type, string method)
    {
        var origin = Generate(type, method, []);
        AssertParses(origin);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(3000)]
    [InlineData(5000)]
    public void OriginalVarAssignmentGenerator_MustParse(int lines)
    {
        // The generated text is independent of the immutable same-name disk corpus.
        var origin = Generate("TestDataGenerator", "BuildTestScript", [lines, "2026-01-01 00:00:00"]);
        Assert.Equal(lines, origin.Text.Count(static value => value == '\n'));
        AssertParses(origin);
    }

    [Fact]
    public void IntentionalSyntaxError_MatchesExactRegisteredOracle()
    {
        var model = Source.Value;
        Assert.Equal([], model.CompilationErrors);
        Assert.Empty(ScriptRegistry.Repository.PendingSyntaxOracles);

        var method = Assert.Single(model.Nodes<MethodDeclarationSyntax>(), static member =>
            BenchmarkSourceModel.MemberName(member) == "ParserCoreBenchmark.ParseWithSyntaxErrors");
        var literal = Assert.Single(method.DescendantNodes().OfType<VariableDeclaratorSyntax>(), static value => value.Identifier.ValueText == "code")
            .Initializer!.Value as LiteralExpressionSyntax;
        Assert.IsType<LiteralExpressionSyntax>(literal);

        var text = literal!.Token.ValueText;
        var id = $"Old8Lang.Benchmarks/Benchmarks/Parser/ParserCoreBenchmark.cs::ParserCoreBenchmark.ParseWithSyntaxErrors#code@{BenchmarkSourceModel.Position(literal)}";
        var expected = Assert.Contains(id, ScriptRegistry.Repository.ExpectedSyntaxErrors);

        var (tokens, headers, _) = LangTokenizer.TokenizeWithDirectivesAndDocs(text);
        var error = Assert.Throws<SyntaxError>(() => new Parser(tokens, headers, text, fileName: null).ParseProgram());
        Assert.Equal(expected.TextHash, BenchmarkScriptParser.Hash(text));
        Assert.Equal(expected.ErrorCode, ((Old8Exception)error).ErrorCode);
        Assert.Equal(expected.Line, error.Position.Line);
        Assert.Equal(expected.Column, error.Position.Column);
        Assert.Equal(expected.Message, error.OriginalMessage);
        Assert.Equal([], BenchmarkScriptParser.FindFailures(
            [new ScriptOrigin(id, text, literal, true, [])],
            ScriptRegistry.Repository));
    }

    private static ScriptOrigin Generate(string type, string name, IReadOnlyList<object?> arguments)
    {
        var model = Source.Value;
        Assert.Equal([], model.CompilationErrors);
        var declaration = Assert.Single(model.Nodes<MethodDeclarationSyntax>(), method =>
            BenchmarkSourceModel.MemberName(method) == $"{type}.{name}");
        var symbol = (IMethodSymbol)model.DeclaredSymbolOf(declaration)!;
        Assert.Equal([], new PureMemberVerifier(model).Verify(symbol).Violations);
        var text = Values.Value.Generate(symbol, arguments, declaration);
        var id = $"{type}.{name}({string.Join(",", arguments)})@{BenchmarkSourceModel.Position(declaration)}";
        return new ScriptOrigin(id, text, declaration, false, []);
    }

    private void AssertParses(ScriptOrigin origin)
    {
        output.WriteLine($"original-input id={origin.Id} sha256={BenchmarkScriptParser.Hash(origin.Text)} lines={origin.LineCount}");
        var failures = BenchmarkScriptParser.FindFailures([origin], new ScriptRegistry());
        foreach (var failure in failures) output.WriteLine(failure);
        Assert.Equal([], failures);
    }
}
