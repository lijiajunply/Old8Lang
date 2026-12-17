using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>影响列表中的一条位置记录。</summary>
public sealed record SignatureLocation(
    string Uri,
    SourceLocation Location,
    string Kind,
    string? Reason,
    string? Snippet,
    int TokenIndex = -1,
    string? Name = null,
    string? CallTarget = null);

/// <summary>一次函数签名影响分析的内部结果。</summary>
public sealed record SignatureFunctionAnalysis(
    SymbolInfo? Target,
    string? TargetFileUri,
    bool TargetResolved,
    bool TargetSpeculative,
    bool IsIndexComplete,
    string? IndexIncompleteReason,
    List<SignatureLocation> Declarations,
    List<SignatureLocation> DirectCalls,
    List<SignatureLocation> UncertainCandidates,
    List<SignatureLocation> UnwritableTargets,
    bool IsExported,
    bool IsEscaped,
    bool HasCrossFileConsumers,
    string? ResolutionFailure,
    bool HasFunctionScope)
{
    public int TotalCount => Declarations.Count + DirectCalls.Count + UncertainCandidates.Count + UnwritableTargets.Count;
}

/// <summary>参数改名的规划结果；拒绝时 Locations 为空。</summary>
public sealed record ParameterRenamePlan(
    bool IsAllowed,
    bool IsApplicable,
    string? Reason,
    SymbolInfo? Function,
    SymbolInfo? Parameter,
    List<SourceLocation> Locations,
    string? NewName)
{
    public static ParameterRenamePlan NotApplicable() => new(false, false, null, null, null, [], null);

    public static ParameterRenamePlan Refused(
        SymbolInfo? function,
        SymbolInfo? parameter,
        string reason,
        string? newName = null) => new(false, true, reason, function, parameter, [], newName);

    public static ParameterRenamePlan Success(
        SymbolInfo function,
        SymbolInfo parameter,
        string newName,
        List<SourceLocation> locations) => new(true, true, null, function, parameter, locations, newName);
}

/// <summary>完整的签名影响分析及可选的参数改名预览计划。</summary>
public sealed record SignatureImpactResult(
    SignatureFunctionAnalysis Analysis,
    SymbolInfo? Parameter,
    ParameterRenamePlan? PreviewPlan);

/// <summary>
/// 更改签名（J1/J2）分析器：只读分类声明、直接调用、无法确认的动态候选与不可写目标；
/// 限制性参数改名的安全子集为当前文件顶层非导出、无逃逸、无嵌套遮蔽冲突的函数参数，
/// 同步参数声明、函数体引用及已绑定直接调用的命名实参，任一不确定项整组拒绝且零编辑。
/// </summary>
public static class ChangeSignatureAnalyzer
{
    // 上下文关键字保留同名标识符兼容，不进入改名禁用词表；全局保留关键字（含 record/required）禁止作为改名目标
    private static readonly HashSet<string> KeywordNames = Enum.GetNames<KeywordType>()
        .Select(name => name.ToLowerInvariant())
        .ToHashSet(StringComparer.Ordinal);

