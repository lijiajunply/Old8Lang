using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using LspSymbolKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.SymbolKind;
using ModelSymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.Tests.LanguageServer.Handlers.Visualization;

/// <summary>循环/记录不变量、old 语境、类型别名精化与 scope/comptime 高亮的 LSP 回归。</summary>
public class CandidateExtensionsLanguageServerTests
{
    private const int KeywordTokenType = 16;

    [Fact]
    public async Task SemanticTokens_HighlightsLoopRecordInvariantsOldAliasesScopeAndComptime()
    {
        const string code = """
            record User(age:int) {
                invariant { this.age >= 0 }
            }
            class Box {
                private value:int <- 0
                invariant { this.value >= 0 }
                public func bump(x:int):int
                    ensures { result == old(this.value) + x }
                {
                    while this.value < 1
                        invariant { this.value >= 0 }
                    {
                        this.value <- this.value + 1
                    }
                    return this.value
                }
            }
            type Age <- int where 0 <= value and value <= 150
            distinct OrderId <- int
            old <- 1
            x <- comptime 1 + 1
            async func scopeUse():int {
                async scope {
                    y <- 1
                }
                return 1
            }
            """;
        var lines = code.Replace("\r\n", "\n").Split('\n');
        var tokens = await GetSemanticTokensAsync(code, "file:///candidate_lsp_semantic.old8");

        Assert.True(IsKeywordAt(tokens, lines, 1, "invariant"));
        Assert.False(IsKeywordAt(tokens, lines, 1, "value"));
        Assert.True(IsKeywordAt(tokens, lines, 5, "invariant"));
        Assert.False(IsKeywordAt(tokens, lines, 5, "value"));
        Assert.True(IsKeywordAt(tokens, lines, 7, "old"));
        Assert.False(IsKeywordAt(tokens, lines, 19, "old"));
        Assert.True(IsKeywordAt(tokens, lines, 10, "invariant"));
        Assert.True(IsKeywordAt(tokens, lines, 17, "type"));
        Assert.True(IsKeywordAt(tokens, lines, 17, "value"));
        Assert.True(IsKeywordAt(tokens, lines, 18, "distinct"));
        Assert.True(IsKeywordAt(tokens, lines, 20, "comptime"));
        Assert.True(IsKeywordAt(tokens, lines, 22, "scope"));
    }

    [Fact]
    public async Task TypeAliasSymbols_HoverDocumentSymbolsAndCompletionUseTypeAliasKind()
    {
        const string code = """
            type Age <- int where 0 <= value and value <= 150
            distinct OrderId <- int
            func take(a:Age):int -> a
            """;
        const string uri = "file:///candidate_lsp_alias.old8";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uri, code);
        Assert.NotNull(document.SymbolTable);

        var age = document.SymbolTable!["Age"];
        Assert.Equal(ModelSymbolKind.TypeAlias, age.Kind);
        Assert.Equal(0, age.Location.Line);
        Assert.Equal(5, age.Location.Column);
        Assert.Equal(8, age.Location.EndColumn);
        Assert.StartsWith("type Age <- int", age.Type);

        var order = document.SymbolTable["OrderId"];
        Assert.Equal(ModelSymbolKind.TypeAlias, order.Kind);
        Assert.Equal(1, order.Location.Line);
        Assert.Equal(9, order.Location.Column);
        Assert.StartsWith("distinct OrderId <- int", order.Type);

        var hoverHandler = new HoverHandler(manager);
        var hover = await hoverHandler.Handle(new HoverParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(1, 9)
        }, CancellationToken.None);
        Assert.NotNull(hover);
        var markup = Assert.IsType<MarkupContent>(hover!.Contents.MarkupContent);
        Assert.Contains("distinct OrderId <- int", markup.Value);

        var symbolHandler = new DocumentSymbolHandler(manager);
        var symbols = await symbolHandler.Handle(new DocumentSymbolParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        }, CancellationToken.None);
        Assert.NotNull(symbols);
        var documentSymbols = symbols!.Select(item => item.DocumentSymbol!).ToList();
        Assert.Contains(documentSymbols, symbol =>
            symbol.Name == "Age" && symbol.Kind == LspSymbolKind.Struct);
        Assert.Contains(documentSymbols, symbol =>
            symbol.Name == "OrderId" && symbol.Kind == LspSymbolKind.Struct);

        var completionHandler = new CompletionHandler(manager);
        var completion = await completionHandler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(2, 17)
        }, CancellationToken.None);
        Assert.NotNull(completion);
        Assert.Contains(completion!, item => item.Label == "Age" &&
                                             item.Kind == CompletionItemKind.Class);
    }

    private static async Task<List<(int Line, int Start, int Length, int Type)>> GetSemanticTokensAsync(
        string code, string uri)
    {
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);
        var handler = new SemanticTokensHandler(manager);
        var result = await handler.Handle(new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        }, CancellationToken.None);
        Assert.NotNull(result);
        return Decode(result!.Data);
    }

    private static bool IsKeywordAt(
        List<(int Line, int Start, int Length, int Type)> tokens, string[] lines, int line, string text)
    {
        var start = lines[line].IndexOf(text, StringComparison.Ordinal);
        if (start < 0) return false;
        return tokens.Any(t =>
            t.Line == line && t.Start == start && t.Length == text.Length && t.Type == KeywordTokenType);
    }

    private static List<(int Line, int Start, int Length, int Type)> Decode(IEnumerable<int>? data)
    {
        List<(int Line, int Start, int Length, int Type)> result = [];
        if (data == null) return result;
        var values = data.ToArray();
        var line = 0;
        var start = 0;
        for (var i = 0; i + 4 < values.Length; i += 5)
        {
            var deltaLine = values[i];
            var deltaStart = values[i + 1];
            line += deltaLine;
            start = deltaLine == 0 ? start + deltaStart : deltaStart;
            result.Add((line, start, values[i + 2], values[i + 3]));
        }

        return result;
    }
}
