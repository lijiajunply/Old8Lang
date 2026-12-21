using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Handlers.Visualization;

public class ContextualKeywordLanguageServerTests
{
    private const int KeywordTokenType = 16;

    [Fact]
    public async Task Completion_ListsReservedKeywordsAndFiltersContextualWordsByCursorContext()
    {
        var items = await CompleteAtAsync("x <- <CURSOR>");

        var keywords = KeywordLabels(items);
        var contextual = ContextualLabels(items);

        Assert.Contains("record", keywords);
        Assert.Contains("required", keywords);
        Assert.DoesNotContain("record", contextual);
        Assert.DoesNotContain("required", contextual);
        Assert.DoesNotContain("function", contextual);
        Assert.DoesNotContain("function", keywords);

        Assert.Contains("nameof", contextual);
        Assert.Contains("dsl", contextual);
        Assert.DoesNotContain("get", contextual);
        Assert.DoesNotContain("set", contextual);
        Assert.DoesNotContain("init", contextual);
        Assert.DoesNotContain("cdecl", contextual);
        Assert.DoesNotContain("stdcall", contextual);
        Assert.DoesNotContain("winapi", contextual);
    }

    [Fact]
    public async Task Completion_FiltersContextualWordsPerSyntaxContext()
    {
        var classBody = ContextualLabels(await CompleteAtAsync("""
            class C {
                <CURSOR>
            }
            """));
        Assert.Empty(classBody);

        var propertyBody = ContextualLabels(await CompleteAtAsync("""
            class C {
                public x:int { <CURSOR> }
            }
            """));
        Assert.Equal(new HashSet<string> { "get", "set", "init" }, propertyBody);

        var afterAccessor = ContextualLabels(await CompleteAtAsync("""
            class C {
                public x:int { get; <CURSOR> }
            }
            """));
        Assert.Equal(new HashSet<string> { "get", "set", "init" }, afterAccessor);

        var fieldInitializer = ContextualLabels(await CompleteAtAsync("""
            class C {
                public x:int <- <CURSOR>
            }
            """));
        Assert.Equal(new HashSet<string> { "nameof", "dsl" }, fieldInitializer);

        var recordDefault = ContextualLabels(await CompleteAtAsync("record R(x:int <- <CURSOR>) {}"));
        Assert.Equal(new HashSet<string> { "nameof", "dsl" }, recordDefault);

        var accessorExpression = ContextualLabels(await CompleteAtAsync("""
            class C {
                public x:int {
                    get => <CURSOR>
                }
            }
            """));
        Assert.Equal(new HashSet<string> { "nameof", "dsl" }, accessorExpression);

        var accessorBlock = ContextualLabels(await CompleteAtAsync("""
            class C {
                public x:int {
                    get { <CURSOR> }
                }
            }
            """));
        Assert.Equal(new HashSet<string> { "nameof", "dsl" }, accessorBlock);

        var externConvention = ContextualLabels(await CompleteAtAsync("extern \"lib\" <CURSOR>"));
        Assert.Equal(new HashSet<string> { "cdecl", "stdcall", "winapi" }, externConvention);

        var externBlock = ContextualLabels(await CompleteAtAsync("""
            extern "lib" {
                <CURSOR>
            }
            """));
        Assert.Equal(new HashSet<string> { "cdecl", "stdcall", "winapi" }, externBlock);

        var externSignature = ContextualLabels(await CompleteAtAsync("extern \"lib\" func <CURSOR>"));
        Assert.Empty(externSignature);
    }

    [Fact]
    public async Task Completion_KeepsSameNameVariableAndMemberCompletions()
    {
        var variableItems = await CompleteAtAsync("""
            init <- 1
            func useIt() -> int {
                return ini<CURSOR>
            }
            """);
        Assert.Contains(variableItems, item =>
            item.Label == "init" && item.Detail != "Old8Lang 上下文关键字");

        var memberItems = await CompleteAtAsync("""
            class C {
                public get:int <- 1
                public func useIt() -> int {
                    return this.<CURSOR>
                }
            }
            """);
        Assert.Contains(memberItems, item =>
            item.Label == "get" && item.Detail != "Old8Lang 上下文关键字");
    }

    private static HashSet<string> KeywordLabels(IEnumerable<CompletionItem> items) =>
        items.Where(item => item.Detail == "Old8Lang 关键字")
            .Select(item => item.Label)
            .ToHashSet();

    private static HashSet<string> ContextualLabels(IEnumerable<CompletionItem> items) =>
        items.Where(item => item.Detail == "Old8Lang 上下文关键字")
            .Select(item => item.Label)
            .ToHashSet();