    public static bool IsValidIdentifier(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        if (name!.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        for (var i = 1; i < name.Length; i++)
        {
            if (!(char.IsLetterOrDigit(name[i]) || name[i] == '_'))
            {
                return false;
            }
        }

        return !KeywordNames.Contains(name);
    }

    /// <summary>在给定 LSP 位置分析目标函数的签名影响，并可按需规划参数改名预览。</summary>
    public static SignatureImpactResult Analyze(
        DocumentParseResult document,
        int line,
        int column,
        WorkspaceIndex? workspaceIndex,
        string? parameterName = null,
        string? newName = null)
    {
        var resolver = BindingResolver.ForDocument(document, workspaceIndex);
        var currentFile = resolver.FindFileByUri(document.Uri);
        if (currentFile == null)
        {
            var failed = EmptyAnalysis("无法定位当前文件。");
            return new SignatureImpactResult(failed, null, null);
        }

        var target = ResolveTarget(document, line, column, resolver, currentFile, workspaceIndex);
        if (target.Function == null)
        {
            var failed = EmptyAnalysis(target.FailureReason ?? "光标位置不是函数、方法或参数。");
            return new SignatureImpactResult(failed, null, null);
        }

        var targetFile = resolver.FindFileByUri(target.Function.Location.Uri)
                         ?? (string.Equals(target.Function.Location.Uri, document.Uri, StringComparison.Ordinal)
                             ? currentFile
                             : null);
        if (targetFile == null)
        {
            var failed = EmptyAnalysis("无法定位目标函数所在文件。");
            return new SignatureImpactResult(failed, null, null);
        }

        var analysis = AnalyzeFunction(target.Function, targetFile, resolver, currentFile, workspaceIndex);
        if (target.Speculative)
        {
            analysis = analysis with { TargetSpeculative = true };
        }

        var parameter = ResolveParameterForPreview(analysis, target, parameterName);

        ParameterRenamePlan? preview = null;
        if (!string.IsNullOrEmpty(newName))
        {
            if (parameter == null)
            {
                preview = ParameterRenamePlan.Refused(
                    target.Function,
                    null,
                    string.IsNullOrEmpty(parameterName)
                        ? "无法确定要改名的参数。"
                        : $"函数 '{target.Function.Name}' 上不存在参数 '{parameterName}'。",
                    newName);
            }
            else
            {
                preview = PlanRenameFromAnalysis(
                    document,
                    currentFile,
                    targetFile,
                    resolver,
                    analysis,
                    target.Function,
                    parameter,
                    newName!);
            }
        }

        return new SignatureImpactResult(analysis, parameter, preview);
    }

    /// <summary>
    /// 若光标处于参数声明、参数引用或已绑定目标函数的命名实参键上，规划受限参数改名。
    /// 非参数目标返回 IsApplicable=false，由调用方继续原有重命名流程。
    /// </summary>
    public static ParameterRenamePlan PlanParameterRenameAtCursor(
        DocumentParseResult document,
        int line,
        int column,
        string newName,
        WorkspaceIndex? workspaceIndex)
    {
        var resolver = BindingResolver.ForDocument(document, workspaceIndex);
        var currentFile = resolver.FindFileByUri(document.Uri);
        if (currentFile == null)
        {
            return ParameterRenamePlan.NotApplicable();
        }

        var target = ResolveTarget(document, line, column, resolver, currentFile, workspaceIndex);
        if (target.Function == null || target.Parameter == null)
        {
            return ParameterRenamePlan.NotApplicable();
        }

        var targetFile = resolver.FindFileByUri(target.Function.Location.Uri)
                         ?? (string.Equals(target.Function.Location.Uri, document.Uri, StringComparison.Ordinal)
                             ? currentFile
                             : null);
        if (targetFile == null)
        {
            return ParameterRenamePlan.Refused(target.Function, target.Parameter, "无法定位目标函数所在文件。", newName);
        }

        var analysis = AnalyzeFunction(target.Function, targetFile, resolver, currentFile, workspaceIndex);
        if (target.Speculative)
        {
            analysis = analysis with { TargetSpeculative = true };
        }

        return PlanRenameFromAnalysis(
            document,
            currentFile,
            targetFile,
            resolver,
            analysis,
            target.Function,
            target.Parameter,
            newName);
    }

    private static SignatureFunctionAnalysis EmptyAnalysis(string reason)
    {
        return new SignatureFunctionAnalysis(
            null,
            null,
            false,
            false,
            true,
            null,
            [],
            [],
            [],
            [],
            false,
            false,
            false,
            reason,
            false);
    }

    private sealed record TargetResolution(
        SymbolInfo? Function,
        SymbolInfo? Parameter,
        bool Speculative,
        string? FailureReason);

    private static TargetResolution ResolveTarget(
        DocumentParseResult document,
        int line,
        int column,
        BindingResolver resolver,
        IndexedFile currentFile,
        WorkspaceIndex? workspaceIndex)
    {
        var tokenMatch = document.TokenIndex?.FindTokenAtPosition(line, column);
        var binding = resolver.ResolveAt(currentFile, line, column);
        var symbol = SymbolFinder.FindSymbolAtPosition(document, line, column, workspaceIndex);

        if (binding?.Symbol.Kind == SymbolKind.Parameter)
        {
            var function = FindFunctionForParameter(document, currentFile, binding.Symbol, workspaceIndex);
            if (function != null)
            {
                return new TargetResolution(function, binding.Symbol, binding.IsSpeculative, null);
            }
        }

        if (binding?.Symbol.Kind is SymbolKind.Function or SymbolKind.Method)
        {
            return new TargetResolution(binding.Symbol, null, binding.IsSpeculative, null);
        }

        if (symbol?.Kind == SymbolKind.Parameter)
        {
            var function = FindFunctionForParameter(document, currentFile, symbol, workspaceIndex);
            if (function != null)
            {
                return new TargetResolution(function, symbol, binding?.IsSpeculative ?? false, null);
            }
        }

        if (symbol?.Kind is SymbolKind.Function or SymbolKind.Method)
        {
            return new TargetResolution(symbol, null, binding?.IsSpeculative ?? false, null);
        }

        if (binding is { IsSpeculative: true } &&
            binding.Symbol.Kind is SymbolKind.Function or SymbolKind.Method)
        {
            return new TargetResolution(binding.Symbol, null, true, null);
        }

        // 命名实参键本身不是绑定引用；尝试经最内层调用解析到目标函数与参数。
        if (tokenMatch != null && tokenMatch.Value.Token.Type == LangTokenType.Identifier)
        {
            var token = tokenMatch.Value.Token;
            var tokenIndex = tokenMatch.Value.Index;
            var tokens = document.Tokens;
            if (tokens != null &&
                tokenIndex + 1 < tokens.Count &&
                tokens[tokenIndex + 1].Type == LangTokenType.Colon)
            {
                var callLocated = CallResolutionService.FindEnclosingCall(document, line, column);
                if (callLocated != null)
                {
                    var call = CallResolutionService.ResolveCallToken(document, callLocated.Value.NameTokenIndex, workspaceIndex);
                    if (call?.Target != null &&
                        call.Target.Kind is SymbolKind.Function or SymbolKind.Method)
                    {
                        var arg = call.Arguments.FirstOrDefault(a =>
                            a.Name != null &&
                            string.Equals(a.Name, token.Value, StringComparison.Ordinal) &&
                            a.StartIndex == tokenIndex);
                        if (arg != null)
                        {
                            var parameter = call.Target.Parameters.FirstOrDefault(p =>
                                string.Equals(p.Name, token.Value, StringComparison.Ordinal));
                            if (parameter != null)
                            {
                                var function = FindFunctionForParameter(document, currentFile, parameter, workspaceIndex)
                                               ?? call.Target;
                                return new TargetResolution(function, parameter, call.Binding?.IsSpeculative ?? false, null);
                            }
                        }
                    }
                }
            }
        }

        return new TargetResolution(null, null, false, "光标位置不是函数、方法或参数。");
    }

    private static SymbolInfo? FindFunctionForParameter(
        DocumentParseResult document,
        IndexedFile currentFile,
        SymbolInfo parameter,
        WorkspaceIndex? workspaceIndex)
    {
        if (parameter.Parent != null &&
            parameter.Parent.Kind is SymbolKind.Function or SymbolKind.Method)
        {
            return parameter.Parent;
        }

        // 兼容复制出的参数符号没有 Parent 的情况：按声明位置定位所属函数。
        if (document.RootScope != null)
        {
            foreach (var scope in document.RootScope.EnumerateAllScopes())
            {
                if (scope.OwnerSymbol != null &&
                    scope.OwnerSymbol.Parameters.Any(p => SymbolFinder.IsSameSymbol(p, parameter)))
                {
                    return scope.OwnerSymbol;
                }
            }
        }

        return null;
    }

    private static SymbolInfo? ResolveParameterForPreview(
        SignatureFunctionAnalysis analysis,
        TargetResolution target,
        string? parameterName)
    {
        if (analysis.Target == null)
        {
            return target.Parameter;
        }

        if (!string.IsNullOrEmpty(parameterName))
        {
            var matched = analysis.Target.Parameters.FirstOrDefault(p =>
                string.Equals(p.Name, parameterName, StringComparison.Ordinal));
            if (matched != null)
            {
                return matched;
            }
        }

        if (target.Parameter != null &&
            analysis.Target.Parameters.Any(p => SymbolFinder.IsSameSymbol(p, target.Parameter)))
        {
            return target.Parameter;
        }

        return analysis.Target.Parameters.Count > 0 ? analysis.Target.Parameters[0] : null;
    }

    private static SignatureFunctionAnalysis AnalyzeFunction(
        SymbolInfo targetFunction,
        IndexedFile targetFile,
        BindingResolver resolver,
        IndexedFile currentFile,
        WorkspaceIndex? workspaceIndex)
    {
        var declarations = new List<SignatureLocation>();
        var directCalls = new List<SignatureLocation>();
        var uncertain = new List<SignatureLocation>();
        var unwritable = new List<SignatureLocation>();
        var seenEntries = new HashSet<string>(StringComparer.Ordinal);

        void AddEntry(
            List<SignatureLocation> list,
            string uri,
            SourceLocation location,
            string kind,
            string? reason,
            string? snippet,
            int tokenIndex,
            string? name = null,
            string? callTarget = null)
        {
            var key = $"{kind}|{uri}|{location.Line}:{location.Column}";
            if (!seenEntries.Add(key))
            {
                return;
            }

            list.Add(new SignatureLocation(uri, location, kind, reason, snippet, tokenIndex, name, callTarget));
        }

        var targetIdentity = BindingResult.BuildIdentity(targetFunction);
        var targetFileUri = targetFile.Uri;
        var targetName = targetFunction.Name;
        var targetTokens = targetFile.Tokens;
        var functionTokenIndex = FindTokenIndexByStart(targetTokens, targetFunction.Location.Line, targetFunction.Location.Column);
        var hasPublicModifier = functionTokenIndex >= 0 && HasPublicModifier(targetTokens, functionTokenIndex);
        var functionScopeRange = FindFunctionScopeRange(targetFile, targetFunction);
        var hasFunctionScope = functionScopeRange != null;

        // 目标声明。
        var declarationLocation = CloneLocation(targetFunction.Location);
        AddEntry(
            declarations,
            targetFileUri,
            declarationLocation,
            "declaration",
            null,
            BuildSnippet(targetFile, targetFunction.Location),
            functionTokenIndex,
            targetName);

        // 索引完整度：配置了根目录时要求完整；未配置根目录时仅已打开文档参与索引。
        var isIndexComplete = true;
        string? indexIncompleteReason = null;
        if (workspaceIndex != null && workspaceIndex.Roots.Count > 0)
        {
            isIndexComplete = workspaceIndex.TryGetIndexCompleteness(out indexIncompleteReason);
        }
        else
        {
            var broken = resolver.Files.FirstOrDefault(file => file.HasError);
            if (broken != null)
            {
                isIndexComplete = false;
                indexIncompleteReason = $"索引中的文件无法完整解析：{broken.Uri}。";
            }
            else if (targetFile.HasError || targetFile.RootScope == null)
            {
                isIndexComplete = false;
                indexIncompleteReason = $"目标文件 '{targetFile.Uri}' 无法完整解析或缺少作用域信息。";
            }
        }

        var isMethod = targetFunction.Kind == SymbolKind.Method;
        var isTopLevel = targetFunction.DeclaringScope == null || targetFunction.DeclaringScope.Kind == ScopeKind.Global;
        var crossFileConsumers = false;
        var isEscaped = false;
        var aliasNames = new HashSet<string>(StringComparer.Ordinal);
        var aliasLocations = new List<(string Uri, int Line, int Column, string Alias, string TokenValue, SourceLocation AssignmentLocation)>();
        var unresolvedSameNameCalls = new List<(string Uri, LangToken Token, int TokenIndex, string FileName)>();

        if (hasPublicModifier)
        {
            AddEntry(
                unwritable,
                targetFileUri,
                declarationLocation,
                "unwritable",
                $"函数 '{targetName}' 使用了 public 修饰符，外部可见，超出受限改写子集。",
                BuildSnippet(targetFile, targetFunction.Location),
                functionTokenIndex,
                targetName);
        }

        if (isMethod)
        {
            AddEntry(
                unwritable,
                targetFileUri,
                declarationLocation,
                "unwritable",
                $"目标 '{targetName}' 是类/接口方法，可能受继承与动态分派影响，首版只读。",
                BuildSnippet(targetFile, targetFunction.Location),
                functionTokenIndex,
                targetName);
        }
        else if (!isTopLevel)
        {
            AddEntry(
                unwritable,
                targetFileUri,
                declarationLocation,
                "unwritable",
                $"目标 '{targetName}' 不是顶层函数，作用域外部不可见/不可改写。",
                BuildSnippet(targetFile, targetFunction.Location),
                functionTokenIndex,
                targetName);
        }

        // 第一遍：按绑定身份扫描全部已索引文件中的函数名出现。
        foreach (var file in resolver.Files)
        {
            var tokens = file.Tokens;
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Type != LangTokenType.Identifier ||
                    !string.Equals(token.Value, targetName, StringComparison.Ordinal))
                {
                    continue;
                }

                var lspLine = Math.Max(0, token.Line - 1);
                var column = token.Column;
                var isDeclarationToken = string.Equals(file.Uri, targetFileUri, StringComparison.Ordinal) &&
                                         functionTokenIndex >= 0 &&
                                         lspLine == targetFunction.Location.Line &&
                                         column == targetFunction.Location.Column;
                if (isDeclarationToken)
                {
                    continue;
                }

                var binding = resolver.ResolveToken(file, i);
                var isInTargetFile = string.Equals(file.Uri, targetFileUri, StringComparison.Ordinal);
                var previous = i > 0 ? tokens[i - 1] : (LangToken?)null;
                var next = i + 1 < tokens.Count ? tokens[i + 1] : (LangToken?)null;
                var isMemberAccess = previous is { Type: LangTokenType.Dot or LangTokenType.QuestionDot };
                var isKey = IsNamedArgumentOrDictKey(tokens, i);
                var isCallCallee = next is { Type: LangTokenType.LeftParen };
                var location = TokenLocation(file.Uri, token);

                if (binding != null && string.Equals(binding.ReferenceIdentity, targetIdentity, StringComparison.Ordinal))
                {
                    if (!isInTargetFile)
                    {
                        crossFileConsumers = true;
                    }

                    if (binding.IsSpeculative)
                    {
                        var reason = binding.Reason ?? "绑定为推测结果，无法确认是否存在动态调用。";
                        AddEntry(
                            uncertain,
                            file.Uri,
                            location,
                            "uncertain",
                            reason,
                            BuildSnippet(file, location),
                            i,
                            targetName,
                            targetName);
                        continue;
                    }

                    if (isCallCallee)
                    {
                        AddEntry(
                            directCalls,
                            file.Uri,
                            location,
                            "directCall",
                            null,
                            BuildSnippet(file, location),
                            i,
                            targetName,
                            targetName);

                        if (!isInTargetFile)
                        {
                            AddEntry(
                                unwritable,
                                targetFileUri,
                                declarationLocation,
                                "unwritable",
                                $"函数 '{targetName}' 在其他文件存在调用/消费者，已对外可见，超出受限非导出单文件子集。",
                                BuildSnippet(targetFile, targetFunction.Location),
                                functionTokenIndex,
                                targetName);
                        }

                        continue;
                    }

                    // 函数名被当作值使用：赋值、传参、返回、容器元素等。
                    isEscaped = true;
                    AddEntry(
                        uncertain,
                        file.Uri,
                        location,
                        "uncertain",
                        $"函数 '{targetName}' 被作为值使用（赋值/传参/返回等），无法穷举后续动态调用点。",
                        BuildSnippet(file, location),
                        i,
                        targetName);

                    if (previous is { Type: LangTokenType.Assignment })
                    {
                        var alias = TryFindAssignmentTargetName(tokens, i - 1);
                        if (alias != null)
                        {
                            aliasNames.Add(alias.Value.Name);
                            aliasLocations.Add((file.Uri, token.Line - 1, token.Column, alias.Value.Name, targetName, TokenLocation(file.Uri, token)));
                        }
                    }

                    continue;
                }

                if (binding != null)
                {
                    // 已证明绑定到其他符号（局部遮蔽、其他同名函数等），不构成目标引用。
                    continue;
                }

                if (isKey)
                {
                    continue;
                }

                if (isMemberAccess)
                {
                    if (isCallCallee)
                    {
                        AddEntry(
                            uncertain,
                            file.Uri,
                            location,
                            "uncertain",
                            $"成员调用 '.{targetName}()' 的接收者类型无法解析，存在动态分派到同名目标的可能。",
                            BuildSnippet(file, location),
                            i,
                            targetName,
                            targetName);
                    }

                    continue;
                }

                if (isCallCallee)
                {
                    unresolvedSameNameCalls.Add((file.Uri, token, i, file.FilePath ?? file.Uri));
                    AddEntry(
                        uncertain,
                        file.Uri,
                        location,
                        "uncertain",
                        $"调用 '{targetName}(...)' 的绑定无法解析（可能是动态分派），无法确认是否指向目标函数。",
                        BuildSnippet(file, location),
                        i,
                        targetName,
                        targetName);
                }
                else
                {
                    AddEntry(
                        uncertain,
                        file.Uri,
                        location,
                        "uncertain",
                        $"存在无法解析的同名标识符 '{targetName}'，无法确认是否为函数值逃逸或动态引用。",
                        BuildSnippet(file, location),
                        i,
                        targetName);
                }
            }
        }

