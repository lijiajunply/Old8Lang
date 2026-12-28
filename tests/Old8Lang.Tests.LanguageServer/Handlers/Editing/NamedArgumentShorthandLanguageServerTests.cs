using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Semantic;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

public class NamedArgumentShorthandLanguageServerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "old8-shorthand-" + Guid.NewGuid().ToString("N"));

    public NamedArgumentShorthandLanguageServerTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, text);
        return DocumentUri.FromFileSystemPath(path).ToString();
    }

    private static string Apply(string source, IEnumerable<TextEdit> edits)
    {
        var lines = source.Split('\n');
        int Offset(Position position) => lines.Take(position.Line).Sum(line => line.Length + 1) + position.Character;
        foreach (var edit in edits.OrderByDescending(edit => Offset(edit.Range.Start)))
        {
            var start = Offset(edit.Range.Start);
            var end = Offset(edit.Range.End);
            source = source[..start] + edit.NewText + source[end..];
        }
        return source;
    }

    [Theory]
    [InlineData(false, "label(name: userName)")]
    [InlineData(true, "label(title: name)")]
    public async Task RenameOneEnd_ExpandsOnlyThatBinding(bool parameter, string expectedCall)
    {
        const string source = """
            func label(name:string):string { return name }
            name <- "Ada"
            result <- label(name:)
            """;
        Write("o8package.json", """{"projectName":"shorthand"}""");
        var uri = Write("main.old8", source);
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var result = await new RenameHandler(manager, index).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Position = parameter ? new Position(0, 11) : new Position(1, 0),
            NewName = parameter ? "title" : "userName"
        }, CancellationToken.None);
        Assert.NotNull(result);
        Assert.NotNull(result.Changes);
        var rewritten = Apply(source, result.Changes[DocumentUri.From(uri)]);
        Assert.Contains(expectedCall, rewritten);
        Assert.Equal(source, manager.GetDocument(uri)!.Text);
    }

    [Fact]
    public async Task ImportedLabel_LocalValueRename_UsesCrossFileSignature()
    {
        Write("o8package.json", """{"projectName":"shorthand"}""");
        const string library = "func label(name:string):string { return name }";
        var libraryUri = Write("lib.old8", library);
        const string source = """
            import { label } from "./lib.old8"
            name <- "Ada"
            result <- label(name:)
            """;
        var uri = Write("main.old8", source);
        var manager = new DocumentManager();
        manager.UpdateDocument(libraryUri, library, documentVersion: 1);
        var document = manager.UpdateDocument(uri, source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var resolver = BindingResolver.ForDocument(document, index);
        var file = resolver.FindFileByUri(uri)!;
        var tokenIndex = file.Tokens.FindIndex(token => token.Line == 3 && token.Value == "name");
        var value = NamedArgumentShorthandBindings.ResolveValue(resolver, file, tokenIndex);
        var label = NamedArgumentShorthandBindings.ResolveLabel(document, index, tokenIndex);
        Assert.NotNull(value);
        Assert.NotNull(label);
        Assert.Equal(uri, value.Symbol.Location.Uri);
        Assert.Equal(libraryUri, label.Location.Uri);
        Assert.NotEqual(value.Identity, BindingResult.BuildIdentity(label));
        var semantic = ReadOnlySemanticModelBuilder.Build(document, index, new WorkspaceConfigurationStore());
        var occurrences = semantic.Occurrences.Where(occurrence => occurrence.Name == "name" && occurrence.Location.Line == 2).ToList();
        Assert.Equal(2, occurrences.Count);
        Assert.Null(semantic.FindOccurrence(uri, 2, occurrences[0].Location.Column));
        Assert.Contains(occurrences, occurrence => occurrence.ReferenceIdentity == value.ReferenceIdentity);
        Assert.Contains(occurrences, occurrence => occurrence.ReferenceIdentity == BindingResult.BuildIdentity(label) &&
            occurrence.BindingSource == SemanticBindingSource.ImportedExport);
        var renamed = await new RenameHandler(manager, index).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Position = new Position(1, 0), NewName = "userName"
        }, CancellationToken.None);
        Assert.NotNull(renamed);
        Assert.NotNull(renamed.Changes);
        Assert.Contains("label(name: userName)", Apply(source, renamed.Changes[DocumentUri.From(uri)]));
        Assert.DoesNotContain(DocumentUri.From(libraryUri), renamed.Changes.Keys);
    }

    [Fact]
    public async Task AmbiguousTokenCursor_ProducesNoRename()
    {
        const string source = "func label(name:string):string { return name }\nname <- \"Ada\"\nlabel(name:)";
        var uri = Write("main.old8", source);
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, source, documentVersion: 1);
        var result = await new RenameHandler(manager).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Position = new Position(2, 6), NewName = "title"
        }, CancellationToken.None);
        Assert.Null(result);
        Assert.Equal(source, manager.GetDocument(uri)!.Text);
    }

    [Fact]
    public async Task ReadOnlySource_ProducesNoEdits()
    {
        const string source = "func label(name:string):string { return name }\nname <- \"Ada\"\nlabel(name:)";
        var uri = Write("readonly.old8", source);
        var path = new Uri(uri).LocalPath;
        var original = File.GetAttributes(path);
        try
        {
            File.SetAttributes(path, original | FileAttributes.ReadOnly);
            var manager = new DocumentManager();
            manager.UpdateDocument(uri, source, documentVersion: 1);
            var result = await new RenameHandler(manager).Handle(new RenameParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
                Position = new Position(1, 0), NewName = "userName"
            }, CancellationToken.None);
            Assert.Null(result);
            Assert.Equal(source, File.ReadAllText(path));
        }
        finally { File.SetAttributes(path, original); }
    }

    [Fact]
    public async Task FormatterAndCompletion_KeepShorthandAndSnapshot()
    {
        const string source = """
            func label(name:string, age:int):string { return name }
            name <- "Ada"
            age <- 36
            result <- label(name:, age:)
            """;
        var uri = Write("main.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uri, source, documentVersion: 1);
        var edits = new FormattingService().FormatDocument(source, new FormattingOptions { TabSize = 4, InsertSpaces = true });
        Assert.Contains("label(name:, age:)", Apply(source, edits));
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Position = new Position(3, 16)
        }, CancellationToken.None);
        Assert.Contains(result.Items, item => item.Label == "name");
        Assert.Same(document, manager.GetDocument(uri));
        Assert.Equal(source, document.Text);
    }
    [Fact]
    public async Task StaleDocument_ProducesNoEdits()
    {
        const string source = "func label(name:string):string { return name }\nname <- \"Ada\"\nlabel(name:)";
        var uri = Write("stale.old8", source);
        var manager = new DocumentManager();
        var original = manager.UpdateDocument(uri, source, documentVersion: 1);
        manager.StageDocumentText(uri, source + "\n", documentVersion: 2);
        var result = await new RenameHandler(manager).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Position = new Position(1, 0), NewName = "userName"
        }, CancellationToken.None);
        Assert.Null(result);
        Assert.Equal(source, original.Text);
    }

    [Fact]
    public async Task ParameterUsedAsAnotherCallsValue_RenamesValueOnly()
    {
        const string source = """
            func other(name:string):string { return name }
            func label(name:string):string { return other(name:) }
            result <- label("Ada")
            """;
        Write("o8package.json", """{"projectName":"shorthand"}""");
        var uri = Write("main.old8", source);
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var result = await new RenameHandler(manager, index).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Position = new Position(1, 11), NewName = "title"
        }, CancellationToken.None);
        Assert.NotNull(result);
        Assert.NotNull(result.Changes);
        Assert.Contains("other(name: title)", Apply(source, result.Changes[DocumentUri.From(uri)]));
    }

    [Fact]
    public async Task ExportedParameterWithCrossFileConsumer_RemainsReadOnly()
    {
        Write("o8package.json", """{"projectName":"shorthand"}""");
        const string library = "func label(name:string):string { return name }";
        var libraryUri = Write("lib.old8", library);
        const string source = "import { label } from \"./lib.old8\"\nname <- \"Ada\"\nlabel(name:)";
        var uri = Write("main.old8", source);
        var manager = new DocumentManager();
        manager.UpdateDocument(libraryUri, library, documentVersion: 1);
        manager.UpdateDocument(uri, source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var result = await new RenameHandler(manager, index).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(libraryUri) },
            Position = new Position(0, 11), NewName = "title"
        }, CancellationToken.None);
        Assert.Null(result);
        Assert.Equal(library, manager.GetDocument(libraryUri)!.Text);
        Assert.Equal(source, manager.GetDocument(uri)!.Text);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(9)]
    public async Task ExpansionAction_PreservesBothBindingsWithVersionedEdit(int column)
    {
        const string source = "func label(name:string):string { return name }\nname <- \"Ada\"\nlabel(name:)";
        var uri = Write("expand.old8", source);
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, source, documentVersion: 7);
        var result = await new CodeActionHandler(manager).Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(new Position(2, column), new Position(2, column)),
            Context = new CodeActionContext { Diagnostics = new Container<Diagnostic>() }
        }, CancellationToken.None);
        Assert.NotNull(result);
        var action = Assert.Single(result, item => item.IsCodeAction &&
            item.CodeAction!.Title.StartsWith("展开同名", StringComparison.Ordinal)).CodeAction!;
        var change = Assert.Single(action.Edit!.DocumentChanges!).TextDocumentEdit!;
        Assert.Equal(7, change.TextDocument.Version);
        Assert.Equal(source.Replace("label(name:)", "label(name: name)", StringComparison.Ordinal),
            Apply(source, change.Edits));
        Assert.Equal(source, manager.GetDocument(uri)!.Text);
    }

    [Fact]
    public void UndefinedCallerValue_DoesNotUseParameterDefaultBinding()
    {
        const string source = "func label(name:string <- \"fallback\"):string { return name }\nlabel(name:)";
        var uri = Write("undefined.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uri, source, documentVersion: 1);
        var resolver = BindingResolver.ForDocument(document, null);
        var file = resolver.FindFileByUri(uri)!;
        var tokenIndex = file.Tokens.FindIndex(token => token.Line == 2 && token.Value == "name");
        Assert.Null(NamedArgumentShorthandBindings.ResolveValue(resolver, file, tokenIndex));
        var label = NamedArgumentShorthandBindings.ResolveLabel(document, null, tokenIndex);
        Assert.NotNull(label);
        Assert.Equal("name", label.Name);
        Assert.Equal(0, label.Location.Line);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameParameterBindingOnBothEnds_KeepsShorthand(bool atCall)
    {
        const string source = "func label(name:string):string { return label(name:) }";
        Write("o8package.json", """{"projectName":"shorthand"}""");
        var uri = Write("recursive.old8", source);
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, source, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        var result = await new RenameHandler(manager, index).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Position = new Position(0, atCall ? source.IndexOf("name:)", StringComparison.Ordinal) : 11),
            NewName = "title"
        }, CancellationToken.None);
        Assert.NotNull(result);
        Assert.NotNull(result.Changes);
        var rewritten = Apply(source, result.Changes[DocumentUri.From(uri)]);
        Assert.Contains("func label(title:string)", rewritten);
        Assert.Contains("label(title:)", rewritten);
        Assert.DoesNotContain("title: name", rewritten);
    }

    [Fact]
    public async Task StaleCodeAction_ProducesNoShorthandExpansion()
    {
        const string source = "func label(name:string):string { return name }\nname <- \"Ada\"\nlabel(name:)";
        var uri = Write("stale-action.old8", source);
        var manager = new DocumentManager();
        var original = manager.UpdateDocument(uri, source, documentVersion: 1);
        manager.StageDocumentText(uri, source + "\n", documentVersion: 2);
        var result = await new CodeActionHandler(manager).Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(new Position(2, 6), new Position(2, 6)),
            Context = new CodeActionContext { Diagnostics = new Container<Diagnostic>() }
        }, CancellationToken.None);
        Assert.NotNull(result);
        Assert.DoesNotContain(result, item => item.IsCodeAction &&
            item.CodeAction!.Title.StartsWith("展开同名", StringComparison.Ordinal));
        Assert.Equal(source, original.Text);
    }

    [Fact]
    public async Task CrossFilePendingTarget_RenameFailsClosed()
    {
        Write("o8package.json", """{"projectName":"shorthand"}""");
        const string library = "func label(name:string):string { return name }";
        const string vars = "name <- \"Ada\"";
        const string main = """
            import { label } from "./lib.old8"
            import { name } from "./vars.old8"
            result <- label(name:)
            """;
        var libraryUri = Write("lib.old8", library);
        var varsUri = Write("vars.old8", vars);
        var mainUri = Write("main.old8", main);
        var manager = new DocumentManager();
        manager.UpdateDocument(libraryUri, library, documentVersion: 1);
        manager.UpdateDocument(varsUri, vars, documentVersion: 1);
        var mainOriginal = manager.UpdateDocument(mainUri, main, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        manager.StageDocumentText(mainUri, main + "\n", documentVersion: 2);
        var result = await new RenameHandler(manager, index).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(varsUri) },
            Position = new Position(0, 0),
            NewName = "userName"
        }, CancellationToken.None);
        Assert.Null(result);
        Assert.Equal(main, mainOriginal.Text);
    }

    [Fact]
    public async Task WorkspaceIndex_ShorthandReferencesCountRenameAndLocalOccurrences_ExcludeExplicitLabels()
    {
        Write("o8package.json", """{"projectName":"shorthand"}""");
        const string library = "func label(name:string):string { return name }";
        const string vars = "name <- \"Ada\"";
        const string main = """
            import { label } from "./lib.old8"
            import { name } from "./vars.old8"
            first <- label(name:)
            second <- label(name: "lit")
            """;
        var libraryUri = Write("lib.old8", library);
        var varsUri = Write("vars.old8", vars);
        var mainUri = Write("main.old8", main);
        var manager = new DocumentManager();
        manager.UpdateDocument(libraryUri, library, documentVersion: 1);
        manager.UpdateDocument(varsUri, vars, documentVersion: 1);
        manager.UpdateDocument(mainUri, main, documentVersion: 1);
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);

        var references = index.FindReferences("name", varsUri);
        Assert.Equal(references.Count, index.CountReferences("name", varsUri));
        var mainRefs = references.Where(location => location.Uri == mainUri).ToList();
        Assert.Contains(mainRefs, location => location.Line == 2);
        Assert.DoesNotContain(mainRefs, location => location.Line == 3);

        var renameLocations = index.FindRenameLocations("name", varsUri);
        Assert.Contains(renameLocations[mainUri], location => location.Line == 2);
        Assert.DoesNotContain(renameLocations[mainUri], location => location.Line == 3);

        var mainFile = index.GetFiles().First(file => file.Uri == mainUri);
        var localOccurrences = WorkspaceIndex.FindLocalOccurrences(mainFile, "name");
        Assert.Contains(localOccurrences, location => location.Line == 2);
        Assert.DoesNotContain(localOccurrences, location => location.Line == 3);

        var renamed = await new RenameHandler(manager, index).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(varsUri) },
            Position = new Position(0, 0),
            NewName = "userName"
        }, CancellationToken.None);
        Assert.NotNull(renamed);
        Assert.NotNull(renamed.Changes);
        Assert.Contains("userName <- \"Ada\"", Apply(vars, renamed.Changes[DocumentUri.From(varsUri)]));
        var rewrittenMain = Apply(main, renamed.Changes[DocumentUri.From(mainUri)]);
        Assert.Contains("label(name: userName)", rewrittenMain);
        Assert.Contains("label(name: \"lit\")", rewrittenMain);
        Assert.DoesNotContain(DocumentUri.From(libraryUri), renamed.Changes.Keys);
    }

    [Fact]
    public async Task MemberCallShorthand_LocalValueRename_ExpandsUsingResolvedMethodSignature()
    {
        const string source = """
            class Greeter {
                public func label(name:string):string { return name }
            }
            first <- Greeter()
            name <- "Ada"
            result <- first.label(name:)
            """;
        var uri = Write("member.old8", source);
        var manager = new DocumentManager();
        var document = manager.UpdateDocument(uri, source, documentVersion: 1);
        var resolver = BindingResolver.ForDocument(document, null);
        var file = resolver.FindFileByUri(uri)!;
        var tokenIndex = file.Tokens.FindIndex(token => token.Line == 6 && token.Value == "name");
        var label = NamedArgumentShorthandBindings.ResolveLabel(document, null, tokenIndex);
        Assert.NotNull(label);
        Assert.Equal("name", label.Name);
        Assert.Equal(1, label.Location.Line);

        var renamed = await new RenameHandler(manager).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uri) },
            Position = new Position(4, 0),
            NewName = "userName"
        }, CancellationToken.None);
        Assert.NotNull(renamed);
        Assert.NotNull(renamed.Changes);
        var rewritten = Apply(source, renamed.Changes[DocumentUri.From(uri)]);
        Assert.Contains("userName <- \"Ada\"", rewritten);
        Assert.Contains("first.label(name: userName)", rewritten);
    }
}
