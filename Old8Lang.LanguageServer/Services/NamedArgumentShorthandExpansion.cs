using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

internal static class NamedArgumentShorthandExpansion
{
    internal static CodeAction? Create(DocumentParseResult document, Position position,
        DocumentManager manager, WorkspaceIndex? workspace)
    {
        if (manager.HasPendingUpdate(document.Uri) ||
            document.DocumentVersion is { } version && manager.GetLatestDocumentVersion(document.Uri) is { } latest && version != latest)
            return null;
        var resolver = BindingResolver.ForDocument(document, workspace);
        var file = resolver.FindFileByUri(document.Uri);
        if (file is null || file.HasError || file.FilePath is { } path && File.Exists(path) &&
            File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
            return null;
        var index = file.Tokens.FindIndex(token => token.Line - 1 == position.Line &&
            position.Character >= token.Column && position.Character < token.Column + token.Value.Length);
        var argument = NamedArgumentShorthandBindings.Find(file, index);
        if (argument is null || index + 1 >= file.Tokens.Count || file.Tokens[index + 1].Type != LangTokenType.Colon)
            return null;
        var colon = file.Tokens[index + 1];
        var edit = new TextEdit
        {
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                new Position(colon.Line - 1, colon.Column + 1), new Position(colon.Line - 1, colon.Column + 1)),
            NewText = " " + argument.Name
        };
        var uri = DocumentUri.From(document.Uri);
        return new CodeAction
        {
            Title = "展开同名命名实参（分别重命名标签或值）",
            Kind = CodeActionKind.RefactorInline,
            Edit = new WorkspaceEdit
            {
                DocumentChanges = new Container<WorkspaceEditDocumentChange>(new WorkspaceEditDocumentChange(
                    new TextDocumentEdit
                    {
                        TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = uri, Version = document.DocumentVersion },
                        Edits = new TextEditContainer(edit)
                    }))
            }
        };
    }
}
