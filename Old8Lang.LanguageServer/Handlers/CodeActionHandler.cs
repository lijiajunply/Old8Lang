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
            }
        }

        return actions;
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
