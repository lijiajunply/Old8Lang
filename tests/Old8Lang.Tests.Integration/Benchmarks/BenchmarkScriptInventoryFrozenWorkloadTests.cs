using Microsoft.CodeAnalysis.CSharp.Syntax;
using Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

namespace Old8Lang.Tests.Integration.Benchmarks;

/// <summary>Lock the five prepared bodies, including both pool loops, all payloads, LCS inputs and graph edges.</summary>
public class BenchmarkScriptInventoryFrozenWorkloadTests
{
    [Theory]
    [InlineData("Old8Lang.Benchmarks/Benchmarks/Parser/ParserMemoryUsageBenchmark.cs", "GarbageCollectionCode", "ff21901772d57339acd10ddccad0b88f735b40d8808b462f7b07c1657413f28c")]
    [InlineData("Old8Lang.Benchmarks/Benchmarks/Parser/ParserMemoryUsageBenchmark.cs", "MemoryLeakTestCode", "61e66d894cf63d26a5c1b6e0160f438db3cceffd647266880147723db411378e")]
    [InlineData("Old8Lang.Benchmarks/Benchmarks/Parser/ParserMemoryUsageBenchmark.cs", "FrequentAllocationCode", "178b2d64010134fa3a1872c5af66b8adc8cb6c9ea107250d6ec1402d6ab6adc9")]
    [InlineData("Old8Lang.Benchmarks/Benchmarks/Parser/ParserMemoryUsageBenchmark.cs", "poolingCode", "a1fc09bcb3ba43a895a8cd57a20832b750a36f6494f617f82ba3395ae6e03b1e")]
    [InlineData("Old8Lang.Benchmarks/Benchmarks/Parser/ParserLargeDataPerformanceBenchmark.cs", "ComplexAlgorithmsCode", "5013ed6553c434bd5ec355ca43f1a6acac6971fe2f16472f6ddf25d2bd8f5d5b")]
    public void FivePreparedScripts_RetainExactBody(string file, string name, string hash)
    {
        var model = BenchmarkSourceModel.Create([(file, File.ReadAllText(Path.Combine(ResourceLocator.RepositoryRoot, file)))]);
        var literals = model.Nodes<LiteralExpressionSyntax>().Where(literal => literal.Parent switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left.ToString() == name,
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent.Parent: FieldDeclarationSyntax } variable } =>
                variable.Identifier.ValueText == name && literal.Token.ValueText.Length > 0,
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax variable } => variable.Identifier.ValueText == name,
            _ => false
        });
        var text = Assert.Single(literals).Token.ValueText.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(hash, BenchmarkScriptParser.Hash(text));
    }
}
