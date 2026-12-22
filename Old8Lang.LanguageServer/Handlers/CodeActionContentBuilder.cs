using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>代码操作内容构建辅助：快速修复分析、自动导入补全、重构操作列表与去重/过滤工具。</summary>
internal sealed class CodeActionContentBuilder(DocumentManager documentManager)
{
    private const int MaxGeneratedFunctionParameters = 8;

    private static readonly HashSet<LangTokenType> StatementBoundaryTokens =
    [
        LangTokenType.Semicolon,
        LangTokenType.LeftBrace,
        LangTokenType.RightBrace,
        LangTokenType.Else,
        LangTokenType.Then,
        LangTokenType.Finally
    ];

    internal static bool TryAnalyzeCall(
        DocumentParseResult document,
        List<LangToken> tokens,
        int nameIndex,
        out CodeActionHandler.CallContextInfo call)
    {
        call = null!;
        if (nameIndex + 1 >= tokens.Count || tokens[nameIndex + 1].Type != LangTokenType.LeftParen)
        {
            return false;
        }

        var parenDepth = 0;
        var bracketDepth = 0;
        var braceDepth = 0;
        var closeIndex = -1;
        var argumentCount = 0;
        var hasArgumentContent = false;
        var currentArgumentHasValue = false;
        var currentArgumentFirstToken = -1;

        for (var i = nameIndex + 1; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Type == LangTokenType.EndOfFile)
            {
                return false;
            }

            if (token.Type == LangTokenType.LeftParen)
            {
                parenDepth++;
                if (parenDepth > 1)
                {
                    hasArgumentContent = true;
                    currentArgumentHasValue = true;
                }
                continue;
            }

            if (token.Type == LangTokenType.RightParen)
            {
                parenDepth--;
                if (parenDepth == 0)
                {
                    if (hasArgumentContent || currentArgumentHasValue)
                    {
                        argumentCount++;
                    }

                    closeIndex = i;
                    break;
                }

                hasArgumentContent = true;
                currentArgumentHasValue = true;
                continue;
            }

            if (token.Type == LangTokenType.LeftBracket)
            {
                bracketDepth++;
                hasArgumentContent = true;
                currentArgumentHasValue = true;
                continue;
            }

            if (token.Type == LangTokenType.RightBracket)
            {
                bracketDepth--;
                continue;
            }

            if (token.Type == LangTokenType.LeftBrace)
            {
                braceDepth++;
                hasArgumentContent = true;
                currentArgumentHasValue = true;
                continue;
            }

            if (token.Type == LangTokenType.RightBrace)
            {
                braceDepth--;
                continue;
            }

            var topLevel = parenDepth == 1 && bracketDepth == 0 && braceDepth == 0;
            if (topLevel && token.Type == LangTokenType.Comma)
            {
                if (!currentArgumentHasValue)
                {
                    return false;
                }

                argumentCount++;
                hasArgumentContent = false;
                currentArgumentHasValue = false;
                currentArgumentFirstToken = -1;
                continue;
            }

            if (topLevel && token.Type == LangTokenType.Colon &&
                currentArgumentFirstToken >= 0 &&
                tokens[currentArgumentFirstToken].Type == LangTokenType.Identifier &&
                (currentArgumentFirstToken + 1 == i))
            {
                // 命名实参无法在没有函数声明时安全生成形参。
                return false;
            }

            if (topLevel && currentArgumentFirstToken < 0)
            {
                currentArgumentFirstToken = i;
            }

            if (topLevel)
            {
                hasArgumentContent = true;
                currentArgumentHasValue = true;
            }
        }

        if (closeIndex < 0 || argumentCount > MaxGeneratedFunctionParameters)
        {
            return false;
        }

