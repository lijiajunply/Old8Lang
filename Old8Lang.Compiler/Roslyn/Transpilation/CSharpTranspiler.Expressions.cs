using System.Globalization;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private static GenericInstanceExpression CloneGenericInstance(GenericInstanceExpression node,
        List<string> typeArguments)
    {
        var clone = node.IsFunctionCall
            ? new GenericInstanceExpression(node.BaseExpression, typeArguments, node.CallArguments ?? [],
                node.Position, node.NamedArgs)
            : new GenericInstanceExpression(node.BaseExpression, typeArguments, node.Position);
        clone.Initializers = node.Initializers;
        return clone;
    }

    private string EmitExpressionCore(LangExpression expression)
    {
        switch (expression)
        {
            case ScalarLiteralExpression literal:
                return EmitLiteral(literal);
            case LangId id:
                return EmitIdentifier(id);
            case PatternConditionExpression patternCondition:
                return EmitPatternCondition(patternCondition);
            case Operation operation:
                return EmitOperation(operation);
            case CallExpression call:
                // 裸调用语句的旧 AST 可能只在外层语句保存位置；保留真实调用点诊断。
                var callPosition = call.Position.Line > 0 ? call.Position : _statementPosition;
                if (Old8Lang.TypeSystem.TypeAliasRuntime.IsDistinctTypeName(call.Id.IdName))
                    return EmitDistinctConstructor(call.Id.IdName, call.Arguments, callPosition);
                return EmitObjectInitializer(
                    EmitGlobalCall(call.Id.IdName, call.Arguments, call.NamedArguments, callPosition,
                        skipRequiredValidation: call.Initializers is { Count: > 0 }),
                    call.Initializers,
                    callPosition);
            case FunctionCallExpression functionCall:
                if (functionCall.FunctionExpression is LangId callId)
                {
                    if (Old8Lang.TypeSystem.TypeAliasRuntime.IsDistinctTypeName(callId.IdName) &&
                        FindLocal(callId.IdName) is null && !_plan.TopLevel.ContainsKey(callId.IdName))
                        return EmitDistinctConstructor(callId.IdName, functionCall.Arguments, functionCall.Position);
                    return EmitObjectInitializer(
                        EmitGlobalCall(callId.IdName, functionCall.Arguments, functionCall.NamedArguments,
                            functionCall.Position, skipRequiredValidation: functionCall.Initializers is { Count: > 0 }),
                        functionCall.Initializers,
                        functionCall.Position);
                }

                return EmitCallableInvocation(
                    EmitExpression(functionCall.FunctionExpression),
                    functionCall.Arguments,
                    functionCall.NamedArguments,
                    functionCall.Position);
            case Instance instance:
                return EmitGlobalCall(instance.Id.IdName, instance.Ids, instance.NamedArgs, instance.Position);
            case LambdaExpression lambda:
                return EmitLambdaExpression(lambda);
            case AsyncStreamExpression asyncStream:
            {
                var csharpName = "__astream_" + _localCounter++;
                var decl = new FunctionDecl("<async_stream>", csharpName, [], asyncStream.Block,
                    true, true, true, asyncStream.Position);
                if (_pendingFunctions.Count == 0)
                {
                    throw new InvalidOperationException("async 流表达式缺少可挂载的局部函数作用域");
                }

                _pendingFunctions.Peek().Add(decl);
                return $"{csharpName}(new global::Old8Lang.Runtime.IlSupport.IlCallArguments(" +
                       "global::System.Array.Empty<object?>(), " +
                       "global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>()))";
            }
            case GenericInstanceExpression generic:
                if (generic.BaseExpression is LangId defaultTargetId &&
                    TryResolveNamedClass(defaultTargetId, out var defaultTargetClass, out _) &&
                    defaultTargetClass.Node.Syntax.GenericParameters is { Count: > 0 } genericDeclParameters &&
                    generic.TypeArguments.Count < genericDeclParameters.Count)
                {
                    var filledTypeArguments = Old8Lang.TypeSystem.GenericDefaultResolver.Fill(
                        genericDeclParameters, generic.TypeArguments, generic.Position);
                    generic = CloneGenericInstance(generic, filledTypeArguments);
                }
                if (generic.IsFunctionCall && generic.BaseExpression is LangId genericFunctionId &&
                    FindFunctions(genericFunctionId.IdName) is { Count: > 0 } genericFunctionCandidates)
                {
                    var genericFunctionDecl = genericFunctionCandidates.FirstOrDefault(candidate =>
                        candidate.GenericParameterDecls is { Count: > 0 } parameters &&
                        parameters.Count > generic.TypeArguments.Count &&
                        candidate.GenericParameterDecls.Any(parameter => parameter.DefaultType is not null));
                    if (genericFunctionDecl?.GenericParameterDecls is { } functionParameters)
                    {
                        var filledFunctionTypeArguments = Old8Lang.TypeSystem.GenericDefaultResolver.Fill(
                            functionParameters, generic.TypeArguments, generic.Position);
                        generic = CloneGenericInstance(generic, filledFunctionTypeArguments);
                    }
                }
                if (generic.IsFunctionCall && generic.BaseExpression is LangId genericId)
                {
                    if (genericId.IdName == "Set")
                    {
                        if (generic.TypeArguments is { Count: > 0 })
                        {
                            return "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.CreateSet(" +
                                   $"{CSharpLiteralEncoder.String(generic.TypeArguments[0])}, " +
                                   $"{EmitArguments(generic.CallArguments ?? [])}, " +
                                   $"{PositionExpression(generic.Position)})";
                        }

                        return EmitGlobalCall(genericId.IdName, generic.CallArguments ?? [],
                            generic.NamedArgs ?? [], generic.Position);
                    }

                    if (TryResolveNamedClass(genericId, out var genericClass, out var genericSymbol) &&
                        genericClass.IsClass)
                    {
                        if (genericClass.IsUnion)
                        {
                            return EmitUnionConstructorCall(genericClass, generic.CallArguments ?? [],
                                generic.NamedArgs ?? [], generic.TypeArguments, generic.Position);
                        }

                        if (genericClass.Node.Syntax.GenericParameters is { Count: > 0 } &&
                            generic.TypeArguments is { Count: > 0 })
                        {
                            var factory = genericSymbol is not null
                                ? ProviderMember(genericSymbol, "__new_" + genericSymbol.Name)
                                : $"{_globalPrefix}{genericClass.FactoryName}";
                            return EmitGenericConstructorCall(genericClass, factory,
                                generic.CallArguments ?? [], generic.NamedArgs ?? [], generic.TypeArguments,
                                generic.Position, generic.Initializers is { Count: > 0 }, generic.Initializers);
                        }

                        if (genericClass.Node.Syntax.GenericParameters is { Count: > 0 })
                        {
                            return EmitObjectInitializer(
                                EmitGlobalCall(genericId.IdName, generic.CallArguments ?? [],
                                    generic.NamedArgs ?? [], generic.Position,
                                    skipRequiredValidation: generic.Initializers is { Count: > 0 }),
                                generic.Initializers, generic.Position);
                        }
                    }

                    return EmitObjectInitializer(
                        EmitGlobalCall(genericId.IdName, generic.CallArguments ?? [],
                            generic.NamedArgs ?? [], generic.Position,
                            skipRequiredValidation: generic.Initializers is { Count: > 0 },
                            explicitTypeArguments: generic.TypeArguments),
                        generic.Initializers, generic.Position);
                }

                throw Unsupported($"R1 转译器暂不支持表达式 GenericInstanceExpression", generic.Position);
            case ThisExpression:
                return _thisExpression;
            case AwaitExpression awaitExpression:
                if (!_inAsyncFunction)
                    return $"global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.AwaitBlocking({EmitExpression(awaitExpression.Expression)})";
                return awaitExpression.IgnoreCancellation
                    ? $"await global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.AwaitUncancellableAsync({EmitExpression(awaitExpression.Expression)})"
                    : $"await global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.AwaitAsync({EmitExpression(awaitExpression.Expression)})";
            case ThrowExpression throwExpression:
                return "global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.Throw(" +
                       $"{EmitExpression(throwExpression.Expression)}, " +
                       $"{(throwExpression.CauseExpression is null ? "null" : EmitExpression(throwExpression.CauseExpression))}, " +
                       $"{(throwExpression.HasExplicitCause ? "true" : "false")}, " +
                       $"{RuntimePositionExpression(throwExpression.Position)})";
            case IndexExpression index:
                return index.IsSafe
                    ? EmitSafeIndex(index.Target, index.Key)
                    : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.GetIndex({EmitExpression(index.Target)}, {EmitExpression(index.Key)})";
            case NestedIndexExpression nested:
                return nested.IsSafe
                    ? EmitSafeIndex(nested.Target, nested.Index)
                    : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.GetIndex({EmitExpression(nested.Target)}, {EmitExpression(nested.Index)})";
            case SliceExpression slice:
                return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Slice({EmitIdentifier(slice.Id)}, " +
                       $"{(slice.Start is null ? "null" : EmitExpression(slice.Start))}, " +
                       $"{(slice.End is null ? "null" : EmitExpression(slice.End))}, " +
                       $"{(slice.Step is null ? "null" : EmitExpression(slice.Step))})";
            case NestedSliceExpression nestedSlice:
                return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Slice({EmitExpression(nestedSlice.Target)}, " +
                       $"{(nestedSlice.Start is null ? "null" : EmitExpression(nestedSlice.Start))}, " +
                       $"{(nestedSlice.End is null ? "null" : EmitExpression(nestedSlice.End))}, " +
                       $"{(nestedSlice.Step is null ? "null" : EmitExpression(nestedSlice.Step))})";
            case NameOfExpression nameOf:
                return EmitNameOf(nameOf);
            case DslExpression dsl:
            {
                var sourceFile = !string.IsNullOrEmpty(dsl.BodyPosition.FileName)
                    ? dsl.BodyPosition.FileName
                    : _sourcePath;
                return "global::Old8Lang.Runtime.Dsl.DslRuntimeBridge.ExecuteForContext(" +
                       $"{_managerExpression}, {CSharpLiteralEncoder.String(dsl.DslId)}, " +
                       $"{CSharpLiteralEncoder.String(dsl.Body)}, {CSharpLiteralEncoder.String(sourceFile)}, " +
                       $"{dsl.BodyPosition.Line}, {dsl.BodyPosition.Column})";
            }
            case ListLiteralExpression list:
                return EmitCollectionLiteral(list.Elements, asArray: false);
            case ArrayLiteralExpression array:
                return EmitCollectionLiteral(array.Elements, asArray: true);
            case DictionaryLiteralExpression dictionary:
                return EmitDictionaryLiteral(dictionary);
            case DictionaryComprehensionExpression dictionaryComprehension:
                return EmitDictionaryComprehension(dictionaryComprehension);
            case ChainedComparisonExpression chainedComparison:
                return EmitChainedComparison(chainedComparison);
            case ComptimeExpression comptime:
                return EmitLiteral(Old8Lang.Runtime.Contracts.ComptimeRuntime.Evaluate(comptime));
            case ResultValidationExpression resultValidation:
                return "global::Old8Lang.Execution.ResultPropagationRuntime.ValidateObject(" +
                       $"{EmitExpression(resultValidation.Operand)}, " +
                       $"{CSharpLiteralEncoder.String(resultValidation.TargetReturnType)}, " +
                       $"{PositionExpression(resultValidation.Position)})";
            case ResultPropagationExpression propagation:
                throw Unsupported("Result 传播只能出现在赋值运算符 `<-?` 位置", propagation.Position);
            case AwaitUsingValidateExpression awaitUsingValidate:
                return "global::Old8Lang.Execution.AwaitUsingRuntime.ValidateObject(" +
                       $"{EmitExpression(awaitUsingValidate.Operand)}, " +
                       $"{PositionExpression(awaitUsingValidate.Position)})";
            case AwaitUsingCombineExpression awaitUsingCombine:
                return "global::Old8Lang.Execution.AwaitUsingRuntime.CombineAndThrow(" +
                       $"{EmitExpression(awaitUsingCombine.BodyError)}, " +
                       $"{EmitExpression(awaitUsingCombine.CleanupError)}, " +
                       $"{PositionExpression(awaitUsingCombine.Position)})";
            case AwaitUsingRethrowExpression awaitUsingRethrow:
                return "global::Old8Lang.Execution.AwaitUsingRuntime.Rethrow(" +
                       $"{EmitExpression(awaitUsingRethrow.ErrorValue)}, " +
                       $"{PositionExpression(awaitUsingRethrow.Position)})";
            case TupleLiteralExpression tuple:
            {
                var tupleFields = tuple.FieldNames is { Count: > 0 }
                    ? $"new string?[] {{ {string.Join(", ", tuple.FieldNames.Select(name => name is null ? "null" : CSharpLiteralEncoder.String(name)))} }}"
                    : "null";
                return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.NewTuple(" +
                       $"{EmitArguments(tuple.Elements)}, {tupleFields})";
            }
            case RangeLiteralExpression range:
                return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.CreateRange(" +
                       $"{(range.Start is null ? "null" : EmitExpression(range.Start))}, " +
                       $"{(range.End is null ? "null" : EmitExpression(range.End))}, " +
                       $"{(range.Step is null ? "null" : EmitExpression(range.Step))}, " +
                       $"{(range.IncludeStart ? "true" : "false")}, {(range.IncludeEnd ? "true" : "false")})";
            case StringTemplateValue template:
                return EmitStringTemplate(template);
            case TernaryExpression ternary:
                if (_inAsyncFunction &&
                    (ContainsAwait(ternary.TrueExpression) || ContainsAwait(ternary.FalseExpression)))
                {
                    return "await global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.ConditionAsync(" +
                           $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({EmitExpression(ternary.Condition)}, {PositionExpression(ternary.Position)}), " +
                           $"async () => {EmitExpression(ternary.TrueExpression)}, " +
                           $"async () => {EmitExpression(ternary.FalseExpression)})";
                }

                return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Condition(" +
                       $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({EmitExpression(ternary.Condition)}, {PositionExpression(ternary.Position)}), " +
                       $"() => {EmitExpression(ternary.TrueExpression)}, () => {EmitExpression(ternary.FalseExpression)})";
            case MatchExpression match:
                return EmitMatchExpression(match);
            case ListComprehension comprehension:
                return EmitListComprehension(comprehension);
            case LazyComprehension lazyComprehension:
                return EmitLazyComprehension(lazyComprehension);
            case Old8Lang.AST.Expression.Linq.LinqExpression linqExpression:
                return EmitLinqExpression(linqExpression);
            case WithExpression withExpression:
                return EmitWithExpression(withExpression);
            case PostfixUpdateExpression postfix:
                return EmitPostfixUpdate(postfix);
            default:
                throw Unsupported($"R1 转译器暂不支持表达式 {expression.GetType().Name}", expression.Position);
        }
    }

    private string EmitDistinctConstructor(string name, IReadOnlyList<LangExpression> arguments,
        SourcePosition position)
    {
        var args = new List<string>(arguments.Count);
        foreach (var argument in arguments)
            args.Add(EmitExpression(argument));
        return "global::Old8Lang.TypeSystem.TypeAliasRuntime.CreateDistinctFromObjects(" +
               $"{CSharpLiteralEncoder.String(name)}, new object?[] {{ {string.Join(", ", args)} }}, " +
               $"{PositionExpression(position)})";
    }

    private string EmitSafeIndex(LangExpression target, LangExpression key)
    {
        var targetExpression = EmitExpression(target);
        if (_inAsyncFunction && ContainsAwait(key))
        {
            return "await global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.SafeIndexAsync(" +
                   $"{targetExpression}, async () => {EmitExpression(key)})";
        }

        return "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.GetIndexSafe(" +
               $"{targetExpression}, () => {EmitExpression(key)})";
    }

    private string EmitLiteral(ScalarLiteralExpression literal)
    {
        return literal.Kind switch
        {
            LiteralKind.Int => Convert.ToInt32(literal.LiteralValue, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            LiteralKind.Double => CSharpLiteralEncoder.Double(Convert.ToDouble(literal.LiteralValue, CultureInfo.InvariantCulture)),
            LiteralKind.Bool => (bool)literal.LiteralValue! ? "true" : "false",
            LiteralKind.String or LiteralKind.RawString => CSharpLiteralEncoder.String((string)literal.LiteralValue!),
            LiteralKind.Char => CSharpLiteralEncoder.Char((char)literal.LiteralValue!),
            LiteralKind.Null => "null",
            LiteralKind.Void => "global::Old8Lang.AST.Expression.Intermediates.VoidLangValue.Instance",
            _ => throw Unsupported($"R1 转译器暂不支持字面量 {literal.Kind}", literal.Position)
        };
    }

    private string EmitObjectInitializer(
        string targetExpression,
        IReadOnlyList<ObjectInitializerMember>? initializers,
        SourcePosition position)
    {
        if (initializers is not { Count: > 0 }) return targetExpression;
        var names = string.Join(", ", initializers.Select(member => CSharpLiteralEncoder.String(member.Name)));
        var factories = string.Join(", ", initializers.Select(member => $"() => {EmitExpression(member.Value)}"));
        // 目标调用可能自带位置，但逐个写入成员仍依赖语句标记。
        _selfLocated = false;
        return "global::Old8Lang.Runtime.IlSupport.IlObjectInitializerIntrinsics.Apply(" +
               $"{targetExpression}, new string[] {{ {names} }}, " +
               $"new global::System.Func<object?>[] {{ {factories} }}, " +
               $"{PositionExpression(position)})";
    }

    private string EmitIdentifier(LangId id)
    {
        if (id.IdName == "_")
        {
            throw new CompilerException("弃元 '_' 不能作为表达式读取", id.Position);
        }

        if (FindLocal(id.IdName) is { } local)
        {
            return local.HasDeletion
                ? $"global::Old8Lang.Runtime.IlSupport.IlDeleteIntrinsics.Read({local.CSharpName}, {local.AliveName}, {CSharpLiteralEncoder.String(id.IdName)}, {PositionExpression(id.Position)})"
                : local.CSharpName;
        }

        if (_plan.TopLevel.TryGetValue(id.IdName, out var global))
        {
            if (_isRootModule && _functionDepth == 0 && _currentClassName is null &&
                !_imports.Variables.ContainsKey(id.IdName) && !_topLevelAssignedInEmit.Contains(id.IdName))
            {
                throw new NameError(id.Position, id.IdName);
            }

            var field = GlobalFieldName(id.IdName);
            var valueExpression = global.HasDeletion
                ? $"global::Old8Lang.Runtime.IlSupport.IlDeleteIntrinsics.Read({field}, {GlobalAliveName(id.IdName)}, {CSharpLiteralEncoder.String(id.IdName)}, {PositionExpression(id.Position)})"
                : field;
            if (_isRootModule)
            {
                valueExpression =
                    "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ReadGlobal(" +
                    $"{valueExpression}, {GlobalInitName(id.IdName)}, " +
                    $"{CSharpLiteralEncoder.String(id.IdName)}, {PositionExpression(id.Position)})";
            }

            return valueExpression;
        }

        if (_currentClassName is not null && _classes.TryGetValue(_currentClassName, out var currentClass) &&
            TryFindMember(currentClass, id.IdName, out var classField, out _, out var fieldOwner) &&
            classField is not null)
        {
            if (!CanAccessMember(classField.IsPrivate, classField.IsProtected, fieldOwner))
            {
                throw new AccessViolationError(id, id.IdName, _currentClassName,
                    classField.IsPrivate ? "private" : "protected");
            }

            return classField.IsStatic
                ? StaticFieldReadExpression(fieldOwner, classField)
                : $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.GetMember(this, " +
                  $"{CSharpLiteralEncoder.String(id.IdName)}, {PositionExpression(id.Position)}, {_managerExpression})";
        }

        if (_imports.Variables.TryGetValue(id.IdName, out var importedVariable))
        {
            return ProviderMember(importedVariable, "__g_" + importedVariable.Name);
        }

        if (_imports.StandardMembers.TryGetValue(id.IdName, out var standardMember))
        {
            return "global::Old8Lang.Runtime.IlSupport.IlStandardLibraryIntrinsics.GetMember(" +
                   $"{_managerExpression}, {CSharpLiteralEncoder.String(standardMember.LibraryName)}, " +
                   $"{CSharpLiteralEncoder.String(standardMember.MemberName)}, {PositionExpression(id.Position)})";
        }

        var functions = FindFunctions(id.IdName);
        if (functions.Count == 1)
        {
            return EmitFunctionValueReference(functions[0]);
        }

        if (functions.Count > 1)
        {
            return EmitOverloadedFunctionValue(id.IdName, functions);
        }

        if (_hiddenDefaultParameters?.Contains(id.IdName) == true)
        {
            return "global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.ThrowNameError(" +
                   $"{PositionExpression(id.Position)}, {CSharpLiteralEncoder.String(id.IdName)})";
        }

        throw new NameError(id.Position, id.IdName);
    }

    private string EmitOperation(Operation operation)
    {
        if (operation.Opera is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            return EmitMemberOperation(operation);
        }

        if (operation.Left is null)
        {
            var right = EmitExpression(operation.Right ?? throw Unsupported("一元运算缺少操作数", operation.Position));
            return operation.Opera switch
            {
                LangTokenType.Minus => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Negate({right})",
                LangTokenType.Exclamation => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Not({right})",
                LangTokenType.NullIdentityCheck => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.IsNull({right})",
                LangTokenType.Plus => right,
                _ => throw Unsupported($"R1 转译器暂不支持一元运算符 {operation.Opera}", operation.Position)
            };
        }

        if (operation.Opera is LangTokenType.LessThan or LangTokenType.GreaterThan
                or LangTokenType.LessThanEquals or LangTokenType.GreaterThanEquals &&
            (IsBooleanExpression(operation.Left) || IsBooleanExpression(operation.Right)))
        {
            throw new InvalidOperationError(operation.Position, "布尔值不支持大小比较");
        }

        if (operation.Opera is LangTokenType.Is or LangTokenType.IsNot or LangTokenType.As)
        {
            if (operation.Right is GenericInstanceExpression { BaseExpression: LangId genericTypeId } &&
                TryResolveNamedClass(genericTypeId, out var genericTargetClass, out _) &&
                !genericTargetClass.IsInterface)
            {
                const string genericOps = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics";
                var evaluated = EmitExpression(operation.Left);
                return operation.Opera switch
                {
                    LangTokenType.Is => $"{genericOps}.IgnoreAndFalse({evaluated})",
                    LangTokenType.IsNot => $"{genericOps}.IgnoreAndTrue({evaluated})",
                    _ => $"{genericOps}.IgnoreAndNull({evaluated})"
                };
            }

            var typeName = EmitTypeName(operation.Right, operation.Position);
            if (operation.Opera is LangTokenType.Is or LangTokenType.IsNot &&
                _imports.Classes.TryGetValue(typeName, out var importedClass) &&
                _externalClasses.TryGetValue(importedClass.ModulePrefix + importedClass.Name, out var declaration))
                typeName = ClassIdentity(declaration);

            var targetValue = EmitExpression(operation.Left);
            const string typeOps = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics";
            if (operation.Opera == LangTokenType.As &&
                operation.Right is LangId targetTypeId &&
                _classes.TryGetValue(targetTypeId.IdName, out var targetClass) && targetClass.IsClass &&
                !targetClass.IsExternal)
            {
                return $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.CastToClass(" +
                       $"{targetValue}, {CSharpLiteralEncoder.String(typeName)}, " +
                       $"__call => {_globalPrefix}{targetClass.FactoryName}(__call), " +
                       $"{PositionExpression(operation.Position)})";
            }

            if (operation.Opera == LangTokenType.As &&
                operation.Right is LangId importedTypeId &&
                _imports.Classes.TryGetValue(importedTypeId.IdName, out var importedTarget) &&
                (!_classes.TryGetValue(importedTarget.ModulePrefix + importedTarget.Name, out var importedDecl) ||
                 importedDecl.IsClass))
            {
                var factory = ProviderMember(importedTarget, "__new_" + importedTarget.Name);
                return $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.CastToClass(" +
                       $"{targetValue}, {CSharpLiteralEncoder.String(importedTarget.Name)}, " +
                       $"__call => {factory}(__call), " +
                       $"{PositionExpression(operation.Position)})";
            }

            return operation.Opera switch
            {
                LangTokenType.Is => $"{typeOps}.IsType({targetValue}, {CSharpLiteralEncoder.String(typeName)}, {_managerExpression})",
                LangTokenType.IsNot => $"!{typeOps}.IsType({targetValue}, {CSharpLiteralEncoder.String(typeName)}, {_managerExpression})",
                _ => $"{typeOps}.AsType({targetValue}, {CSharpLiteralEncoder.String(typeName)}, {_managerExpression})"
            };
        }

        var left = EmitExpression(operation.Left);
        var rhs = EmitExpression(operation.Right ?? throw Unsupported("二元运算缺少操作数", operation.Position));
        const string ops = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics";
        return operation.Opera switch
        {
            LangTokenType.Plus => $"{ops}.Add({left}, {rhs})",
            LangTokenType.Minus => $"{ops}.Sub({left}, {rhs})",
            LangTokenType.Star => $"{ops}.Mul({left}, {rhs})",
            LangTokenType.Slash => $"{ops}.Div({left}, {rhs})",
            LangTokenType.Percent => $"{ops}.Mod({left}, {rhs})",
            LangTokenType.Caret => $"{ops}.Pow({left}, {rhs})",
            LangTokenType.Equals => $"{ops}.Equal({left}, {rhs})",
            LangTokenType.NotEquals => $"{ops}.NotEqual({left}, {rhs})",
            LangTokenType.LessThan => $"{ops}.Less({left}, {rhs})",
            LangTokenType.GreaterThan => $"{ops}.Greater({left}, {rhs})",
            LangTokenType.LessThanEquals => $"{ops}.LessEqual({left}, {rhs})",
            LangTokenType.GreaterThanEquals => $"{ops}.GreaterEqual({left}, {rhs})",
            LangTokenType.In => $"{ops}.In({left}, {rhs})",
            LangTokenType.And => $"({ops}.RequireConditionBool({left}) && {ops}.RequireConditionBool({rhs}))",
            LangTokenType.Or => $"({ops}.RequireConditionBool({left}) || {ops}.RequireConditionBool({rhs}))",
            LangTokenType.Xor => $"{ops}.Xor({left}, {rhs})",
            LangTokenType.NullishCoalescing => _inAsyncFunction && ContainsAwait(operation.Right)
                ? $"await global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.NullishCoalesceAsync({left}, async () => {rhs})"
                : $"{ops}.NullishCoalesce({left}, () => {rhs})",
            _ => throw Unsupported($"R1 转译器暂不支持运算符 {operation.Opera}", operation.Position)
        };
    }

    private static bool IsBooleanExpression(LangExpression? expression) =>
        expression switch
        {
            ScalarLiteralExpression { Kind: LiteralKind.Bool } => true,
            BoolLangValue => true,
            Operation { Opera: LangTokenType.Equals or LangTokenType.NotEquals or LangTokenType.GreaterThan
                or LangTokenType.LessThan or LangTokenType.GreaterThanEquals or LangTokenType.LessThanEquals
                or LangTokenType.And or LangTokenType.Or } => true,
            _ => false
        };

    private static bool IsComparisonOperator(LangTokenType token) =>
        token is LangTokenType.LessThan or LangTokenType.GreaterThan or LangTokenType.LessThanEquals
            or LangTokenType.GreaterThanEquals or LangTokenType.Equals or LangTokenType.NotEquals;

    private static string EmitTypeName(LangExpression? right, SourcePosition fallbackPosition)
    {
        return right switch
        {
            LangId id => id.IdName,
            ScalarLiteralExpression { Kind: LiteralKind.Null } => "null",
            GenericInstanceExpression generic => ExtractGenericTypeName(generic, fallbackPosition),
            null => throw new CompilerException("类型检查缺少类型名", fallbackPosition),
            _ => throw new CompilerException($"R1 转译器暂不支持类型名表达式 {right.GetType().Name}", fallbackPosition)
        };
    }

    private static string ExtractGenericTypeName(GenericInstanceExpression generic, SourcePosition position)
    {
        if (generic.BaseExpression is LangId id) return id.IdName;
        throw new CompilerException($"R1 转译器暂不支持泛型类型名 {generic.GetType().Name}", position);
    }
}
