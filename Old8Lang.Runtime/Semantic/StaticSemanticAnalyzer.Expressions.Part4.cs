using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.Semantic;

partial class StaticSemanticAnalyzer
{
    /// <summary>
    /// 用共享约束收集器/求解器合并本次调用的实参类型，供候选匹配与泛型实参映射复用。
    /// </summary>
    private Dictionary<int, StaticType> CollectSharedCallConstraints(
        string targetName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<StaticType?>? indexedArgumentTypes = null,
        IReadOnlyList<StaticType>? positionalTypes = null)
    {
        var solved = new Dictionary<int, StaticType>();
        var context = new TypeInferenceContext();
        try
        {
            var collector = new TypeConstraintCollector(context, new Old8Lang.Compiler.CodeGeneration.LocalManager());
            var positions = new Dictionary<LangExpression, StaticType>(ReferenceEqualityComparer.Instance);
            if (indexedArgumentTypes is not null)
            {
                for (var i = 0; i < Math.Min(indexedArgumentTypes.Count, arguments.Count); i++)
                {
                    if (indexedArgumentTypes[i] is { IsUnknown: false, IsDynamic: false, IsNull: false } indexed)
                        positions[arguments[i]] = indexed;
                }
            }
            else if (positionalTypes is not null)
            {
                for (var i = 0; i < Math.Min(positionalTypes.Count, arguments.Count); i++)
                {
                    if (positionalTypes[i] is { IsUnknown: false, IsDynamic: false, IsNull: false } indexed)
                        positions[arguments[i]] = indexed;
                }
            }

            collector.CollectFromCallArguments(arguments, targetName, argument =>
            {
                if (!positions.TryGetValue(argument, out var staticType)) return null;
                var clr = staticType.ToClrType();
                return clr == typeof(object) ? null : clr;
            });
            if (context.Constraints.Count == 0) return solved;
            _ = new TypeConstraintSolver(context, _inferenceConfig).Solve();
            for (var i = 0; i < arguments.Count; i++)
            {
                var binding = context.GetTypeBinding(TypeInferenceKeys.Param(targetName, i));
                if (binding is null || binding == typeof(object)) continue;
                var mapped = StaticType.FromClrType(binding);
                if (!mapped.IsUnknown && !mapped.IsDynamic && !mapped.IsNull)
                    solved[i] = mapped;
            }
        }
        catch
        {
            // 静态分析只读，容忍共享访问器无法还原的表达式；其余分析继续使用自身推断结果。
            solved.Clear();
        }

        return solved;
    }

    private Dictionary<int, StaticType> CollectSharedCallConstraints(
        string targetName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<StaticType?> argumentTypes) =>
        CollectSharedCallConstraints(targetName, arguments, argumentTypes, null);

    private bool TrySolveFlatGenericConflict(
        string parameterName,
        StaticType existing,
        StaticType actual,
        out StaticType merged)
    {
        merged = existing;
        var existingClr = existing.ToClrType();
        var actualClr = actual.ToClrType();
        if (existingClr == typeof(object) || actualClr == typeof(object))
            return false;

        var context = new TypeInferenceContext();
        context.AddConstraint(new TypeConstraint(TypeConstraintKind.Assignment, parameterName, existingClr,
            new SourcePosition(), 1.0));
        context.AddConstraint(new TypeConstraint(TypeConstraintKind.Assignment, parameterName, actualClr,
            new SourcePosition(), 1.0));
        var solver = new TypeConstraintSolver(context, _inferenceConfig);
        if (!solver.Solve())
            return false;

        var binding = context.GetTypeBinding(parameterName);
        if (binding is null || binding == typeof(object))
            return false;
        var resolved = StaticType.FromClrType(binding);
        if (resolved.IsUnknown || resolved.IsDynamic)
            return false;
        merged = resolved;
        return true;
    }

    private static bool IsGenericParameter(StaticType type)
    {
        if (type.Arguments.Count > 0) return false;
        if (type.Name.Length == 0) return false;
        if (type.Name.Length == 1 && char.IsUpper(type.Name[0])) return true;
        return type.Name.StartsWith("T", StringComparison.Ordinal) && type.Name.Length >= 2 &&
               char.IsUpper(type.Name[1]) || type.Name.Equals("K", StringComparison.Ordinal) ||
               type.Name.Equals("V", StringComparison.Ordinal) || type.Name.Equals("U", StringComparison.Ordinal) ||
               type.Name.Equals("R", StringComparison.Ordinal) || type.Name.Equals("E", StringComparison.Ordinal);
    }