        // 通过从目标函数赋值得到的变量/别名调用：动态候选。
        if (aliasNames.Count > 0)
        {
            foreach (var file in resolver.Files)
            {
                var tokens = file.Tokens;
                for (var i = 0; i < tokens.Count; i++)
                {
                    var token = tokens[i];
                    if (token.Type != LangTokenType.Identifier ||
                        !aliasNames.Contains(token.Value))
                    {
                        continue;
                    }

                    if (i + 1 >= tokens.Count || tokens[i + 1].Type != LangTokenType.LeftParen)
                    {
                        continue;
                    }

                    if (i > 0 && tokens[i - 1].Type == LangTokenType.Func)
                    {
                        continue;
                    }

                    var binding = resolver.ResolveToken(file, i);
                    if (binding != null &&
                        string.Equals(binding.ReferenceIdentity, targetIdentity, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var location = TokenLocation(file.Uri, token);
                    AddEntry(
                        uncertain,
                        file.Uri,
                        location,
                        "uncertain",
                        $"调用点通过持有函数 '{targetName}' 值的变量/别名 '{token.Value}' 间接调用，无法静态确认目标。",
                        BuildSnippet(file, location),
                        i,
                        token.Value,
                        targetName);
                }
            }
        }

        // 存在未解析的同名调用且目标函数名已逃逸/未解析时，确保动态候选列表包含每个调用位置（去重已处理）。
        foreach (var unresolved in unresolvedSameNameCalls)
        {
            _ = unresolved;
        }

        return new SignatureFunctionAnalysis(
            targetFunction,
            targetFileUri,
            true,
            false,
            isIndexComplete,
            indexIncompleteReason,
            declarations,
            directCalls,
            uncertain,
            unwritable,
            hasPublicModifier,
            isEscaped,
            crossFileConsumers,
            null,
            hasFunctionScope);
    }

    private static ParameterRenamePlan PlanRenameFromAnalysis(
        DocumentParseResult document,
        IndexedFile currentFile,
        IndexedFile targetFile,
        BindingResolver resolver,
        SignatureFunctionAnalysis analysis,
        SymbolInfo function,
        SymbolInfo parameter,
        string newName)
    {
        if (!IsValidIdentifier(newName))
        {
            return ParameterRenamePlan.Refused(function, parameter, $"新名称 '{newName}' 不是合法标识符。", newName);
        }

        if (!analysis.IsIndexComplete)
        {
            return ParameterRenamePlan.Refused(
                function,
                parameter,
                analysis.IndexIncompleteReason ?? "工作区索引不完整，无法证明所有引用已穷举。",
                newName);
        }

        if (analysis.TargetSpeculative)
        {
            return ParameterRenamePlan.Refused(function, parameter, "目标函数绑定为推测结果，无法安全改写。", newName);
        }

        if (targetFile.HasError || targetFile.RootScope == null || !analysis.HasFunctionScope)
        {
            return ParameterRenamePlan.Refused(function, parameter, "目标文件缺少完整作用域信息，无法证明引用已穷举。", newName);
        }

        if (!string.Equals(targetFile.Uri, currentFile.Uri, StringComparison.Ordinal))
        {
            return ParameterRenamePlan.Refused(function, parameter, "仅支持重命名当前文件中声明的函数参数。", newName);
        }

        if (function.Kind != SymbolKind.Function)
        {
            return ParameterRenamePlan.Refused(function, parameter, "方法参数的改名涉及继承与动态分派，首版只读。", newName);
        }

        if (!(function.DeclaringScope == null || function.DeclaringScope.Kind == ScopeKind.Global))
        {
            return ParameterRenamePlan.Refused(function, parameter, "仅支持顶层函数的参数改名。", newName);
        }

        if (analysis.IsExported)
        {
            return ParameterRenamePlan.Refused(function, parameter, $"函数 '{function.Name}' 已公开/导出，存在外部消费者，不能执行受限参数改名。", newName);
        }

        if (analysis.HasCrossFileConsumers)
        {
            return ParameterRenamePlan.Refused(function, parameter, $"函数 '{function.Name}' 在其他文件存在调用/消费者，外部可见时不能执行受限参数改名。", newName);
        }

        if (analysis.UncertainCandidates.Count > 0 || analysis.IsEscaped)
        {
            var reason = analysis.UncertainCandidates.FirstOrDefault()?.Reason
                         ?? $"函数 '{function.Name}' 存在函数值逃逸或无法确认的调用。";
            return ParameterRenamePlan.Refused(function, parameter, reason, newName);
        }

        if (analysis.UnwritableTargets.Count > 0)
        {
            return ParameterRenamePlan.Refused(function, parameter, analysis.UnwritableTargets[0].Reason ?? "目标函数不在可写子集内。", newName);
        }

        // 参数必须确实是目标函数的参数。
        var canonicalParameter = function.Parameters.FirstOrDefault(p => SymbolFinder.IsSameSymbol(p, parameter))
                                 ?? function.Parameters.FirstOrDefault(p =>
                                     string.Equals(p.Name, parameter.Name, StringComparison.Ordinal) &&
                                     p.Location.Line == parameter.Location.Line &&
                                     p.Location.Column == parameter.Location.Column);
        if (canonicalParameter == null)
        {
            return ParameterRenamePlan.Refused(function, parameter, "无法确认目标参数属于该函数。", newName);
        }

        var oldName = canonicalParameter.Name;
        var tokens = targetFile.Tokens;
        var scopeRange = FindFunctionScopeRange(targetFile, function);
        if (scopeRange == null)
        {
            return ParameterRenamePlan.Refused(function, parameter, "缺少函数作用域范围，无法证明参数引用完整。", newName);
        }

        var edits = new Dictionary<string, SourceLocation>(StringComparer.Ordinal);
        void AddEdit(SourceLocation location)
        {
            var key = $"{location.Uri}|{location.Line}:{location.Column}";
            if (!edits.TryAdd(key, location))
            {
                return;
            }
        }

        var changed = !string.Equals(oldName, newName, StringComparison.Ordinal);

        // 命名冲突：其他参数、函数作用域内的其他绑定/未解析同名标识符。
        if (changed)
        {
            foreach (var other in function.Parameters)
            {
                if (!SymbolFinder.IsSameSymbol(other, canonicalParameter) &&
                    string.Equals(other.Name, newName, StringComparison.Ordinal))
                {
                    return ParameterRenamePlan.Refused(function, parameter, $"参数 '{newName}' 已存在，改名会产生重复形参。", newName);
                }
            }

            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Type != LangTokenType.Identifier ||
                    !string.Equals(token.Value, newName, StringComparison.Ordinal))
                {
                    continue;
                }

                var line = Math.Max(0, token.Line - 1);
                if (!PositionInRange(line, token.Column, scopeRange))
                {
                    continue;
                }

                var previous = i > 0 ? tokens[i - 1] : (LangToken?)null;
                if (previous is { Type: LangTokenType.Dot or LangTokenType.QuestionDot })
                {
                    // 成员名不参与局部作用域绑定。
                    continue;
                }

                var binding = resolver.ResolveToken(targetFile, i);
                if (binding == null)
                {
                    if (IsNamedArgumentOrDictKey(tokens, i))
                    {
                        continue;
                    }

                    return ParameterRenamePlan.Refused(
                        function,
                        parameter,
                        $"函数作用域内存在无法解析的同名标识符 '{newName}'，无法证明改名不会改变绑定。",
                        newName);
                }

                if (binding.IsSpeculative)
                {
                    return ParameterRenamePlan.Refused(
                        function,
                        parameter,
                        $"函数作用域内 '{newName}' 的绑定为推测结果，无法证明改名不会改变绑定。",
                        newName);
                }

                if (!string.Equals(binding.Symbol.Name, canonicalParameter.Name, StringComparison.Ordinal) ||
                    binding.Symbol.Kind != SymbolKind.Parameter)
                {
                    return ParameterRenamePlan.Refused(
                        function,
                        parameter,
                        $"函数作用域内已存在符号/引用 '{newName}'，参数改名为 '{newName}' 会造成遮蔽冲突。",
                        newName);
                }
            }
        }

