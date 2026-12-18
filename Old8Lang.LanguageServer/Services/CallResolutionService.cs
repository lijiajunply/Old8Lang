using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>调用点的一个实参：token 区间与可选的命名参数键。</summary>
public sealed record CallArgumentInfo(int StartIndex, int EndIndex, string? Name)
{
    public bool IsNamed => Name != null;
}

/// <summary>
/// 签名帮助、参数名提示与补全共享的调用解析结果。
/// 目标身份优先来自 BindingResolver，成员调用复用 MemberChainAnalyzer；
/// 实参到形参的映射只在能确定时给出，绝不按函数名跨作用域缓存。
/// </summary>
public sealed record CallResolution(
    string FunctionName,
    int NameTokenIndex,
    int OpenIndex,
    int CloseIndex,
    SymbolInfo? Target,
    BindingResult? Binding,
    IReadOnlyList<CallArgumentInfo> Arguments,
    IReadOnlyList<int?> ArgumentToParameter,
    int ActiveArgumentIndex,
    int ActiveParameterIndex,
    bool MappingUncertain,
    bool IsMemberCall,
    bool ShadowedNonCallable,
    string? Reason,
    string? TargetDisplayName = null)
{
    public bool IsResolved => Target != null;
    public IReadOnlyList<SymbolInfo> Parameters => Target?.Parameters ?? [];

    public int? ParameterForArgument(int argumentIndex) =>
        argumentIndex >= 0 && argumentIndex < ArgumentToParameter.Count
            ? ArgumentToParameter[argumentIndex]
            : null;
}