    private static async Task<CompletionList> CompleteAtAsync(string sourceWithMarker)
    {
        const string marker = "<CURSOR>";
        var index = sourceWithMarker.IndexOf(marker, StringComparison.Ordinal);
        Assert.Equal(true, index >= 0);
        var source = sourceWithMarker.Remove(index, marker.Length);
        var before = source[..Math.Min(index, source.Length)];
        var line = before.Count(c => c == '\n');
        var lastNewline = before.LastIndexOf('\n');
        var character = lastNewline < 0 ? before.Length : before.Length - lastNewline - 1;

        var uri = $"file:///contextual_{Guid.NewGuid():N}.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, source);
        var handler = new CompletionHandler(manager);
        return await handler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(line, character)
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SemanticTokens_ClassifiesReservedKeywords_AndContextualWords()
    {
        const string code = """
            record User(id:int) {}
            class C {
                public required name:string
                public x:int { get; init; }
                public func init() { this.x <- 1 }
            }
            init <- 7
            PrintLine(init.ToStr())
            """;
        var uri = "file:///contextual_semantic.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);
        var handler = new SemanticTokensHandler(manager);
        var result = await handler.Handle(new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) }
        }, CancellationToken.None);

        Assert.NotNull(result); Assert.NotSame(null, result);
        var tokens = Decode(result.Data);

        Assert.Contains(tokens, t => t is { Line: 0, Start: 0, Length: 6, Type: KeywordTokenType });
        Assert.Contains(tokens, t => t is { Line: 2, Start: 11, Length: 8, Type: KeywordTokenType });
        Assert.Contains(tokens, t => t is { Line: 3, Start: 19, Length: 3, Type: KeywordTokenType });
        Assert.Contains(tokens, t => t is { Line: 3, Start: 24, Length: 4, Type: KeywordTokenType });
        Assert.DoesNotContain(tokens,
            t => t is { Line: 7, Start: 0, Length: 4 } && t.Type == KeywordTokenType);
    }

    [Fact]
    public async Task SemanticTokens_MultilineAccessorsAndScopedNameofUseSyntaxContext()
    {
        const string code = """
            class C {
                public _v:int <- 1
                public value:int {
                    get => this._v
                    set { this._v <- value }
                }
                public func nameof(x:int):int -> x + 1
                public func callIt() -> int { return this.nameof(4) }
            }
            v <- 9
            n <- nameof(v)
            extern "msvcrt.dll" cdecl func printf(format:string) -> int
            extern "kernel32.dll" stdcall {
                cdecl func GetCurrentThreadId() -> int as GetTid
            }
            """;
        var tokens = await GetSemanticTokensAsync(code, "file:///contextual_syntax.old8");
        var lines = code.Replace("\r\n", "\n").Split('\n');

        Assert.Equal(true, IsKeywordAt(tokens, lines, 3, "get"));
        Assert.Equal(true, IsKeywordAt(tokens, lines, 4, "set"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 6, "nameof"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 7, "nameof"));
        Assert.Equal(true, IsKeywordAt(tokens, lines, 10, "nameof"));
        Assert.Equal(true, IsKeywordAt(tokens, lines, 11, "cdecl"));
        Assert.Equal(true, IsKeywordAt(tokens, lines, 12, "stdcall"));
        Assert.Equal(true, IsKeywordAt(tokens, lines, 13, "cdecl"));
    }

    [Fact]
    public async Task SemanticTokens_BlockStartOrdinaryNamesAndCallingConventionBindingsAreNotKeywords()
    {
        const string code = """
            func f() {
                {
                    init;
                }
                {
                    get;
                }
                cdecl
                stdcall
                winapi
            }
            init <- 1
            get <- 2
            cdecl <- 3
            stdcall <- 4
            winapi <- 5
            PrintLine((init + get + cdecl + stdcall + winapi).ToStr())
            """;
        var tokens = await GetSemanticTokensAsync(code, "file:///contextual_non_keywords.old8");
        var lines = code.Replace("\r\n", "\n").Split('\n');

        Assert.Equal(false, IsKeywordAt(tokens, lines, 2, "init"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 5, "get"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 7, "cdecl"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 8, "stdcall"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 9, "winapi"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 11, "init"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 12, "get"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 13, "cdecl"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 14, "stdcall"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 15, "winapi"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 16, "init"));
    }

    [Fact]
    public async Task Rename_AllowsContextualWordAsNewName_ForOrdinaryBinding()
    {
        const string code = """
            foo <- 1
            PrintLine(foo.ToStr())
            """;
        var uri = "file:///contextual_rename.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);
        var handler = new RenameHandler(manager);
        var result = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0),
            NewName = "init"
        }, CancellationToken.None);

        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.NotNull(result.Changes); Assert.NotSame(null, result.Changes);
        Assert.Equal(true, result.Changes.ContainsKey(new Uri(uri)));
        Assert.NotEmpty(result.Changes[new Uri(uri)]);
    }

    [Theory]
    [InlineData("record")]
    [InlineData("required")]
    public async Task Rename_RejectsReservedKeywordAsNewName(string newName)
    {
        const string code = """
            foo <- 1
            PrintLine(foo.ToStr())
            """;
        var uri = "file:///reserved_rename.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);
        var handler = new RenameHandler(manager);
        var result = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0),
            NewName = newName
        }, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task Completion_UnionContextualKeywordOnlyAtStatementStart()
    {
        var top = ContextualLabels(await CompleteAtAsync("<CURSOR>"));
        Assert.Contains("union", top);

        var afterDeclaration = ContextualLabels(await CompleteAtAsync("""
            union State { Idle }
            <CURSOR>
            """));
        Assert.Contains("union", afterDeclaration);

        var expressionPosition = ContextualLabels(await CompleteAtAsync("x <- <CURSOR>"));
        Assert.DoesNotContain("union", expressionPosition);

        var classBody = ContextualLabels(await CompleteAtAsync("""
            class C {
                <CURSOR>
            }
            """));
        Assert.DoesNotContain("union", classBody);

        var unionBody = ContextualLabels(await CompleteAtAsync("""
            union State {
                <CURSOR>
            }
            """));
        Assert.DoesNotContain("union", unionBody);
    }

    [Fact]
    public async Task SemanticTokens_UnionKeywordOnlyAtDeclaration()
    {
        const string code = """
            union State {
                Idle
                Done(value:string)
            }
            func show(s:State) -> string {
                return switch s {
                    case State.Idle -> "idle"
                    case State.Done(v) -> v
                }
            }
            union <- 1
            PrintLine(union.ToStr())
            """;
        var tokens = await GetSemanticTokensAsync(code, "file:///union_semantic.old8");
        var lines = code.Replace("\r\n", "\n").Split('\n');

        Assert.Equal(true, IsKeywordAt(tokens, lines, 0, "union"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 10, "union"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 11, "union"));
    }

    [Fact]
    public async Task SemanticTokens_ContractClausesAndResultUseContextualIdentity()
    {
        const string code = """
            func floorAt(x:int, lower:int):int
                requires { lower >= 0 }
                ensures { result >= lower && result >= x }
            {
                result <- x
                return result
            }
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
            }
            requires <- 1
            ensures <- 2
            invariant <- 3
            result <- 4
            PrintLine((requires + ensures + invariant + result).ToStr())
            """;
        var tokens = await GetSemanticTokensAsync(code, "file:///contract_semantic.old8");
        var lines = code.Replace("\r\n", "\n").Split('\n');

        Assert.Equal(true, IsKeywordAt(tokens, lines, 1, "requires"));
        Assert.Equal(true, IsKeywordAt(tokens, lines, 2, "ensures"));
        Assert.Equal(true, IsKeywordAt(tokens, lines, 2, "result"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 4, "result"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 5, "result"));
        Assert.Equal(true, IsKeywordAt(tokens, lines, 9, "invariant"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 11, "requires"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 12, "ensures"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 13, "invariant"));
        Assert.Equal(false, IsKeywordAt(tokens, lines, 14, "result"));
    }

    [Fact]
    public async Task Completion_UnionTypeMemberListsTags()
    {
        var items = await CompleteAtAsync("""
            union State {
                Idle
                Done(value:string)
            }
            x <- State.<CURSOR>
            """);
        Assert.Contains(items, item => item.Label == "Idle");
        Assert.Contains(items, item => item.Label == "Done");
    }

    [Fact]
    public async Task Rename_UnionDeclarationCoversConstructorPatternAndTypePositions()
    {
        const string code = """
            union LoadState {
                Idle
                Done(value:string)
            }
            func show(s:LoadState) -> string {
                return switch s {
                    case LoadState.Idle -> "idle"
                    case LoadState.Done(v) -> v
                }
            }
            a <- LoadState.Done("x")
            PrintLine(show(a))
            """;
        var uri = "file:///union_rename.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, code);
        var handler = new RenameHandler(manager);
        var result = await handler.Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 6),
            NewName = "LoadResult"
        }, CancellationToken.None);

        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.NotNull(result.Changes); Assert.NotSame(null, result.Changes);
        Assert.Equal(true, result.Changes.ContainsKey(new Uri(uri)));
        var edits = result.Changes[new Uri(uri)].ToList();
        Assert.Equal(true, edits.Count >= 5);
        Assert.All(edits, edit => Assert.Equal("LoadResult", edit.NewText));
        var positions = edits.Select(e => (e.Range.Start.Line, e.Range.Start.Character)).ToHashSet();
        Assert.Contains((0, 6), positions);
        Assert.Contains((4, 12), positions);
        Assert.Contains((6, 13), positions);
        Assert.Contains((7, 13), positions);
        Assert.Contains((10, 5), positions);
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
        Assert.NotNull(result); Assert.NotSame(null, result);
        return Decode(result.Data);
    }

    private static bool IsKeywordAt(
        List<(int Line, int Start, int Length, int Type)> tokens, string[] lines, int line, string text)
    {
        var start = lines[line].IndexOf(text, StringComparison.Ordinal);
        Assert.Equal(true, start >= 0);
        return tokens.Any(t =>
            t.Line == line && t.Start == start && t.Length == text.Length && t.Type == KeywordTokenType);
    }

    private static List<(int Line, int Start, int Length, int Type)> Decode(IEnumerable<int>? data)
    {
        var result = new List<(int Line, int Start, int Length, int Type)>();
        if (data == null)
        {
            return result;
        }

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
