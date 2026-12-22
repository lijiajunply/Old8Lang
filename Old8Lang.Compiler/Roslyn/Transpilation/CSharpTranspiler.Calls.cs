using System.Globalization;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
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
            staticClassId.IdName is "Assert" or "Thread" or "TestRunner" or "Mock" or "DateTime" or "TimeSpan")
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
            FindLocal(taskSchedulerId.IdName) is null && !_plan.TopLevel.ContainsKey(taskSchedulerId.IdName) &&
            operation.Right is LangId { IdName: "Default" })
        {
            return "new global::Old8Lang.AST.Expression.StaticValues.TaskSchedulerLangValue(" +
                   $"global::System.Threading.Tasks.TaskScheduler.Default, {PositionExpression(operation.Position)})";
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
                        return ProviderMember(moduleRef, "__fn_" + moduleMethod) + "(" +
                               $"{EmitCallArguments(moduleArguments, moduleNamedArguments, modulePosition)})";
                    }

                    var callable = ProviderMember(moduleRef, "__g_" + moduleMethod);
                    return EmitCallableInvocation(callable, moduleArguments, moduleNamedArguments, modulePosition);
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
                return ProviderMember(importedClassRef,
                    "__static_" + importedClassRef.Name + "_" + importedStaticMember.IdName);
            }

            var (importedMethod, importedArguments, importedNamedArguments, importedPosition) =
                ExtractCall(operation.Right, operation.Position);
            return ProviderMember(importedClassRef,
                       "__static_" + importedClassRef.Name + "_" + importedMethod) + "(" +
                   $"{EmitCallArguments(importedArguments, importedNamedArguments, importedPosition)})";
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
                        GlobalStaticFieldName(staticOwner, staticField));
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
                    return WrapClassTypeArguments(staticClass, staticTypeArguments, getterCall);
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
                        staticCall = $"{_globalPrefix}{staticMethod.CSharpMethodName}(" +
                                     $"{EmitCallArguments(staticArguments, staticNamedArguments, staticPosition)})";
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
                               $"{PositionExpression(position)}, {_managerExpression}, {EmitNamedArray(namedArguments)})";
                    }

                    return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.SafeInvokeInstance(" +
                           $"{leftExpr}, {CSharpLiteralEncoder.String(methodName)}, " +
                           $"() => {EmitArguments(arguments)}, {PositionExpression(position)}, {_managerExpression}, " +
                           $"{EmitNamedArray(namedArguments)})";
                }

                if (operation.Left is ThisExpression && _currentClassName is not null &&
                    _classes.TryGetValue(_currentClassName, out var directClass) &&
                    !IsMethodOverriddenInSubclasses(directClass, methodName))
                {
                    var directMethods = CollectClassMethods(directClass, methodName, false);
                    if (directMethods.Count == 1)
                    {
                        return $"{leftExpr}.{directMethods[0].CSharpMethodName}(" +
                               $"{EmitCallArguments(arguments, namedArguments, position)})";
                    }

                    if (directMethods.Count > 1)
                    {
                        return EmitClassMethodOverloadInvocation(methodName, position, directMethods,
                            leftExpr + ".", EmitCallArguments(arguments, namedArguments, position));
                    }
                }

                return $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.InvokeInstance({leftExpr}, " +
                       $"{CSharpLiteralEncoder.String(methodName)}, {EmitArguments(arguments)}, " +
                       $"{PositionExpression(position)}, {_managerExpression}, {EmitNamedArray(namedArguments)})";
            }
        }
    }
    private string EmitGlobalCall(
        string name,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        bool skipRequiredValidation = false,
        IReadOnlyList<string>? explicitTypeArguments = null)
    {
        if (explicitTypeArguments is null && FindDirectLambda(name) is { } directLambda)
        {
            return EmitDirectLambdaCall(directLambda, arguments, namedArguments, position);
        }

        if (FindLocal(name) is not null || _plan.TopLevel.ContainsKey(name))
        {
            var callable = EmitIdentifier(new LangId(name, position: position));
            if (FindLocal(name) is null && _plan.TopLevel.ContainsKey(name))
            {
                var fallbackFunctions = FindFunctions(name);
                if (fallbackFunctions.Count > 0)
                {
                    string fallback;
                    if (fallbackFunctions.Count == 1)
                    {
                        var fallbackFunction = fallbackFunctions[0];
                        fallback = fallbackFunction.Decorators is { Count: > 0 } && !fallbackFunction.IsLocal
                            ? EmitCallableInvocation(_globalPrefix + DecoratedFieldName(fallbackFunction.Name), arguments,
                                namedArguments, position)
                            : $"{_globalPrefix}{fallbackFunction.CSharpName}(__call)";
                    }
                    else
                    {
                        fallback = EmitMethodOverloadCall(name, position, fallbackFunctions, arguments,
                            namedArguments, function => _globalPrefix + function.CSharpName);
                    }

                    var fallbackLambda = fallbackFunctions.Count == 1 && fallbackFunctions[0].Decorators is { Count: > 0 }
                        ? $"__call => {fallback}"
                        : $"__call => {fallback}";
                    return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.InvokeCallableOr(" +
                           $"{callable}, {EmitCallArguments(arguments, namedArguments, position)}, " +
                           $"{PositionExpression(position)}, {fallbackLambda})";
                }
            }

            return EmitCallableInvocation(callable, arguments, namedArguments, position);
        }

        if (name is "Spawn" or "spawn" && arguments.Count > 0 &&
            FindFunctions(name).Count == 0 && !_imports.Functions.ContainsKey(name) &&
            !_imports.StandardMembers.ContainsKey(name))
        {
            var extraArguments = arguments.Skip(1).ToList();
            var boundMethod = Old8Lang.GlobalFunctions.Implementations.SpawnFunction
                .TryCreateBoundMethodLambda(arguments[0], extraArguments, position);
            if (boundMethod is not null)
            {
                var transformed = new List<LangExpression>(arguments.Count) { boundMethod };
                transformed.AddRange(extraArguments);
                arguments = transformed;
            }
        }

        if (explicitTypeArguments is { Count: > 0 })
        {
            var genericFunctions = FindFunctions(name)
                .Where(function => function.GenericParameters is { Count: > 0 })
                .ToList();
            if (genericFunctions.Count > 0)
            {
                var chosen = genericFunctions.FirstOrDefault(function =>
                                 function.GenericParameters!.Count == explicitTypeArguments.Count)
                             ?? genericFunctions[0];
                if (chosen.IsLocal)
                {
                    ValidateDirectCall(chosen, arguments, namedArguments, position);
                    return EmitValidatedGenericCall(chosen, chosen.CSharpName, arguments, namedArguments,
                        position, explicitTypeArguments);
                }

                return EmitValidatedGenericCall(chosen, _globalPrefix + chosen.CSharpName, arguments,
                    namedArguments, position, explicitTypeArguments);
            }
        }

        var resolvedFunctions = FindFunctions(name);
        var resolvedFunction = resolvedFunctions.Count > 0 ? resolvedFunctions[0] : null;
        if (resolvedFunction is { IsLocal: true })
        {
            ValidateDirectCall(resolvedFunction, arguments, namedArguments, position);
            return $"{resolvedFunction.CSharpName}({EmitCallArguments(arguments, namedArguments, position)})";
        }

        if (_currentClassName is not null && _classes.TryGetValue(_currentClassName, out var currentClass) &&
            TryFindMember(currentClass, name, out var currentField, out var currentMethod, out _))
        {
            if (currentMethod is not null && currentMethod.IsStatic)
            {
                var staticMethods = CollectClassMethods(currentClass, name, true);
                if (staticMethods.Count > 1)
                {
                    return EmitMethodOverloadCall(name, position, staticMethods, arguments, namedArguments,
                        staticMethod => $"{_globalPrefix}{staticMethod.CSharpMethodName}");
                }

                return $"{_globalPrefix}{currentMethod.CSharpMethodName}(" +
                       $"{EmitCallArguments(arguments, namedArguments, position)})";
            }

            if (currentMethod is not null && !currentMethod.IsStatic)
            {
                return $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.InvokeInstance(this, " +
                       $"{CSharpLiteralEncoder.String(name)}, {EmitPositionalArray(arguments)}, " +
                       $"{PositionExpression(position)}, {_managerExpression}, {EmitNamedArray(namedArguments)})";
            }

            if (currentField is not null)
            {
                var fieldAccess = currentField.IsStatic
                    ? GlobalStaticFieldName(currentClass, currentField)
                    : $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.GetMember(this, " +
                      $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(position)}, {_managerExpression})";
                return EmitCallableInvocation(fieldAccess, arguments, namedArguments, position);
            }
        }

        if (resolvedFunctions.Count > 1)
        {
            return EmitMethodOverloadCall(name, position, resolvedFunctions, arguments, namedArguments,
                function => _globalPrefix + function.CSharpName);
        }

        if (resolvedFunction is { } function)
        {
            ValidateDirectCall(function, arguments, namedArguments, position);
            if (function.GenericParameters is { Count: > 0 })
            {
                ValidateGenericCallInference(function, arguments, namedArguments, position);
            }
            if (function.Decorators is { Count: > 0 } && !function.IsLocal)
            {
                var decorated = _globalPrefix + DecoratedFieldName(function.Name);
                return EmitCallableInvocation(decorated, arguments, namedArguments, position);
            }

            var target = _globalPrefix + function.CSharpName;
            return $"{target}({EmitCallArguments(arguments, namedArguments, position)})";
        }

        if (_imports.Functions.TryGetValue(name, out var importedFunction))
        {
            return ProviderMember(importedFunction, "__fn_" + importedFunction.Name) + "(" +
                   $"{EmitCallArguments(arguments, namedArguments, position)})";
        }

        if (_imports.Classes.TryGetValue(name, out var importedClass))
        {
            var callArguments = EmitCallArguments(arguments, namedArguments, position);
            if (skipRequiredValidation) callArguments += ", true";
            return ProviderMember(importedClass, "__new_" + importedClass.Name) + "(" + callArguments + ")";
        }

        if (_imports.StandardMembers.TryGetValue(name, out var standardMember))
        {
            return "global::Old8Lang.Runtime.IlSupport.IlStandardLibraryIntrinsics.Invoke(" +
                   $"{_managerExpression}, {CSharpLiteralEncoder.String(standardMember.LibraryName)}, " +
                   $"{CSharpLiteralEncoder.String(standardMember.MemberName)}, {EmitArguments(arguments)}, " +
                   $"{EmitNamedArray(namedArguments)}, {PositionExpression(position)})";
        }

        if (_managedExternFunctions.TryGetValue(name, out var managedExtern))
        {
            return "global::Old8Lang.Runtime.IlSupport.IlExternIntrinsics.InvokeManaged(" +
                   $"{CSharpLiteralEncoder.String(managedExtern.AssemblyName)}, " +
                   $"{CSharpLiteralEncoder.String(managedExtern.TypeName)}, " +
                   $"{CSharpLiteralEncoder.String(managedExtern.MethodName)}, " +
                   $"{EmitStringArray(managedExtern.ParameterTypeNames)}, {EmitArguments(arguments)}, " +
                   $"{EmitNamedArray(namedArguments)}, {PositionExpression(position)})";
        }

        if (_nativeExternFunctions.TryGetValue(name, out var nativeExtern))
        {
            return "global::Old8Lang.Runtime.IlSupport.IlExternIntrinsics.InvokeNative(" +
                   $"{CSharpLiteralEncoder.String(nativeExtern.DllName)}, " +
                   $"{CSharpLiteralEncoder.String(nativeExtern.FunctionName)}, " +
                   $"{CSharpLiteralEncoder.String(nativeExtern.CallingConvention)}, " +
                   $"{EmitStringArray(nativeExtern.ParameterTypeNames)}, " +
                   $"{CSharpLiteralEncoder.String(nativeExtern.ReturnTypeName)}, {EmitArguments(arguments)}, " +
                   $"{PositionExpression(position)})";
        }

        if (_enums.ContainsKey(name))
        {
            return "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.ThrowInvalidOperation(" +
                   $"{CSharpLiteralEncoder.String($"对象 '{name}' (类型: Value) 不可调用")}, " +
                   $"{PositionExpression(position)})";
        }

        if (_classes.TryGetValue(name, out var classDecl) && classDecl.IsClass && !classDecl.IsExternal)
        {
            if (classDecl.IsUnion)
            {
                return EmitUnionConstructorCall(classDecl, arguments, namedArguments, null, position);
            }

            var callArguments = EmitCallArguments(arguments, namedArguments, position);
            if (skipRequiredValidation) callArguments += ", true";
            return $"{_globalPrefix}{classDecl.FactoryName}({callArguments})";
        }

        if (Old8Lang.Error.Enhanced.LangErrorTypes.IsConstructible(name))
        {
            return "global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.Construct(" +
                   $"{CSharpLiteralEncoder.String(name)}, {EmitArguments(arguments)}, " +
                   $"{EmitNamedArray(namedArguments)}, {PositionExpression(position)})";
        }

        if (namedArguments.Count > 0)
        {
            throw Unsupported($"R1 转译器暂不支持命名参数调用 '{name}'", position);
        }

        const string bridge = "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge";
        return name switch
        {
            "PrintLine" when arguments.Count == 0 =>
                "global::Old8Lang.Runtime.IlSupport.IlFastBuiltIns.PrintLine()",
            "PrintLine" when arguments.Count == 1 =>
                $"global::Old8Lang.Runtime.IlSupport.IlFastBuiltIns.PrintLine({EmitExpression(arguments[0])})",
            "print" or "Print" when arguments.Count == 0 =>
                "global::Old8Lang.Runtime.IlSupport.IlFastBuiltIns.Print(null)",
            "print" or "Print" when arguments.Count == 1 =>
                $"global::Old8Lang.Runtime.IlSupport.IlFastBuiltIns.Print({EmitExpression(arguments[0])})",
            "Len" when arguments.Count == 1 => EmitLenCall(arguments[0], position),
            "Type" or "TypeOf" when arguments.Count == 1 =>
                $"global::Old8Lang.Runtime.IlSupport.IlFastBuiltIns.TypeOf({EmitExpression(arguments[0])})",
            "ToList" when arguments.Count == 1 =>
                $"global::Old8Lang.Runtime.IlSupport.IlFastBuiltIns.ToList({EmitExpression(arguments[0])})",
            _ => $"{bridge}.InvokeGlobal({CSharpLiteralEncoder.String(name)}, {EmitArguments(arguments)}, {PositionExpression(position)}, {_managerExpression})"
        };
    }
}
