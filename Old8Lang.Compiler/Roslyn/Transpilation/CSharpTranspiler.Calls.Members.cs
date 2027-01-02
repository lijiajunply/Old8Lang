using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitMemberOperation(Operation operation)
    {
        if (operation.Left is LangId staticClassId &&
            FindLocal(staticClassId.IdName) is null &&
            !_plan.TopLevel.ContainsKey(staticClassId.IdName) &&
            staticClassId.IdName is "Assert" or "Thread" or "TestRunner" or "Mock" or "DateTime" or "TimeSpan" or "Bytes")
        {
            if (operation.Right is LangId staticMemberId)
            {
                return "global::Old8Lang.Runtime.IlSupport.IlStaticClassIntrinsics.Invoke(" +
                       $"{CSharpLiteralEncoder.String(staticClassId.IdName)}, " +
                       $"{CSharpLiteralEncoder.String(staticMemberId.IdName)}, " +
                       "global::System.Array.Empty<object?>(), " +
                       "global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>(), " +
                       $"{PositionExpression(operation.Position)})";
            }

            var (staticMethod, staticArguments, staticNamed, staticPosition) =
                ExtractCall(operation.Right, operation.Position);
            ValidateStaticClassCall(staticClassId.IdName, staticMethod, staticArguments, staticNamed, staticPosition);
            return "global::Old8Lang.Runtime.IlSupport.IlStaticClassIntrinsics.Invoke(" +
                   $"{CSharpLiteralEncoder.String(staticClassId.IdName)}, " +
                   $"{CSharpLiteralEncoder.String(staticMethod)}, {EmitArguments(staticArguments)}, " +
                   $"{EmitNamedArray(staticNamed)}, {PositionExpression(staticPosition)})";
        }

        if (operation.Left is LangId { IdName: "Task" } taskId &&
            FindLocal(taskId.IdName) is null && !_plan.TopLevel.ContainsKey(taskId.IdName))
        {
            if (operation.Right is LangId taskMember)
            {
                if (taskMember.IdName == "Factory")
                {
                    return "new global::Old8Lang.AST.Expression.StaticValues.TaskFactoryClassLangValue()";
                }

                throw Unsupported($"R1 转译器暂不支持 Task.{taskMember.IdName}", operation.Position);
            }

            var (taskMethod, taskArguments, taskNamed, taskPosition) =
                ExtractCall(operation.Right, operation.Position);
            ValidateStaticClassCall("Task", taskMethod, taskArguments, taskNamed, taskPosition);
            return "global::Old8Lang.Runtime.IlSupport.IlTaskIntrinsics.InvokeStatic(" +
                   $"{CSharpLiteralEncoder.String(taskMethod)}, {EmitArguments(taskArguments)}, " +
                   $"{EmitNamedArray(taskNamed)}, {PositionExpression(taskPosition)})";
        }

        if (operation.Left is LangId { IdName: "TaskScheduler" } taskSchedulerId &&
            FindLocal(taskSchedulerId.IdName) is null && !_plan.TopLevel.ContainsKey(taskSchedulerId.IdName))
        {
            if (operation.Right is LangId { IdName: "Default" })
            {
                return "new global::Old8Lang.AST.Expression.StaticValues.TaskSchedulerLangValue(" +
                       $"global::System.Threading.Tasks.TaskScheduler.Default, {PositionExpression(operation.Position)})";
            }
            if (CallSyntaxAdapter.Normalize(operation.Right) is Instance { Id.IdName: "Default" })
            {
                throw new InvalidOperationError(operation.Position, "TaskScheduler.Default 是属性，不能作为方法调用");
            }
        }

        if (operation.Left is LangId errorOwnerId &&
            Old8Lang.Error.Enhanced.LangErrorStaticApi.IsStaticOwner(errorOwnerId.IdName) &&
            FindLocal(errorOwnerId.IdName) is null && !_plan.TopLevel.ContainsKey(errorOwnerId.IdName) &&
            FindFunction(errorOwnerId.IdName) is null)
        {
            var (errorMethod, errorArgs, errorNamed, errorPos) = ExtractCall(operation.Right, operation.Position);
            return "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.InvokeErrorStatic(" +
                   $"{CSharpLiteralEncoder.String(errorOwnerId.IdName)}, " +
                   $"{CSharpLiteralEncoder.String(errorMethod)}, {EmitArguments(errorArgs)}, " +
                   $"{EmitNamedArray(errorNamed)}, {PositionExpression(errorPos)})";
        }

        if (operation.Left is LangId standardAliasId &&
            _imports.StandardAliases.TryGetValue(standardAliasId.IdName, out var standardLibrary))
        {
            if (operation.Right is LangId standardMember)
            {
                return "global::Old8Lang.Runtime.IlSupport.IlStandardLibraryIntrinsics.GetMember(" +
                       $"{_managerExpression}, {CSharpLiteralEncoder.String(standardLibrary)}, " +
                       $"{CSharpLiteralEncoder.String(standardMember.IdName)}, {PositionExpression(operation.Position)})";
            }

            var (standardMethod, standardArguments, standardNamedArguments, standardPosition) =
                ExtractCall(operation.Right, operation.Position);
            var callPosition = standardAliasId.Position.Line > 0 ? standardAliasId.Position : standardPosition;
            return "global::Old8Lang.Runtime.IlSupport.IlStandardLibraryIntrinsics.Invoke(" +
                   $"{_managerExpression}, {CSharpLiteralEncoder.String(standardLibrary)}, " +
                   $"{CSharpLiteralEncoder.String(standardMethod)}, {EmitArguments(standardArguments)}, " +
                   $"{EmitNamedArray(standardNamedArguments)}, {PositionExpression(callPosition)})";
        }

        if (operation.Left is LangId moduleAliasId &&
            FindLocal(moduleAliasId.IdName) is null &&
            !_plan.TopLevel.ContainsKey(moduleAliasId.IdName) &&
            _imports.ModuleAliases.TryGetValue(moduleAliasId.IdName, out var moduleRef))
        {
            if (operation.Right is LangId moduleMemberId &&
                moduleRef.Exports.TryGetValue(moduleMemberId.IdName, out var moduleMemberKind))
            {
                return moduleMemberKind switch
                {
                    ModuleExportKind.Function =>
                        ProviderMember(moduleRef, "__fn_" + moduleMemberId.IdName),
                    ModuleExportKind.Variable =>
                        ProviderMember(moduleRef, "__g_" + moduleMemberId.IdName),
                    ModuleExportKind.Class =>
                        ProviderMember(moduleRef, "__new_" + moduleMemberId.IdName) + "(" +
                        "new global::Old8Lang.Runtime.IlSupport.IlCallArguments(" +
                        "global::System.Array.Empty<object?>(), " +
                        "global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>()))",
                    _ => throw new CompilerException(
                        $"模块 '{moduleAliasId.IdName}' 的导出 '{moduleMemberId.IdName}' 不支持成员访问",
                        operation.Position)
                };
            }

            if (operation.Right is not LangId)
            {
                var (moduleMethod, moduleArguments, moduleNamedArguments, modulePosition) =
                    ExtractCall(operation.Right, operation.Position);
                if (moduleRef.Exports.TryGetValue(moduleMethod, out var moduleKind))
                {
                    if (moduleKind == ModuleExportKind.Class)
                    {
                        throw new CompilerException($"变量 '{moduleMethod}' 未声明", operation.Position);
                    }

                    if (moduleKind == ModuleExportKind.Function)
                    {
                        ValidateModuleAliasFunctionCall(moduleRef, moduleMethod, moduleArguments,
                            moduleNamedArguments, operation.Position);
                        return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                               ProviderMember(moduleRef, "__fn_" + moduleMethod) + "(" +
                               $"{EmitCallArguments(moduleArguments, moduleNamedArguments, modulePosition)}))";
                    }

                    var callable = ProviderMember(moduleRef, "__g_" + moduleMethod);
                    return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                           EmitCallableInvocation(callable, moduleArguments, moduleNamedArguments, modulePosition) + ")";
                }
            }
        }

        if (operation.Left is LangId importedClassId &&
            FindLocal(importedClassId.IdName) is null &&
            !_plan.TopLevel.ContainsKey(importedClassId.IdName) &&
            _imports.Classes.TryGetValue(importedClassId.IdName, out var importedClassRef))
        {
            if (operation.Right is LangId importedStaticMember)
            {
                var importedDecl = _classOrder.FirstOrDefault(candidate =>
                    string.Equals(candidate.ModulePrefix, importedClassRef.ModulePrefix, StringComparison.Ordinal) &&
                    string.Equals(candidate.Name, importedClassRef.Name, StringComparison.Ordinal));
                if (importedDecl is not null &&
                    TryFindStaticField(importedDecl, importedStaticMember.IdName,
                        out var importedField, out var importedFieldOwner))
                {
                    if (!CanAccessMember(importedField.IsPrivate, importedField.IsProtected, importedFieldOwner))
                    {
                        throw new AccessViolationError(operation, importedStaticMember.IdName,
                            importedClassRef.Name,
                            importedField.IsPrivate ? "private" : "protected");
                    }

                    return StaticFieldReadExpression(importedFieldOwner, importedField);
                }

                return ProviderMember(importedClassRef,
                    "__static_" + importedClassRef.Name + "_" + importedStaticMember.IdName);
            }

            var (importedMethod, importedArguments, importedNamedArguments, importedPosition) =
                ExtractCall(operation.Right, operation.Position);
            return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                   ProviderMember(importedClassRef,
                       "__static_" + importedClassRef.Name + "_" + importedMethod) + "(" +
                   $"{EmitCallArguments(importedArguments, importedNamedArguments, importedPosition)}))";
        }

        if (TryEmitEnumMember(operation, out var enumMemberExpression))
        {
            return enumMemberExpression;
        }

        if (operation.Left is SuperExpression)
        {
            return EmitSuperMember(operation);
        }

        if (TryResolveStaticClassReceiver(operation.Left, out var staticClass, out var staticTypeArguments))
        {
            if (operation.Right is LangId staticFieldName)
            {
                if (TryFindStaticField(staticClass, staticFieldName.IdName, out var staticField, out var staticOwner))
                {
                    if (!CanAccessMember(staticField.IsPrivate, staticField.IsProtected, staticOwner))
                    {
                        throw new AccessViolationError(operation, staticFieldName.IdName, staticClass.Name,
                            staticField.IsPrivate ? "private" : "protected");
                    }

                    return WrapClassTypeArguments(staticClass, staticTypeArguments,
                        StaticFieldReadExpression(staticOwner, staticField));
                }

                if (TryFindStaticMethod(staticClass, PropertyRuntime.GetterName(staticFieldName.IdName),
                        out var staticGetter, out var staticGetterOwner))
                {
                    if (!CanAccessMember(staticGetter.IsPrivate, staticGetter.IsProtected, staticGetterOwner))
                    {
                        throw new AccessViolationError(operation, staticFieldName.IdName, staticClass.Name,
                            staticGetter.IsPrivate ? "private" : "protected");
                    }

                    var getterCall = $"{_globalPrefix}{staticGetter.CSharpMethodName}(" +
                                    $"new global::Old8Lang.Runtime.IlSupport.IlCallArguments(" +
                                    $"global::System.Array.Empty<object?>(), " +
                                    $"global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>()))";
                    return WrapClassTypeArguments(staticClass, staticTypeArguments,
                        "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                        getterCall + ")");
                }

                if (TryFindStaticMethod(staticClass, staticFieldName.IdName, out var tagMethod, out var tagOwner))
                {
                    if (!CanAccessMember(tagMethod.IsPrivate, tagMethod.IsProtected, tagOwner))
                    {
                        throw new AccessViolationError(operation, staticFieldName.IdName, staticClass.Name,
                            tagMethod.IsPrivate ? "private" : "protected");
                    }

                    if (staticClass.IsUnion && IsUnionTag(staticClass, staticFieldName.IdName))
                    {
                        return WrapClassTypeArguments(staticClass, staticTypeArguments,
                            EmitUnionFactoryCall(staticClass, staticFieldName.IdName, [], [],
                                staticTypeArguments, operation.Position));
                    }
                }
            }
            else
            {
                var (staticMethodName, staticArguments, staticNamedArguments, staticPosition) =
                    ExtractCall(operation.Right, operation.Position);
                if (TryFindStaticMethod(staticClass, staticMethodName, out var staticMethod, out var staticOwner))
                {
                    if (!CanAccessMember(staticMethod.IsPrivate, staticMethod.IsProtected, staticOwner))
                    {
                        throw new AccessViolationError(operation, staticMethodName, staticClass.Name,
                            staticMethod.IsPrivate ? "private" : "protected");
                    }

                    if (staticClass.IsUnion && IsUnionTag(staticClass, staticMethodName))
                    {
                        return WrapClassTypeArguments(staticClass, staticTypeArguments,
                            EmitUnionFactoryCall(staticClass, staticMethodName, staticArguments,
                                staticNamedArguments, staticTypeArguments, staticPosition));
                    }

                    var staticOverloads = CollectClassMethods(staticClass, staticMethodName, true);
                    string staticCall;
                    if (staticOverloads.Count > 1)
                    {
                        staticCall = EmitMethodOverloadCall(staticMethodName, staticPosition, staticOverloads,
                            staticArguments, staticNamedArguments,
                            method => $"{_globalPrefix}{method.CSharpMethodName}");
                    }
                    else
                    {
                        staticCall = "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                                     $"{_globalPrefix}{staticMethod.CSharpMethodName}(" +
                                     $"{EmitCallArguments(staticArguments, staticNamedArguments, staticPosition)}))";
                    }

                    return WrapClassTypeArguments(staticClass, staticTypeArguments, staticCall);
                }
            }
        }

        ValidateKnownClassMember(operation);
        if (TryEmitGenericInstanceMember(operation, out var genericMember))
        {
            return genericMember;
        }

        ValidateSequenceReceiverCall(operation);

        var leftExpr = EmitExpression(operation.Left ?? throw Unsupported("成员访问缺少接收者", operation.Position));
        switch (operation.Right)
        {
            case LangId member:
                if (operation.Opera == LangTokenType.QuestionDot)
                {
                    return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.SafeGetMember(" +
                           $"{leftExpr}, {CSharpLiteralEncoder.String(member.IdName)}, " +
                           $"{PositionExpression(operation.Position)}, {_managerExpression})";
                }

                if (TryEmitListCount(leftExpr, member.IdName, "ReadCount", operation.Position, out var count))
                    return count;
                return $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.GetMember({leftExpr}, {CSharpLiteralEncoder.String(member.IdName)}, {PositionExpression(operation.Position)}, {_managerExpression})";
            default:
            {
                var (methodName, arguments, namedArguments, position) = ExtractCall(operation.Right, operation.Position);
                if (operation.Left is LangId lockedWrapperId && _lockedWrappers.Contains(lockedWrapperId.IdName))
                {
                    var expectedArity = methodName switch
                    {
                        "Get" or "Increment" or "Decrement" => 0,
                        "Set" or "Update" or "Add" => 1,
                        _ => -1
                    };
                    if (expectedArity >= 0 && arguments.Count != expectedArity)
                    {
                        throw new InvalidOperationError(operation.Position,
                            $"锁定变量不支持方法 '{methodName}'（期望 {expectedArity} 个参数，实际 {arguments.Count} 个）");
                    }
                }

                if (operation.Opera != LangTokenType.QuestionDot &&
                    ResolveKnownReceiverClass(operation.Left) is { } callReceiverClass &&
                    _classes.TryGetValue(callReceiverClass, out var callReceiverDecl) &&
                    TryFindMember(callReceiverDecl, methodName, out var callField, out _, out _) &&
                    callField is not null)
                {
                    var fieldAccess = $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.GetMember({leftExpr}, " +
                                      $"{CSharpLiteralEncoder.String(methodName)}, {PositionExpression(position)}, {_managerExpression})";
                    return EmitCallableInvocation(fieldAccess, arguments, namedArguments, position);
                }

                if (operation.Opera == LangTokenType.QuestionDot)
                {
                    if (_inAsyncFunction)
                    {
                        var argumentsFactory = arguments.Any(ContainsAwait)
                            ? $"async () => {EmitPositionalArray(arguments)}"
                            : $"() => global::System.Threading.Tasks.Task.FromResult<object?[]>({EmitPositionalArray(arguments)})";
                        return $"await global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.SafeInvokeInstanceAsync(" +
                               $"{leftExpr}, {CSharpLiteralEncoder.String(methodName)}, {argumentsFactory}, " +
                               $"{PositionExpression(position)}, {_managerExpression}, {EmitNamedArray(namedArguments)}, " +
                               $"{CallerClassNameExpression()}, {CallerClassChainExpression()})";
                    }

                    return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.SafeInvokeInstance(" +
                           $"{leftExpr}, {CSharpLiteralEncoder.String(methodName)}, " +
                           $"() => {EmitArguments(arguments)}, {PositionExpression(position)}, {_managerExpression}, " +
                           $"{EmitNamedArray(namedArguments)}, {CallerClassNameExpression()}, {CallerClassChainExpression()})";
                }

                if (operation.Left is ThisExpression && _currentClassName is not null &&
                    _classes.TryGetValue(_currentClassName, out var directClass) &&
                    !IsMethodOverriddenInSubclasses(directClass, methodName))
                {
                    var directMethods = CollectClassMethods(directClass, methodName, false);
                    if (directMethods.Count == 1)
                    {
                        return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                               $"{leftExpr}.{directMethods[0].CSharpMethodName}(" +
                               $"{EmitCallArguments(arguments, namedArguments, position)}))";
                    }

                    if (directMethods.Count > 1)
                    {
                        return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                               EmitClassMethodOverloadInvocation(methodName, position, directMethods,
                                   leftExpr + ".", EmitCallArguments(arguments, namedArguments, position)) + ")";
                    }
                }

                if (TryEmitListAdd(operation.Left, leftExpr, methodName, arguments, namedArguments, position, out var listAdd))
                    return listAdd;
                if (arguments.Count == 0 && namedArguments.Count == 0 &&
                    TryEmitListCount(leftExpr, methodName, "InvokeCount", position, out var listCount))
                    return listCount;
                return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                       $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.InvokeInstance({leftExpr}, " +
                       $"{CSharpLiteralEncoder.String(methodName)}, {EmitArguments(arguments)}, " +
                       $"{PositionExpression(position)}, {_managerExpression}, {EmitNamedArray(namedArguments)}, " +
                       $"{CallerClassNameExpression()}, {CallerClassChainExpression()}))";
            }
        }
    }
}