        var valueUsed = IsCallValueUsed(document, tokens, nameIndex, closeIndex);
        call = new CodeActionHandler.CallContextInfo(argumentCount, valueUsed);
        return true;
    }

    internal static bool IsCallValueUsed(
        DocumentParseResult document,
        List<LangToken> tokens,
        int nameIndex,
        int closeIndex)
    {
        var nameToken = tokens[nameIndex];
        var hasTokenBeforeOnLine = false;
        foreach (var lineIndex in document.TokenIndex.EnumerateLineTokenIndices(nameToken.Line - 1))
        {
            if (lineIndex < nameIndex)
            {
                hasTokenBeforeOnLine = true;
                break;
            }
        }

        if (hasTokenBeforeOnLine)
        {
            return true;
        }

        if (nameIndex > 0)
        {
            var previous = tokens[nameIndex - 1];
            if (previous.Type != LangTokenType.EndOfFile &&
                !StatementBoundaryTokens.Contains(previous.Type))
            {
                return true;
            }
        }

        if (closeIndex + 1 < tokens.Count)
        {
            var next = tokens[closeIndex + 1];
            if (next.Type != LangTokenType.EndOfFile && next.Line == tokens[closeIndex].Line &&
                next.Type != LangTokenType.Semicolon)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool AddCaseCorrection(
        DocumentParseResult document,
        Diagnostic incoming,
        DiagnosticInfo current,
        string name,
        int tokenIndex,
        bool preferredSupport,
        List<CodeAction> actions)
    {
        if (document.RootScope is null || document.Tokens is null)
        {
            return false;
        }

        var token = document.Tokens[tokenIndex];
        var lspLine = Math.Max(0, current.Line - 1);
        var lspColumn = Math.Max(0, current.Column);
        if (token.Line - 1 != lspLine || token.Column != lspColumn)
        {
            return false;
        }

        var matches = document.RootScope.GetVisibleSymbols(lspLine, lspColumn)
            .Where(symbol => string.Equals(symbol.Name, name, StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToList();
        if (matches.Count != 1 || matches[0].Name == name)
        {
            return false;
        }

        var replacement = matches[0].Name;
        var edit = new TextEdit
        {
            Range = new Range(
                new Position(lspLine, lspColumn),
                new Position(lspLine, lspColumn + name.Length)),
            NewText = replacement
        };
        actions.Add(new CodeAction
        {
            Title = $"将 '{name}' 更正为 '{replacement}'",
            Kind = CodeActionKind.QuickFix,
            IsPreferred = preferredSupport,
            Diagnostics = new Container<Diagnostic>(incoming),
            Edit = CreateWorkspaceEdit(document, edit)
        });
        return true;
    }

    internal void AddAutoImportFixes(
        DocumentParseResult document,
        Diagnostic incoming,
        DiagnosticInfo current,
        string symbolName,
        List<CodeAction> actions)
    {
        var workspace = documentManager.WorkspaceIndex;
        if (workspace == null)
        {
            return;
        }

        var resolver = BindingResolver.ForDocument(document, workspace);
        var currentFile = resolver.FindFileByUri(document.Uri);
        if (currentFile == null)
        {
            return;
        }

        var line = Math.Max(0, current.Line - 1);
        var column = Math.Max(0, current.Column);
        var currentBinding = resolver.ResolveAt(currentFile, line, column);
        if (currentBinding != null && !currentBinding.IsSpeculative)
        {
            return;
        }

        var reference = new SourceLocation
        {
            Uri = document.Uri,
            Line = line,
            Column = column,
            EndLine = line,
            EndColumn = column + symbolName.Length
        };

        var candidates = resolver.GetExportCandidates(currentFile, symbolName);
        foreach (var (_, entries) in candidates.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (entries.Count == 0)
            {
                continue;
            }

            var targetFile = entries[0].File;
            var plan = AutoImportPlanner.PlanExistingAlias(
                resolver, currentFile, targetFile, symbolName, reference)
                ?? AutoImportPlanner.PlanNewImport(document, currentFile, targetFile, symbolName);
            if (plan == null)
            {
                continue;
            }

            AddPlanAction(document, incoming, plan, actions);
        }

        foreach (var (moduleSpecifier, targetFile, _) in resolver.GetPackageExportCandidates(currentFile, symbolName))
        {
            var plan = AutoImportPlanner.PlanExistingAlias(
                resolver, currentFile, targetFile, symbolName, reference)
                ?? AutoImportPlanner.PlanNewImport(document, currentFile, targetFile, symbolName, moduleSpecifier);
            if (plan == null)
            {
                continue;
            }

            AddPlanAction(document, incoming, plan, actions);
        }
    }

    internal static void AddPlanAction(
        DocumentParseResult document,
        Diagnostic incoming,
        AutoImportPlan plan,
        List<CodeAction> actions)
    {
        actions.Add(new CodeAction
        {
            Title = plan.Title,
            Kind = CodeActionKind.QuickFix,
            Diagnostics = new Container<Diagnostic>(incoming),
            Edit = CreateWorkspaceEdit(document, plan.Edit)
        });
    }

    /// <summary>
    /// 生成重构操作
    /// </summary>
    internal List<CodeAction> GenerateRefactorings(
        DocumentParseResult document,
        Range range,
        bool includeExtract,
        bool includeInline)
    {
        var actions = new List<CodeAction>();

        // 提取函数（如果选中了代码）
        if (includeExtract && (range.Start.Line != range.End.Line || range.Start.Character != range.End.Character))
        {
            var extraction = ExtractFunctionAnalyzer.Analyze(document, range, documentManager.WorkspaceIndex);
            var action = new CodeAction
            {
                Title = "提取为函数",
                Kind = CodeActionKind.RefactorExtract
            };

            if (extraction.IsAllowed && extraction.Edit != null)
            {
                action = action with { Edit = extraction.Edit };
            }
            else
            {
                action = action with
                {
                    Disabled = new CodeActionDisabled
                    {
                        Reason = extraction.Reason ?? "无法证明提取安全。"
                    }
                };
            }

            actions.Add(action);
        }

        // 提取变量（仅对单行简单赋值右侧的完整表达式放行；语义不安全时给出禁用原因）
        if (includeExtract && range.Start.Line == range.End.Line && range.Start.Character != range.End.Character)
        {
            var extraction = ExtractVariableAnalyzer.Analyze(document, range, documentManager.WorkspaceIndex);
            if (extraction.IsAllowed && extraction.Edit != null)
            {
                actions.Add(new CodeAction
                {
                    Title = $"提取为变量 '{extraction.VariableName}'",
                    Kind = CodeActionKind.RefactorExtract,
                    Edit = extraction.Edit
                });
            }
            else if (extraction.IsApplicable)
            {
                actions.Add(new CodeAction
                {
                    Title = "提取为变量",
                    Kind = CodeActionKind.RefactorExtract,
                    Disabled = new CodeActionDisabled
                    {
                        Reason = extraction.Reason ?? "无法证明提取安全。"
                    }
                });
            }
        }

        // 内联变量（首版仅纯字面量且恰好单次读取的局部变量；不支持的候选返回禁用原因）
        if (includeInline)
        {
            var inline = InlineVariableAnalyzer.Analyze(document, range, documentManager.WorkspaceIndex);
            if (inline.IsApplicable)
            {
                var action = new CodeAction
                {
                    Title = $"内联变量 '{inline.VariableName}'",
                    Kind = CodeActionKind.RefactorInline
                };

                if (inline.IsAllowed && inline.Edit != null)
                {
                    action = action with { Edit = inline.Edit };
                }
                else
                {
                    action = action with
                    {
                        Disabled = new CodeActionDisabled
                        {
                            Reason = inline.Reason ?? "无法证明内联安全。"
                        }
                    };
                }

                actions.Add(action);
            }
        }

        return actions;
    }

    internal static WorkspaceEdit CreateWorkspaceEdit(DocumentParseResult document, params TextEdit[] edits)
    {
        var documentUri = DocumentUri.From(document.Uri);
        var list = edits.ToList();
        return new WorkspaceEdit
        {
            Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
            {
                [documentUri] = list
            },
            DocumentChanges = new Container<WorkspaceEditDocumentChange>(
                new WorkspaceEditDocumentChange(new TextDocumentEdit
                {
                    TextDocument = new OptionalVersionedTextDocumentIdentifier
                    {
                        Uri = documentUri,
                        Version = document.DocumentVersion
                    },
                    Edits = new TextEditContainer(list)
                }))
        };
    }

    internal static bool IsKindAllowed(CodeActionKind? actionKind, Container<CodeActionKind>? only)
    {
        if (only is null)
        {
            return true;
        }

        if (actionKind is null)
        {
            return false;
        }

        foreach (var requested in only)
        {
            if (KindMatches(actionKind.Value, requested))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool KindMatches(CodeActionKind actionKind, CodeActionKind requested)
    {
        var action = actionKind.ToString();
        var wanted = requested.ToString();
        if (string.IsNullOrEmpty(action) || string.IsNullOrEmpty(wanted))
        {
            return false;
        }

        if (string.Equals(action, wanted, StringComparison.Ordinal))
        {
            return true;
        }

        return action.Length > wanted.Length &&
               action.StartsWith(wanted, StringComparison.Ordinal) &&
               action[wanted.Length] == '.';
    }

    internal static string BuildDeduplicationKey(CodeAction action)
    {
        var edits = new List<string>();
        if (action.Edit != null)
        {
            if (action.Edit.Changes is not null)
            {
                foreach (var (uri, textEdits) in action.Edit.Changes)
                {
                    foreach (var edit in textEdits)
                    {
                        edits.Add($"{uri}:{edit.Range.Start.Line}:{edit.Range.Start.Character}:{edit.Range.End.Line}:{edit.Range.End.Character}={edit.NewText}");
                    }
                }
            }
            else if (action.Edit.DocumentChanges is not null)
            {
                foreach (var documentChange in action.Edit.DocumentChanges)
                {
                    if (documentChange.IsTextDocumentEdit && documentChange.TextDocumentEdit != null)
                    {
                        var textDocumentEdit = documentChange.TextDocumentEdit!;
                        foreach (var edit in textDocumentEdit.Edits)
                        {
                            edits.Add($"{textDocumentEdit.TextDocument.Uri}:{edit.Range.Start.Line}:{edit.Range.Start.Character}:{edit.Range.End.Line}:{edit.Range.End.Character}={edit.NewText}");
                        }
                    }
                }
            }
        }

        return $"{action.Kind}|{action.Title}|{action.Disabled?.Reason}|{string.Join(';', edits)}";
    }

    internal static string? GetDiagnosticCode(Diagnostic diagnostic)
    {
        return diagnostic.Code.HasValue ? diagnostic.Code.Value.String : null;
    }

    internal static bool RangesEqual(Range left, Range right)
        => left.Start.Line == right.Start.Line &&
           left.Start.Character == right.Start.Character &&
           left.End.Line == right.End.Line &&
           left.End.Character == right.End.Character;

    internal static bool RangesIntersect(Range left, Range right)
    {
        var leftStartsBeforeRightEnds = CodeActionTextHelpers.ComparePositions(left.Start, right.End) <= 0;
        var rightStartsBeforeLeftEnds = CodeActionTextHelpers.ComparePositions(right.Start, left.End) <= 0;
        return leftStartsBeforeRightEnds && rightStartsBeforeLeftEnds;
    }
}
