using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;

namespace Old8Lang.LanguageServer.Services;

/// <summary>简写的标签与值共享源码范围，绑定身份仍相互独立。</summary>
public static class NamedArgumentShorthandBindings
{
    private static readonly ConditionalWeakTable<IndexedFile, Dictionary<(int Line, int Column), NamedArgument>> Arguments = new();

    public static NamedArgument? Find(IndexedFile file, int tokenIndex)
    {
        if (file.Ast is null || tokenIndex < 0 || tokenIndex >= file.Tokens.Count)
            return null;
        var arguments = Arguments.GetValue(file, snapshot =>
        {
            var map = new Dictionary<(int Line, int Column), NamedArgument>();
            foreach (var argument in StructuralRenameLocationHelpers.WalkAst(snapshot.Ast!)
                         .OfType<NamedArgument>().Where(static argument => argument.IsShorthand))
            {
                map.TryAdd((argument.Position.Line, argument.Position.Column), argument);
            }

            return map;
        });
        var token = file.Tokens[tokenIndex];
        return arguments.GetValueOrDefault((token.Line, token.Column));
    }

    public static BindingResult? ResolveValue(BindingResolver resolver, IndexedFile file, int tokenIndex)
    {
        var argument = Find(file, tokenIndex);
        return argument is null ? null : resolver.ResolveNameAt(file,
            argument.Position.Line - 1, argument.Position.Column, argument.Name);
    }

    public static SymbolInfo? ResolveLabel(DocumentParseResult document, WorkspaceIndex? workspace, int tokenIndex)
    {
        if (document.Tokens is not { } tokens || tokenIndex < 0 || tokenIndex >= tokens.Count)
            return null;
        var token = tokens[tokenIndex];
        var call = CallResolutionService.ResolveAt(document, new Position(token.Line - 1, token.Column), workspace);
        if (call is null || call.MappingUncertain || call.Target is null ||
            call.Binding is { IsSpeculative: true } ||
            (call.Binding is null && !call.IsMemberCall &&
             !string.Equals(call.Target.Location.Uri, BuiltInErrorSupport.SyntheticUri, StringComparison.Ordinal)) ||
            call.Target.DeclaringScope?.AllDeclarations.Count(candidate =>
                candidate.Name == call.Target.Name && candidate.Kind == call.Target.Kind) > 1)
            return null;
        var matches = call.Parameters.Where(parameter => parameter.Name == token.Value).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    internal static SemanticOccurrence? LabelOccurrence(DocumentParseResult document,
        WorkspaceIndex? workspace, IndexedFile file, int tokenIndex)
    {
        var argument = Find(file, tokenIndex);
        if (argument is null)
            return null;
        var symbol = ResolveLabel(document, workspace, tokenIndex);
        var location = SemanticSourceSpan.At(file.Uri, argument.Position.Line - 1,
            argument.Position.Column, argument.Name.Length);
        var identity = symbol is null ? null : BindingResult.BuildIdentity(symbol);
        var bindingSource = symbol is null
            ? SemanticBindingSource.None
            : string.Equals(symbol.Location.Uri, BuiltInErrorSupport.SyntheticUri, StringComparison.Ordinal)
                ? SemanticBindingSource.BuiltIn
                : string.Equals(symbol.Location.Uri, file.Uri, StringComparison.Ordinal)
                    ? SemanticBindingSource.Local
                    : SemanticBindingSource.ImportedExport;
        return new SemanticOccurrence(location, argument.Name, identity, identity,
            bindingSource, false,
            SemanticTypeEvidence.Unknown(symbol is null ? SemanticUnknownReason.NoBinding : SemanticUnknownReason.None,
                "命名实参标签绑定；同一范围另有调用点值绑定。"), [],
            symbol is null ? SemanticUnknownReason.NoBinding : SemanticUnknownReason.None,
            symbol is null ? "无法唯一解析命名实参标签。" : null, null, []);
    }

    internal static bool TryExpandEdit(IndexedFile file, DocumentParseResult document,
        WorkspaceIndex? workspace, BindingResolver resolver, SourceLocation location, string newName,
        bool renameLabel, SymbolInfo? target, out TextEdit? edit)
    {
        edit = null;
        var index = file.Tokens.FindIndex(token => token.Line - 1 == location.Line && token.Column == location.Column);
        var argument = Find(file, index);
        if (argument is null || argument.Name == newName)
            return true;
        var value = ResolveValue(resolver, file, index);
        var label = ResolveLabel(document, workspace, index);
        if (value is null || value.IsSpeculative || label is null || index + 1 >= file.Tokens.Count ||
            file.Tokens[index + 1].Type != LangTokenType.Colon)
            return false;
        var targetIdentity = target is null ? null : BindingResult.BuildIdentity(target);
        var valueMatches = targetIdentity is not null && value.Identity == targetIdentity;
        var labelMatches = targetIdentity is not null && BindingResult.BuildIdentity(label) == targetIdentity;
        if (targetIdentity is not null && !valueMatches && !labelMatches)
            return false;
        var both = valueMatches && labelMatches;
        if (targetIdentity is not null)
            renameLabel = labelMatches;
        var colon = file.Tokens[index + 1];
        edit = new TextEdit
        {
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                new Position(location.Line, location.Column), new Position(colon.Line - 1, colon.Column + 1)),
            NewText = both ? newName + ":" : renameLabel
                ? $"{newName}: {argument.Name}"
                : $"{argument.Name}: {newName}"
        };
        return true;
    }
}
