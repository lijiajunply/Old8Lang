using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Semantic;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 代码操作处理器 - 提供快速修复和重构建议
/// </summary>
public class CodeActionHandler : ICodeActionHandler
{
    private readonly DocumentManager _documentManager;
    private readonly ClientCapabilityStore? _capabilityStore;
    private readonly WorkspaceIndex? _workspaceIndex;
    private readonly CodeActionContentBuilder _contentBuilder;

    public CodeActionHandler(
        DocumentManager documentManager,
        ClientCapabilityStore? capabilityStore = null,
        WorkspaceIndex? workspaceIndex = null)
    {
        _documentManager = documentManager;
        _capabilityStore = capabilityStore;
        _workspaceIndex = workspaceIndex;
        _contentBuilder = new CodeActionContentBuilder(documentManager);
    }

    public CodeActionRegistrationOptions GetRegistrationOptions(
        CodeActionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        if (_capabilityStore != null)
        {
            _capabilityStore.CodeActionDisabledSupport = capability?.DisabledSupport ?? false;
            _capabilityStore.CodeActionIsPreferredSupport = capability?.IsPreferredSupport ?? false;
            var documentChanges = false;
            if (clientCapabilities != null)
            {
                var workspace = clientCapabilities.Workspace;
                var workspaceEditCapability = workspace != null ? workspace.WorkspaceEdit.Value : null;
                documentChanges = workspaceEditCapability?.DocumentChanges ?? false;
            }

            _capabilityStore.WorkspaceEditDocumentChanges = documentChanges;
        }

        return new CodeActionRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang"),
            CodeActionKinds = new[]
            {
                CodeActionKind.QuickFix,
                CodeActionKind.Refactor,
                CodeActionKind.RefactorExtract,
                CodeActionKind.RefactorInline,
                CodeActionKind.SourceOrganizeImports,
                CodeActionKind.SourceFixAll
            }
        };
    }

    public Task<CommandOrCodeActionContainer?> Handle(CodeActionParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri.ToString();
        var hadPendingUpdate = _documentManager.HasPendingUpdate(uri);
        var document = _documentManager.GetDocument(uri);

        if (document == null)
        {
            return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer());
        }

        var only = request.Context.Only;
        if (only is not null && !only.Any())
        {
            return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer());
        }

        var wantQuickFix = only is null || only.Any(kind => CodeActionContentBuilder.KindMatches(CodeActionKind.QuickFix, kind));
        var wantExtract = only is null || only.Any(kind =>
            CodeActionContentBuilder.KindMatches(CodeActionKind.Refactor, kind) || CodeActionContentBuilder.KindMatches(CodeActionKind.RefactorExtract, kind));
        var wantInline = only is null || only.Any(kind =>
            CodeActionContentBuilder.KindMatches(CodeActionKind.Refactor, kind) || CodeActionContentBuilder.KindMatches(CodeActionKind.RefactorInline, kind));
        var wantOrganizeImports = only is null || only.Any(kind =>
            CodeActionContentBuilder.KindMatches(CodeActionKind.SourceOrganizeImports, kind));
        var wantBatchFix = only is null || only.Any(kind =>
            CodeActionContentBuilder.KindMatches(CodeActionKind.SourceFixAll, kind));

        var disabledSupport = _capabilityStore?.CodeActionDisabledSupport ?? true;
        var preferredSupport = _capabilityStore?.CodeActionIsPreferredSupport ?? true;

        var lines = document.Text.Split('\n');
        var generated = new List<CodeAction>();
        if (wantInline && !hadPendingUpdate && NamedArgumentShorthandExpansion.Create(document, request.Range.Start,
                _documentManager, _workspaceIndex ?? _documentManager.WorkspaceIndex) is { } expansion)
            generated.Add(expansion);

        if (wantQuickFix)
        {
            foreach (var diagnostic in request.Context.Diagnostics)
            {
                generated.AddRange(GenerateQuickFixes(document, lines, diagnostic, request.Range, preferredSupport));
            }
        }

        if (wantExtract || wantInline)
        {
            generated.AddRange(_contentBuilder.GenerateRefactorings(document, request.Range, wantExtract, wantInline));
        }

        if (wantOrganizeImports)
        {
            var organize = OrganizeImportsAnalyzer.Analyze(document, _documentManager.WorkspaceIndex);
            if (organize.IsApplicable)
            {
                var action = new CodeAction
                {
                    Title = "整理导入",
                    Kind = CodeActionKind.SourceOrganizeImports
                };

                if (organize.IsAllowed && organize.Edit != null)
                {
                    action = action with { Edit = organize.Edit };
                }
                else
                {
                    action = action with
                    {
                        Disabled = new CodeActionDisabled
                        {
                            Reason = organize.Reason ?? "无法证明整理导入后语义不变。"
                        }
                    };
                }

                generated.Add(action);
            }
        }

        if (wantBatchFix)
        {
            var batch = LocalBatchFixAnalyzer.Analyze(document, _documentManager.WorkspaceIndex);
            if (batch.IsApplicable)
            {
                var action = new CodeAction
                {
                    Title = "批量安全修复当前文件",
                    Kind = CodeActionKind.SourceFixAll
                };

                if (batch.IsAllowed && batch.Edit != null)
                {
                    action = action with { Edit = batch.Edit };
                }
                else
                {
                    action = action with
                    {
                        Disabled = new CodeActionDisabled
                        {
                            Reason = batch.Reason ?? "无法证明批量修复安全。"
                        }
                    };
                }

                generated.Add(action);
            }
        }

        var codeActions = new List<CommandOrCodeAction>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var generatedAction in generated)
        {
            var action = generatedAction;
            if (!CodeActionContentBuilder.IsKindAllowed(action.Kind, only))
            {
                continue;
            }

            if (action.Disabled != null && !disabledSupport)
            {
                continue;
            }

            if (action.Edit != null &&
                _capabilityStore != null &&
                !_capabilityStore.WorkspaceEditDocumentChanges)
            {
                if (!disabledSupport)
                {
                    continue;
                }

                action = action with
                {
                    Edit = null,
                    Disabled = new CodeActionDisabled
                    {
                        Reason = "客户端未声明版本化编辑能力（workspace.workspaceEdit.documentChanges），无法保证应用时文档未被修改。"
                    }
                };
            }

            // 目前只提供可直接应用的编辑或带原因的禁用项；不认识的命令不对外暴露。
            if (action.Edit == null && action.Disabled == null)
            {
                continue;
            }

            if (!seen.Add(CodeActionContentBuilder.BuildDeduplicationKey(action)))
            {
                continue;
            }

            codeActions.Add(new CommandOrCodeAction(action));
        }

        return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer(codeActions));
    }

    private List<CodeAction> GenerateQuickFixes(
        DocumentParseResult document,
        string[] lines,
        Diagnostic incoming,
        Range requestRange,
        bool preferredSupport)
    {
        var actions = new List<CodeAction>();
        var current = ResolveCurrentDiagnostic(document, lines, incoming);
        if (current == null)
        {
            return actions;
        }

        var currentRange = DiagnosticRangeMapper.GetRange(lines, current);
        if (!CodeActionContentBuilder.RangesIntersect(currentRange, requestRange))
        {
            return actions;
        }

        if (current.QuickFix is { Edits.Count: > 0 } semanticFix)
        {
            AddSemanticQuickFix(document, incoming, current, semanticFix, preferredSupport, actions);
            return actions;
        }

        var symbol = TryGetSymbol(document, current);
        if (symbol == null)
        {
            return actions;
        }

        var (symbolName, tokenIndex) = symbol.Value;
        var isUndefined = current.Code == DiagnosticCodes.UndefinedSymbol;
        var isSpeculative = current.Code == DiagnosticCodes.SpeculativeBinding;
        if (!isUndefined && !isSpeculative)
        {
            return actions;
        }

        var hasCaseCorrection = CodeActionContentBuilder.AddCaseCorrection(
            document, incoming, current, symbolName, tokenIndex, preferredSupport, actions);
        if (hasCaseCorrection)
        {
            return actions;
        }

        if (isUndefined)
        {
            var tokens = document.Tokens!;
            if (CodeActionContentBuilder.TryAnalyzeCall(document, tokens, tokenIndex, out var call))
            {
                AddDefineFunction(document, incoming, current, symbolName, call, actions);
            }
            else
            {
                AddDefineVariable(document, lines, incoming, current, symbolName, actions);
            }
        }

        _contentBuilder.AddAutoImportFixes(document, incoming, current, symbolName, actions);
        return actions;
    }

    private void AddSemanticQuickFix(
        DocumentParseResult document,
        Diagnostic incoming,
        DiagnosticInfo current,
        StaticQuickFix fix,
        bool preferredSupport,
        List<CodeAction> actions)
    {
        _ = current;
        CodeAction BuildDisabled(string reason)
        {
            // 外层按客户端 disabledSupport 能力过滤或把编辑降级为禁用项。
            return new CodeAction
            {
                Title = fix.Title,
                Kind = CodeActionKind.QuickFix,
                Diagnostics = new Container<Diagnostic>(incoming),
                Disabled = new CodeActionDisabled { Reason = reason }
            };
        }

        if (!_documentManager.IsLatestVersion(document.Uri, document))
        {
            actions.Add(BuildDisabled("文档版本已更新，请基于最新内容重新请求修复。"));
            return;
        }

        var filePath = TryGetSemanticFilePath(document.Uri);
        if (filePath != null && File.Exists(filePath))
        {
            try
            {
                var attributes = File.GetAttributes(filePath);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    actions.Add(BuildDisabled("当前文件只读，无法应用修复。"));
                    return;
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 只读属性探测失败时继续走内容重检。
            }
        }

        var (allowed, reason) = Stage3SemanticService.ValidateQuickFix(
            document,
            fix,
            document.Diagnostics,
            workspaceIndex: _workspaceIndex ?? _documentManager.WorkspaceIndex);
        if (!allowed)
        {
            actions.Add(BuildDisabled(reason ?? "应用修复后重新检查未通过。"));
            return;
        }

        // 只允许改写当前文档；跨文件或只读依赖上的修复不提供。
        var uri = DocumentUri.From(document.Uri).ToString();
        var edits = new List<TextEdit>();
        foreach (var edit in fix.Edits)
        {
            if (!string.Equals(edit.Uri, document.Uri, StringComparison.Ordinal) &&
                !string.Equals(edit.Uri, uri, StringComparison.Ordinal))
            {
                actions.Add(BuildDisabled("该修复涉及其他文件或只读依赖，已关闭自动编辑。"));
                return;
            }

            edits.Add(new TextEdit
            {
                Range = new Range(
                    new Position(Math.Max(0, edit.StartLine - 1), Math.Max(0, edit.StartColumn)),
                    new Position(Math.Max(0, edit.EndLine - 1), Math.Max(0, edit.EndColumn))),
                NewText = edit.NewText
            });
        }

        if (edits.Count == 0)
        {
            return;
        }

        var action = new CodeAction
        {
            Title = fix.Title,
            Kind = CodeActionKind.QuickFix,
            Diagnostics = new Container<Diagnostic>(incoming),
            Edit = CodeActionContentBuilder.CreateWorkspaceEdit(document, [.. edits]),
            IsPreferred = preferredSupport
        };
        actions.Add(action);
    }

    private static string? TryGetSemanticFilePath(string uri)
    {
        if (!uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return DocumentUriPaths.ToFilePath(uri);
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            return null;
        }
    }

    private static DiagnosticInfo? ResolveCurrentDiagnostic(
        DocumentParseResult document,
        string[] lines,
        Diagnostic incoming)
    {
        var incomingCode = CodeActionContentBuilder.GetDiagnosticCode(incoming);
        var incomingSource = string.IsNullOrEmpty(incoming.Source) ? null : incoming.Source;
        DiagnosticInfo? match = null;
        var count = 0;

        foreach (var diagnostic in document.Diagnostics)
        {
            if (incomingSource != null && !string.Equals(diagnostic.Source, incomingSource, StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(incomingCode) && !string.Equals(diagnostic.Code, incomingCode, StringComparison.Ordinal))
            {
                continue;
            }

            var currentRange = DiagnosticRangeMapper.GetRange(lines, diagnostic);
            var exactRange = CodeActionContentBuilder.RangesEqual(currentRange, incoming.Range);
            var collapsedAtStart = incoming.Range.Start.Line == incoming.Range.End.Line &&
                                   incoming.Range.Start.Character == incoming.Range.End.Character &&
                                   CodeActionTextHelpers.ComparePositions(incoming.Range.Start, currentRange.Start) == 0;
            if (!exactRange && !collapsedAtStart)
            {
                continue;
            }

            match = diagnostic;
            count++;
        }

        return count == 1 ? match : null;
    }

    private static (string Name, int TokenIndex)? TryGetSymbol(DocumentParseResult document, DiagnosticInfo current)
    {
        var tokens = document.Tokens;
        if (tokens == null)
        {
            return null;
        }

        var lspLine = Math.Max(0, current.Line - 1);
        var lspColumn = Math.Max(0, current.Column);
        var index = document.TokenIndex.FindTokenIndexAtExactStart(lspLine, lspColumn);
        if (index < 0 || index >= tokens.Count)
        {
            return null;
        }

        var token = tokens[index];
        if (token.Type != LangTokenType.Identifier)
        {
            return null;
        }

        return (token.Value, index);
    }

    private static void AddDefineVariable(
        DocumentParseResult document,
        string[] lines,
        Diagnostic incoming,
        DiagnosticInfo current,
        string name,
        List<CodeAction> actions)
    {
        var lspLine = Math.Clamp(current.Line - 1, 0, Math.Max(0, lines.Length - 1));
        var lineText = lspLine < lines.Length ? lines[lspLine].TrimEnd('\r') : "";
        var indentLength = 0;
        while (indentLength < lineText.Length && (lineText[indentLength] == ' ' || lineText[indentLength] == '\t'))
        {
            indentLength++;
        }

        var indent = lineText[..indentLength];
        var eol = CodeActionTextHelpers.DetectLineEnding(document.Text);
        var edit = new TextEdit
        {
            Range = new Range(new Position(lspLine, 0), new Position(lspLine, 0)),
            NewText = $"{indent}{name} <- null{eol}"
        };

        actions.Add(new CodeAction
        {
            Title = $"定义变量 '{name} <- null'（插入到第 {lspLine + 1} 行前）",
            Kind = CodeActionKind.QuickFix,
            Diagnostics = new Container<Diagnostic>(incoming),
            Edit = CodeActionContentBuilder.CreateWorkspaceEdit(document, edit)
        });
    }

    private static void AddDefineFunction(
        DocumentParseResult document,
        Diagnostic incoming,
        DiagnosticInfo current,
        string name,
        CallContextInfo call,
        List<CodeAction> actions)
    {
        _ = current;
        var parameters = string.Join(", ", Enumerable.Range(0, call.ArgumentCount).Select(i => $"p{i}: any"));
        var returnType = call.ValueUsed ? "any" : "void";
        var eol = CodeActionTextHelpers.DetectLineEnding(document.Text);
        var body = call.ValueUsed
            ? $"\treturn null"
            : "\t// TODO: 实现";
        var functionText = $"func {name}({parameters}):{returnType} {{{eol}{body}{eol}}}{eol}";
        var separator = document.Text.Length == 0
            ? ""
            : document.Text.EndsWith('\n') || document.Text.EndsWith('\r')
                ? eol
                : eol + eol;
        var endPosition = CodeActionTextHelpers.GetEndPosition(document.Text);
        var edit = new TextEdit
        {
            Range = new Range(endPosition, endPosition),
            NewText = separator + functionText
        };

        actions.Add(new CodeAction
        {
            Title = $"定义函数 '{name}({parameters}):{returnType}'（追加到文件末尾）",
            Kind = CodeActionKind.QuickFix,
            Diagnostics = new Container<Diagnostic>(incoming),
            Edit = CodeActionContentBuilder.CreateWorkspaceEdit(document, edit)
        });
    }
    internal sealed record CallContextInfo(int ArgumentCount, bool ValueUsed);
}
