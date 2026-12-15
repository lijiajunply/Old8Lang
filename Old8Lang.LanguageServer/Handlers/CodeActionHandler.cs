using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.LanguageServer.Services;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 代码操作处理器 - 提供快速修复和重构建议
/// </summary>
public class CodeActionHandler(DocumentManager documentManager) : ICodeActionHandler
{
    public CodeActionRegistrationOptions GetRegistrationOptions(
        CodeActionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new CodeActionRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang"),
            CodeActionKinds = new[]
            {
                CodeActionKind.QuickFix,
                CodeActionKind.Refactor,
                CodeActionKind.RefactorExtract,
                CodeActionKind.RefactorInline,
                CodeActionKind.Source,
                CodeActionKind.SourceOrganizeImports
            }
        };
    }

    public Task<CommandOrCodeActionContainer?> Handle(CodeActionParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri.ToString();
        var document = documentManager.GetDocument(uri);

        if (document == null)
        {
            return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer());
        }

        var codeActions = new List<CommandOrCodeAction>();

        // 遍历诊断信息，生成快速修复
        foreach (var diagnostic in request.Context.Diagnostics)
        {
            var fixes = GenerateQuickFixes(document, diagnostic);
            codeActions.AddRange(fixes);
        }

        // 添加重构操作（基于光标位置）
        var refactorings = GenerateRefactorings(document, request.Range);
        codeActions.AddRange(refactorings);

        return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer(codeActions));
    }

    /// <summary>
    /// 生成快速修复
    /// </summary>
    private List<CommandOrCodeAction> GenerateQuickFixes(Models.DocumentParseResult document, Diagnostic diagnostic)
    {
        var actions = new List<CommandOrCodeAction>();

        // 检查是否是"未定义的符号"错误
        if (diagnostic.Message.Contains("未定义的符号"))
        {
            var symbolName = ExtractSymbolName(diagnostic.Message);
            if (symbolName != null)
            {
                AddCaseCorrection(document, diagnostic, symbolName, actions);

                // 建议1: 定义变量
                actions.Add(new CommandOrCodeAction(new CodeAction
                {
                    Title = $"定义变量 '{symbolName}'",
                    Kind = CodeActionKind.QuickFix,
                    Diagnostics = new Container<Diagnostic>(diagnostic),
                    Edit = new WorkspaceEdit
                    {
                        Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                        {
                            [DocumentUri.From(document.Uri)] =
                            [
                                new TextEdit
                                {
                                    Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                                        new Position(diagnostic.Range.Start.Line, 0),
                                        new Position(diagnostic.Range.Start.Line, 0)
                                    ),
                                    NewText = $"{symbolName} <- null\n"
                                }
                            ]
                        }
                    }
                }));

                // 建议2: 定义函数
                actions.Add(new CommandOrCodeAction(new CodeAction
                {
                    Title = $"定义函数 '{symbolName}'",
                    Kind = CodeActionKind.QuickFix,
                    Diagnostics = new Container<Diagnostic>(diagnostic),
                    Edit = new WorkspaceEdit
                    {
                        Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                        {
                            [DocumentUri.From(document.Uri)] =
                            [
                                new TextEdit
                                {
                                    Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                                        new Position(diagnostic.Range.Start.Line, 0),
                                        new Position(diagnostic.Range.Start.Line, 0)
                                    ),
                                    NewText = $"func {symbolName}() -> void {{\n\t// TODO: 实现\n}}\n\n"
                                }
                            ]
                        }
                    }
                }));

                // 建议3: 从项目模块导出自导入
                AddAutoImportFixes(document, diagnostic, symbolName, actions);
            }
        }
        else if (diagnostic.Message.Contains("推测") || diagnostic.Message.Contains("未找到显式 import"))
        {
            var symbolName = ExtractSymbolName(diagnostic.Message);
            if (symbolName != null)
            {
                AddAutoImportFixes(document, diagnostic, symbolName, actions);
            }
        }

        return actions;
    }

    private static void AddCaseCorrection(Models.DocumentParseResult document, Diagnostic diagnostic,
        string name, List<CommandOrCodeAction> actions)
    {
        var start = diagnostic.Range.Start;
        if (document.RootScope is null || document.Tokens is null) return;
        var index = document.TokenIndex.FindTokenIndexAtExactStart(start.Line, start.Character);
        if (index < 0 || document.Tokens[index].Value != name) return;

        var matches = document.RootScope.GetVisibleSymbols(start.Line, start.Character)
            .Where(symbol => string.Equals(symbol.Name, name, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToList();
        if (matches.Count != 1 || matches[0].Name == name) return;

        var replacement = matches[0].Name;
        actions.Add(new CommandOrCodeAction(new CodeAction
        {
            Title = $"将 '{name}' 更正为 '{replacement}'",
            Kind = CodeActionKind.QuickFix,
            Diagnostics = new Container<Diagnostic>(diagnostic),
            Edit = new WorkspaceEdit
            {
                Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                {
                    [DocumentUri.From(document.Uri)] =
                    [
                        new TextEdit
                        {
                            Range = new(start, new Position(start.Line, start.Character + name.Length)),
                            NewText = replacement
                        }
                    ]
                }
            }
        }));
    }

    private void AddAutoImportFixes(
        Models.DocumentParseResult document,
        Diagnostic diagnostic,
        string symbolName,
        List<CommandOrCodeAction> actions)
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

        var line = (int)diagnostic.Range.Start.Line;
        var column = (int)diagnostic.Range.Start.Character;
        var currentBinding = resolver.ResolveAt(currentFile, line, column);
        if (currentBinding != null && !currentBinding.IsSpeculative)
        {
            return;
        }

        var candidates = resolver.GetExportCandidates(currentFile, symbolName);
        foreach (var (uri, entries) in candidates.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (entries.Count == 0)
            {
                continue;
            }

            var targetFile = entries[0].File;
            var reference = new Models.SourceLocation
            {
                Uri = document.Uri,
                Line = line,
                Column = column,
                EndLine = line,
                EndColumn = column + symbolName.Length
            };

            var plan = AutoImportPlanner.PlanExistingAlias(
                resolver, currentFile, targetFile, symbolName, reference)
                ?? AutoImportPlanner.PlanNewImport(document, currentFile, targetFile, symbolName);
            if (plan == null)
            {
                continue;
            }

            AddPlanAction(document, diagnostic, plan, actions);
        }

        foreach (var (moduleSpecifier, targetFile, _) in resolver.GetPackageExportCandidates(currentFile, symbolName))
        {
            var plan = AutoImportPlanner.PlanExistingAlias(
                resolver, currentFile, targetFile, symbolName, new Models.SourceLocation
                {
                    Uri = document.Uri,
                    Line = line,
                    Column = column,
                    EndLine = line,
                    EndColumn = column + symbolName.Length
                })
                ?? AutoImportPlanner.PlanNewImport(document, currentFile, targetFile, symbolName, moduleSpecifier);
            if (plan == null)
            {
                continue;
            }

            AddPlanAction(document, diagnostic, plan, actions);
        }
    }

    private static void AddPlanAction(
        Models.DocumentParseResult document,
        Diagnostic diagnostic,
        AutoImportPlan plan,
        List<CommandOrCodeAction> actions)
    {
        actions.Add(new CommandOrCodeAction(new CodeAction
        {
            Title = plan.Title,
            Kind = CodeActionKind.QuickFix,
            Diagnostics = new Container<Diagnostic>(diagnostic),
            Edit = new WorkspaceEdit
            {
                Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                {
                    [DocumentUri.From(document.Uri)] = [plan.Edit]
                }
            }
        }));
    }

    /// <summary>
    /// 生成重构操作
    /// </summary>
    private List<CommandOrCodeAction> GenerateRefactorings(Models.DocumentParseResult document, OmniSharp.Extensions.LanguageServer.Protocol.Models.Range range)
    {
        var actions = new List<CommandOrCodeAction>();

        // 提取函数（如果选中了代码）
        if (range.Start.Line != range.End.Line || range.Start.Character != range.End.Character)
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

            actions.Add(new CommandOrCodeAction(action));
        }

        // 提取变量（仅对单行简单赋值右侧的完整表达式放行）
        if (range.Start.Line == range.End.Line && range.Start.Character != range.End.Character)
        {
            var extraction = ExtractVariableAnalyzer.Analyze(document, range);
            if (extraction.IsAllowed && extraction.Edit != null)
            {
                actions.Add(new CommandOrCodeAction(new CodeAction
                {
                    Title = $"提取为变量 '{extraction.VariableName}'",
                    Kind = CodeActionKind.RefactorExtract,
                    Edit = extraction.Edit
                }));
            }
        }

        return actions;
    }

    /// <summary>
    /// 从错误消息中提取符号名称
    /// </summary>
    private string? ExtractSymbolName(string message)
    {
        // 匹配格式: "未定义的符号 'symbolName'"
        var match = System.Text.RegularExpressions.Regex.Match(message, @"'([^']+)'");
        if (match.Success)
        {
            return match.Groups[1].Value;
        }
        return null;
    }
}