public static class CallResolutionService
{
    public static bool IsMemberCallToken(List<LangToken> tokens, int nameTokenIndex) =>
        nameTokenIndex > 0 && tokens[nameTokenIndex - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot;

    /// <summary>
    /// 查找光标所在的最内层函数调用。返回 name/open/close token 下标与活动实参序号。
    /// 若光标处不是可命名的调用（例如声明或非标识符前导的括号），返回 null。
    /// </summary>
    public static (int NameTokenIndex, int OpenIndex, int CloseIndex, int ActiveArgumentIndex)? FindEnclosingCall(
        DocumentParseResult document,
        int line,
        int column)
    {
        var tokens = document.Tokens;
        if (tokens == null || tokens.Count == 0)
        {
            return null;
        }

        var cursorIndex = document.TokenIndex.FindLastTokenAtOrBefore(line, column);
        if (cursorIndex < 0)
        {
            return null;
        }

        // 光标位于右括号之后时，仍停留在刚刚结束的调用内，便于关闭括号后继续查看。
        var startIndex = cursorIndex;
        if (tokens[startIndex].Type == LangTokenType.RightParen)
        {
            startIndex--;
        }

        var depth = 0;
        var commaCount = 0;
        for (var i = startIndex; i >= 0; i--)
        {
            var token = tokens[i];
            if (token.Type == LangTokenType.RightParen)
            {
                depth++;
            }
            else if (token.Type == LangTokenType.LeftParen)
            {
                if (depth == 0)
                {
                    if (i > 0 &&
                        tokens[i - 1].Type == LangTokenType.Identifier &&
                        !IsDeclarationParen(tokens, i - 1))
                    {
                        var close = FindMatchingParen(tokens, i);
                        if (close < 0)
                        {
                            close = tokens.Count - 1;
                        }

                        return (i - 1, i, close, commaCount);
                    }

                    return null;
                }

                depth--;
            }
            else if (token.Type == LangTokenType.Comma && depth == 0)
            {
                commaCount++;
            }
        }

        return null;
    }

    public static bool IsDeclarationParen(List<LangToken> tokens, int nameTokenIndex)
    {
        if (nameTokenIndex <= 0)
        {
            return false;
        }

        var previous = tokens[nameTokenIndex - 1];
        if (previous.Type is LangTokenType.Func or LangTokenType.Class or LangTokenType.Interface or LangTokenType.Enum)
        {
            return true;
        }

        // async func name(...)
        return previous.Type == LangTokenType.Identifier &&
               string.Equals(previous.Value, "async", StringComparison.Ordinal) &&
               nameTokenIndex > 1 &&
               tokens[nameTokenIndex - 2].Type is LangTokenType.Func;
    }

    public static int FindMatchingParen(List<LangToken> tokens, int openIndex)
    {
        var depth = 0;
        for (var i = openIndex; i < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.LeftParen)
            {
                depth++;
            }
            else if (tokens[i].Type == LangTokenType.RightParen)
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    public static List<CallArgumentInfo> SplitArguments(List<LangToken> tokens, int openIndex, int closeIndex)
    {
        var args = new List<CallArgumentInfo>();
        var end = closeIndex < 0 ? tokens.Count : closeIndex;
        var parenDepth = 0;
        var bracketDepth = 0;
        var braceDepth = 0;
        var currentStart = -1;
        var currentEnd = -1;
        var currentName = (string?)null;
        var currentTokens = new List<int>();

        void Flush()
        {
            if (currentStart < 0)
            {
                return;
            }

            if (currentName == null && currentTokens.Count >= 2)
            {
                var first = tokens[currentTokens[0]];
                var second = tokens[currentTokens[1]];
                if (first.Type == LangTokenType.Identifier && second.Type == LangTokenType.Colon)
                {
                    currentName = first.Value;
                }
            }

            args.Add(new CallArgumentInfo(currentStart, currentEnd, currentName));
            currentStart = -1;
            currentEnd = -1;
            currentName = null;
            currentTokens.Clear();
        }

        for (var i = openIndex + 1; i < end; i++)
        {
            var token = tokens[i];
            if (parenDepth == 0 && bracketDepth == 0 && braceDepth == 0 &&
                token.Type == LangTokenType.Comma)
            {
                Flush();
                continue;
            }

            if (currentStart < 0)
            {
                if (token.Type == LangTokenType.Comma)
                {
                    continue;
                }

                currentStart = i;
            }

            currentEnd = i + 1;
            currentTokens.Add(i);
            switch (token.Type)
            {
                case LangTokenType.LeftParen: parenDepth++; break;
                case LangTokenType.RightParen: parenDepth--; break;
                case LangTokenType.LeftBracket: bracketDepth++; break;
                case LangTokenType.RightBracket: bracketDepth--; break;
                case LangTokenType.LeftBrace: braceDepth++; break;
                case LangTokenType.RightBrace: braceDepth--; break;
            }
        }

        Flush();
        return args;
    }

    public static CallResolution? ResolveAt(
        DocumentParseResult document,
        Position position,
        WorkspaceIndex? workspaceIndex)
    {
        var located = FindEnclosingCall(document, (int)position.Line, (int)position.Character);
        if (located == null)
        {
            return null;
        }

        var resolution = Resolve(
            document,
            located.Value.NameTokenIndex,
            located.Value.OpenIndex,
            located.Value.CloseIndex,
            located.Value.ActiveArgumentIndex,
            workspaceIndex);
        return resolution;
    }

    public static CallResolution? ResolveCallToken(
        DocumentParseResult document,
        int nameTokenIndex,
        WorkspaceIndex? workspaceIndex)
    {
        var tokens = document.Tokens;
        if (tokens == null || nameTokenIndex < 0 || nameTokenIndex >= tokens.Count)
        {
            return null;
        }

        var openIndex = nameTokenIndex + 1;
        if (openIndex >= tokens.Count || tokens[openIndex].Type != LangTokenType.LeftParen)
        {
            return null;
        }

        var closeIndex = FindMatchingParen(tokens, openIndex);
        return Resolve(document, nameTokenIndex, openIndex, closeIndex, -1, workspaceIndex);
    }

    private static CallResolution Resolve(
        DocumentParseResult document,
        int nameTokenIndex,
        int openIndex,
        int closeIndex,
        int activeArgumentIndex,
        WorkspaceIndex? workspaceIndex)
    {
        var tokens = document.Tokens!;
        var nameToken = tokens[nameTokenIndex];
        var functionName = nameToken.Value;
        var isMemberCall = IsMemberCallToken(tokens, nameTokenIndex);
        var arguments = SplitArguments(tokens, openIndex, closeIndex);
        var effectiveClose = closeIndex < 0 ? tokens.Count - 1 : closeIndex;

        var resolver = BindingResolver.ForDocument(document, workspaceIndex);
        var currentFile = resolver.FindFileByUri(document.Uri);
        BindingResult? binding = currentFile == null ? null : resolver.ResolveToken(currentFile, nameTokenIndex);

        SymbolInfo? target = null;
        var shadowedNonCallable = false;
        string? reason = null;

        if (isMemberCall && binding != null && binding.Kind is BindingKind.Member or BindingKind.ModuleAliasMember)
        {
            target = binding.Symbol;
        }

        if (target == null && !isMemberCall && binding != null)
        {
            if (binding.Symbol.Kind is SymbolKind.Function or SymbolKind.Method or SymbolKind.Class)
            {
                target = binding.Symbol;
            }
            else
            {
                shadowedNonCallable = true;
                reason = "同名局部符号不是可调用目标";
            }
        }

        if (target == null && binding == null && !isMemberCall &&
            workspaceIndex != null &&
            workspaceIndex.TryResolveSymbol(functionName, document.Uri, out var workspaceSymbol, out _) &&
            workspaceSymbol != null &&
            workspaceSymbol.Kind is SymbolKind.Function or SymbolKind.Method or SymbolKind.Class)
        {
            target = workspaceSymbol;
        }

        // 内置错误构造式没有符号表声明，用合成初始化签名提供命名参数提示
        if (target == null && binding == null && !isMemberCall)
        {
            target = BuiltInErrorSupport.TryGetConstructor(functionName);
        }

        if (target == null && isMemberCall)
        {
            var analyzer = new MemberChainAnalyzer(
                document,
                new Position(Math.Max(0, (int)nameToken.Line - 1), Math.Max(0, nameToken.Column)),
                workspaceIndex);
            var chain = analyzer.AnalyzeChainAtDotIndex(nameTokenIndex - 1);
            if (chain == null)
            {
                reason = "接收者类型未知";
            }
            else if (chain.IsStaticAccess || chain.TargetType != null)
            {
                var found = TypeResolver.FindMember(
                    chain.TargetType,
                    functionName,
                    document.SymbolTable ?? new Dictionary<string, SymbolInfo>(),
                    workspaceIndex,
                    document.Uri);
                if (found != null)
                {
                    target = found.Value.Member;
                }
                else
                {
                    reason = $"类型 {chain.TargetType.Name} 上没有成员 {functionName}";
                }
            }
        }

        // 构造函数没有 init 时仍可显示类名签名（空参数列表）。
        string? targetDisplayName = null;
        if (target is { Kind: SymbolKind.Class })
        {
            var initFound = TypeResolver.FindMember(
                target,
                "init",
                document.SymbolTable ?? new Dictionary<string, SymbolInfo>(),
                workspaceIndex,
                document.Uri);
            if (initFound != null)
            {
                targetDisplayName = target.Name;
                target = initFound.Value.Member;
            }
        }

        if (target != null && target.Kind is not (SymbolKind.Function or SymbolKind.Method))
        {
            target = null;
            reason ??= "目标不是函数或方法";
        }

        var parameters = target?.Parameters ?? [];
        var (argumentToParameter, mappingUncertain) = MapArguments(arguments, parameters);

        if (activeArgumentIndex < 0)
        {
            activeArgumentIndex = Math.Max(0, arguments.Count - 1);
            if (arguments.Count == 0)
            {
                activeArgumentIndex = 0;
            }
        }

        var activeParameter = activeArgumentIndex >= 0 && activeArgumentIndex < argumentToParameter.Count
            ? argumentToParameter[activeArgumentIndex]
            : null;
        if (activeParameter == null && !mappingUncertain)
        {
            activeParameter = arguments.Count < parameters.Count
                ? Math.Max(0, arguments.Count)
                : Math.Max(0, parameters.Count - 1);
        }

        return new CallResolution(
            functionName,
            nameTokenIndex,
            openIndex,
            effectiveClose,
            target,
            binding,
            arguments,
            argumentToParameter,
            activeArgumentIndex,
            Math.Max(0, activeParameter ?? 0),
            mappingUncertain,
            isMemberCall,
            shadowedNonCallable,
            reason,
            targetDisplayName);
    }

    public static (List<int?> Mapping, bool Uncertain) MapArguments(
        IReadOnlyList<CallArgumentInfo> arguments,
        IReadOnlyList<SymbolInfo> parameters)
    {
        var mapping = new List<int?>(arguments.Count);
        for (var i = 0; i < arguments.Count; i++)
        {
            mapping.Add(null);
        }

        if (parameters.Count == 0)
        {
            return (mapping, arguments.Count > 0);
        }

        var uncertain = false;
        var used = new HashSet<int>();
        var positionalIndex = 0;
        var seenNamed = false;
        var last = parameters.Count - 1;
        var hasParams = parameters[last].IsParams;

        for (var i = 0; i < arguments.Count; i++)
        {
            var arg = arguments[i];
            if (arg.Name != null)
            {
                seenNamed = true;
                var matches = new List<int>();
                for (var p = 0; p < parameters.Count; p++)
                {
                    if (string.Equals(parameters[p].Name, arg.Name, StringComparison.Ordinal))
                    {
                        matches.Add(p);
                    }
                }

                if (matches.Count == 1 && used.Add(matches[0]))
                {
                    mapping[i] = matches[0];
                }
                else
                {
                    uncertain = true;
                }
            }
            else
            {
                if (seenNamed)
                {
                    // 位置实参出现在命名实参之后，语言本身不允许，映射不唯一。
                    uncertain = true;
                }

                int? parameterIndex;
                if (positionalIndex < parameters.Count)
                {
                    parameterIndex = positionalIndex;
                }
                else if (hasParams)
                {
                    parameterIndex = last;
                }
                else
                {
                    parameterIndex = null;
                    uncertain = true;
                }

                positionalIndex++;
                if (parameterIndex is int pIndex)
                {
                    if (used.Add(pIndex))
                    {
                        mapping[i] = pIndex;
                    }
                    else
                    {
                        uncertain = true;
                    }
                }
            }
        }

        return (mapping, uncertain);
    }
}
