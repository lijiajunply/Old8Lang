using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.LanguageServer.Dsl;
using Old8Lang.LanguageServer.Services;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 语义标记处理器 - 提供基于语义的精确语法高亮
/// </summary>
public class SemanticTokensHandler(DocumentManager documentManager, DslEditorService? dsl = null) : SemanticTokensHandlerBase
{
    // 语义标记类型（按LSP协议标准定义）
    // 注意：元素类型必须是 SemanticTokenType 而不是 string。
    // 若声明为 string[]，下面的 Array.IndexOf(TokenTypes, SemanticTokenType.X) 会绑定到
    // 非泛型的 Array.IndexOf(Array, object)，用 Equals 比较 string 与 SemanticTokenType，
    // 结果恒为 -1，ClassifyToken 返回的索引全部为负，整个语义高亮将不会产生任何标记。
    private static readonly SemanticTokenType[] TokenTypes =
    [
        SemanticTokenType.Namespace,   // 0
        SemanticTokenType.Class,       // 1
        SemanticTokenType.Enum,        // 2
        SemanticTokenType.Interface,   // 3
        SemanticTokenType.Struct,      // 4
        SemanticTokenType.TypeParameter, // 5
        SemanticTokenType.Type,        // 6
        SemanticTokenType.Parameter,   // 7
        SemanticTokenType.Variable,    // 8
        SemanticTokenType.Property,    // 9
        SemanticTokenType.EnumMember,  // 10
        SemanticTokenType.Decorator,   // 11
        SemanticTokenType.Event,       // 12
        SemanticTokenType.Function,    // 13
        SemanticTokenType.Method,      // 14
        SemanticTokenType.Macro,       // 15
        SemanticTokenType.Keyword,     // 16
        SemanticTokenType.Modifier,    // 17
        SemanticTokenType.Comment,     // 18
        SemanticTokenType.String,      // 19
        SemanticTokenType.Number,      // 20
        SemanticTokenType.Regexp,      // 21
        SemanticTokenType.Operator     // 22
    ];

    // 语义标记修饰符
    private static readonly string[] TokenModifiers =
    [
        SemanticTokenModifier.Declaration,    // 0
        SemanticTokenModifier.Definition,     // 1
        SemanticTokenModifier.Readonly,       // 2
        SemanticTokenModifier.Static,         // 3
        SemanticTokenModifier.Deprecated,     // 4
        SemanticTokenModifier.Abstract,       // 5
        SemanticTokenModifier.Async,          // 6
        SemanticTokenModifier.Modification,   // 7
        SemanticTokenModifier.Documentation,  // 8
        SemanticTokenModifier.DefaultLibrary  // 9
    ];

