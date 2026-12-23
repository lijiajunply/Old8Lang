using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.TypeSystem;

namespace Old8Lang.Semantic;

partial class StaticSemanticAnalyzer
{
    private bool TryResolveBuiltinFunction(
        string name,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        out StaticType returnType)
    {
        _ = position;
        _ = expected;
        returnType = Unknown;
        if (!RuntimeSemanticBridge.HasGlobalFunction(name)) return false;
        foreach (var arg in arguments)
        {
            if (arg is LambdaExpression lambda)
                AnalyzeLambda(lambda, null, null, $"内置函数 {name} 实参", out _);
            else
                InferExpression(arg);
        }

        foreach (var named in namedArguments) InferExpression(named.Value);
        returnType = RuntimeSemanticBridge.ResolveGlobalReturnType(name, arguments);
        return true;
    }

    private StaticType InvokeOverloads(
        string name,
        List<FunctionDecl> candidates,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        IReadOnlyList<StaticType>? explicitTypeArgs,
        StaticType? receiverType,
        LangExpression? callExpression)
    {
        _ = callExpression;
        if (_callDepth > 24)
        {
            Report(StaticDiagnosticCodes.RecursiveInference,
                $"调用 '{name}' 的推断深度超过上限，保留未知识别结果", position, "inference", proofError: false);
            return Unknown;
        }

        var nonLambdaArgTypes = new StaticType?[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is LambdaExpression) continue;
            nonLambdaArgTypes[i] = InferExpression(arguments[i]);
        }

        var namedTypes = new Dictionary<string, StaticType>(StringComparer.Ordinal);
        foreach (var named in namedArguments)
        {
            if (named.Value is LambdaExpression) continue;
            namedTypes[named.Name] = InferExpression(named.Value);
        }

        var sharedArgumentTypes = CollectSharedCallConstraints(name, arguments, nonLambdaArgTypes);
        var candidateInfos = new List<StaticCallCandidateInfo>();
        var viable = new List<(FunctionDecl Fn, Dictionary<string, StaticType> Map, StaticType ReturnType, bool TrialValid, string Reason)>();

        foreach (var candidate in candidates)
        {
            var map = new Dictionary<string, StaticType>(StringComparer.Ordinal);
            if (explicitTypeArgs is not null)
            {
                for (var i = 0; i < Math.Min(explicitTypeArgs.Count, candidate.GenericParameters.Count); i++)
                    map[candidate.GenericParameters[i]] = explicitTypeArgs[i];
            }

            var match = MatchCandidateArguments(candidate, arguments, namedArguments, nonLambdaArgTypes, namedTypes, map,
                receiverType, expected, sharedArgumentTypes);
            if (!match.Valid)
            {
                candidateInfos.Add(MakeCandidateInfo(candidate, false, SemanticCandidateStatus.Rejected, match.Reason, match.ReturnType));
                continue;
            }

            // Trial lambda analysis for candidates that still need disambiguation or return inference.
            var trial = TrialCandidate(candidate, arguments, namedArguments, match.Map, receiverType, map, expected);
            if (!trial.Valid)
            {
                candidateInfos.Add(MakeCandidateInfo(candidate, false, SemanticCandidateStatus.Rejected, trial.Reason, trial.ReturnType));
                continue;
            }

            viable.Add((candidate, match.Map, trial.ReturnType, true, trial.Reason));
            candidateInfos.Add(MakeCandidateInfo(candidate, false, SemanticCandidateStatus.Selected, "参数与返回约束匹配", trial.ReturnType));
        }

        if (viable.Count == 0)
        {
            var details = candidateInfos.Count > 0 ? candidateInfos : null;
            if (!InTrial)
            {
                var reasonText = candidateInfos.Count > 0
                    ? string.Join("；", candidateInfos.Select(c => c.Reason))
                    : "没有匹配的重载";
                Report(StaticDiagnosticCodes.TypeMismatch,
                    $"调用 '{name}' 没有可行的重载候选：{reasonText}",
                    position, "overload", proofError: true);
                AddEvidence("call", name, position, Unknown, TypeEvidenceKind.Unknown,
                    SemanticUnknownReason.AmbiguousBinding,
                    $"调用 '{name}' 没有可行的重载候选", null, null, CurrentScope?.Identity, details);
                _calls.AddRange(candidateInfos);
            }

            return Unknown;
        }

