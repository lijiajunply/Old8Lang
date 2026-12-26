using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.LanguageServer.Dsl;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 悬停提示处理器
/// </summary>
public class HoverHandler(
    DocumentManager documentManager,
    WorkspaceIndex? workspaceIndex = null,
    DslEditorService? dsl = null) : IHoverHandler
{
    public HoverRegistrationOptions GetRegistrationOptions(
        HoverCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new HoverRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang")
        };
    }

    public Task<Hover?> Handle(HoverParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri.ToString();
        var document = documentManager.GetDocument(uri);
        if (dsl is not null && CompletionHandler.FindDslPosition(document, request.Position) is { } inside)
        {
            return HoverDslAsync(dsl, uri, inside.Region, inside.Point, cancellationToken);
        }

        if (document?.SymbolTable == null)
        {
            return Task.FromResult<Hover?>(null);
        }

        // 查找光标位置的符号（作用域感知 + 继承/成员链 + 跨文件回退）
        var line = request.Position.Line;
        var column = request.Position.Character;
        var effectiveWorkspace = workspaceIndex ?? documentManager.WorkspaceIndex;
        var resolver = BindingResolver.ForDocument(document, effectiveWorkspace);
        var currentFile = resolver.FindFileByUri(uri);
        var binding = currentFile == null ? null : resolver.ResolveAt(currentFile, line, column);
        if (binding == null)
        {
            var sequenceSymbol = TryResolveSequenceMember(document, request.Position, effectiveWorkspace);
            if (sequenceSymbol != null)
            {
                var sequenceHover = new Hover
                {
                    Contents = new MarkedStringsOrMarkupContent(new MarkupContent
                    {
                        Kind = MarkupKind.Markdown,
                        Value = BuildHoverContent(sequenceSymbol, string.Empty)
                    })
                };
                return Task.FromResult<Hover?>(sequenceHover);
            }

            return Task.FromResult<Hover?>(null);
        }

        // 类型收窄证据：同一标识符使用点若已有收窄类型，优先显示收窄结果。
        var narrowedType = FindNarrowedType(document, binding.Symbol, request.Position);
        // 构建悬停内容（含绑定来源说明）
        var content = BuildHoverContent(binding.Symbol, BuildOriginNote(binding), narrowedType);

        var hover = new Hover
        {
            Contents = new MarkedStringsOrMarkupContent(new MarkupContent
            {
                Kind = MarkupKind.Markdown,
                Value = content
            })
        };

        return Task.FromResult<Hover?>(hover);
    }

    private static async Task<Hover?> HoverDslAsync(
        DslEditorService dsl, string uri, DslRegion region, DslHostPointDto point, CancellationToken cancellationToken)
    {
        var markdown = await dsl.HoverAsync(uri, region, point, cancellationToken).ConfigureAwait(false);
        return string.IsNullOrEmpty(markdown)
            ? null
            : new Hover
            {
                Contents = new MarkedStringsOrMarkupContent(new MarkupContent { Kind = MarkupKind.Markdown, Value = markdown })
            };
    }

    private static Models.SymbolInfo? TryResolveSequenceMember(
        Models.DocumentParseResult document,
        Position position,
        WorkspaceIndex? workspaceIndex)
    {
        var tokens = document.Tokens;
        if (tokens == null || tokens.Count == 0)
        {
            return null;
        }

        var tokenLine = position.Line + 1;
        var tokenColumn = position.Character;
        var cursorIndex = document.TokenIndex.FindLastTokenAtOrBefore(tokenLine - 1, tokenColumn);
        if (cursorIndex < 0 || cursorIndex >= tokens.Count)
        {
            return null;
        }

        var token = tokens[cursorIndex];
        if (token.Type != LangParser.LangTokenType.Identifier || token.Line != tokenLine)
        {
            return null;
        }

        var dotIndex = cursorIndex - 1;
        if (dotIndex < 0 ||
            tokens[dotIndex].Type is not (LangParser.LangTokenType.Dot or LangParser.LangTokenType.QuestionDot))
        {
            return null;
        }

        var analyzer = new MemberChainAnalyzer(document, new Position(0, 0), workspaceIndex);
        var chain = analyzer.AnalyzeChainAtDotIndex(dotIndex);
        if (chain == null)
        {
            return null;
        }

        var found = TypeResolver.FindMember(
            chain.TargetType,
            token.Value,
            document.SymbolTable ?? new Dictionary<string, Models.SymbolInfo>(),
            workspaceIndex,
            document.Uri);
        return found?.Member;
    }

    /// <summary>
    /// 构建悬停提示内容
    /// </summary>
    private static string BuildOriginNote(BindingResult binding)
    {
        var lines = new List<string>();
        if (binding.IsSpeculative)
        {
            lines.Add($"> {binding.Reason ?? "未找到显式导入，按同项目唯一同名声明推测"}；推测绑定不能用于批量重命名。");
        }
        else if (!string.IsNullOrEmpty(binding.ModuleName))
        {
            lines.Add($"> 通过导入 `{binding.ModuleName}` 绑定");
        }

        if (binding.Kind == BindingKind.ModuleAlias)
        {
            lines.Add($"> 模块别名：`{binding.ModuleName}`");
        }

        return lines.Count == 0 ? string.Empty : string.Join("\n", lines) + "\n\n";
    }

    private static string? FindNarrowedType(Models.DocumentParseResult document, Models.SymbolInfo symbol,
        Position position)
    {
        var evidence = document.SemanticResult?.Evidence;
        if (evidence is null) return null;
        var line = position.Line + 1;
        foreach (var item in evidence.Reverse())
        {
            if (!item.IsKnown || item.Kind != "identifier" ||
                !string.Equals(item.Name, symbol.Name, StringComparison.Ordinal)) continue;
            if (item.Line != line) continue;
            if (position.Character < item.Column || position.Character >= item.Column + symbol.Name.Length) continue;
            if (item.TypeName is "unknown" or "") continue;
            return item.TypeName;
        }

        return null;
    }

    private static string BuildHoverContent(Models.SymbolInfo symbol, string originNote, string? narrowedType = null)
    {
        var lines = new List<string>();

        if (!string.IsNullOrEmpty(originNote))
        {
            lines.Add(originNote.TrimEnd());
            lines.Add("");
        }

        // 添加访问修饰符和static标记
        var modifiers = new List<string>();
        if (symbol.AccessModifier != Models.AccessModifier.Public)
        {
            modifiers.Add(symbol.AccessModifier.ToString().ToLowerInvariant());
        }
        if (symbol.IsStatic)
        {
            modifiers.Add("static");
        }
        if (symbol.IsRequired)
        {
            modifiers.Add("required");
        }
        if (symbol.IsRecordField && !symbol.IsSynthetic)
        {
            modifiers.Add("record field");
        }

        // 构建显示类型 - 优先使用符号类型信息
        string displayType;
        if (symbol.Kind == Models.SymbolKind.Method && !string.IsNullOrEmpty(symbol.Name))
        {
            var parameters = string.Join(", ", symbol.Parameters.Select(p =>
                string.IsNullOrEmpty(p.Type) ? p.Name : $"{p.Name}:{p.Type}"));
            displayType = string.IsNullOrEmpty(symbol.Type)
                ? $"{symbol.Name}({parameters})"
                : $"{symbol.Name}({parameters}):{symbol.Type}";
        }
        else if (!string.IsNullOrEmpty(narrowedType) && symbol.Kind is Models.SymbolKind.Variable or Models.SymbolKind.Parameter)
        {
            displayType = $"{symbol.Name}: {narrowedType}";
        }
        else if (!string.IsNullOrEmpty(symbol.Type))
        {
            // 对于变量、参数与具名元组字段，显示 "名称: 类型" 的格式
            displayType = symbol.Kind is Models.SymbolKind.Variable or Models.SymbolKind.Parameter ||
                          (symbol.Kind == Models.SymbolKind.Property && symbol.IsSynthetic)
                ? $"{symbol.Name}: {symbol.Type}"
                : symbol.Type;
        }
        else
        {
            // 如果没有类型信息，使用符号名称和类型构建
            displayType = symbol.Kind switch
            {
                Models.SymbolKind.Variable => $"var {symbol.Name}",
                Models.SymbolKind.Function => $"func {symbol.Name}",
                Models.SymbolKind.Class => $"class {symbol.Name}",
                Models.SymbolKind.Interface => $"interface {symbol.Name}",
                Models.SymbolKind.Enum => $"enum {symbol.Name}",
                Models.SymbolKind.Method => $"func {symbol.Name}",
                Models.SymbolKind.Property => $"{symbol.Name}",
                Models.SymbolKind.TypeAlias => $"type {symbol.Name}",
                _ => symbol.Name
            };
        }

        if (symbol.Kind is Models.SymbolKind.Class or Models.SymbolKind.Interface)
        {
            if (!string.IsNullOrEmpty(symbol.BaseClassName))
            {
                displayType += $" extends {symbol.BaseClassName}";
            }

            if (symbol.InterfaceNames.Count > 0)
            {
                var kw = symbol.IsInterface ? "extends" : "implements";
                displayType += $" {kw} {string.Join(", ", symbol.InterfaceNames)}";
            }

            if (symbol.MixinNames.Count > 0)
            {
                displayType += $" with {string.Join(", ", symbol.MixinNames)}";
            }
        }

        // 添加类型签名
        lines.Add("```old8lang");
        if (modifiers.Count > 0)
        {
            lines.Add($"// {string.Join(" ", modifiers)}");
        }
        lines.Add(displayType);
        lines.Add("```");
        lines.Add("");

        // 如果是成员，显示所属类；合成元组成员没有真实源码位置。
        if (symbol.Parent != null)
        {
            lines.Add(symbol.Parent.IsSynthetic
                ? $"*属于具名元组: `{symbol.Parent.Name}`*"
                : $"*属于类: `{symbol.Parent.Name}`*");
            lines.Add("");
        }

        // 添加文档注释
        if (!string.IsNullOrEmpty(symbol.Documentation))
        {
            lines.Add(symbol.Documentation);
            lines.Add("");
        }

        // 添加位置信息（合成符号没有源码定义位置）
        if (!symbol.IsSynthetic)
        {
            lines.Add($"*定义于 {symbol.Location.Uri}:{symbol.Location.Line + 1}*");
        }

        return string.Join("\n", lines);
    }
}