    private void Unify(StaticType pattern, StaticType actual, Dictionary<string, StaticType> map)
    {
        if (pattern.IsUnknown || actual.IsUnknown || pattern.IsDynamic || actual.IsDynamic) return;
        if (IsGenericParameter(pattern))
        {
            if (!map.ContainsKey(pattern.Name) || map[pattern.Name].IsUnknown)
                map[pattern.Name] = actual;
            else if (map[pattern.Name].IsNull && !actual.IsNull)
                map[pattern.Name] = actual;
            else if (!map[pattern.Name].Name.Equals(actual.Name, StringComparison.OrdinalIgnoreCase))
            {
                var genericMap = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal)
                {
                    [pattern.Name] = map[pattern.Name].ToTypeInfo()
                };
                var constraints = new List<(string Pattern, ITypeInfo ActualType)>
                {
                    (pattern.Name, actual.ToTypeInfo())
                };
                var inferred = _genericInference.InferTypeArgumentsFromPatterns(constraints, genericMap);
                if (inferred is not null)
                    map[pattern.Name] = StaticType.FromTypeInfo(inferred[pattern.Name]);
            }
            return;
        }

        if (pattern.Name.Equals(actual.Name, StringComparison.OrdinalIgnoreCase) &&
            pattern.Arguments.Count == actual.Arguments.Count)
        {
            for (var i = 0; i < pattern.Arguments.Count; i++)
                Unify(pattern.Arguments[i], actual.Arguments[i], map);
        }
        else if (pattern.IsFunc && actual.IsFunc && pattern.Arguments.Count == actual.Arguments.Count)
        {
            for (var i = 0; i < pattern.Arguments.Count; i++)
                Unify(pattern.Arguments[i], actual.Arguments[i], map);
        }
    }

    private (bool Valid, string Reason, StaticType ReturnType) TrialCandidate(
        FunctionDecl candidate,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        Dictionary<string, StaticType> map,
        StaticType? receiverType,
        Dictionary<string, StaticType> workingMap,
        StaticType? expected)
    {
        _trialDepth++;
        var savedEvidence = _evidence.Count;
        var savedCalls = _calls.Count;
        var savedDiagnostics = _diagnostics.Count;
        var savedFlow = _flow.Clone();
        var savedLambdaConflicts = _lambdaConflictCount;
        var savedLambdaMessage = _lastLambdaConflictMessage;
        try
        {
            var (valid, result, reason) = AnalyzeCandidateBody(candidate, arguments, namedArguments, workingMap, receiverType,
                expected, recordEvidence: false, trial: true);
            return (valid, reason, result);
        }
        finally
        {
            _trialDepth--;
            _lambdaConflictCount = savedLambdaConflicts;
            _lastLambdaConflictMessage = savedLambdaMessage;
            if (_evidence.Count > savedEvidence) _evidence.RemoveRange(savedEvidence, _evidence.Count - savedEvidence);
            if (_calls.Count > savedCalls) _calls.RemoveRange(savedCalls, _calls.Count - savedCalls);
            if (_diagnostics.Count > savedDiagnostics)
                _diagnostics.RemoveRange(savedDiagnostics, _diagnostics.Count - savedDiagnostics);
            _flow.CopyFrom(savedFlow);
        }
    }

    private (StaticType ReturnType, string Reason, IReadOnlyList<StaticCallCandidateInfo>? Details) InvokeSelectedFunction(
        FunctionDecl fn,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        Dictionary<string, StaticType> map,
        StaticType? receiverType,
        string callName,
        List<StaticCallCandidateInfo>? candidateInfos,
        bool recordEvidence)
    {
        if (recordEvidence)
        {
            CheckContractCall(fn, arguments, namedArguments, position);
        }

        var (_, result, reason) = AnalyzeCandidateBody(fn, arguments, namedArguments, map, receiverType, expected,
            recordEvidence, trial: false);
        var infos = candidateInfos?.Select(c => c with
        {
            Selected = c.DefinitionUri == fn.Uri && c.DefinitionLine == fn.Position.Line &&
                       c.DefinitionColumn == fn.Position.Column && c.Name == fn.Name,
            Status = c.DefinitionUri == fn.Uri && c.DefinitionLine == fn.Position.Line &&
                     c.DefinitionColumn == fn.Position.Column && c.Name == fn.Name ? "Selected" : c.Status,
            Reason = c.DefinitionUri == fn.Uri && c.DefinitionLine == fn.Position.Line &&
                     c.DefinitionColumn == fn.Position.Column && c.Name == fn.Name ? reason : c.Reason
        }).ToList();
        if (recordEvidence)
        {
            _calls.AddRange(infos ?? [MakeCandidateInfo(fn, true, SemanticCandidateStatus.Selected, reason, result)]);
        }

        return (result, reason, infos);
    }

    private (bool Valid, StaticType ReturnType, string Reason) AnalyzeCandidateBody(
        FunctionDecl fn,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        Dictionary<string, StaticType> map,
        StaticType? receiverType,
        StaticType? expected,
        bool recordEvidence,
        bool trial)
    {
        var namedByName = namedArguments.ToDictionary(n => n.Name, n => n, StringComparer.Ordinal);
        var positionalCount = arguments.Count;
        var paramTypes = new List<StaticType>();
        for (var i = 0; i < fn.Parameters.Count; i++)
        {
            var param = fn.Parameters[i];
            var pattern = StaticType.Parse(param.AssumptionType);
            LangExpression? actualExpr = i < positionalCount
                ? arguments[i]
                : namedByName.TryGetValue(param.IdName, out var named) ? named.Value : null;
            if (actualExpr is null && i == 0 && fn.MethodOwner is not null && receiverType is not null)
            {
                var recvType = receiverType.IsNullable ? receiverType.NonNullable() : receiverType;
                if (!pattern.IsUnknown && !UnifyOrCheck(pattern, recvType, map, out var recvReason))
                {
                    if (!trial)
                        Report(StaticDiagnosticCodes.TypeMismatch,
                            $"方法 '{fn.Name}' 接收者类型 {recvType.DisplayName} 与声明 {pattern.DisplayName} 不匹配：{recvReason}",
                            fn.Position, "call-context", proofError: true);
                    return (false, Unknown, recvReason);
                }

                continue;
            }

            if (actualExpr is LambdaExpression lambda)
            {
                var expectedParam = DeriveLambdaExpectedParameter(pattern, map);
                var expectedReturn = DeriveLambdaExpectedReturn(pattern, map);
                if (expectedReturn is { IsUnknown: false } && IsGenericParameter(pattern) == false &&
                    pattern.IsFunc && pattern.FunctionReturn is not null)
                {
                    expectedReturn = pattern.Substitute(map).FunctionReturn;
                }

                var conflictsBefore = _lambdaConflictCount;
                _lastLambdaConflictMessage = null;
                var lambdaType = AnalyzeLambda(lambda, expectedParam is null ? null : [expectedParam], expectedReturn,
                    $"调用 {fn.Name} 的参数 '{param.IdName}'", out var declaredLambdaReturn, null, null);
                if (!pattern.IsUnknown)
                    Unify(pattern, lambdaType, map);
                if (_lambdaConflictCount != conflictsBefore)
                    return (false, Unknown, _lastLambdaConflictMessage ??
                        $"Lambda 实参 '{param.IdName}' 与候选 {fn.Identity} 冲突");
                continue;
            }

            if (actualExpr is not null && !pattern.IsUnknown)
            {
                var actualType = InferExpression(actualExpr, pattern.Substitute(map));
                if (!actualType.IsUnknown && !pattern.IsUnknown)
                {
                    var substituted = pattern.Substitute(map);
                    if (!StaticType.IsAssignableTo(actualType, substituted, out var reason) &&
                        !UnifyOrCheck(pattern, actualType, map, out _))
                    {
                        if (!trial)
                        {
                            Report(StaticDiagnosticCodes.TypeMismatch,
                                $"调用 '{fn.Name}' 的参数 '{param.IdName}' 需要 {substituted.DisplayName}，实参为 {actualType.DisplayName}（{reason}）",
                                actualExpr.Position, "call-context", proofError: true,
                                related: [MakeRelated(fn.Position, $"函数声明位置 {fn.Name}")]);
                        }

                        return (false, Unknown, reason);
                    }
                }
            }
        }

        var returnPattern = fn.ReturnType;
        var substitutedReturn = returnPattern.Substitute(map);
        if (returnPattern.IsUnknown || returnPattern.IsDynamic || IsGenericParameter(returnPattern) && !map.ContainsKey(returnPattern.Name))
        {
            var inferred = EnsureFunctionReturnInferred(fn, map);
            if (!inferred.IsUnknown)
                substitutedReturn = inferred.Substitute(map);
            else if (IsGenericParameter(returnPattern) && IsGenericParameter(substitutedReturn) == false)
                substitutedReturn = returnPattern.Substitute(map);
        }

        if (expected is { IsUnknown: false } && !expected.IsDynamic && IsGenericParameter(returnPattern) &&
            !map.ContainsKey(returnPattern.Name) && !substitutedReturn.IsUnknown && !substitutedReturn.IsGenericParameterLike())
        {
            if (!StaticType.IsAssignableTo(substitutedReturn, expected, out var retReason) &&
                !StaticType.IsAssignableTo(expected, substitutedReturn, out _))
            {
                if (!trial)
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"调用 '{fn.Name}' 的返回类型 {substitutedReturn.DisplayName} 不满足期望类型 {expected.DisplayName}（{retReason}）",
                        fn.Position, "call-context", proofError: true);
            }
        }

        if (substitutedReturn.IsUnknown)
        {
            // IL/VM require concrete types; report an actionable annotation hint.
            if (!trial && _options.TypeInferenceEnabled && (_mode == SemanticTargetMode.Il || _mode == SemanticTargetMode.Vm))
            {
                foreach (var param in fn.Parameters.Where(p => string.IsNullOrWhiteSpace(p.AssumptionType)))
                {
                    var paramType = map.TryGetValue(param.AssumptionType, out var mapped) ? mapped : Unknown;
                }

                if (_options.ExplicitTargetRequested || !IsDynamic)
                {
                    var needsAnnotation = fn.Parameters.Any(p => p.DefaultValue is null && string.IsNullOrWhiteSpace(p.AssumptionType));
                    if (needsAnnotation || string.IsNullOrWhiteSpace(fn.ReturnAnnotation))
                    {
                        Report(StaticDiagnosticCodes.ModeIncompatible,
                            $"目标模式 {_mode} 需要具体类型，无法为 '{fn.Name}' 确定返回类型；请补充参数或返回类型注解，或切换后端",
                            fn.Syntax.Id?.Position ?? fn.Syntax.Position, "mode-compatibility",
                            allowInDynamic: _options.ExplicitTargetRequested);
                    }
                }
            }

            if (!trial)
            {
                AddEvidence("call", fn.Name, fn.Position, Unknown, TypeEvidenceKind.Unknown,
                    SemanticUnknownReason.MissingTypeAnnotation,
                    $"无法确定函数 '{fn.Name}' 的返回类型（递归或缺少证据）", fn.Identity, fn.Identity,
                    CurrentScope?.Identity);
            }
        }

        return (true, substitutedReturn, substitutedReturn.IsUnknown ? "缺少返回类型证据" : "类型已确定");
    }

    private StaticType EnsureFunctionReturnInferred(FunctionDecl fn, Dictionary<string, StaticType> map)
    {
        if (fn.ReturnAnnotation is { Length: > 0 })
            return fn.ReturnType;

        if (fn.CachedInferredReturn is not null)
            return fn.CachedInferredReturn;

        var key = $"return:{fn.Identity}";
        if (!_activeInferenceKeys.Add(key))
        {
            if (IsChecked || IsStrict)
            {
                Report(StaticDiagnosticCodes.RecursiveInference,
                    $"函数 '{fn.Name}' 的返回类型推断形成递归，已停止并保留未知；请补充返回类型注解",
                    fn.Position, "inference", proofError: false);
            }

            return Unknown;
        }

        _callDepth++;
        var declarationKey = $"decl:{_uri}:{RuntimeHelpers.GetHashCode(fn.Syntax)}";
        var hadDeclaration = _analyzedDeclarations.Remove(declarationKey);
        try
        {
            var savedFlow = _flow;
            var savedScopes = _scopes.ToArray();
            _flow = new FlowState();
            var returnType = AnalyzeFunctionDeclaration(fn, receiverType: fn.MethodOwner is null ? null : new StaticType(fn.MethodOwner),
                analyzeBody: true, outerFlow: null);
            if (!returnType.IsUnknown) fn.CachedInferredReturn = returnType;
            _flow = savedFlow;
            while (_scopes.Count > savedScopes.Length) _scopes.Pop();
            return returnType;
        }
        finally
        {
            if (hadDeclaration) _analyzedDeclarations.Add(declarationKey);
            _callDepth--;
            _activeInferenceKeys.Remove(key);
        }
    }

    internal StaticType AnalyzeLambda(
        LambdaExpression lambda,
        IReadOnlyList<StaticType>? expectedParams,
        StaticType? expectedReturn,
        string reason,
        out StaticType declaredReturn,
        string? receiverName = null,
        string? methodName = null)
    {
        declaredReturn = StaticType.Parse(lambda.Id?.AssumptionType);
        var savedFlow = _flow;
        _flow = new FlowState();
        var scopeIdentity = $"lambda:{_uri}:{lambda.Position.Line}:{lambda.Position.Column}:{++_scopeCounter}:{++_lambdaDepth}";
        BeginScope(scopeIdentity, isFunction: true, functionName: "<lambda>");
        var fnCtx = new FunctionContext
        {
            Name = "<lambda>",
            Identity = scopeIdentity,
            DeclaredReturn = declaredReturn,
            IsAsync = lambda.IsAsync,
            ScopeIdentity = scopeIdentity,
            IsLambda = true
        };
        _functionStack.Push(fnCtx);

        var paramInfos = new List<(string Name, StaticType Type, bool IsExplicit)>();
        var hadParameterConflict = false;
        for (var i = 0; i < lambda.Parameters.Count; i++)
        {
            var param = lambda.Parameters[i];
            var explicitType = StaticType.Parse(param.AssumptionType);
            var expectedParam = expectedParams is not null && i < expectedParams.Count ? expectedParams[i] : Unknown;
            var boundType = explicitType.IsUnknown ? expectedParam : explicitType;
            var explicitReason = string.Empty;
            if (!explicitType.IsUnknown && !expectedParam.IsUnknown && !expectedParam.IsDynamic &&
                !StaticType.IsAssignableTo(explicitType, expectedParam, out explicitReason) &&
                !StaticType.IsAssignableTo(expectedParam, explicitType, out _))
            {
                hadParameterConflict = true;
                _lambdaConflictCount++;
                _lastLambdaConflictMessage =
                    $"Lambda 参数 '{param.IdName}' 的显式注解 {explicitType.DisplayName} 与调用上下文期望 {expectedParam.DisplayName} 冲突：{explicitReason}";
                if (!InTrial)
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        _lastLambdaConflictMessage,
                        param.Position, "call-context", proofError: true);
                }
            }

            var varInfo = new VarInfo
            {
                Name = param.IdName,
                Type = boundType,
                IsExplicit = !explicitType.IsUnknown,
                IsDynamicBoundary = boundType.IsDynamic,
                IsMutable = true,
                Identity = BindingIdentity(param.IdName, param.Position, $"{scopeIdentity}#{param.IdName}", "Parameter"),
                ScopeIdentity = scopeIdentity,
                Position = param.Position,
                Depth = _functionStack.Count
            };
            CurrentScope.Variables[param.IdName] = varInfo;
            _flow.Variables[param.IdName] = varInfo;
            paramInfos.Add((param.IdName, boundType, !explicitType.IsUnknown));

            if (!InTrial && !param.IdName.StartsWith("<>__o8", StringComparison.Ordinal))
            {
                AddEvidence("lambda-parameter", param.IdName, param.Position, boundType,
                    !explicitType.IsUnknown ? TypeEvidenceKind.ExplicitAnnotation :
                    boundType.IsUnknown ? TypeEvidenceKind.Unknown : TypeEvidenceKind.Inferred,
                    boundType.IsUnknown ? SemanticUnknownReason.MissingTypeAnnotation : SemanticUnknownReason.None,
                    boundType.IsUnknown
                        ? $"Lambda 参数 '{param.IdName}' 缺少显式注解且调用上下文无法推断"
                        : explicitType.IsUnknown
                            ? $"从上下文 {reason} 推断 Lambda 参数类型"
                            : "来自显式参数注解",
                    varInfo.Identity, varInfo.Identity, scopeIdentity);

                if (explicitType.IsUnknown && boundType.IsUnknown && (IsStrict))
                {
                    var fixEdits = BuildLambdaAnnotationEdit(param, boundType);
                    Report(StaticDiagnosticCodes.UnknownEvidence,
                        $"Lambda 参数 '{param.IdName}' 缺少可推断的类型证据（上下文：{reason}）；请补充参数注解或显式使用 any",
                        param.Position, "unknown-evidence", proofError: true,
                        fixTitle: fixEdits is null ? "显式标记为 any" : $"为参数 '{param.IdName}' 补充注解",
                        fixKind: fixEdits is null ? StaticQuickFixKinds.MakeExplicitDynamic : StaticQuickFixKinds.AddLambdaAnnotation,
                        edits: fixEdits ?? BuildExplicitDynamicAnnotationEdit(param));
                }
                else if (explicitType.IsUnknown && boundType.IsUnknown && IsChecked)
                {
                    Report(StaticDiagnosticCodes.UnknownEvidence,
                        $"Lambda 参数 '{param.IdName}' 的类型未知：{reason} 未提供足够证据",
                        param.Position, "unknown-evidence", proofError: true);
                }
            }
        }

        AnalyzeBlockBody(lambda.Body, createScope: true);
        var bodyReturn = declaredReturn.IsUnknown ? MergeReturnTypes(fnCtx.ReturnTypes) : declaredReturn;
        if (!declaredReturn.IsUnknown)
        {
            foreach (var ret in fnCtx.ReturnTypes)
            {
                if (!ret.IsUnknown && !StaticType.IsAssignableTo(ret, declaredReturn, out var reasonRet) && !InTrial)
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"Lambda 返回类型 {ret.DisplayName} 与声明的 {declaredReturn.DisplayName} 冲突：{reasonRet}",
                        lambda.Position, "return", proofError: true);
                }
            }
        }

        if (!hadParameterConflict && expectedReturn is { IsUnknown: false, IsDynamic: false } &&
            !HasUnresolvedGenericParameter(expectedReturn) && !bodyReturn.IsUnknown &&
            !StaticType.IsAssignableTo(bodyReturn, expectedReturn, out var expectedReason))
        {
            _lambdaConflictCount++;
            if (!InTrial)
            {
                var existingFix = _diagnostics.LastOrDefault();
                Report(StaticDiagnosticCodes.TypeMismatch,
                    $"Lambda 返回类型 {bodyReturn.DisplayName} 不满足调用上下文期望 {expectedReturn.DisplayName}：{expectedReason}",
                    lambda.Position, "call-context", proofError: true);
            }
        }

        var resultType = new StaticType("func", [.. paramInfos.Select(p => p.Type), bodyReturn]);
        if (!InTrial)
        {
            AddEvidence("lambda-result", $"<lambda>{lambda.Position.Line}:{lambda.Position.Column}",
                lambda.Position, resultType,
                bodyReturn.IsUnknown ? TypeEvidenceKind.Unknown : TypeEvidenceKind.Inferred,
                bodyReturn.IsUnknown ? SemanticUnknownReason.MissingTypeAnnotation : SemanticUnknownReason.None,
                bodyReturn.IsUnknown ? "Lambda 返回类型未知" : $"Lambda 返回类型由控制流推断（{reason}）",
                scopeIdentity, scopeIdentity, scopeIdentity);

            // Provide annotation quick fixes for omitted parameters when types were inferred.
            foreach (var param in lambda.Parameters.Where(p => string.IsNullOrWhiteSpace(p.AssumptionType)))
            {
                var inferred = paramInfos.FirstOrDefault(p => p.Name == param.IdName);
                if (!inferred.Type.IsUnknown && param.Position.Line > 0)
                {
                    // Evidence already carries inferred type; quick fix is surfaced on relevant diagnostics.
                }
            }
        }

        var capturedWrites = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assigned in fnCtx.AssignedNames)
        {
            if (assigned == "<await>") continue;
            var outer = LookupOuterVariable(assigned, scopeIdentity);
            if (outer is not null) capturedWrites.Add(assigned);
        }

        if (capturedWrites.Count > 0)
        {
            _lambdaCapturedByNode[lambda] = capturedWrites;
        }

        _functionStack.Pop();
        EndScope();
        _flow = savedFlow;
        foreach (var assigned in fnCtx.AssignedNames)
        {
            if (assigned == "<await>")
            {
                WithdrawProofsAfterAwait();
                continue;
            }

            var canonical = ResolveCanonical(assigned);
            _flow.ProvenNonNull.Remove(canonical);
            if (_flow.Variables.TryGetValue(canonical, out var assignedVar) && assignedVar.IsMutable)
                _flow.ProvenNull.Remove(canonical);
        }

        _lambdaDepth--;
        return resultType;
    }

} 