        if (viable.Count > 1)
        {
            var ambiguous = candidateInfos.Select(c => c with { Selected = false, Status = "Ambiguous", Reason = "多个候选同分" }).ToList();
            if (!InTrial)
            {
                Report(StaticDiagnosticCodes.AmbiguousCall,
                    $"调用 '{name}' 存在 {viable.Count} 个同分候选，缺少进一步类型证据以确定唯一重载：{string.Join("、", viable.Select(v => v.Fn.Identity))}",
                    position, "overload", proofError: true,
                    related: [.. viable.Select(v => new StaticRelatedLocation(v.Fn.Uri, Math.Max(1, v.Fn.Position.Line),
                        Math.Max(0, v.Fn.Position.Column), Math.Max(1, v.Fn.Position.Line),
                        Math.Max(0, v.Fn.Position.Column), $"候选 {v.Fn.Name}/{v.Fn.Parameters.Count}"))]);
                _calls.AddRange(ambiguous);
                AddEvidence("call", name, position, Unknown, TypeEvidenceKind.Unknown,
                    SemanticUnknownReason.AmbiguousBinding,
                    $"重载候选同分，无法唯一确定 '{name}' 的返回类型，保留未知而不污染候选",
                    null, null, CurrentScope?.Identity, ambiguous);
            }

            return Unknown;
        }

