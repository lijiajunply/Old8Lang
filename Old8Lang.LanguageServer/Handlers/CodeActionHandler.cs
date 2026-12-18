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

    private readonly DocumentManager _documentManager;
    private readonly ClientCapabilityStore? _capabilityStore;
    private readonly WorkspaceIndex? _workspaceIndex;

    public CodeActionHandler(
        DocumentManager documentManager,
        ClientCapabilityStore? capabilityStore = null,
        WorkspaceIndex? workspaceIndex = null)
    {
        _documentManager = documentManager;
        _capabilityStore = capabilityStore;
        _workspaceIndex = workspaceIndex;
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

        var wantQuickFix = only is null || only.Any(kind => KindMatches(CodeActionKind.QuickFix, kind));
        var wantExtract = only is null || only.Any(kind =>
            KindMatches(CodeActionKind.Refactor, kind) || KindMatches(CodeActionKind.RefactorExtract, kind));
        var wantInline = only is null || only.Any(kind =>
            KindMatches(CodeActionKind.Refactor, kind) || KindMatches(CodeActionKind.RefactorInline, kind));
        var wantOrganizeImports = only is null || only.Any(kind =>
            KindMatches(CodeActionKind.SourceOrganizeImports, kind));
        var wantBatchFix = only is null || only.Any(kind =>
            KindMatches(CodeActionKind.SourceFixAll, kind));

        var disabledSupport = _capabilityStore?.CodeActionDisabledSupport ?? true;
        var preferredSupport = _capabilityStore?.CodeActionIsPreferredSupport ?? true;

        var lines = document.Text.Split('\n');
        var generated = new List<CodeAction>();

        if (wantQuickFix)
        {
            foreach (var diagnostic in request.Context.Diagnostics)
            {
                generated.AddRange(GenerateQuickFixes(document, lines, diagnostic, request.Range, preferredSupport));
            }
        }

        if (wantExtract || wantInline)
        {
            generated.AddRange(GenerateRefactorings(document, request.Range, wantExtract, wantInline));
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
            if (!IsKindAllowed(action.Kind, only))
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

            if (!seen.Add(BuildDeduplicationKey(action)))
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
        if (!RangesIntersect(currentRange, requestRange))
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

        var hasCaseCorrection = AddCaseCorrection(
            document, incoming, current, symbolName, tokenIndex, preferredSupport, actions);
        if (hasCaseCorrection)
        {
            return actions;
        }

        if (isUndefined)
        {
            var tokens = document.Tokens!;
            if (TryAnalyzeCall(document, tokens, tokenIndex, out var call))
            {
                AddDefineFunction(document, incoming, current, symbolName, call, actions);
            }
            else
            {
                AddDefineVariable(document, lines, incoming, current, symbolName, actions);
            }
        }

        AddAutoImportFixes(document, incoming, current, symbolName, actions);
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
            catch
            {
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
        var uri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.From(document.Uri).ToString();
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
            Edit = CreateWorkspaceEdit(document, edits.ToArray()),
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
            return DocumentUri.From(uri).GetFileSystemPath();
        }
        catch
        {
            return null;
        }
    }

    private static DiagnosticInfo? ResolveCurrentDiagnostic(
        DocumentParseResult document,
        string[] lines,
        Diagnostic incoming)
    {
        var incomingCode = GetDiagnosticCode(incoming);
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
            var exactRange = RangesEqual(currentRange, incoming.Range);
            var collapsedAtStart = incoming.Range.Start.Line == incoming.Range.End.Line &&
                                   incoming.Range.Start.Character == incoming.Range.End.Character &&
                                   ComparePositions(incoming.Range.Start, currentRange.Start) == 0;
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
        var eol = DetectLineEnding(document.Text);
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
            Edit = CreateWorkspaceEdit(document, edit)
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
        var parameters = string.Join(", ", Enumerable.Range(0, call.ArgumentCount).Select(i => $"p{i}: any"));
        var returnType = call.ValueUsed ? "any" : "void";
        var eol = DetectLineEnding(document.Text);
        var body = call.ValueUsed
            ? $"\treturn null"
            : "\t// TODO: 实现";
        var functionText = $"func {name}({parameters}):{returnType} {{{eol}{body}{eol}}}{eol}";
        var separator = document.Text.Length == 0
            ? ""
            : document.Text.EndsWith('\n') || document.Text.EndsWith('\r')
                ? eol
                : eol + eol;
        var endPosition = GetEndPosition(document.Text);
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
            Edit = CreateWorkspaceEdit(document, edit)
        });
    }

    private static bool TryAnalyzeCall(
        DocumentParseResult document,
        List<LangToken> tokens,
        int nameIndex,
        out CallContextInfo call)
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
        call = new CallContextInfo(argumentCount, valueUsed);
        return true;
    }

    private static bool IsCallValueUsed(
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

    private static bool AddCaseCorrection(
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

    private void AddAutoImportFixes(
        DocumentParseResult document,
        Diagnostic incoming,
        DiagnosticInfo current,
        string symbolName,
        List<CodeAction> actions)
    {
        var workspace = _documentManager.WorkspaceIndex;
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
        foreach (var (uri, entries) in candidates.OrderBy(pair => pair.Key, StringComparer.Ordinal))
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

    private static void AddPlanAction(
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
    private List<CodeAction> GenerateRefactorings(
        DocumentParseResult document,
        Range range,
        bool includeExtract,
        bool includeInline)
    {
        var actions = new List<CodeAction>();

        // 提取函数（如果选中了代码）
        if (includeExtract && (range.Start.Line != range.End.Line || range.Start.Character != range.End.Character))
        {
            var extraction = ExtractFunctionAnalyzer.Analyze(document, range, _documentManager.WorkspaceIndex);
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
            var extraction = ExtractVariableAnalyzer.Analyze(document, range, _documentManager.WorkspaceIndex);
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
            var inline = InlineVariableAnalyzer.Analyze(document, range, _documentManager.WorkspaceIndex);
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

    private static WorkspaceEdit CreateWorkspaceEdit(DocumentParseResult document, params TextEdit[] edits)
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

    private static bool IsKindAllowed(CodeActionKind? actionKind, Container<CodeActionKind>? only)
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

    private static bool KindMatches(CodeActionKind actionKind, CodeActionKind requested)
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

    private static string BuildDeduplicationKey(CodeAction action)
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

    private static string? GetDiagnosticCode(Diagnostic diagnostic)
    {
        return diagnostic.Code.HasValue ? diagnostic.Code.Value.String : null;
    }

    private static bool RangesEqual(Range left, Range right)
        => left.Start.Line == right.Start.Line &&
           left.Start.Character == right.Start.Character &&
           left.End.Line == right.End.Line &&
           left.End.Character == right.End.Character;

    private static bool RangesIntersect(Range left, Range right)
    {
        var leftStartsBeforeRightEnds = ComparePositions(left.Start, right.End) <= 0;
        var rightStartsBeforeLeftEnds = ComparePositions(right.Start, left.End) <= 0;
        return leftStartsBeforeRightEnds && rightStartsBeforeLeftEnds;
    }

    private static int ComparePositions(Position left, Position right)
    {
        var line = left.Line.CompareTo(right.Line);
        return line != 0 ? line : left.Character.CompareTo(right.Character);
    }

    private static string DetectLineEnding(string text)
    {
        var newline = text.IndexOf('\n');
        if (newline > 0 && text[newline - 1] == '\r')
        {
            return "\r\n";
        }

        return "\n";
    }

    private static Position GetEndPosition(string text)
    {
        if (text.Length == 0)
        {
            return new Position(0, 0);
        }

        var line = 0;
        var lineStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                line++;
                lineStart = i + 1;
            }
            else if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new Position(line, text.Length - lineStart);
    }

    private sealed record CallContextInfo(int ArgumentCount, bool ValueUsed);
}
