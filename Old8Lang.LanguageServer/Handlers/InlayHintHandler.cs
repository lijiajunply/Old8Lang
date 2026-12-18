using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Semantic;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 参数名内联提示处理器：使用共享调用解析，仅在目标与实参映射确定时标注。
/// 命名实参、实参与形参同名、未知接收者和映射不唯一的参数一律省略。
/// </summary>
public class InlayHintHandler(
    DocumentManager documentManager,
    WorkspaceIndex? workspaceIndex = null,
    WorkspaceConfigurationStore? configurationStore = null)
    : IInlayHintsHandler
{
    public Task<InlayHintContainer?> Handle(InlayHintParams request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uri = request.TextDocument.Uri.ToString();
        var document = documentManager.GetDocument(uri);
        var hints = new List<InlayHint>();

        if (document?.Tokens == null || document.SymbolTable == null)
        {
            return Task.FromResult<InlayHintContainer?>(new InlayHintContainer(hints));
        }

        var tokens = document.Tokens;
        var effectiveWorkspace = workspaceIndex ?? documentManager.WorkspaceIndex;
        var config = (configurationStore ?? documentManager.ConfigurationStore)
            ?.GetForUri(uri, effectiveWorkspace?.Roots);
        var startLine = Math.Max(0, (int)request.Range.Start.Line - 8);
        var endLine = (int)request.Range.End.Line;
        var (startIdx, endIdx) = document.TokenIndex.GetTokenRangeForLines(startLine, endLine);

        if (config?.ParameterHintsEnabled != false)
        {
            CollectParameterHints(request, document, tokens, effectiveWorkspace, startIdx, endIdx, hints);
        }

        if (config?.InferredTypeHintsEnabled == true)
        {
            CollectSemanticTypeHints(request, document, tokens, startIdx, endIdx, hints);
            CollectInferredTypeHints(request, tokens, startIdx, endIdx, hints);
        }

        return Task.FromResult<InlayHintContainer?>(new InlayHintContainer(hints));
    }

    private static void CollectParameterHints(
        InlayHintParams request,
        DocumentParseResult document,
        List<LangToken> tokens,
        WorkspaceIndex? effectiveWorkspace,
        int startIdx,
        int endIdx,
        List<InlayHint> hints)
    {
        for (var i = startIdx; i < endIdx; i++)
        {
            var token = tokens[i];
            if (token.Type != LangTokenType.Identifier ||
                i + 1 >= tokens.Count ||
                tokens[i + 1].Type != LangTokenType.LeftParen ||
                CallResolutionService.IsDeclarationParen(tokens, i))
            {
                continue;
            }

            var resolution = CallResolutionService.ResolveCallToken(document, i, effectiveWorkspace);
            if (resolution?.Target == null)
            {
                continue;
            }

            var parameters = resolution.Target.Parameters;
            if (parameters.Count == 0 || !IsArityCompatible(resolution, parameters))
            {
                continue;
            }

            for (var argumentIndex = 0; argumentIndex < resolution.Arguments.Count; argumentIndex++)
            {
                var argument = resolution.Arguments[argumentIndex];
                if (argument.IsNamed)
                {
                    continue;
                }

                var parameterIndex = resolution.ParameterForArgument(argumentIndex);
                if (parameterIndex is not int mapped || mapped < 0 || mapped >= parameters.Count)
                {
                    continue;
                }

                // 实参与形参同名时标注没有信息量。
                if (IsSameNameArgument(tokens, argument, parameters[mapped].Name))
                {
                    continue;
                }

                if (resolution.MappingUncertain && argumentIndex >= parameters.Count)
                {
                    continue;
                }

                var argumentToken = tokens[argument.StartIndex];
                var position = new Position(argumentToken.Line - 1, argumentToken.Column);
                if (!IsInRequestedRange(position, request.Range))
                {
                    continue;
                }

                var parameter = parameters[mapped];
                hints.Add(new InlayHint
                {
                    Position = position,
                    Label = new StringOrInlayHintLabelParts($"{parameter.Name}:"),
                    Kind = InlayHintKind.Parameter,
                    PaddingRight = true,
                    Tooltip = string.IsNullOrEmpty(parameter.Type)
                        ? null
                        : $"{parameter.Name}: {parameter.Type}"
                });
            }
        }
    }

    private static void CollectSemanticTypeHints(
        InlayHintParams request,
        DocumentParseResult document,
        List<LangToken> tokens,
        int startIdx,
        int endIdx,
        List<InlayHint> hints)
    {
        var evidence = document.SemanticResult?.Evidence;
        if (evidence is null || evidence.Count == 0)
        {
            return;
        }

        var tokenByPosition = new Dictionary<(int Line, int Column), int>();
        for (var i = startIdx; i < endIdx && i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Type == LangTokenType.Identifier)
            {
                tokenByPosition[(token.Line, token.Column)] = i;
            }
        }

        var seenPositions = new HashSet<(int Line, int Character)>();
        foreach (var item in evidence)
        {
            if (!item.IsKnown ||
                item.EvidenceKind == TypeEvidenceKind.ExplicitAnnotation)
            {
                continue;
            }

            if (item.TypeName is "unknown" or "dynamic" or "any" or "object" or "obj" or "void")
            {
                continue;
            }

            var kind = item.Kind;
            if (kind is not ("lambda-parameter" or "parameter" or "identifier"))
            {
                continue;
            }

            if (!tokenByPosition.TryGetValue((item.Line, item.Column), out var tokenIndex))
            {
                continue;
            }

            var token = tokens[tokenIndex];
            if (!string.Equals(token.Value, item.Name, StringComparison.Ordinal))
            {
                continue;
            }

            LangToken? next = tokenIndex + 1 < tokens.Count ? tokens[tokenIndex + 1] : null;
            var eligible = kind switch
            {
                "lambda-parameter" => next is { Line: var line, Type: var nextType } &&
                                      line == token.Line &&
                                      nextType is LangTokenType.RightParen or LangTokenType.Comma,
                "parameter" => next is { Line: var line, Type: var nextType } &&
                               line == token.Line &&
                               nextType is LangTokenType.RightParen or LangTokenType.Comma,
                "identifier" => next is { Line: var line, Type: var nextType } &&
                                line == token.Line &&
                                nextType == LangTokenType.Assignment,
                _ => false
            };
            if (!eligible)
            {
                continue;
            }

            var position = new Position(token.Line - 1, token.Column + token.Value.Length);
            if (!IsInRequestedRange(position, request.Range) ||
                !seenPositions.Add(((int)position.Line, (int)position.Character)))
            {
                continue;
            }

            hints.Add(new InlayHint
            {
                Position = position,
                Label = new StringOrInlayHintLabelParts($": {item.TypeName}"),
                Kind = InlayHintKind.Type,
                PaddingLeft = true,
                Tooltip = string.IsNullOrEmpty(item.Reason) ? null : item.Reason
            });
        }
    }

    private static void CollectInferredTypeHints(
        InlayHintParams request,
        List<LangToken> tokens,
        int startIdx,
        int endIdx,
        List<InlayHint> hints)
    {
        var existingPositions = hints
            .Where(h => h.Kind == InlayHintKind.Type)
            .Select(h => ((int)h.Position.Line, (int)h.Position.Character))
            .ToHashSet();
        for (var i = startIdx; i + 2 < endIdx && i + 2 < tokens.Count; i++)
        {
            var identifier = tokens[i];
            if (identifier.Type != LangTokenType.Identifier ||
                tokens[i + 1].Type != LangTokenType.Assignment)
            {
                continue;
            }

            if (i > 0 && tokens[i - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot or LangTokenType.Colon)
            {
                continue;
            }

            var literal = tokens[i + 2];
            string? inferred = literal.Type switch
            {
                LangTokenType.Number => literal.Value.Contains('.') || literal.Value.Contains('e', StringComparison.OrdinalIgnoreCase)
                    ? "double"
                    : "int",
                LangTokenType.String => "string",
                LangTokenType.Char => "char",
                LangTokenType.True or LangTokenType.False => "bool",
                _ => null
            };
            if (inferred == null)
            {
                continue;
            }

            // 只看简单字面量初始化，后续 token 仍属于同一语句时可能不是声明初始值。
            if (i + 3 < tokens.Count && tokens[i + 3].Line == literal.Line)
            {
                var next = tokens[i + 3].Type;
                if (next is not (LangTokenType.Semicolon or LangTokenType.RightBrace or LangTokenType.RightParen))
                {
                    continue;
                }
            }

            var position = new Position(identifier.Line - 1, identifier.Column + identifier.Value.Length);
            if (!IsInRequestedRange(position, request.Range) ||
                existingPositions.Contains(((int)position.Line, (int)position.Character)))
            {
                continue;
            }

            hints.Add(new InlayHint
            {
                Position = position,
                Label = new StringOrInlayHintLabelParts($": {inferred}"),
                Kind = InlayHintKind.Type,
                PaddingLeft = true
            });
        }
    }

    public InlayHintRegistrationOptions GetRegistrationOptions(
        InlayHintClientCapabilities capability,
        ClientCapabilities clientCapabilities)
    {
        return new InlayHintRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang"),
            ResolveProvider = false
        };
    }

    private static bool IsArityCompatible(CallResolution resolution, IReadOnlyList<SymbolInfo> parameters)
    {
        var hasParams = parameters.Any(p => p.IsParams);
        var required = parameters.Count(p => !p.HasDefaultValue && !p.IsParams);
        if (resolution.Arguments.Count > parameters.Count && !hasParams)
        {
            return false;
        }

        if (resolution.Arguments.Count < required)
        {
            // 命名实参可能补上非顺序参数，由映射结果判断是否满足必需参数。
            var provided = resolution.ArgumentToParameter
                .Where(p => p.HasValue)
                .Select(p => p!.Value)
                .ToHashSet();
            var missingRequired = false;
            for (var i = 0; i < parameters.Count; i++)
            {
                if (!parameters[i].HasDefaultValue && !parameters[i].IsParams && !provided.Contains(i))
                {
                    missingRequired = true;
                    break;
                }
            }

            return !missingRequired;
        }

        return true;
    }

    private static bool IsSameNameArgument(List<LangToken> tokens, CallArgumentInfo argument, string parameterName)
    {
        if (argument.EndIndex - argument.StartIndex != 1)
        {
            return false;
        }

        var token = tokens[argument.StartIndex];
        return token.Type == LangTokenType.Identifier &&
               string.Equals(token.Value, parameterName, StringComparison.Ordinal);
    }

    private static bool IsInRequestedRange(Position position, OmniSharp.Extensions.LanguageServer.Protocol.Models.Range range)
    {
        if (position.Line < range.Start.Line || position.Line > range.End.Line)
        {
            return false;
        }

        if (position.Line == range.Start.Line && position.Character < range.Start.Character)
        {
            return false;
        }

        if (position.Line == range.End.Line && position.Character > range.End.Character)
        {
            return false;
        }

        return true;
    }
}