        // 参数声明与函数体引用：只改写绑定到目标参数的位置。
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Type != LangTokenType.Identifier ||
                !string.Equals(token.Value, oldName, StringComparison.Ordinal))
            {
                continue;
            }

            var line = Math.Max(0, token.Line - 1);
            var isDeclarationToken = line == canonicalParameter.Location.Line &&
                                     token.Column == canonicalParameter.Location.Column;
            if (isDeclarationToken)
            {
                AddEdit(TokenLocation(targetFile.Uri, token));
                continue;
            }

            var previous = i > 0 ? tokens[i - 1] : (LangToken?)null;
            if (previous is { Type: LangTokenType.Dot or LangTokenType.QuestionDot })
            {
                // `.oldName` 是成员访问，不是参数引用。
                continue;
            }

            if (IsNamedArgumentOrDictKey(tokens, i))
            {
                // 命名实参键与字典键单独按调用点处理，避免误当作参数引用。
                continue;
            }

            var binding = resolver.ResolveToken(targetFile, i);
            if (binding == null)
            {
                var insideFunction = PositionInRange(line, token.Column, scopeRange);
                if (!insideFunction)
                {
                    continue;
                }

                return ParameterRenamePlan.Refused(
                    function,
                    parameter,
                    $"存在无法解析的同名标识符 '{oldName}'，无法证明引用集合完整。",
                    newName);
            }

            if (binding.IsSpeculative)
            {
                return ParameterRenamePlan.Refused(
                    function,
                    parameter,
                    $"参数 '{oldName}' 的引用存在推测绑定，无法证明引用集合完整。",
                    newName);
            }

            if (binding.Symbol.Kind == SymbolKind.Parameter &&
                SymbolFinder.IsSameSymbol(binding.Symbol, canonicalParameter))
            {
                AddEdit(TokenLocation(targetFile.Uri, token));
            }
        }

        // 直接调用点：同步命名实参键，校验映射唯一且没有新增键冲突。
        foreach (var call in analysis.DirectCalls)
        {
            if (!string.Equals(call.Uri, targetFile.Uri, StringComparison.Ordinal))
            {
                return ParameterRenamePlan.Refused(function, parameter, "存在跨文件直接调用点，超出受限子集。", newName);
            }

            var nameIndex = call.TokenIndex >= 0
                ? call.TokenIndex
                : FindTokenIndexByStart(tokens, call.Location.Line, call.Location.Column);
            if (nameIndex < 0 || nameIndex + 1 >= tokens.Count ||
                tokens[nameIndex + 1].Type != LangTokenType.LeftParen)
            {
                return ParameterRenamePlan.Refused(function, parameter, "直接调用点语法不完整，无法同步命名实参。", newName);
            }

            var openIndex = nameIndex + 1;
            var closeIndex = CallResolutionService.FindMatchingParen(tokens, openIndex);
            if (closeIndex < 0)
            {
                return ParameterRenamePlan.Refused(function, parameter, "直接调用点缺少右括号，无法证明实参完整。", newName);
            }

            var arguments = CallResolutionService.SplitArguments(tokens, openIndex, closeIndex);
            var (_, mappingUncertain) = CallResolutionService.MapArguments(arguments, function.Parameters);
            if (mappingUncertain)
            {
                return ParameterRenamePlan.Refused(
                    function,
                    parameter,
                    $"直接调用点 '{function.Name}(...)' 的实参映射不确定，无法安全同步命名实参。",
                    newName);
            }

            var oldKeyLocations = new List<SourceLocation>();
            foreach (var argument in arguments)
            {
                if (argument.Name == null)
                {
                    continue;
                }

                var keyIndex = argument.StartIndex;
                if (keyIndex < 0 || keyIndex + 1 >= tokens.Count ||
                    tokens[keyIndex].Type != LangTokenType.Identifier ||
                    tokens[keyIndex + 1].Type != LangTokenType.Colon ||
                    !string.Equals(tokens[keyIndex].Value, argument.Name, StringComparison.Ordinal))
                {
                    return ParameterRenamePlan.Refused(
                        function,
                        parameter,
                        $"直接调用点 '{function.Name}(...)' 的命名实参语法无法确认。",
                        newName);
                }

                if (string.Equals(argument.Name, oldName, StringComparison.Ordinal))
                {
                    oldKeyLocations.Add(TokenLocation(targetFile.Uri, tokens[keyIndex]));
                }
                else if (changed && string.Equals(argument.Name, newName, StringComparison.Ordinal))
                {
                    return ParameterRenamePlan.Refused(
                        function,
                        parameter,
                        $"直接调用点 '{function.Name}(...)' 已存在命名实参 '{newName}'，改名为 '{newName}' 会产生重复或歧义。",
                        newName);
                }
            }

            if (oldKeyLocations.Count > 1)
            {
                return ParameterRenamePlan.Refused(
                    function,
                    parameter,
                    $"直接调用点 '{function.Name}(...)' 重复使用命名实参 '{oldName}'，映射不唯一。",
                    newName);
            }

            foreach (var keyLocation in oldKeyLocations)
            {
                AddEdit(keyLocation);
            }
        }

        // 其他调用点（含动态/无法解析目标）若使用旧参数名作为命名实参键，必须阻止以防运行时按名称匹配。
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Type != LangTokenType.Identifier ||
                !string.Equals(token.Value, oldName, StringComparison.Ordinal) ||
                i + 1 >= tokens.Count ||
                tokens[i + 1].Type != LangTokenType.Colon ||
                !IsNamedArgumentOrDictKey(tokens, i))
            {
                continue;
            }

            // 字典字面量键不属于调用实参；仅当该键处于调用实参列表内才按命名实参处理。
            if (!IsInsideCallArguments(tokens, i, out var callNameIndex))
            {
                continue;
            }

            var callBinding = resolver.ResolveToken(targetFile, callNameIndex);
            if (callBinding != null &&
                !callBinding.IsSpeculative &&
                string.Equals(callBinding.ReferenceIdentity, BindingResult.BuildIdentity(function), StringComparison.Ordinal))
            {
                // 已由直接调用点同步（或会在上面处理）。
                continue;
            }

            if (callBinding == null || callBinding.IsSpeculative)
            {
                return ParameterRenamePlan.Refused(
                    function,
                    parameter,
                    $"存在无法解析目标的调用使用了命名实参 '{oldName}'，无法证明其不会动态调用目标函数。",
                    newName);
            }

            // 明确绑定到其他函数/方法/构造调用的命名键与目标参数无关。
        }

        var ordered = edits.Values
            .OrderBy(location => location.Line)
            .ThenBy(location => location.Column)
            .ToList();
        if (ordered.Count == 0)
        {
            return ParameterRenamePlan.Refused(function, parameter, "没有找到可改名的参数位置。", newName);
        }

        return ParameterRenamePlan.Success(function, canonicalParameter, newName, ordered);
    }

    private static bool PositionInRange(int line, int column, SourceLocation range)
    {
        if (line < range.Line || line > range.EndLine)
        {
            return false;
        }

        if (line == range.Line && column < range.Column)
        {
            return false;
        }

        if (line == range.EndLine && column > range.EndColumn)
        {
            return false;
        }

        return true;
    }

    private static (string Name, int TokenIndex)? TryFindAssignmentTargetName(List<LangToken> tokens, int assignmentIndex)
    {
        if (assignmentIndex < 1)
        {
            return null;
        }

        var line = tokens[assignmentIndex].Line;
        var cursor = assignmentIndex - 1;
        // 跳过简单类型标注 `name: type <- value`，优先取冒号前的标识符。
        var colonIndex = -1;
        for (var i = cursor; i >= 0 && tokens[i].Line == line; i--)
        {
            if (tokens[i].Type == LangTokenType.Colon && colonIndex < 0)
            {
                colonIndex = i;
                continue;
            }

            if (tokens[i].Type is LangTokenType.Assignment or LangTokenType.Semicolon or
                LangTokenType.LeftBrace or LangTokenType.RightBrace or LangTokenType.Comma)
            {
                break;
            }

            if (tokens[i].Type == LangTokenType.Identifier)
            {
                if (colonIndex < 0 && i != cursor)
                {
                    // `name: type <- value` 中 `type` 紧挨 `<-`，继续向前找到 `name`。
                    continue;
                }

                return (tokens[i].Value, i);
            }
        }

        if (colonIndex > 0 && tokens[colonIndex - 1].Type == LangTokenType.Identifier)
        {
            return (tokens[colonIndex - 1].Value, colonIndex - 1);
        }

        return null;
    }

    private static bool IsInsideCallArguments(List<LangToken> tokens, int tokenIndex, out int callNameIndex)
    {
        callNameIndex = -1;
        var parenDepth = 0;
        var bracketDepth = 0;
        var braceDepth = 0;

        for (var i = tokenIndex - 1; i >= 0; i--)
        {
            var type = tokens[i].Type;
            switch (type)
            {
                case LangTokenType.RightParen:
                    parenDepth++;
                    break;
                case LangTokenType.LeftParen:
                    if (parenDepth == 0 && bracketDepth == 0 && braceDepth == 0)
                    {
                        if (i > 0 && tokens[i - 1].Type == LangTokenType.Identifier)
                        {
                            callNameIndex = i - 1;
                            return true;
                        }

                        return false;
                    }

                    parenDepth--;
                    break;
                case LangTokenType.RightBracket:
                    bracketDepth++;
                    break;
                case LangTokenType.LeftBracket:
                    bracketDepth--;
                    break;
                case LangTokenType.RightBrace:
                    braceDepth++;
                    break;
                case LangTokenType.LeftBrace:
                    braceDepth--;
                    break;
            }
        }

        return false;
    }

    private static bool IsNamedArgumentOrDictKey(List<LangToken> tokens, int tokenIndex)
    {
        if (tokenIndex + 1 >= tokens.Count ||
            tokens[tokenIndex].Type != LangTokenType.Identifier ||
            tokens[tokenIndex + 1].Type != LangTokenType.Colon)
        {
            return false;
        }

        if (tokenIndex == 0)
        {
            return false;
        }

        return tokens[tokenIndex - 1].Type is LangTokenType.LeftParen
            or LangTokenType.LeftBrace
            or LangTokenType.Comma;
    }

    private static bool HasPublicModifier(List<LangToken> tokens, int nameIndex)
    {
        for (var i = nameIndex - 1; i >= 0 && i >= nameIndex - 12; i--)
        {
            var type = tokens[i].Type;
            if (type == LangTokenType.Public)
            {
                return true;
            }

            if (type is LangTokenType.Func or LangTokenType.Async or LangTokenType.Private
                or LangTokenType.Static or LangTokenType.Protected)
            {
                continue;
            }

            break;
        }

        return false;
    }

    private static SourceLocation? FindFunctionScopeRange(IndexedFile file, SymbolInfo function)
    {
        if (file.RootScope == null)
        {
            return null;
        }

        foreach (var scope in file.RootScope.EnumerateAllScopes())
        {
            if (scope.Kind is ScopeKind.Function or ScopeKind.Method &&
                scope.OwnerSymbol != null &&
                SymbolFinder.IsSameSymbol(scope.OwnerSymbol, function))
            {
                return scope.Range;
            }
        }

        return null;
    }

    private static int FindTokenIndexByStart(List<LangToken> tokens, int line, int column)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Line - 1 == line && token.Column == column)
            {
                return i;
            }
        }

        return -1;
    }

    private static SourceLocation TokenLocation(string uri, LangToken token) => new()
    {
        Uri = uri,
        Line = Math.Max(0, token.Line - 1),
        Column = token.Column,
        EndLine = Math.Max(0, token.Line - 1),
        EndColumn = token.Column + token.Value.Length
    };

    private static SourceLocation CloneLocation(SourceLocation location) => new()
    {
        Uri = location.Uri,
        Line = location.Line,
        Column = location.Column,
        EndLine = location.EndLine,
        EndColumn = location.EndColumn
    };

    private static string? BuildSnippet(IndexedFile file, SourceLocation location)
    {
        try
        {
            var lines = SafeEditText.SplitLinesWithoutCr(file.Text);
            if (location.Line < 0 || location.Line >= lines.Length)
            {
                return null;
            }

            var line = lines[location.Line].Trim();
            return line.Length <= 160 ? line : line[..160] + "...";
        }
        catch
        {
            return null;
        }
    }

    private static string? BuildSnippet(IndexedFile file, LangToken token)
    {
        return BuildSnippet(file, TokenLocation(file.Uri, token));
    }
}
