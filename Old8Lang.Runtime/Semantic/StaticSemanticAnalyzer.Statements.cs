using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.Execution;
using System.Runtime.CompilerServices;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private SourcePosition _currentStatementPosition;

    internal void AddBinding(
        string name,
        StaticType type,
        bool explicitType,
        SourcePosition position,
        bool isDynamicBoundary,
        bool isMutable = true)
    {
        var scope = CurrentScope;
        var info = new VarInfo
        {
            Name = name,
            Type = type,
            IsExplicit = explicitType,
            IsDynamicBoundary = isDynamicBoundary || type.IsDynamic,
            IsMutable = isMutable,
            Identity = BindingIdentity(name, position, $"{scope.Identity}#{name}"),
            ScopeIdentity = scope.Identity,
            Position = position,
            Depth = _functionStack.Count
        };
        scope.Variables[name] = info;
        _flow.Variables[name] = info;
        _flow.KnownScalars.Remove(name);
    }

    internal void AnalyzeBlockBody(BlockStatement block, bool createScope)
    {
        if (createScope)
        {
            CollectDeclarations(block, isTopLevel: false);
            _ = CurrentScope;
            var parentKeys = _flow.Variables.Keys.ToHashSet(StringComparer.Ordinal);
            BeginScope();
            var newScopeIdentity = CurrentScope.Identity;
            try
            {
                AnalyzeStatements(block);
            }
            finally
            {
                EndScope();
                foreach (var key in _flow.Variables.Keys.ToList())
                {
                    if (!parentKeys.Contains(key) &&
                        _flow.Variables[key].ScopeIdentity == newScopeIdentity)
                    {
                        _flow.Variables.Remove(key);
                    }
                }
            }

            return;
        }

        AnalyzeStatements(block);
    }

    private static bool IsPreludeSynthetic(OldStatement statement) =>
        string.Equals(statement.Position.FileName, ResultPrelude.FileName, StringComparison.Ordinal);

    private void AnalyzeStatements(BlockStatement block)
    {
        foreach (var statement in block.ImportStatements)
        {
            if (IsPreludeSynthetic(statement))
                continue;
            switch (statement)
            {
                case FuncInit func:
                    AnalyzeFunctionDeclaration(func.Syntax, null, true, func.Position);
                    break;
                case AsyncFuncInit asyncFunc:
                    AnalyzeFunctionDeclaration(asyncFunc.Syntax, null, true, asyncFunc.Position);
                    break;
                case ClassInit classInit:
                    AnalyzeClassDeclaration(classInit);
                    break;
                case ImportStatement:
                    break;
                case EnumInit:
                    break;
                default:
                    AnalyzeStatement(statement);
                    break;
            }
        }

        foreach (var statement in block.OtherStatements)
        {
            if (IsPreludeSynthetic(statement))
                continue;
            if (_flow.Terminated || _flow.Breaks || _flow.Continues)
            {
                if (statement is not BlockStatement { OtherStatements.Count: 0, ImportStatements.Count: 0 })
                {
                    Report(StaticDiagnosticCodes.Unreachable,
                        "此语句位于已经终止的控制流之后，不可达", statement.Position, "unreachable", proofError: true);
                }
            }

            AnalyzeStatement(statement);
        }
    }

    private void AnalyzeStatementCore(OldStatement statement)
    {
        _currentStatementPosition = statement.Position;
        switch (statement)
        {
            case BlockStatement block:
                AnalyzeBlockBody(block, createScope: true);
                break;
            case SetStatement set:
                AnalyzeSetStatement(set);
                break;
            case ReturnStatement ret:
                AnalyzeReturn(ret);
                break;
            case IfStatement ifStmt:
                AnalyzeIf(ifStmt);
                break;
            case WhileStatement whileStmt:
                AnalyzeWhile(whileStmt);
                break;
            case ForStatement forStmt:
                AnalyzeFor(forStmt);
                break;
            case ForInStatement forIn:
                AnalyzeForIn(forIn);
                break;
            case AsyncForInStatement asyncForIn:
                AnalyzeAsyncForIn(asyncForIn);
                break;
            case TryStatement tryStmt:
                AnalyzeTry(tryStmt);
                break;
            case SwitchStatement switchStmt:
                AnalyzeSwitch(switchStmt);
                break;
            case ThrowStatement throwStmt:
                if (throwStmt.Expression is not null) InferExpression(throwStmt.Expression);
                if (throwStmt.CauseExpression is not null) InferExpression(throwStmt.CauseExpression);
                _flow.Terminated = true;
                break;
            case DeferStatement defer:
                AnalyzeDefer(defer);
                break;
            case UsingStatement usingStmt:
                AnalyzeUsing(usingStmt);
                break;
            case DelStatement delStmt:
                if (delStmt.Id is { } delId)
                {
                    var canonicalDel = ResolveCanonical(delId.IdName);
                    _flow.ProvenNonNull.Remove(canonicalDel);
                    _flow.ProvenNull.Remove(canonicalDel);
                    _flow.NarrowedTypes.Remove(canonicalDel);
                    _flow.Aliases.Remove(canonicalDel);
                    _flow.KnownScalars.Remove(canonicalDel);
                }
                break;
            case BreakStatement:
                _flow.Terminated = true;
                _flow.Breaks = true;
                break;
            case ContinueStatement:
                _flow.Terminated = true;
                _flow.Continues = true;
                break;
            case YieldStatement yieldStmt:
                InferExpression(yieldStmt.YieldExpression);
                break;
            case FuncRunStatement funcRun:
                if (funcRun.Expression is not null) InferExpression(funcRun.Expression);
                break;
            case FuncInit func:
                AnalyzeFunctionDeclaration(func.Syntax, null, true, func.Position);
                break;
            case AsyncFuncInit asyncFunc:
                AnalyzeFunctionDeclaration(asyncFunc.Syntax, null, true, asyncFunc.Position);
                break;
            case ClassInit classInit:
                AnalyzeClassDeclaration(classInit);
                break;
            case EnumInit:
                break;
            case ImportStatement:
                break;
            case SelectStatement selectStmt:
                AnalyzeSelect(selectStmt);
                break;
            default:
                AnalyzeGenericStatement(statement);
                break;
        }
    }

    private void AnalyzeGenericStatement(OldStatement statement)
    {
        // Fall back to reflecting statement children so novel statements still get basic checks.
        foreach (var property in statement.GetType().GetProperties())
        {
            if (property.GetIndexParameters().Length > 0) continue;
            object? value;
            try { value = property.GetValue(statement); }
            catch (Exception caughtException) when (caughtException is System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) { continue; }
            if (value is LangExpression expression)
            {
                InferExpression(expression);
            }
            else if (value is OldStatement childStatement)
            {
                AnalyzeStatement(childStatement);
            }
            else if (value is System.Collections.IEnumerable enumerable and not string)
            {
                foreach (var item in enumerable)
                {
                    if (item is OldStatement s) AnalyzeStatement(s);
                    else if (item is LangExpression e) InferExpression(e);
                }
            }
        }
    }

    private void AnalyzeSelect(SelectStatement selectStmt)
    {
        // Best-effort: analyze channels / message cases via reflection when shape varies.
        foreach (var property in selectStmt.GetType().GetProperties())
        {
            if (property.GetIndexParameters().Length > 0) continue;
            object? value;
            try { value = property.GetValue(selectStmt); }
            catch (Exception caughtException) when (caughtException is System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) { continue; }
            if (value is System.Collections.IEnumerable enumerable and not string)
            {
                foreach (var item in enumerable)
                {
                    if (item is OldStatement s) AnalyzeStatement(s);
                    else if (item is LangExpression e) InferExpression(e);
                }
            }
            else if (value is OldStatement s2)
            {
                AnalyzeStatement(s2);
            }
            else if (value is LangExpression e2)
            {
                InferExpression(e2);
            }
        }
    }

    // ------------------------------------------------------------------
    // Declarations
    // ------------------------------------------------------------------
    internal StaticType AnalyzeFunctionDeclaration(
        FunctionSyntax syntax,
        StaticType? receiverType,
        bool analyzeBody,
        SourcePosition? declarationPosition = null)
    {
        var name = syntax.Id?.IdName ?? "<lambda>";
        var key = $"decl:{_uri}:{RuntimeHelpers.GetHashCode(syntax)}";
        var existingFn = Functions.TryGetValue(name, out var registered)
            ? registered.FirstOrDefault(f => ReferenceEquals(f.Syntax, syntax))
            : null;
        var identity = existingFn?.Identity ?? $"{_uri}#{name}/{syntax.Parameters.Count}";

        if (!analyzeBody)
            return existingFn?.ReturnType ?? StaticType.Parse(syntax.Id?.AssumptionType);

        if (!_analyzedDeclarations.Add(key))
        {
            return existingFn?.CachedInferredReturn ?? existingFn?.ReturnType ?? Unknown;
        }

        var savedFlow = _flow;
        var savedScopes = _scopes.ToArray();
        _flow = new FlowState();
        var scopeIdentity = $"func:{identity}:{++_scopeCounter}";
        BeginScope(scopeIdentity, isFunction: true, functionName: name);

        var declaredReturn = StaticType.Parse(syntax.Id?.AssumptionType);
        var fnCtx = new FunctionContext
        {
            Name = name,
            Identity = identity,
            DeclaredReturn = declaredReturn,
            IsAsync = syntax.IsAsync,
            ScopeIdentity = scopeIdentity,
            UnstableNames = CollectUnstableNames(syntax.Body, syntax.Parameters)
        };
        _functionStack.Push(fnCtx);

        var genericParams = syntax.GenericParameters?.Select(g => g.Name).ToList() ?? [];
        foreach (var generic in genericParams)
        {
            var genericVar = new VarInfo
            {
                Name = generic,
                Type = new StaticType(generic),
                IsExplicit = true,
                Identity = $"{scopeIdentity}#<generic:{generic}>",
                ScopeIdentity = scopeIdentity,
                Depth = _functionStack.Count,
                Position = syntax.Position
            };
            _flow.Variables[genericVar.Name] = genericVar;
        }

        if (receiverType is not null && syntax.Id is not null)
        {
            var thisInfo = new VarInfo
            {
                Name = "this",
                Type = receiverType,
                IsExplicit = true,
                IsMutable = false,
                Identity = $"{scopeIdentity}#this",
                ScopeIdentity = scopeIdentity,
                Depth = _functionStack.Count,
                Position = syntax.Position
            };
            CurrentScope.Variables["this"] = thisInfo;
            _flow.Variables["this"] = thisInfo;
        }

        foreach (var parameter in syntax.Parameters)
        {
            var annotation = StaticType.Parse(parameter.AssumptionType);
            var paramType = annotation;
            if (paramType.IsUnknown && !string.IsNullOrWhiteSpace(parameter.AssumptionType))
                paramType = new StaticType(parameter.AssumptionType);
            var explicitType = !string.IsNullOrWhiteSpace(parameter.AssumptionType);
            var info = new VarInfo
            {
                Name = parameter.IdName,
                Type = paramType,
                IsExplicit = explicitType,
                IsDynamicBoundary = annotation.IsDynamic,
                IsMutable = true,
                Identity = BindingIdentity(parameter.IdName, parameter.Position, $"{scopeIdentity}#{parameter.IdName}", "Parameter"),
                ScopeIdentity = scopeIdentity,
                Depth = _functionStack.Count,
                Position = parameter.Position
            };
            CurrentScope.Variables[parameter.IdName] = info;
            _flow.Variables[parameter.IdName] = info;

            if (!InTrial && parameter.Position.Line > 0 && !explicitType && genericParams.Count == 0)
            {
                // Parameter evidence is recorded for hint/rename consumers.
                AddEvidence("parameter", parameter.IdName, parameter.Position, paramType,
                    TypeEvidenceKind.Unknown, SemanticUnknownReason.MissingTypeAnnotation,
                    $"参数 '{parameter.IdName}' 未声明类型注解", info.Identity, info.Identity, scopeIdentity);
            }
            else if (!InTrial && explicitType && parameter.Position.Line > 0)
            {
                AddEvidence("parameter", parameter.IdName, parameter.Position, paramType,
                    TypeEvidenceKind.ExplicitAnnotation, SemanticUnknownReason.None,
                    "来自显式参数注解", info.Identity, info.Identity, scopeIdentity);
            }

            if (parameter.DefaultValue is not null)
            {
                var defaultValue = InferExpression(parameter.DefaultValue, explicitType ? annotation : null);
                if (explicitType && !defaultValue.IsUnknown &&
                    !StaticType.IsAssignableTo(defaultValue, annotation, out var defReason))
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"参数 '{parameter.IdName}' 的默认值类型 {defaultValue.DisplayName} 与注解 {annotation.DisplayName} 冲突：{defReason}",
                        parameter.DefaultValue.Position, "declaration", proofError: true,
                        related: [MakeRelated(parameter.Position, "参数声明位置")]);
                }
            }
        }

        AnalyzeBlockBody(syntax.Body, createScope: true);
        CheckContractFunctionPostcondition(existingFn?.ContractSyntax ?? syntax);
        var inferred = MergeReturnTypes(fnCtx.ReturnTypes);
        if (declaredReturn.IsUnknown)
        {
            var result = inferred;
            if (existingFn is not null && !result.IsUnknown) existingFn.CachedInferredReturn = result;
            _functionStack.Pop();
            EndScope();
            _flow = savedFlow;
            RestoreScopes(savedScopes);
            return result;
        }

        _functionStack.Pop();
        EndScope();
        _flow = savedFlow;
        RestoreScopes(savedScopes);
        if (existingFn is not null && !declaredReturn.IsUnknown) existingFn.CachedInferredReturn = declaredReturn;
        return declaredReturn;
    }

    private void RestoreScopes(ScopeInfo[] saved)
    {
        while (_scopes.Count > saved.Length) _scopes.Pop();
    }

    private void AnalyzeClassDeclaration(ClassInit classInit)
    {
        if (IsPreludeSynthetic(classInit))
            return;
        var syntax = classInit.Syntax;
        var key = $"class:{_uri}:{RuntimeHelpers.GetHashCode(syntax)}";
        if (!_analyzedDeclarations.Add(key)) return;

        if (!Classes.TryGetValue(syntax.ClassName, out var classDecl))
        {
            RegisterClass(syntax);
            if (!Classes.TryGetValue(syntax.ClassName, out classDecl)) return;
        }

        var receiverType = new StaticType(classDecl.Name);
        var methodPositions = new Dictionary<FunctionSyntax, SourcePosition>();
        foreach (var statement in syntax.Body.ImportStatements)
        {
            if (statement is ClassFuncInitStatement methodInit)
            {
                methodPositions[methodInit.Function] = methodInit.Position;
            }
        }

        foreach (var method in classDecl.Methods)
        {
            var position = methodPositions.TryGetValue(method.Syntax, out var registeredPosition)
                ? registeredPosition
                : method.Position;
            AnalyzeFunctionDeclaration(method.Syntax, receiverType, true, position);
        }

        foreach (var statement in syntax.Body.ImportStatements)
        {
            if (statement is ClassFuncInitStatement)
            {
            }
            else if (statement is ClassFieldSetStatement fieldSet)
            {
                var expected = StaticType.Parse(fieldSet.Id.AssumptionType);
                var valueType = InferExpression(fieldSet.Value, expected.IsUnknown ? null : expected);
                if (!expected.IsUnknown && !valueType.IsUnknown &&
                    !StaticType.IsAssignableTo(valueType, expected, out var reason))
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"字段 '{fieldSet.Id.IdName}' 声明为 {expected.DisplayName}，初始化值为 {valueType.DisplayName}：{reason}",
                        fieldSet.Value.Position, "declaration", proofError: true);
                }
            }
        }

        foreach (var statement in syntax.Body.OtherStatements)
        {
            if (statement is ClassFuncInitStatement) continue;
            AnalyzeStatement(statement);
        }
    }

    // ------------------------------------------------------------------
    // Assignments and returns
    // ------------------------------------------------------------------
    private void AnalyzeSetStatement(SetStatement set)
    {
        var isSyntheticTarget = set.Id is not null &&
                                set.Id.IdName.StartsWith("<>__o8_compound_", StringComparison.Ordinal);

        if (set.Id is not null)
        {
            var id = set.Id;
            var name = id.IdName;
            var canonical = ResolveCanonical(name);
            var isConst = StaticType.IsConstAnnotation(id.AssumptionType);
            var annotation = StaticType.Parse(id.AssumptionType);
            var hasAnnotation = !string.IsNullOrWhiteSpace(id.AssumptionType) && !isConst;

            if (isSyntheticTarget && set.Value is LangId rhsId)
            {
                // Synthetic compound temporary alias: track alias to resolve guards like isnull(tmp).
                var rhsCanonical = ResolveCanonical(rhsId.IdName);
                var rhsVar = LookupVariable(rhsCanonical);
                var rhsType = rhsVar is null ? Unknown : EffectiveFlowType(rhsCanonical, rhsVar);
                var tempInfo = new VarInfo
                {
                    Name = name,
                    Type = rhsType,
                    IsExplicit = false,
                    IsMutable = true,
                    Identity = $"{CurrentScope.Identity}#{name}",
                    ScopeIdentity = CurrentScope.Identity,
                    Position = id.Position,
                    Depth = _functionStack.Count
                };
                _flow.Variables[name] = tempInfo;
                _flow.Aliases[name] = rhsCanonical;
                return;
            }

            var existing = LookupVariable(canonical);
            if (existing is not null && existing.IsConst && !isSyntheticTarget)
            {
                Report(StaticDiagnosticCodes.TypeMismatch,
                    $"只读变量 '{name}' 不能重新赋值",
                    id.Position, "assignment", proofError: true,
                    related: [MakeRelated(existing.Position, $"只读变量声明位置 {name}")]);
            }

            var expected = hasAnnotation ? annotation : null;
            if (existing is not null && existing.IsExplicit && expected is null)
                expected = existing.Type;
            var valueType = InferExpression(set.Value, expected);
            if (existing is not null && existing.IsExplicit && !valueType.IsUnknown)
            {
                var targetType = existing.Type;
                if (!StaticType.IsAssignableTo(valueType, targetType, out var reason))
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"无法将类型 {valueType.DisplayName} 赋给变量 '{name}'（声明类型 {targetType.DisplayName}）：{reason}",
                        set.Value.Position, "assignment", proofError: true,
                        related: [MakeRelated(existing.Position, $"变量声明位置 {name}")]);
                }
            }

            if (hasAnnotation && !valueType.IsUnknown && !annotation.IsUnknown &&
                !StaticType.IsAssignableTo(valueType, annotation, out var annReason))
            {
                Report(StaticDiagnosticCodes.TypeMismatch,
                    $"赋值类型 {valueType.DisplayName} 与变量 '{name}' 的注解 {annotation.DisplayName} 冲突：{annReason}",
                    set.Value.Position, "assignment", proofError: true,
                    related: [MakeRelated(id.Position, $"变量声明位置 {name}")]);
            }

            if (isSyntheticTarget)
            {
                var tempInfo = new VarInfo
                {
                    Name = name,
                    Type = hasAnnotation ? annotation : valueType,
                    IsExplicit = hasAnnotation,
                    IsMutable = true,
                    Identity = $"{CurrentScope.Identity}#{name}",
                    ScopeIdentity = CurrentScope.Identity,
                    Position = id.Position,
                    Depth = _functionStack.Count
                };
                _flow.Variables[name] = tempInfo;
                _flow.Aliases.Remove(name);
                _flow.ProvenNonNull.Remove(name);
                _flow.ProvenNull.Remove(name);
                if (!valueType.IsUnknown && !valueType.IsNullable && !valueType.IsNull)
                    _flow.ProvenNonNull.Add(name);
                else if (valueType.IsNull)
                    _flow.ProvenNull.Add(name);
                RecordKnownScalar(canonical, set.Value);
                return;
            }

            var isNew = existing is null;
            var storedType = hasAnnotation ? annotation : existing is not null && existing.IsExplicit ? existing.Type : valueType;
            if (existing is not null && !existing.IsExplicit && hasAnnotation)
                existing.Type = annotation;

            MarkAssigned(canonical);
            VarInfo targetVar;
            if (existing is not null && existing.ScopeIdentity != CurrentScope.Identity && !isNew)
            {
                // Assignment to outer/function variable preserves its identity.
                targetVar = existing;
                if (!targetVar.IsExplicit && !hasAnnotation && !storedType.IsUnknown)
                    targetVar.Type = storedType;
                _flow.Variables[canonical] = targetVar;
            }
            else if (existing is not null && existing.IsExplicit)
            {
                targetVar = existing;
                _flow.Variables[canonical] = targetVar;
            }
            else if (existing is not null)
            {
                targetVar = existing;
                if (!hasAnnotation && !storedType.IsUnknown && !IsGenericParameterType(targetVar.Type))
                    targetVar.Type = storedType;
                _flow.Variables[canonical] = targetVar;
            }
            else
            {
                var scope = CurrentScope;
                targetVar = new VarInfo
                {
                    Name = name,
                    Type = storedType,
                    IsExplicit = hasAnnotation || isConst,
                    IsDynamicBoundary = hasAnnotation && annotation.IsDynamic,
                    IsMutable = !isConst,
                    IsConst = isConst,
                    Identity = BindingIdentity(name, id.Position, $"{scope.Identity}#{name}"),
                    ScopeIdentity = scope.Identity,
                    Position = id.Position,
                    Depth = _functionStack.Count
                };
                scope.Variables[name] = targetVar;
                _flow.Variables[canonical] = targetVar;
            }

            if (set.Value is LambdaExpression assignedLambda &&
                _lambdaCapturedByNode.TryGetValue(assignedLambda, out var capturedWrites) && capturedWrites.Count > 0)
            {
                _closureWritesByVariable[canonical] = new HashSet<string>(capturedWrites, StringComparer.Ordinal);
            }

            _flow.Aliases.Remove(canonical);
            _flow.ProvenNonNull.Remove(canonical);
            _flow.ProvenNull.Remove(canonical);
            _flow.NarrowedTypes.Remove(canonical);
            if (valueType.IsNull)
            {
                _flow.ProvenNull.Add(canonical);
            }
            else if (!valueType.IsNullable && !valueType.IsUnknown && !valueType.IsDynamic && !valueType.IsVoid)
            {
                _flow.ProvenNonNull.Add(canonical);
                RecordNullabilityFact(name, valueType, id.Position, "assigned-nonnull", "赋值为确定非空值", isProof: true);
            }

            if (targetVar.IsExplicit && !valueType.IsUnknown && hasAnnotation && valueType.IsNullable == false &&
                targetVar.Type.IsNullable)
            {
                // Nullable variable annotated but assigned non-null remains nullable by static annotation;
                // flow proof carries the non-null guarantee.
            }

            RecordKnownScalar(canonical, set.Value);

            return;
        }

        if (set.LeftExpression is not null)
        {
            AnalyzeLeftExpressionAssignment(set);
            return;
        }

        if (set.DestructuringPattern is not null)
        {
            var valueType = InferExpression(set.Value);
            var names = set.DestructuringPattern.Targets?.Select(t => t.Name).Where(n => n is not null).ToList()
 ?? [];
            for (var i = 0; i < names.Count; i++)
            {
                var elemType = valueType.IsTuple && i < valueType.Arguments.Count ? valueType.Arguments[i]
                    : valueType.IsList || valueType.IsLazy ? valueType.ElementType : Unknown;
                AddBinding(names[i], elemType, explicitType: false, set.Position, isDynamicBoundary: false);
            }
        }
    }

    private static bool IsGenericParameterType(StaticType type) => type.Arguments.Count == 0 && type.Name.Length == 1 &&
        char.IsUpper(type.Name[0]);

    private void AnalyzeLeftExpressionAssignment(SetStatement set)
    {
        var left = set.LeftExpression!;
        switch (left)
        {
            case Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } dot:
                var receiverExpr = dot.Left;
                var receiverType = receiverExpr is null ? Unknown : InferExpression(receiverExpr);
                var memberName = ExtractMemberName(dot.Right) ?? string.Empty;
                if (dot.Opera == LangTokenType.Dot && !receiverType.IsDynamic && !receiverType.IsUnknown &&
                    (receiverType.IsNullable || receiverType.IsNull) && !IsIdentifierProvenNonNull(receiverExpr))
                {
                    Report(StaticDiagnosticCodes.NullDereference,
                        $"向可能为空的接收者写入成员 '.{memberName}' 可能解引用空值", dot.Position, "nullability", proofError: true);
                }

                var memberType = LookupMemberType(receiverType, memberName, dot.Position, out _, out _);
                var valueType = InferExpression(set.Value, memberType.IsUnknown ? null : memberType);
                if (!memberType.IsUnknown && !valueType.IsUnknown &&
                    !StaticType.IsAssignableTo(valueType, memberType, out var reason))
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"写入成员 '{memberName}' 的类型 {valueType.DisplayName} 与声明 {memberType.DisplayName} 冲突：{reason}",
                        set.Value.Position, "assignment", proofError: true);
                }

                WithdrawAllMutableProofs();
                break;
            case IndexExpression index:
                InferIdentifier(index.Target, true);
                InferExpression(index.Key);
                InferExpression(set.Value);
                WithdrawAllMutableProofs();
                break;
            case NestedIndexExpression nestedIndex:
                InferExpression(nestedIndex.Target);
                InferExpression(nestedIndex.Index);
                InferExpression(set.Value);
                WithdrawAllMutableProofs();
                break;
            default:
                InferExpression(left);
                InferExpression(set.Value);
                WithdrawAllMutableProofs();
                break;
        }
    }

    private bool IsIdentifierProvenNonNull(LangExpression? expression)
    {
        if (expression is not LangId id) return false;
        var canonical = ResolveCanonical(id.IdName);
        var variable = LookupVariable(canonical);
        if (variable is null) return false;
        return _flow.ProvenNonNull.Contains(canonical) ||
               (!variable.Type.IsNullable && !variable.Type.IsUnknown && !variable.Type.IsDynamic && !variable.Type.IsNull && !variable.IsMutable);
    }

    private void WithdrawAllMutableProofs()
    {
        foreach (var key in _flow.ProvenNonNull.ToList())
        {
            var variable = LookupVariableRaw(key);
            if (variable is null || variable.IsMutable || variable.IsFieldOrProperty)
                _flow.ProvenNonNull.Remove(key);
        }

        foreach (var key in _flow.ProvenNull.ToList())
        {
            var variable = LookupVariableRaw(key);
            if (variable is null || variable.IsMutable)
                _flow.ProvenNull.Remove(key);
        }

        foreach (var key in _flow.NarrowedTypes.Keys.ToList())
        {
            var variable = LookupVariableRaw(key);
            if (variable is null || variable.IsMutable || variable.IsFieldOrProperty)
                _flow.NarrowedTypes.Remove(key);
        }
    }

    private void AnalyzeReturn(ReturnStatement ret)
    {
        var ctx = CurrentFunctionContext();
        var expected = ctx?.DeclaredReturn ?? Unknown;
        if (ctx is not null && ctx.IsLambda && expected.IsUnknown)
        {
            // Lambda expected return may arrive from call context; InferExpression handles lambdas separately.
        }

        var valueType = InferExpression(ret.Expression, expected.IsUnknown ? null : expected);
        if (ctx is not null)
        {
            ctx.ReturnTypes.Add(valueType);
            if (!expected.IsUnknown && !expected.IsDynamic && !valueType.IsUnknown &&
                !StaticType.IsAssignableTo(valueType, expected, out var reason))
            {
                Report(StaticDiagnosticCodes.TypeMismatch,
                    $"返回类型 {valueType.DisplayName} 与声明的返回类型 {expected.DisplayName} 冲突：{reason}",
                    ret.Expression.Position, "return", proofError: true);
            }
        }

        _flow.Terminated = true;
    }

    // ------------------------------------------------------------------
    // Control flow and guard premises
    // ------------------------------------------------------------------
    private void AnalyzeIf(IfStatement ifStmt)
    {
        var children = ifStmt.Children.ToList();
        if (children.Count == 0) return;
        var falseFlow = _flow.Clone();
        var liveFlows = new List<FlowState>();

        foreach (var child in children)
        {
            // Evaluate condition in the path where previous branches didn't match.
            _flow.CopyFrom(falseFlow);
            var baseFlowVariables = _flow.Variables.ToDictionary(static pair => pair.Key,
                static pair => pair.Value, StringComparer.Ordinal);
            var baseScopeVariables = new Dictionary<string, VarInfo>(CurrentScope.Variables, StringComparer.Ordinal);
            var knownCondition = EvaluateKnownCondition(child.Condition);
            InferExpression(child.Condition);
            var conditionChangedKeys = _flow.Variables
                .Where(pair => !baseFlowVariables.TryGetValue(pair.Key, out var previous) ||
                               !ReferenceEquals(previous, pair.Value))
                .Select(static pair => pair.Key)
                .ToList();
            var afterCondition = _flow.Clone();

            // Then branch.
            var thenFlow = afterCondition.Clone();
            _flow.CopyFrom(thenFlow);
            ApplyConditionPremise(child.Condition, truthy: true, _flow);
            _flow.ContractUnreachable |= knownCondition is false;
            FlowState thenResult;
            try
            {
                AnalyzeBlockBody(child.Block, createScope: true);
                thenResult = _flow.Clone();
            }
            finally
            {
                RestoreScopeConditionBindings(CurrentScope, baseScopeVariables, conditionChangedKeys);
            }

            RestoreFlowConditionBindings(thenResult, baseFlowVariables, conditionChangedKeys);
            if (!thenResult.Terminated)
                liveFlows.Add(thenResult);

            // False path continues to next elif/else with negated premise; pattern bindings stay branch-local.
            falseFlow = afterCondition.Clone();
            RestoreFlowConditionBindings(falseFlow, baseFlowVariables, conditionChangedKeys);
            ApplyConditionPremise(child.Condition, truthy: false, falseFlow);
            falseFlow.ContractUnreachable |= knownCondition is true;
        }

        _flow.CopyFrom(falseFlow);
        if (ifStmt.ElseBlock is not null)
        {
            AnalyzeBlockBody(ifStmt.ElseBlock, createScope: true);
            if (!_flow.Terminated)
                liveFlows.Add(_flow.Clone());
        }
        else
        {
            liveFlows.Add(falseFlow.Clone());
        }

        if (liveFlows.Count == 0)
        {
            _flow.CopyFrom(falseFlow);
            _flow.Terminated = true;
            return;
        }

        var merged = liveFlows[0];
        for (var i = 1; i < liveFlows.Count; i++)
            merged = FlowState.Merge(merged, liveFlows[i]);
        merged.Terminated = false;
        merged.Breaks = liveFlows.All(f => f.Breaks);
        merged.Continues = liveFlows.All(f => f.Continues);
        _flow.CopyFrom(merged);
    }

    private static void RestoreScopeConditionBindings(ScopeInfo scope, Dictionary<string, VarInfo> baseVariables,
        IReadOnlyList<string> changedKeys)
    {
        foreach (var key in changedKeys)
        {
            if (baseVariables.TryGetValue(key, out var previous))
                scope.Variables[key] = previous;
            else
                scope.Variables.Remove(key);
        }
    }

    private static void RestoreFlowConditionBindings(FlowState flow, Dictionary<string, VarInfo> baseVariables,
        IReadOnlyList<string> changedKeys)
    {
        foreach (var key in changedKeys)
        {
            if (baseVariables.TryGetValue(key, out var previous))
                flow.Variables[key] = previous;
            else
                flow.Variables.Remove(key);
        }
    }

    private static bool static_TypeIsNarrowable(string typeName) =>
        !string.IsNullOrWhiteSpace(typeName) &&
        !typeName.Equals("any", StringComparison.OrdinalIgnoreCase) &&
        !typeName.Equals("object", StringComparison.OrdinalIgnoreCase) &&
        !typeName.Equals("dynamic", StringComparison.OrdinalIgnoreCase);

    private void ApplyConditionPremise(LangExpression? condition, bool truthy, FlowState flow)
    {
        if (condition is null) return;
        if (condition is Operation { Opera: LangTokenType.And } and && truthy)
        {
            ApplyConditionPremise(and.Left, true, flow);
            ApplyConditionPremise(and.Right, true, flow);
            return;
        }

        if (condition is Operation { Opera: LangTokenType.Or } or)
        {
            if (!truthy)
            {
                ApplyConditionPremise(or.Left, false, flow);
                ApplyConditionPremise(or.Right, false, flow);
            }

            return;
        }

        if (condition is Operation { Opera: LangTokenType.Not or LangTokenType.Exclamation } not &&
            not.Right is not null)
        {
            ApplyConditionPremise(not.Right, !truthy, flow);
            return;
        }

        var premise = ExtractNullPremise(condition);
        if (premise is null) return;
        var (name, kind, typeName, _) = premise.Value;
        var canonical = ResolveCanonical(name);
        if (!_flow.Variables.TryGetValue(canonical, out var targetVariable) ||
            targetVariable.IsFieldOrProperty)
        {
            return;
        }

        if (targetVariable.Depth == 0) return;

        if (kind is PremiseKind.TypeMatch or PremiseKind.TypeMismatch)
        {
            var positiveMatch = kind == PremiseKind.TypeMatch ? truthy : !truthy;
            if (positiveMatch)
            {
                flow.ProvenNonNull.Add(canonical);
                flow.ProvenNull.Remove(canonical);
                if (!string.IsNullOrWhiteSpace(typeName) &&
                    static_TypeIsNarrowable(typeName))
                    flow.NarrowedTypes[canonical] = StaticType.Parse(typeName);
            }
            else
            {
                flow.NarrowedTypes.Remove(canonical);
            }

            return;
        }

        var assertsNull = kind == PremiseKind.IsNull ? truthy : !truthy;
        if (assertsNull)
        {
            flow.ProvenNull.Add(canonical);
            flow.ProvenNonNull.Remove(canonical);
        }
        else
        {
            flow.ProvenNonNull.Add(canonical);
            flow.ProvenNull.Remove(canonical);
        }
    }

    private enum PremiseKind
    {
        IsNull,
        IsNonNull,
        TypeMatch,
        TypeMismatch
    }

    private (string Name, PremiseKind Kind, string? TypeName, string? BindingName)? ExtractNullPremise(LangExpression condition)
    {
        if (condition is PatternConditionExpression pattern && pattern.MatchedValue is LangId patternId)
        {
            return (patternId.IdName, PremiseKind.TypeMatch, pattern.TypeName, pattern.BindingName);
        }

        if (condition is CallExpression call && call.Id.IdName.Equals("isnull", StringComparison.OrdinalIgnoreCase) &&
            call.Arguments.Count == 1 && call.Arguments[0] is LangId callId)
        {
            return (callId.IdName, PremiseKind.IsNull, null, null);
        }

        if (condition is FunctionCallExpression fcall && fcall.FunctionExpression is LangId fid &&
            fid.IdName.Equals("isnull", StringComparison.OrdinalIgnoreCase) &&
            fcall.Arguments.Count == 1 && fcall.Arguments[0] is LangId fcallId)
        {
            return (fcallId.IdName, PremiseKind.IsNull, null, null);
        }

        if (condition is Operation operation)
        {
            if (operation.Opera == LangTokenType.NullIdentityCheck)
            {
                if (operation.Left is LangId leftNullId)
                    return (leftNullId.IdName, PremiseKind.IsNull, null, null);
                if (operation.Right is LangId rightNullId)
                    return (rightNullId.IdName, PremiseKind.IsNull, null, null);
            }
            if (operation.Opera is LangTokenType.Not or LangTokenType.Exclamation &&
                operation.Right is not null)
            {
                var inner = ExtractNullPremise(operation.Right);
                if (inner is not null)
                {
                    var p = inner.Value;
                    var inverted = p.Kind switch
                    {
                        PremiseKind.IsNull => PremiseKind.IsNonNull,
                        PremiseKind.IsNonNull => PremiseKind.IsNull,
                        PremiseKind.TypeMatch => PremiseKind.TypeMismatch,
                        PremiseKind.TypeMismatch => PremiseKind.TypeMatch,
                        _ => p.Kind
                    };
                    return (p.Name, inverted, p.TypeName, p.BindingName);
                }
            }

            if (operation.Opera is LangTokenType.Equals or LangTokenType.NotEquals or LangTokenType.Is or
                LangTokenType.IsNot)
            {
                var isNullCheck = operation.Opera is LangTokenType.Equals or LangTokenType.Is;
                if (operation.Opera is LangTokenType.NotEquals or LangTokenType.IsNot) isNullCheck = false;
                if (operation.Left is LangId leftId && IsNullExpression(operation.Right))
                    return (leftId.IdName, isNullCheck ? PremiseKind.IsNull : PremiseKind.IsNonNull, null, null);
                if (operation.Right is LangId rightId && IsNullExpression(operation.Left))
                    return (rightId.IdName, isNullCheck ? PremiseKind.IsNull : PremiseKind.IsNonNull, null, null);
                if (operation.Opera is LangTokenType.Is or LangTokenType.IsNot &&
                    operation.Left is LangId testId && operation.Right is not null)
                {
                    var typeName = operation.Right is LangId typeId ? typeId.IdName : operation.Right.ToString();
                    return (testId.IdName, operation.Opera == LangTokenType.Is
                        ? PremiseKind.TypeMatch
                        : PremiseKind.TypeMismatch, typeName, null);
                }
            }
        }

        return null;
    }

    private static bool IsNullExpression(LangExpression? expression) =>
        expression is ScalarLiteralExpression { Kind: LiteralKind.Null } ||
        expression is LangId id && id.IdName.Equals("null", StringComparison.OrdinalIgnoreCase);

    private (object? Then, object? Else) ExtractConditionPremises(LangExpression? condition)
    {
        _ = condition;
        // Placeholder for compatibility with expression analyzer bitwise conditions; not used for proofs directly.
        return (null, null);
    }

    private void ApplyPremise(object premise, bool truthy)
    {
        _ = truthy;
        _ = premise;
        // Intentionally empty: premise details are applied through ApplyConditionPremise.
    }

    private void AnalyzeWhile(WhileStatement whileStmt)
    {
        var neverEnters = EvaluateKnownCondition(whileStmt.Condition) is false;
        InferExpression(whileStmt.Condition);
        var conditionFlow = _flow.Clone();
        var exitFalse = conditionFlow.Clone();
        ApplyConditionPremise(whileStmt.Condition, false, exitFalse);
        ApplyConditionPremise(whileStmt.Condition, true, _flow);

        var loopFlow = _flow.Clone();
        FlowState? lastBodyFlow = null;
        for (var iteration = 0; iteration < 2; iteration++)
        {
            _flow.CopyFrom(loopFlow);
            _flow.ContractUnreachable |= neverEnters;
            AnalyzeStatement(whileStmt.Block);
            var bodyFlow = _flow.Clone();
            bodyFlow.Terminated = false;
            bodyFlow.Breaks = false;
            bodyFlow.Continues = false;
            lastBodyFlow = bodyFlow;
            loopFlow = FlowState.Merge(conditionFlow.Clone(), bodyFlow);
            ApplyConditionPremise(whileStmt.Condition, true, loopFlow);
        }

        // Exit is reachable either when the condition is false before/after an iteration
        // or through a break; the true condition premise must not leak into the exit state.
        var exit = FlowState.Merge(exitFalse, lastBodyFlow ?? exitFalse);
        exit.Terminated = false;
        exit.Breaks = false;
        exit.Continues = false;
        _flow.CopyFrom(exit);
    }

    private void AnalyzeFor(ForStatement forStmt)
    {
        BeginScope();
        var scopeIdentity = CurrentScope.Identity;
        AnalyzeSetStatement(forStmt.Init);
        var neverEnters = EvaluateKnownCondition(forStmt.Condition) is false;
        ForgetWrittenScalars(forStmt);
        var entry = _flow.Clone();
        InferExpression(forStmt.Condition);
        var conditionFlow = _flow.Clone();
        ApplyConditionPremise(forStmt.Condition, true, _flow);
        var loopFlow = _flow.Clone();
        for (var iteration = 0; iteration < 2; iteration++)
        {
            _flow.CopyFrom(loopFlow);
            _flow.ContractUnreachable |= neverEnters;
            AnalyzeBlockBody(forStmt.Block, createScope: true);
            AnalyzeStatement(forStmt.Operation);
            var bodyFlow = _flow.Clone();
            bodyFlow.Terminated = false;
            bodyFlow.Breaks = false;
            bodyFlow.Continues = false;
            loopFlow = FlowState.Merge(conditionFlow.Clone(), bodyFlow);
        }

        var exit = FlowState.Merge(entry, loopFlow);
        exit.Terminated = false;
        exit.Breaks = false;
        exit.Continues = false;
        _flow.CopyFrom(exit);
        EndScope();
        foreach (var key in _flow.Variables.Keys.ToList())
        {
            if (_flow.Variables[key].ScopeIdentity == scopeIdentity)
                _flow.Variables.Remove(key);
        }
    }

    private void AnalyzeTry(TryStatement tryStmt)
    {
        var entry = _flow.Clone();
        var writeSet = new HashSet<string>(StringComparer.Ordinal);
        _tryWriteStacks.Push(writeSet);
        try
        {
            AnalyzeBlockBody(tryStmt.TryBlock, createScope: true);
        }
        finally
        {
            _tryWriteStacks.Pop();
        }

        var live = new List<FlowState>();
        if (!_flow.Terminated) live.Add(_flow.Clone());
        var trySuccess = _flow.Clone();
        if (tryStmt.ElseBlock is not null && !_flow.Terminated)
        {
            _flow.CopyFrom(trySuccess);
            AnalyzeBlockBody(tryStmt.ElseBlock, createScope: true);
            live.Clear();
            if (!_flow.Terminated) live.Add(_flow.Clone());
        }

        foreach (var clause in tryStmt.CatchClauses)
        {
            _flow.CopyFrom(entry);
            foreach (var written in writeSet)
            {
                _flow.ProvenNonNull.Remove(written);
                _flow.ProvenNull.Remove(written);
                _flow.NarrowedTypes.Remove(written);
                if (_flow.Variables.TryGetValue(written, out var catchVar) && !catchVar.IsExplicit)
                    catchVar.Type = Unknown;
            }

            if (clause.BoundName is
            { Length: > 0 } boundName and not "_")
            {
                var catchType = clause.Types.Count > 0 ? StaticType.Parse(clause.Types[0].Name) : new StaticType("Exception");
                BeginScope();
                var scopeIdentity = CurrentScope.Identity;
                AddBinding(boundName, catchType, explicitType: clause.Types.Count > 0, clause.Variable?.Position ?? clause.Position, false);
                if (clause.Filter is not null) InferExpression(clause.Filter);
                AnalyzeBlockBody(clause.Body, createScope: true);
                if (!_flow.Terminated) live.Add(_flow.Clone());
                EndScope();
                foreach (var key in _flow.Variables.Keys.ToList())
                {
                    if (_flow.Variables[key].ScopeIdentity == scopeIdentity) _flow.Variables.Remove(key);
                }
            }
            else
            {
                if (clause.Filter is not null) InferExpression(clause.Filter);
                AnalyzeBlockBody(clause.Body, createScope: true);
                if (!_flow.Terminated) live.Add(_flow.Clone());
            }
        }

        if (live.Count == 0)
        {
            _flow.CopyFrom(trySuccess);
            _flow.Terminated = true;
        }
        else
        {
            var merged = live[0];
            for (var i = 1; i < live.Count; i++) merged = FlowState.Merge(merged, live[i]);
            merged.Terminated = false;
            _flow.CopyFrom(merged);
        }

        if (tryStmt.FinallyBlock is not null)
        {
            var beforeFinally = _flow.Clone();
            ForgetWrittenScalars(tryStmt);
            AnalyzeBlockBody(tryStmt.FinallyBlock, createScope: true);
            if (_flow.Terminated)
            {
                // finally terminates; stays terminated for subsequent code.
            }
            else if (beforeFinally.Terminated)
            {
                _flow.Terminated = true;
            }
        }
    }

    private void AnalyzeDefer(DeferStatement defer)
    {
        var before = _flow.Clone();
        var scopeSnapshot = _flow.Variables.ToDictionary(p => p.Key, p => p.Value);
        AnalyzeStatement(defer.Statement);
        var after = _flow.Clone();
        // Restore normal flow but withdraw proofs for variables mutated by deferred code.
        _flow.CopyFrom(before);
        foreach (var key in before.ProvenNonNull)
        {
            if (!after.ProvenNonNull.Contains(key)) _flow.ProvenNonNull.Remove(key);
        }

        foreach (var pair in scopeSnapshot)
        {
            if (_flow.Variables.TryGetValue(pair.Key, out var current) && pair.Value.IsMutable != current.IsMutable)
                current.IsMutable = true;
        }
    }

    private void AnalyzeUsing(UsingStatement usingStmt)
    {
        var resourceType = InferExpression(usingStmt.ResourceExpression);
        BeginScope();
        var scopeIdentity = CurrentScope.Identity;
        if (usingStmt.VariableName is { Length: > 0 } name)
            AddBinding(name, resourceType, false, usingStmt.VariablePosition, resourceType.IsDynamic);
        AnalyzeBlockBody(usingStmt.BlockStatement, createScope: true);
        EndScope();
        foreach (var key in _flow.Variables.Keys.ToList())
        {
            if (_flow.Variables[key].ScopeIdentity == scopeIdentity) _flow.Variables.Remove(key);
        }
    }

    internal void RecordNullabilityFact(string symbol, StaticType type, SourcePosition position, string state, string reason, bool isProof)
    {
        if (InTrial) return;
        _nullFacts.Add(new StaticNullabilityFact(
            _uri, symbol, Math.Max(1, position.Line), Math.Max(0, position.Column),
            NullabilityOf(type), state, reason, isProof));
    }

    internal void RecordCoverage(StaticBranchCoverage coverage)
    {
        if (InTrial) return;
        _coverage.Add(coverage);
    }
}
