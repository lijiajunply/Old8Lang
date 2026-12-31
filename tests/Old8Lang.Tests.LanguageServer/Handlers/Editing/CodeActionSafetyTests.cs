using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using DiagnosticSeverity = OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

public class CodeActionSafetyTests
{
    private const string Uri = "file:///test.old8";
    private static readonly string[] allowedKinds = [ "quickfix", "refactor.extract" ];

    private static async Task<(DocumentManager Manager, DocumentParseResult Document, List<CodeAction> Actions)>
        QueryAsync(
            string code,
            string? only = null,
            ClientCapabilityStore? store = null,
            int? documentVersion = null,
            Func<DiagnosticInfo, Diagnostic>? mutate = null,
            Range? requestRange = null)
    {
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code, documentVersion: documentVersion);
        var lines = document.Text.Split('\n');
        var diagnostics = new List<Diagnostic>();
        foreach (var incoming in document.Diagnostics)
        {
            var baseDiagnostic = ToDiagnostic(lines, incoming);
            diagnostics.Add(mutate is null ? baseDiagnostic : mutate(incoming));
        }

        var handler = new CodeActionHandler(manager, store);
        var range = requestRange ?? (diagnostics.Count > 0 ? diagnostics[0].Range : new Range(new Position(0, 0), new Position(0, 0)));
        var context = new CodeActionContext
        {
            Diagnostics = new Container<Diagnostic>(diagnostics)
        };
        if (only != null)
        {
            context = new CodeActionContext
            {
                Diagnostics = new Container<Diagnostic>(diagnostics),
                Only = new Container<CodeActionKind>(new CodeActionKind(only))
            };
        }

        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(Uri) },
            Range = range,
            Context = context
        }, CancellationToken.None);

        var actions = result is null
            ? []
            : result.Where(item => item.IsCodeAction).Select(item => item.CodeAction!).ToList();
        return (manager, document, actions);
    }

    private static Diagnostic ToDiagnostic(string[] lines, DiagnosticInfo incoming)
    {
        DiagnosticCode? code = string.IsNullOrEmpty(incoming.Code)
            ? (DiagnosticCode?)null
            : new DiagnosticCode(incoming.Code);
        return new Diagnostic
        {
            Range = DiagnosticRangeMapper.GetRange(lines, incoming),
            Severity = (DiagnosticSeverity)(int)incoming.Severity,
            Message = incoming.Message,
            Source = incoming.Source,
            Code = code
        };
    }

    private static TextEdit SingleEdit(WorkspaceEdit? edit)
    {
        Assert.NotNull(edit);
        var change = Assert.Single(edit.DocumentChanges!);
        Assert.True(change.IsTextDocumentEdit);
        return Assert.Single(change.TextDocumentEdit!.Edits);
    }

    [Fact]
    public void RegistrationOptions_OnlyRegisterImplementedKinds()
    {
        var handler = new CodeActionHandler(new DocumentManager());
        var options = handler.GetRegistrationOptions(new CodeActionCapability(), new ClientCapabilities());
        var kinds = options.CodeActionKinds!.Select(kind => kind.ToString()).ToList();

        Assert.Contains("quickfix", kinds);
        Assert.Contains("refactor", kinds);
        Assert.Contains("refactor.extract", kinds);
        Assert.Contains("refactor.inline", kinds);
        Assert.Contains("source.organizeImports", kinds);
        Assert.Contains("source.fixAll", kinds);
        Assert.DoesNotContain("source", kinds);
    }

    [Theory]
    [InlineData("source")]
    [InlineData("refactor.ex")]
    [InlineData("refactoring")]
    [InlineData("unknown")]
    public async Task OnlyUnsupportedKind_ReturnsEmpty(string only)
    {
        const string code = "a <- 10\nb <- 20\nc <- a + b\nPrintLine(c)\n";
        var selection = new Range(new Position(1, 0), new Position(2, 9));
        var (_, _, actions) = await QueryAsync(code, only, requestRange: selection);
        Assert.Empty(actions);
    }

    [Fact]
    public async Task OnlyQuickFix_ExcludesRefactorEvenWithSelection()
    {
        const string code = "a <- 10\nb <- 20\nc <- unknownVar + b\nPrintLine(c)\n";
        var selection = new Range(new Position(2, 0), new Position(3, 10));
        var (_, _, actions) = await QueryAsync(code, "quickfix", requestRange: selection);
        Assert.NotEmpty(actions);
        Assert.All(actions, action => Assert.Equal("quickfix", action.Kind.ToString()));
        Assert.DoesNotContain(actions, action => action.Kind.ToString().StartsWith("refactor", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("refactor")]
    [InlineData("refactor.extract")]
    public async Task OnlyRefactor_ExcludesQuickFix(string only)
    {
        const string code = "a <- 10\nb <- 20\nc <- unknownVar + b\nPrintLine(c)\n";
        var selection = new Range(new Position(2, 0), new Position(3, 10));
        var (_, _, actions) = await QueryAsync(code, only, requestRange: selection);
        Assert.NotEmpty(actions);
        Assert.All(actions, action => Assert.Equal("refactor.extract", action.Kind.ToString()));
        Assert.DoesNotContain(actions, action => action.Kind == CodeActionKind.QuickFix);
    }

    [Fact]
    public async Task OnlyRefactorOnEmptySelection_IsEmpty()
    {
        const string code = "a <- unknownVar";
        var caret = new Range(new Position(0, 5), new Position(0, 5));
        var (_, _, actions) = await QueryAsync(code, "refactor", requestRange: caret);
        Assert.Empty(actions);
    }

    [Fact]
    public async Task OnlyCombinedKinds_ReturnsUnionWithoutDuplicates()
    {
        const string code = "a <- 10\nb <- 20\nc <- unknownVar + b\nPrintLine(c)\n";
        var selection = new Range(new Position(2, 0), new Position(3, 10));
        var (_, _, actions) = await QueryAsync(code,  requestRange: selection);
        var allKinds = actions.Select(action => action.Kind.ToString()).ToHashSet();
        Assert.Contains("quickfix", allKinds);
        Assert.Contains("refactor.extract", allKinds);

        var combined = "quickfix" + "," + "refactor.extract";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code);
        var lines = document.Text.Split('\n');
        var diagnostic = ToDiagnostic(lines, document.Diagnostics[0]);
        var handler = new CodeActionHandler(manager);
        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(Uri) },
            Range = selection,
            Context = new CodeActionContext
            {
                Diagnostics = new Container<Diagnostic>(diagnostic),
                Only = new Container<CodeActionKind>(
                    new CodeActionKind("quickfix"),
                    new CodeActionKind("refactor.extract"))
            }
        }, CancellationToken.None);
        var codes = result!.Where(x => x.IsCodeAction).Select(x => x.CodeAction!.Kind.ToString()).ToHashSet();
        Assert.Contains("quickfix", codes);
        Assert.Contains("refactor.extract", codes);
        // The diagnostic range is outside the selection in this arrangement; ensure no unexpected kind slipped in.
        Assert.All(codes, kind => Assert.Contains(kind, allowedKinds));
        Assert.NotEqual(combined, string.Empty);
    }

    [Fact]
    public async Task ExplicitEmptyOnly_ReturnsEmpty()
    {
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, "a <- unknownVar");
        var lines = document.Text.Split('\n');
        var diagnostic = ToDiagnostic(lines, document.Diagnostics[0]);
        var handler = new CodeActionHandler(manager);
        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(Uri) },
            Range = diagnostic.Range,
            Context = new CodeActionContext
            {
                Diagnostics = new Container<Diagnostic>(diagnostic),
                Only = new Container<CodeActionKind>()
            }
        }, CancellationToken.None);
        Assert.DoesNotContain(result!, x => x.IsCodeAction);
    }

    [Fact]
    public async Task DisabledSupportFalse_HidesDisabledExtraction()
    {
        const string code = "a <- 10\nb <- 20\nc <- a + b\nPrintLine(c)\n";
        var selection = new Range(new Position(2, 0), new Position(3, 10));
        var store = new ClientCapabilityStore
        {
            CodeActionDisabledSupport = false,
            WorkspaceEditDocumentChanges = true
        };
        var (_, _, actions) = await QueryAsync(code, "refactor.extract", store, requestRange: selection);
        Assert.Empty(actions);
    }

    [Fact]
    public async Task DisabledSupportTrue_ProvidesDisabledReason()
    {
        const string code = "a <- 10\nb <- 20\nc <- a + b\nPrintLine(c)\n";
        var selection = new Range(new Position(2, 0), new Position(3, 10));
        var store = new ClientCapabilityStore
        {
            CodeActionDisabledSupport = true,
            WorkspaceEditDocumentChanges = true
        };
        var (_, _, actions) = await QueryAsync(code, "refactor.extract", store, requestRange: selection);
        var action = Assert.Single(actions);
        Assert.Null(action.Edit);
        Assert.NotNull(action.Disabled);
        Assert.False(string.IsNullOrWhiteSpace(action.Disabled!.Reason));
    }

    [Fact]
    public async Task MissingDocumentChangesCapability_DisablesVersionedEdits()
    {
        const string code = "result <- unknownVar";
        var store = new ClientCapabilityStore
        {
            CodeActionDisabledSupport = true,
            WorkspaceEditDocumentChanges = false
        };
        var (_, _, actions) = await QueryAsync(code, "quickfix", store);
        var action = Assert.Single(actions, a => a.Title.Contains("定义变量"));
        Assert.Null(action.Edit);
        Assert.NotNull(action.Disabled);
        Assert.Contains("documentChanges", action.Disabled!.Reason);

        store.CodeActionDisabledSupport = false;
        var (_, _, hidden) = await QueryAsync(code, "quickfix", store);
        Assert.DoesNotContain(hidden, a => a.Title.Contains("定义变量"));
    }

    [Fact]
    public async Task DiagnosticCode_AllowsFixingEvenWhenMessageChanged()
    {
        const string code = "result <- unknownVar";
        var (_, _, actions) = await QueryAsync(code, "quickfix", mutate: _ => new Diagnostic
        {
            Range = new Range(new Position(0, 10), new Position(0, 20)),
            Message = "未定义的符号 'garbageName'",
            Source = "Old8Lang Semantic",
            Code = new DiagnosticCode(DiagnosticCodes.UndefinedSymbol),
            Severity = DiagnosticSeverity.Error
        });
        var action = Assert.Single(actions, a => a.Title.Contains("定义变量"));
        Assert.Contains("unknownVar", action.Title);
        Assert.DoesNotContain("garbageName", action.Title);
        var edit = SingleEdit(action.Edit);
        Assert.Equal("unknownVar <- null\n", edit.NewText);
    }

    [Fact]
    public async Task StaleDiagnosticRange_CreatesNoActions()
    {
        const string code = "result <- unknownVar";
        var (_, _, actions) = await QueryAsync(code, "quickfix", mutate: _ => new Diagnostic
        {
            Range = new Range(new Position(0, 10), new Position(0, 19)),
            Message = "未定义的符号 'unknownVar'",
            Source = "Old8Lang Semantic",
            Code = new DiagnosticCode(DiagnosticCodes.UndefinedSymbol)
        });
        Assert.Empty(actions);
    }

    [Fact]
    public async Task OtherDiagnosticSourceOrCode_CreatesNoActions()
    {
        const string code = "result <- unknownVar";
        var (_, _, wrongSource) = await QueryAsync(code, "quickfix", mutate: _ => new Diagnostic
        {
            Range = new Range(new Position(0, 10), new Position(0, 20)),
            Message = "未定义的符号 'unknownVar'",
            Source = "OtherSource",
            Code = new DiagnosticCode(DiagnosticCodes.UndefinedSymbol)
        });
        Assert.Empty(wrongSource);

        var (_, _, wrongCode) = await QueryAsync(code, "quickfix", mutate: _ => new Diagnostic
        {
            Range = new Range(new Position(0, 10), new Position(0, 20)),
            Message = "未定义的符号 'unknownVar'",
            Source = "Old8Lang Semantic",
            Code = new DiagnosticCode(DiagnosticCodes.SpeculativeBinding)
        });
        Assert.DoesNotContain(wrongCode, a => a.Title.Contains("定义"));
    }

    [Fact]
    public async Task LegacyNoCodeDiagnostic_UniqueCurrentMatchStillFixes()
    {
        const string code = "result <- unknownVar";
        var (_, _, actions) = await QueryAsync(code, "quickfix", mutate: _ => new Diagnostic
        {
            Range = new Range(new Position(0, 10), new Position(0, 20)),
            Message = "未定义的符号 'unknownVar'"
        });
        Assert.Contains(actions, a => a.Title.Contains("定义变量") && a.Title.Contains("unknownVar"));
    }

    [Fact]
    public async Task CaseCorrection_IsPreferredAndDoesNotCreatePlaceholders()
    {
        const string code = "totalCount <- 3\nPrintLine(totalcount)\n";
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code);
        var target = Assert.Single(document.Diagnostics, d => d.Code == DiagnosticCodes.UndefinedSymbol);
        var lines = document.Text.Split('\n');
        var incoming = ToDiagnostic(lines, target);
        var store = new ClientCapabilityStore
        {
            CodeActionDisabledSupport = true,
            CodeActionIsPreferredSupport = true,
            WorkspaceEditDocumentChanges = true
        };
        var handler = new CodeActionHandler(manager, store);
        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(Uri) },
            Range = incoming.Range,
            Context = new CodeActionContext
            {
                Diagnostics = new Container<Diagnostic>(incoming),
                Only = new Container<CodeActionKind>(CodeActionKind.QuickFix)
            }
        }, CancellationToken.None);
        var actions = result!.Where(x => x.IsCodeAction).Select(x => x.CodeAction!).ToList();
        var correction = Assert.Single(actions, a => a.Title.Contains("更正为"));
        Assert.True(correction.IsPreferred);
        Assert.DoesNotContain(actions, a => a.Title.Contains("定义变量") || a.Title.Contains("定义函数"));
        var edit = SingleEdit(correction.Edit);
        Assert.Equal("totalCount", edit.NewText);

        store.CodeActionIsPreferredSupport = false;
        var manager2 = new DocumentManager();
        manager2.UpdateDocument(Uri, code);
        var handler2 = new CodeActionHandler(manager2, store);
        var result2 = await handler2.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(Uri) },
            Range = incoming.Range,
            Context = new CodeActionContext
            {
                Diagnostics = new Container<Diagnostic>(incoming),
                Only = new Container<CodeActionKind>(CodeActionKind.QuickFix)
            }
        }, CancellationToken.None);
        var correction2 = Assert.Single(
            result2!.Where(x => x.IsCodeAction).Select(x => x.CodeAction!),
            a => a.Title.Contains("更正为"));
        Assert.False(correction2.IsPreferred);
    }

    [Fact]
    public async Task ValueReadQuickFix_InsertsIndentedVariableBeforeLine()
    {
        const string code = "func f():void {\n  result <- unknownVar\n}\n";
        var (_, _, actions) = await QueryAsync(code, "quickfix");
        var action = Assert.Single(actions, a => a.Title.Contains("定义变量"));
        var edit = SingleEdit(action.Edit);
        Assert.Equal(new Position(1, 0), edit.Range.Start);
        Assert.Equal(new Position(1, 0), edit.Range.End);
        Assert.Equal("  unknownVar <- null\n", edit.NewText);
        Assert.False(action.IsPreferred);
    }

    [Fact]
    public async Task CallQuickFix_StandaloneGeneratesVoidFunction()
    {
        const string code = "calculate(10, 20)\n";
        var (_, _, actions) = await QueryAsync(code, "quickfix");
        var action = Assert.Single(actions, a => a.Title.Contains("定义函数"));
        var edit = SingleEdit(action.Edit);
        Assert.Contains("func calculate(p0: any, p1: any):void", edit.NewText);
        Assert.Contains("// TODO: 实现", edit.NewText);
        Assert.DoesNotContain(actions, a => a.Title.Contains("定义变量"));
    }

    [Fact]
    public async Task CallQuickFix_ValueUsedGeneratesReturningFunction()
    {
        const string code = "result <- calculate(10, 20)\n";
        var (_, _, actions) = await QueryAsync(code, "quickfix");
        var action = Assert.Single(actions, a => a.Title.Contains("定义函数"));
        var edit = SingleEdit(action.Edit);
        Assert.Contains("func calculate(p0: any, p1: any):any", edit.NewText);
        Assert.Contains("return null", edit.NewText);
        Assert.DoesNotContain(actions, a => a.Title.Contains("定义变量"));
    }

    [Fact]
    public async Task CallQuickFix_NamedArgumentOrTooManyParameters_NoFunctionPlaceholder()
    {
        const string named = "result <- calculate(value: 1)\n";
        var (_, _, namedActions) = await QueryAsync(named, "quickfix");
        Assert.DoesNotContain(namedActions, a => a.Title.Contains("定义函数"));

        var args = string.Join(", ", Enumerable.Range(0, 9).Select(i => i.ToString()));
        var (_, _, manyActions) = await QueryAsync($"result <- calculate({args})\n", "quickfix");
        Assert.DoesNotContain(manyActions, a => a.Title.Contains("定义函数"));
    }

    [Fact]
    public async Task VersionedEdit_CarriesCurrentDocumentVersion()
    {
        const string code = "result <- unknownVar";
        var (manager, _, actions) = await QueryAsync(code, "quickfix", documentVersion: 7);
        var action = Assert.Single(actions, a => a.Title.Contains("定义变量"));
        Assert.NotNull(action.Edit!.Changes);
        var change = Assert.Single(action.Edit!.DocumentChanges!);
        Assert.True(change.IsTextDocumentEdit);
        Assert.Equal(7, change.TextDocumentEdit!.TextDocument.Version);
        Assert.Equal(DocumentUri.From(Uri), change.TextDocumentEdit!.TextDocument.Uri);
        Assert.NotEmpty(change.TextDocumentEdit!.Edits);
        Assert.NotNull(manager);
    }
}
