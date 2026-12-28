using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>参数重命名规划辅助：在受限子集内校验并收集安全改写的声明与引用位置。</summary>
internal static class ChangeSignatureRenamePlanner
{
    internal static ParameterRenamePlan PlanRenameFromAnalysis(
        DocumentParseResult document,
        IndexedFile currentFile,
        IndexedFile targetFile,
        BindingResolver resolver,
        SignatureFunctionAnalysis analysis,
        SymbolInfo function,
        SymbolInfo parameter,
        string newName)
    {
        _ = document;
        if (!ChangeSignatureAnalyzer.IsValidIdentifier(newName))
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
        var scopeRange = ChangeSignatureScopeHelpers.FindFunctionScopeRange(targetFile, function);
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
                if (!ChangeSignatureTokenHelpers.PositionInRange(line, token.Column, scopeRange))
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
                    if (ChangeSignatureTokenHelpers.IsNamedArgumentOrDictKey(tokens, i))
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
                AddEdit(ChangeSignatureScopeHelpers.TokenLocation(targetFile.Uri, token));
                continue;
            }

            var previous = i > 0 ? tokens[i - 1] : (LangToken?)null;
            if (previous is { Type: LangTokenType.Dot or LangTokenType.QuestionDot })
            {
                // `.oldName` 是成员访问，不是参数引用。
                continue;
            }

            if (ChangeSignatureTokenHelpers.IsNamedArgumentOrDictKey(tokens, i) &&
                NamedArgumentShorthandBindings.Find(targetFile, i) is null)
            {
                // 命名实参键与字典键单独按调用点处理，避免误当作参数引用。
                continue;
            }

            var binding = resolver.ResolveToken(targetFile, i);
            if (binding == null)
            {
                var insideFunction = ChangeSignatureTokenHelpers.PositionInRange(line, token.Column, scopeRange);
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
                AddEdit(ChangeSignatureScopeHelpers.TokenLocation(targetFile.Uri, token));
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
                : ChangeSignatureScopeHelpers.FindTokenIndexByStart(tokens, call.Location.Line, call.Location.Column);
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
                    oldKeyLocations.Add(ChangeSignatureScopeHelpers.TokenLocation(targetFile.Uri, tokens[keyIndex]));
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
                !ChangeSignatureTokenHelpers.IsNamedArgumentOrDictKey(tokens, i))
            {
                continue;
            }

            // 字典字面量键不属于调用实参；仅当该键处于调用实参列表内才按命名实参处理。
            if (!ChangeSignatureTokenHelpers.IsInsideCallArguments(tokens, i, out var callNameIndex))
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
}
