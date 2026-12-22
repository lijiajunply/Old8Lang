using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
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

        if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_'))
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

        var analysis = ChangeSignatureFunctionAnalyzer.AnalyzeFunction(target.Function, targetFile, resolver, currentFile, workspaceIndex);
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
                preview = ChangeSignatureRenamePlanner.PlanRenameFromAnalysis(
                    document,
                    currentFile,
                    targetFile,
                    resolver,
                    analysis,
                    target.Function,
                    parameter,
                    newName);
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

        var analysis = ChangeSignatureFunctionAnalyzer.AnalyzeFunction(target.Function, targetFile, resolver, currentFile, workspaceIndex);
        if (target.Speculative)
        {
            analysis = analysis with { TargetSpeculative = true };
        }

        return ChangeSignatureRenamePlanner.PlanRenameFromAnalysis(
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
        _ = currentFile;
        _ = workspaceIndex;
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
}

