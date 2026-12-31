using System.Collections.Immutable;
using Old8Lang.Analyzers;

namespace Old8Lang.Tests.Integration.Architecture;

public class ParserStringDispatchAnalyzerTests
{
    private const string Id = ParserStringDispatchAnalyzer.DiagnosticId;
    private const string ParserPath = "/repo/Old8Lang.Syntax/LangParser/Parsers/TestParser.cs";

    private static string WrapParserBody(string body) =>
        $$"""
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using Old8Lang.LangParser;

        @NS@ Old8Lang.LangParser
        {
            public class LangToken
            {
                public string Value { get; set; } = "";
                public int Type { get; set; }
            }
        }

        @NS@ TestParser
        {
            public class Parser
            {
                private const string KeywordConst = "func";
                private LangToken CurrentToken = new LangToken();

                private bool Flag() => true;
                private LangToken? PeekToken() => CurrentToken;
                private Exception CreateSyntaxError(string message) => new Exception(message);

                private void Run()
                {
                    {{body}}
                }
            }
        }
        """.Replace("@NS@", "namespace");

    private static async Task<ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> AnalyzeAsync(
        string body,
        string assemblyName = "Old8Lang.Syntax",
        string filePath = ParserPath)
    {
        var diagnostics = await AnalyzerTestHarness.AnalyzeAsync(
            WrapParserBody(body),
            new ParserStringDispatchAnalyzer(),
            assemblyName,
            filePath);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "AD0001");
        return diagnostics;
    }

    [Theory]
    [InlineData("if (CurrentToken.Value == \"func\") { Console.WriteLine(1); }")]
    [InlineData("if (CurrentToken.Value != \"func\") { Console.WriteLine(1); }")]
    [InlineData("var b = \"func\" == CurrentToken.Value;")]
    [InlineData("var b = CurrentToken.Value == KeywordConst;")]
    [InlineData("var b = string.Equals(CurrentToken.Value, \"func\");")]
    [InlineData("var b = string.Equals(CurrentToken.Value, \"func\", StringComparison.Ordinal);")]
    [InlineData("var b = \"func\".Equals(CurrentToken.Value);")]
    [InlineData("var b = CurrentToken.Value.Equals(\"func\");")]
    [InlineData("var b = CurrentToken.Value is \"func\";")]
    [InlineData("var b = CurrentToken.Value is \"func\" or \"class\";")]
    [InlineData("var b = CurrentToken.Value is not \"func\";")]
    [InlineData("switch (CurrentToken.Value) { case \"func\": Console.WriteLine(1); break; }")]
    [InlineData("switch (CurrentToken.Value) { case \"func\" when Flag(): Console.WriteLine(1); break; default: break; }")]
    [InlineData("var x = CurrentToken.Value switch { \"func\" => 1, _ => 0 };")]
    [InlineData("var b = new[] { \"func\", \"class\" }.Contains(CurrentToken.Value);")]
    [InlineData("var b = new[] { \"func\", \"class\" }.Contains(CurrentToken.Value, StringComparer.Ordinal);")]
    [InlineData("var b = new List<string> { \"func\" }.Contains(CurrentToken.Value);")]
    [InlineData("var b = Enumerable.Contains(new[] { \"func\" }, CurrentToken.Value);")]
    [InlineData("var b = Enumerable.Contains(new[] { \"func\" }, CurrentToken.Value, StringComparer.Ordinal);")]
    [InlineData("var b = PeekToken()?.Value == \"func\";")]
    [InlineData("if (PeekToken()?.Value == \"func\") { Console.WriteLine(1); }")]
    [InlineData("var b = PeekToken()?.Value is \"func\";")]
    public async Task ParserStringComparison_ReportsDiagnostic(string body)
    {
        var diagnostics = await AnalyzeAsync(body);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == Id);
    }

    [Fact]
    public async Task CollectionExpressionContains_ReportsDiagnostic()
    {
        var source = """
            using System;
            using System.Linq;
            @NS@ Old8Lang.LangParser { public class LangToken { public string Value { get; set; } = ""; } }
            @NS@ TestParser
            {
                public class Parser
                {
                    private Old8Lang.LangParser.LangToken CurrentToken = new();
                    private void Run()
                    {
                        var b = ((string[])["func"]).Contains(CurrentToken.Value);
                        var c = Enumerable.Contains(new[] { "func" }, CurrentToken.Value);
                    }
                }
            }
            """.Replace("@NS@", "namespace");
        var diagnostics = await AnalyzerTestHarness.AnalyzeAsync(source, new ParserStringDispatchAnalyzer());
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "AD0001");
        Assert.Equal(2, diagnostics.Count(diagnostic => diagnostic.Id == Id));
    }

    [Theory]
    [InlineData("if (CurrentToken.Value == \"_\") { Console.WriteLine(1); }")]
    [InlineData("if (CurrentToken.Value == \"func\") { throw CreateSyntaxError(\"bad\"); }")]
    [InlineData("if (CurrentToken.Value == \"func\") throw CreateSyntaxError(\"bad\");")]
    [InlineData("if (CurrentToken.Value == \"func\" && Flag()) { throw CreateSyntaxError(\"bad\"); }")]
    [InlineData("if (CurrentToken.Value is \"func\" or \"class\") { throw CreateSyntaxError(\"bad\"); }")]
    [InlineData("switch (CurrentToken.Value) { case \"func\": throw CreateSyntaxError(\"bad\"); case \"_\": Console.WriteLine(1); break; }")]
    [InlineData("var x = CurrentToken.Value switch { \"func\" => throw CreateSyntaxError(\"bad\"), _ => 0 };")]
    [InlineData("throw CreateSyntaxError(CurrentToken.Value == \"func\" ? \"a\" : \"b\");")]
    [InlineData("var kw = \"func\"; var b = CurrentToken.Value == kw;")]
    [InlineData("var s = \"x\"; var b = s == \"func\";")]
    [InlineData("var b = CurrentToken.Type == 1;")]
    [InlineData("var b = CurrentToken.Value == \"_\";")]
    [InlineData("if (new[] { \"&&\", \"||\" }.Contains(CurrentToken.Value)) { throw CreateSyntaxError(\"bad\"); }")]
    [InlineData("if (new[] { \"func\" }.Contains(CurrentToken.Value, StringComparer.Ordinal)) { throw CreateSyntaxError(\"bad\"); }")]
    [InlineData("var b = new[] { \"_\" }.Contains(CurrentToken.Value);")]
    [InlineData("var b = Enumerable.Contains(new[] { \"_\" }, CurrentToken.Value, StringComparer.Ordinal);")]
    [InlineData("if (PeekToken()?.Value == \"func\") { throw CreateSyntaxError(\"bad\"); }")]
    [InlineData("var b = PeekToken()?.Value == \"_\";")]
    public async Task AllowedOrRuntimeComparison_DoesNotReport(string body)
    {
        var diagnostics = await AnalyzeAsync(body);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == Id);
    }

    [Fact]
    public async Task OutOfScopePathOrAssembly_DoesNotReport()
    {
        const string body = "if (CurrentToken.Value == \"func\") { Console.WriteLine(1); }";

        var otherPath = await AnalyzeAsync(body, filePath: "/repo/Old8Lang.Syntax/LangParser/Other.cs");
        Assert.DoesNotContain(otherPath, diagnostic => diagnostic.Id == Id);

        var generatedPath = await AnalyzeAsync(body, filePath: "/repo/Old8Lang.Syntax/LangParser/Parsers/Generated/Test.generated.cs");
        Assert.DoesNotContain(generatedPath, diagnostic => diagnostic.Id == Id);

        var otherAssembly = await AnalyzeAsync(body, assemblyName: "Old8Lang.Runtime");
        Assert.DoesNotContain(otherAssembly, diagnostic => diagnostic.Id == Id);
    }
}