    protected override SemanticTokensRegistrationOptions CreateRegistrationOptions(
        SemanticTokensCapability capability, ClientCapabilities clientCapabilities)
    {
        return new SemanticTokensRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang"),
            Legend = new SemanticTokensLegend
            {
                TokenTypes = new Container<SemanticTokenType>(TokenTypes),
                TokenModifiers = new Container<SemanticTokenModifier>(TokenModifiers.Select(m => new SemanticTokenModifier(m)))
            },
            Full = new SemanticTokensCapabilityRequestFull
            {
                Delta = false
            },
            Range = true
        };
    }

    protected override Task<SemanticTokensDocument> GetSemanticTokensDocument(
        ITextDocumentIdentifierParams @params, CancellationToken cancellationToken)
    {
        // 如果 RegistrationOptions 未初始化（例如在测试环境中），创建默认的 Legend
        var legend = RegistrationOptions?.Legend ?? new SemanticTokensLegend
        {
            TokenTypes = new Container<SemanticTokenType>(TokenTypes),
            TokenModifiers = new Container<SemanticTokenModifier>(TokenModifiers.Select(m => new SemanticTokenModifier(m)))
        };

        return Task.FromResult(new SemanticTokensDocument(legend));
    }

    protected override async Task Tokenize(
        SemanticTokensBuilder builder, ITextDocumentIdentifierParams identifier, CancellationToken cancellationToken)
    {
        var document = documentManager.GetDocument(identifier.TextDocument.Uri.ToString());
        if (document == null || document.Tokens == null)
        {
            return;
        }

        // 遍历所有token，生成语义标记；上下文词只在实际语法位置按关键字分类
        var tokens = document.Tokens;
        var contextualKeywordIndices = ContextualKeywordUsageAnalyzer.Analyze(document);
        for (var tokenIndex = 0; tokenIndex < tokens.Count; tokenIndex++)
        {
            var token = tokens[tokenIndex];
            if (token.Type == LangTokenType.RawDslBlock && dsl is not null)
            {
                await PushDslTokensAsync(builder, dsl, document, tokenIndex, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var (tokenTypeIndex, modifiers) = ClassifyToken(token, tokenIndex, document, contextualKeywordIndices);

            if (tokenTypeIndex.HasValue && tokenTypeIndex.Value >= 0 && tokenTypeIndex.Value < TokenTypes.Length)
            {
                var line = token.Line - 1; // 行号 1-based -> 0-based
                var column = token.Column; // 列号本就是 0-based，不能再减 1
                var length = token.Value.Length;

                // Push 方法的签名是: Push(line, column, length, tokenTypeIndex, modifiersBitfield)
                // modifiersBitfield 是一个 int，表示修饰符的位字段
                var modifiersBitfield = 0;
                for (int i = 0; i < modifiers.Length; i++)
                {
                    // 查找修饰符在数组中的索引
                    for (int j = 0; j < TokenModifiers.Length; j++)
                    {
                        if (TokenModifiers[j] == modifiers[i].ToString())
                        {
                            modifiersBitfield |= (1 << j);
                            break;
                        }
                    }
                }

                builder.Push(line, column, length, tokenTypeIndex.Value, modifiersBitfield);
            }
        }
    }

    /// <summary>加入插件给出的高亮；种类未声明、位置无效或互相重叠的片段忽略</summary>
    private static async Task PushDslTokensAsync(
        SemanticTokensBuilder builder, DslEditorService dsl, DocumentParseResult document, int tokenIndex, CancellationToken cancellationToken)
    {
        var region = DslRegion.Find(document).First(item => item.TokenIndex == tokenIndex);
        var tokens = await dsl.TokenizeAsync(document.Uri, region, cancellationToken).ConfigureAwait(false);
        var previousEnd = (Line: 0, Column: 0);
        foreach (var token in tokens.OrderBy(token => (token.Line, token.Column)))
        {
            var kind = Array.FindIndex(TokenTypes, type => type.ToString() == token.Kind);
            if (kind < 0 || region.ToSourceSpan(token.Line, token.Column, token.Length) is not { } span ||
                (span.Line, span.Column).CompareTo(previousEnd) < 0)
            {
                continue;
            }

            builder.Push(span.Line - 1, span.Column, span.Length, kind, 0);
            previousEnd = (span.Line, span.Column + span.Length);
        }
    }

    /// <summary>
    /// 对token进行分类，返回语义类型和修饰符
    /// </summary>
    private (int? tokenType, SemanticTokenModifier[] modifiers) ClassifyToken(
        LangToken token, int tokenIndex, DocumentParseResult document, HashSet<int> contextualKeywordIndices)
    {
        var modifiers = new List<SemanticTokenModifier>();

        switch (token.Type)
        {
            // 关键字
            case LangTokenType.Func:
            case LangTokenType.Async:
            case LangTokenType.Class:
            case LangTokenType.If:
            case LangTokenType.Elif:
            case LangTokenType.Else:
            case LangTokenType.For:
            case LangTokenType.While:
            case LangTokenType.Return:
            case LangTokenType.Break:
            case LangTokenType.Continue:
            case LangTokenType.Switch:
            case LangTokenType.Case:
            case LangTokenType.Default:
            case LangTokenType.Try:
            case LangTokenType.Catch:
            case LangTokenType.Finally:
            case LangTokenType.Throw:
            case LangTokenType.Import:
            case LangTokenType.Extern:
            case LangTokenType.Yield:
            case LangTokenType.Using:
            case LangTokenType.Select:
            case LangTokenType.From:
            case LangTokenType.Record:
            case LangTokenType.Required:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Keyword), modifiers.ToArray());

            // 修饰符
            case LangTokenType.Public:
            case LangTokenType.Private:
            case LangTokenType.Protected:
            case LangTokenType.Static:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Modifier), modifiers.ToArray());

            // 文档注释
            case LangTokenType.DocComment:
                modifiers.Add(new SemanticTokenModifier(SemanticTokenModifier.Documentation));
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Comment), modifiers.ToArray());

            // 字符串
            case LangTokenType.String:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.String), modifiers.ToArray());

            // 数字
            case LangTokenType.Number:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Number), modifiers.ToArray());

            // 运算符
            case LangTokenType.Plus:
            case LangTokenType.Minus:
            case LangTokenType.Star:        // *
            case LangTokenType.Slash:       // /
            case LangTokenType.Percent:     // %
            case LangTokenType.Caret:       // ^
            case LangTokenType.Assignment:
            case LangTokenType.ResultPropagationAssignment:
            case LangTokenType.Equals:      // ==
            case LangTokenType.NotEquals:   // !=
            case LangTokenType.GreaterThan: // >
            case LangTokenType.GreaterThanEquals: // >=
            case LangTokenType.LessThan:    // <
            case LangTokenType.LessThanEquals:    // <=
            case LangTokenType.And:
            case LangTokenType.Or:
            case LangTokenType.Not:
            case LangTokenType.Ampersand:   // &
            case LangTokenType.Pipe:        // |
            case LangTokenType.Xor:
            case LangTokenType.Wavy:        // ~
            case LangTokenType.Dot:
            case LangTokenType.QuestionDot:
            case LangTokenType.DotDot:
            case LangTokenType.Ellipsis:
            case LangTokenType.NullishCoalescing:
            case LangTokenType.Arrow:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Operator), modifiers.ToArray());

            // 标识符 - 上下文关键字在相应语法位置按关键字高亮，其余仍按符号分类
            case LangTokenType.Identifier:
                if (contextualKeywordIndices.Contains(tokenIndex))
                    return (Array.IndexOf(TokenTypes, SemanticTokenType.Keyword), modifiers.ToArray());
                return ClassifyIdentifier(token, document, modifiers);

            default:
                return (null, [.. modifiers]);
        }
    }

    /// <summary>
    /// 对标识符进行语义分类
    /// </summary>
    private (int? tokenType, SemanticTokenModifier[] modifiers) ClassifyIdentifier(
        LangToken token, DocumentParseResult document, List<SemanticTokenModifier> modifiers)
    {
        if (document.SymbolTable == null)
        {
            return (Array.IndexOf(TokenTypes, SemanticTokenType.Variable), modifiers.ToArray());
        }

        // 优先通过词法作用域链与成员链定位符号（准确区分参数、局部遮蔽变量、继承成员等）
        var scoped = SymbolFinder.FindSymbolAtPosition(
            document, token.Line - 1, token.Column, documentManager.WorkspaceIndex);
        if (scoped != null)
        {
            return ClassifySymbol(scoped, modifiers);
        }

        var symbolName = token.Value;

        // 回退到顶层符号表
        if (document.SymbolTable.TryGetValue(symbolName, out var symbol))
        {
            return ClassifySymbol(symbol, modifiers);
        }

        // 回退查找所有类的成员
        foreach (var kvp in document.SymbolTable)
        {
            if (TypeResolver.IsTypeSymbol(kvp.Value))
            {
                if (kvp.Value.Members.TryGetValue(symbolName, out var memberSymbol))
                {
                    return ClassifySymbol(memberSymbol, modifiers);
                }
            }
        }

        // 默认为变量
        return (Array.IndexOf(TokenTypes, SemanticTokenType.Variable), modifiers.ToArray());
    }

    /// <summary>
    /// 根据符号信息分类
    /// </summary>
    private (int? tokenType, SemanticTokenModifier[] modifiers) ClassifySymbol(
        SymbolInfo symbol, List<SemanticTokenModifier> modifiers)
    {
        // 添加静态修饰符
        if (symbol.IsStatic)
        {
            modifiers.Add(new SemanticTokenModifier(SemanticTokenModifier.Static));
        }

        // 根据符号类型分类
        switch (symbol.Kind)
        {
            case Models.SymbolKind.Class:
                modifiers.Add(new SemanticTokenModifier(SemanticTokenModifier.Declaration));
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Class), modifiers.ToArray());

            case Models.SymbolKind.Interface:
                modifiers.Add(new SemanticTokenModifier(SemanticTokenModifier.Declaration));
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Interface), modifiers.ToArray());

            case Models.SymbolKind.Enum:
                modifiers.Add(new SemanticTokenModifier(SemanticTokenModifier.Declaration));
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Enum), modifiers.ToArray());

            case Models.SymbolKind.EnumMember:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.EnumMember), modifiers.ToArray());

            case Models.SymbolKind.Function:
                modifiers.Add(new SemanticTokenModifier(SemanticTokenModifier.Declaration));
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Function), modifiers.ToArray());

            case Models.SymbolKind.Method:
                modifiers.Add(new SemanticTokenModifier(SemanticTokenModifier.Declaration));
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Method), modifiers.ToArray());

            case Models.SymbolKind.Property:
            case Models.SymbolKind.Field:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Property), modifiers.ToArray());

            case Models.SymbolKind.Parameter:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Parameter), modifiers.ToArray());

            case Models.SymbolKind.Variable:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Variable), modifiers.ToArray());

            case Models.SymbolKind.Constant:
                modifiers.Add(new SemanticTokenModifier(SemanticTokenModifier.Readonly));
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Variable), modifiers.ToArray());

            case Models.SymbolKind.Module:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Namespace), modifiers.ToArray());

            default:
                return (Array.IndexOf(TokenTypes, SemanticTokenType.Variable), modifiers.ToArray());
        }
    }
}
