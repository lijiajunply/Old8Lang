using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Services;

public class IfPatternLanguageSupportTests
{
    private const string TypePatternCode = """
        value <- "hello"
        if value is text:string and text.Length > 0 {
          PrintLine(text)
        } else {
          PrintLine("empty")
        }
        PrintLine("done")
        """;

    [Fact]
    public void TypeBinding_VisibleInSafeConditionAndBranchOnly()
    {
        var (root, _) = Build(IfPatternLanguageSupportTests.TypePatternCode);
        var lines = TypePatternCode.Split('\n');

        var conditionLine = 1;
        var conditionColumn = lines[conditionLine].IndexOf("text.Length", StringComparison.Ordinal) + 2;
        var conditionVisible = root.GetVisibleSymbols(conditionLine, conditionColumn);
        var conditionBinding = Assert.Single(conditionVisible, s => s.Name == "text");
        Assert.Equal("string", conditionBinding.Type);

        var bodyLine = 2;
        var bodyVisible = root.GetVisibleSymbols(bodyLine, lines[bodyLine].IndexOf("text", StringComparison.Ordinal) + 1);
        Assert.Contains(bodyVisible, s => s.Name == "text");

        var elseLine = 4;
        var elseVisible = root.GetVisibleSymbols(elseLine, 2);
        Assert.DoesNotContain(elseVisible, s => s.Name == "text");

        var afterLine = 6;
        var afterVisible = root.GetVisibleSymbols(afterLine, 2);
        Assert.DoesNotContain(afterVisible, s => s.Name == "text");
    }

    [Fact]
    public void TypeBinding_NoUndefinedDiagnostics()
    {
        var uri = "file:///if_pattern_type.old8";
        var manager = new DocumentManager();
        var doc = manager.UpdateDocument(uri, TypePatternCode);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Message.Contains("未定义的符号"));
    }

    [Fact]
    public async Task TypeBinding_DefinitionAndRenameWorkOnSafePath()
    {
        var uri = "file:///if_pattern_rename.old8";
        var manager = new DocumentManager();
        var doc = manager.UpdateDocument(uri, TypePatternCode);
        var lines = TypePatternCode.Split('\n');
        var bodyLine = 2;
        var bodyColumn = lines[bodyLine].IndexOf("text", StringComparison.Ordinal);

        var symbol = SymbolFinder.FindSymbolAtPosition(doc, bodyLine, bodyColumn);
        Assert.NotNull(symbol);
        Assert.Equal("text", symbol.Name);
        Assert.Equal("string", symbol.Type);
        Assert.Equal(1, symbol.Location.Line); // 0-based line of binding token in condition

        var handler = new RenameHandler(manager);
        var edit = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(bodyLine, bodyColumn),
            NewName = "label"
        }, CancellationToken.None);

        Assert.NotNull(edit);
        Assert.NotNull(edit.Changes);
        var changes = edit.Changes[new Uri(uri)].ToList();
        Assert.Equal(3, changes.Count);
        Assert.All(changes, change => Assert.Equal("label", change.NewText));
    }

    [Fact]
    public void StructuralBindings_VisibleInBranchAndAnalyzedWithoutUndefined()
    {
        const string code = """
            user <- {"name": "Ada", "age": 21}
            if user is {name: n, age: a} and a >= 18 {
              PrintLine(n)
            }
            """;
        var (root, doc) = Build(code, "file:///if_pattern_structural.old8");
        var lines = code.Split('\n');
        var bodyLine = 2;
        var bodyVisible = root.GetVisibleSymbols(bodyLine, 4);
        Assert.Contains(bodyVisible, s => s.Name == "n");
        Assert.Contains(bodyVisible, s => s.Name == "a");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Message.Contains("未定义的符号"));
    }

    private static (SymbolScope Root, DocumentParseResult Document) Build(string code, string uri = "if_pattern.old8")
    {
        var tokens = LangTokenizer.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code, uri);
        var ast = parser.ParseProgram();
        var builder = new SymbolTableBuilder(uri, tokens);
        var table = builder.Build(ast);
        var doc = new DocumentParseResult
        {
            Uri = uri,
            Text = code,
            Tokens = tokens,
            Ast = ast,
            SymbolTable = table,
            RootScope = builder.RootScope,
            Diagnostics = []
        };
        var analyzer = new SemanticAnalyzer(doc);
        doc.Diagnostics.AddRange(analyzer.Analyze());
        return (builder.RootScope!, doc);
    }
}