        var selected = viable[0];
        var finalMap = BuildFullMap(selected.Fn, arguments, namedArguments, selected.Map, receiverType);
        var (result, finalReason, finalCandidates) = InvokeSelectedFunction(selected.Fn, arguments, namedArguments,
            position, expected, finalMap, receiverType, name, candidateInfos, recordEvidence: !InTrial);
        AddEvidence("call-result", name, position, result,
            result.IsUnknown ? TypeEvidenceKind.Unknown : TypeEvidenceKind.Inferred,
            result.IsUnknown ? SemanticUnknownReason.TargetTypeUnknown : SemanticUnknownReason.None,
            finalReason, selected.Fn.Identity, selected.Fn.Identity, CurrentScope?.Identity, finalCandidates);
        return result;
    }

    private Dictionary<string, StaticType> BuildFullMap(
        FunctionDecl candidate,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        Dictionary<string, StaticType> partialMap,
        StaticType? receiverType)
    {
        var map = new Dictionary<string, StaticType>(partialMap, StringComparer.Ordinal);
        var namedByParam = new Dictionary<string, LangExpression>(StringComparer.Ordinal);
        foreach (var named in namedArguments) namedByParam[named.Name] = named.Value;
        for (var i = 0; i < candidate.Parameters.Count; i++)
        {
            var param = candidate.Parameters[i];
            var pattern = StaticType.Parse(param.AssumptionType);
            LangExpression? actualExpr = null;
            if (i < arguments.Count)
            {
                actualExpr = arguments[i];
            }
            else if (namedByParam.TryGetValue(param.IdName, out var namedExpr))
            {
                actualExpr = namedExpr;
            }
            else if (i == 0 && receiverType is not null && candidate.MethodOwner is not null)
            {
                actualExpr = null;
            }

            if (actualExpr is LambdaExpression lambda)
            {
                var expectedParam = DeriveLambdaExpectedParameter(pattern, map);
                var expectedRet = DeriveLambdaExpectedReturn(pattern, map);
                _trialDepth++;
                StaticType lambdaType;
                try
                {
                    lambdaType = AnalyzeLambda(lambda, expectedParam is null ? null : [expectedParam], expectedRet,
                        $"调用 {candidate.Name} 的实参 {param.IdName}", out _);
                }
                finally
                {
                    _trialDepth--;
                }

                if (!pattern.IsUnknown)
                    Unify(pattern, lambdaType, map);
            }
        }

        return map;
    }

    private static StaticType? DeriveLambdaExpectedParameter(StaticType pattern, Dictionary<string, StaticType> map)
    {
        var substituted = pattern.Substitute(map);
        if (substituted.IsFunc && substituted.FunctionParameters.Count > 0)
        {
            var parameter = substituted.FunctionParameters[0];
            return HasUnresolvedGenericParameter(parameter, map) ? null : parameter;
        }
        if (pattern.IsUnknown)
            return null;
        return substituted.IsUnknown || HasUnresolvedGenericParameter(substituted, map) ? null : substituted;
    }

    private static StaticType? DeriveLambdaExpectedReturn(StaticType pattern, Dictionary<string, StaticType> map)
    {
        var substituted = pattern.Substitute(map);
        if (substituted.IsFunc && substituted.FunctionReturn is { IsUnknown: false } ret)
            return HasUnresolvedGenericParameter(ret, map) ? null : ret;
        return null;
    }

    private static bool HasUnresolvedGenericParameter(StaticType type)
    {
        if (type.IsUnknown || type.IsDynamic) return false;
        if (type.Arguments.Count == 0) return IsGenericParameter(type);
        return type.Arguments.Any(HasUnresolvedGenericParameter);
    }

    private static bool HasUnresolvedGenericParameter(StaticType type, IReadOnlyDictionary<string, StaticType> map)
    {
        if (type.IsUnknown || type.IsDynamic) return false;
        if (type.Arguments.Count == 0)
            return IsGenericParameter(type) && !BoundGenericNames(map).Contains(type.Name);
        return type.Arguments.Any(arg => HasUnresolvedGenericParameter(arg, map));
    }

    private static HashSet<string> BoundGenericNames(IReadOnlyDictionary<string, StaticType> map)
    {
        var names = new HashSet<string>(map.Keys, StringComparer.Ordinal);
        foreach (var value in map.Values)
            CollectGenericNames(value, names);
        return names;
    }

    private static void CollectGenericNames(StaticType type, HashSet<string> names)
    {
        if (type.Arguments.Count == 0)
        {
            if (IsGenericParameter(type)) names.Add(type.Name);
            return;
        }

        foreach (var argument in type.Arguments)
            CollectGenericNames(argument, names);
    }

    private StaticType InvokeUserFunction(
        FunctionDecl fn,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        IReadOnlyList<StaticType>? explicitTypeArgs,
        StaticType? receiverType,
        string? callName,
        out string reason)
    {
        reason = string.Empty;
        var map = new Dictionary<string, StaticType>(StringComparer.Ordinal);
        if (explicitTypeArgs is not null)
        {
            for (var i = 0; i < Math.Min(explicitTypeArgs.Count, fn.GenericParameters.Count); i++)
                map[fn.GenericParameters[i]] = explicitTypeArgs[i];
        }

        var nonLambdaArgTypes = new StaticType?[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is LambdaExpression) continue;
            nonLambdaArgTypes[i] = InferExpression(arguments[i]);
        }

        var namedTypes = new Dictionary<string, StaticType>(StringComparer.Ordinal);
        foreach (var named in namedArguments)
        {
            if (named.Value is LambdaExpression) continue;
            namedTypes[named.Name] = InferExpression(named.Value);
        }

        var sharedArgumentTypes = CollectSharedCallConstraints(callName ?? fn.Name, arguments, nonLambdaArgTypes);
        var match = MatchCandidateArguments(fn, arguments, namedArguments, nonLambdaArgTypes, namedTypes, map,
            receiverType, expected, sharedArgumentTypes);
        if (!match.Valid)
        {
            Report(StaticDiagnosticCodes.TypeMismatch, $"调用 '{callName ?? fn.Name}' 的参数不匹配：{match.Reason}",
                position, "call-context", proofError: true,
                related: [MakeRelated(fn.Position, $"声明位置 {fn.Name}")]);
            reason = match.Reason;
            return Unknown;
        }

        var (result, finalReason, _) = InvokeSelectedFunction(fn, arguments, namedArguments, position, expected,
            BuildFullMap(fn, arguments, namedArguments, match.Map, receiverType), receiverType, callName ?? fn.Name,
            null, recordEvidence: !InTrial);
        reason = finalReason;
        return result;
    }

    private (bool Valid, string Reason, StaticType ReturnType, Dictionary<string, StaticType> Map) MatchCandidateArguments(
        FunctionDecl candidate,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        StaticType?[] nonLambdaArgTypes,
        Dictionary<string, StaticType> namedTypes,
        Dictionary<string, StaticType> map,
        StaticType? receiverType,
        StaticType? expected = null,
        IReadOnlyDictionary<int, StaticType>? sharedArgumentTypes = null)
    {
        var namedByName = namedArguments.GroupBy(n => n.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var positionalCount = arguments.Count;
        var hasParams = candidate.Parameters.Count > 0 && candidate.Parameters[^1].IsParams;
        var required = candidate.Parameters.Count(p => p.DefaultValue is null && !p.IsParams);
        var providedCount = positionalCount + namedArguments.Count;
        if (providedCount < required || (!hasParams && providedCount > candidate.Parameters.Count))
            return (false, $"实参数量 {providedCount} 与形参数量 {candidate.Parameters.Count} 不匹配", Unknown, map);

        var usedParams = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < candidate.Parameters.Count; i++)
        {
            var param = candidate.Parameters[i];
            var pattern = StaticType.Parse(param.AssumptionType);
            if (param.IsParams)
            {
                var elemPat = pattern.IsList || pattern.IsLazy ? pattern.ElementType : pattern;
                for (var j = i; j < positionalCount; j++)
                {
                    var actual = nonLambdaArgTypes[j];
                    if (actual is null) continue; // lambda
                    if (!UnifyOrCheck(elemPat, actual, map, out var r))
                        return (false, $"参数 '{param.IdName}'：{r}", Unknown, map);
                }

                continue;
            }

            LangExpression? expr = null;
            StaticType? actualType = null;
            var bound = false;
            if (i < positionalCount)
            {
                expr = arguments[i];
                actualType = nonLambdaArgTypes[i];
                usedParams.Add(param.IdName);
                bound = true;
            }
            else if (namedByName.TryGetValue(param.IdName, out var named))
            {
                expr = named.Value;
                namedTypes.TryGetValue(param.IdName, out actualType);
                usedParams.Add(param.IdName);
                bound = true;
            }
            else if (i == 0 && candidate.MethodOwner is not null && receiverType is not null)
            {
                actualType = receiverType.IsNullable ? receiverType.NonNullable() : receiverType;
                bound = true;
            }

            if (!bound)
            {
                if (param.DefaultValue is null && !(i == 0 && candidate.MethodOwner is not null))
                    return (false, $"缺少参数 '{param.IdName}'", Unknown, map);
                continue;
            }

            if (expr is LambdaExpression) continue; // handled after expected types are threaded
            if ((actualType is null || actualType.IsUnknown) &&
                sharedArgumentTypes is not null && sharedArgumentTypes.TryGetValue(i, out var solvedArgument))
            {
                actualType = solvedArgument;
            }
            if (actualType is null || actualType.IsUnknown) continue;

            if (!pattern.IsUnknown)
            {
                if (IsGenericParameter(pattern) && !map.ContainsKey(pattern.Name) &&
                    sharedArgumentTypes is not null && sharedArgumentTypes.TryGetValue(i, out var sharedForGeneric))
                {
                    map[pattern.Name] = sharedForGeneric;
                }
                if (pattern.IsFunc && actualType.IsFunc)
                {
                    if (!UnifyOrCheck(pattern, actualType, map, out var funcReason))
                        return (false, $"参数 '{param.IdName}'：{funcReason}", Unknown, map);
                }
                else if (!UnifyOrCheck(pattern, actualType, map, out var reason))
                {
                    return (false, $"参数 '{param.IdName}' 期望 {pattern.Substitute(map).DisplayName}，实参为 {actualType.DisplayName}：{reason}", Unknown, map);
                }
            }
        }

        // Unmatched named arguments.
        foreach (var named in namedArguments)
        {
            if (!candidate.Parameters.Any(p => p.IdName == named.Name))
                return (false, $"未知命名参数 '{named.Name}'", Unknown, map);
        }

        // Reverse constraint from return annotation to expected type.
        if (expected is { IsUnknown: false } && !string.IsNullOrWhiteSpace(candidate.ReturnAnnotation))
        {
            var returnPattern = candidate.ReturnType;
            if (!returnPattern.IsUnknown && !returnPattern.IsDynamic)
                Unify(returnPattern, expected, map);
        }

        return (true, "匹配", StaticType.Unknown, map);
    }

    private bool UnifyOrCheck(StaticType pattern, StaticType actual, Dictionary<string, StaticType> map, out string reason)
    {
        reason = string.Empty;
        if (pattern.IsUnknown || pattern.IsDynamic || actual.IsUnknown || actual.IsDynamic)
            return true;

        if (IsGenericParameter(pattern))
        {
            if (map.TryGetValue(pattern.Name, out var existing))
            {
                if (existing.IsUnknown) { map[pattern.Name] = actual; return true; }
                if (existing.IsNull && !actual.IsNull) { map[pattern.Name] = actual; return true; }
                if (actual.IsNull) return true;
                if (existing.Name.Equals(actual.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (actual.IsNullable && !existing.IsNullable)
                        map[pattern.Name] = existing.AsNullable();
                    return true;
                }

                // 先用既有 TypeConstraintSolver 求解同一泛型参数的合并约束。
                if (TrySolveFlatGenericConflict(pattern.Name, existing, actual, out var solved))
                {
                    map[pattern.Name] = actual.IsNullable ? solved.AsNullable() : solved;
                    return true;
                }

                // 再复用既有 GenericTypeInference 的模式匹配规则处理嵌套/数值提升约束。
                var genericMap = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal)
                {
                    [pattern.Name] = existing.ToTypeInfo()
                };
                if (_genericInference.TryMatchTypePattern(pattern.Name, actual.ToTypeInfo(), genericMap, out var patternReason))
                {
                    map[pattern.Name] = StaticType.FromTypeInfo(genericMap[pattern.Name]);
                    return true;
                }

                if (StaticType.IsAssignableTo(actual, existing, out _) ||
                    StaticType.IsAssignableTo(existing, actual, out _))
                {
                    if (actual.IsNullable && !existing.IsNullable)
                        map[pattern.Name] = existing.AsNullable();
                    return true;
                }

                reason = $"泛型参数 {pattern.Name} 同时被约束为 {existing.DisplayName} 与 {actual.DisplayName}（{patternReason}）";
                return false;
            }

            map[pattern.Name] = actual;
            return true;
        }

        if (pattern.IsFunc && actual.IsFunc)
        {
            if (pattern.Arguments.Count != actual.Arguments.Count)
            {
                reason = $"函数签名参数数量不一致（{pattern.DisplayName} 与 {actual.DisplayName}）";
                return false;
            }

            for (var i = 0; i < pattern.Arguments.Count; i++)
            {
                if (!UnifyOrCheck(pattern.Arguments[i], actual.Arguments[i], map, out reason))
                    return false;
            }

            return true;
        }

        if (!string.IsNullOrWhiteSpace(pattern.AliasTarget))
            pattern = StaticType.Parse(pattern.AliasTarget + (pattern.IsNullable ? "?" : ""));
        if (!string.IsNullOrWhiteSpace(actual.AliasTarget))
            actual = StaticType.Parse(actual.AliasTarget + (actual.IsNullable ? "?" : ""));
        if (pattern.IsNullable && !actual.IsNullable && !actual.IsNull)
        {
            // Nullable target accepts non-null source; compare inner.
            pattern = pattern.NonNullable();
        }

        if (actual.IsNullable && !pattern.IsNullable && !actual.IsNull && !IsGenericParameter(pattern))
        {
            reason = $"可空类型 {actual.DisplayName} 不能赋给非可空类型 {pattern.DisplayName}";
            return false;
        }

        if (!pattern.Name.Equals(actual.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (pattern.Name == "double" && actual.Name == "int") return true;
            if (pattern.Name is "list" or "lazy" && actual.Name is "list" or "lazy")
            {
                if (pattern.Arguments.Count > 0 && actual.Arguments.Count > 0)
                    return UnifyOrCheck(pattern.ElementType, actual.ElementType, map, out reason);
                return true;
            }

            // Named type vs dynamic/object already handled above.
            reason = $"类型不匹配：{actual.DisplayName} 无法赋给 {pattern.DisplayName}";
            return false;
        }

        if (pattern.Arguments.Count != actual.Arguments.Count)
        {
            reason = $"泛型实参数量不一致：{actual.DisplayName} 无法赋给 {pattern.DisplayName}";
            return false;
        }

        for (var i = 0; i < pattern.Arguments.Count; i++)
        {
            if (!UnifyOrCheck(pattern.Arguments[i], actual.Arguments[i], map, out reason))
                return false;
        }

        return true;
    }

} 
