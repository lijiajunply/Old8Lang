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
            var callable = EmitExpression(new LangId(name, position: position));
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
                    return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                           $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.InvokeCallableOr(" +
                           $"{callable}, {EmitCallArguments(arguments, namedArguments, position)}, " +
                           $"{PositionExpression(position)}, {fallbackLambda}))";
                }
            }

            return TryEmitFixedInvocation(callable, arguments, namedArguments, position, out var invocation)
                ? invocation
                : EmitCallableInvocation(callable, arguments, namedArguments, position);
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
                var effectiveTypeArguments = chosen.GenericParameterDecls is { Count: > 0 } parameterDecls
                    ? Old8Lang.TypeSystem.GenericDefaultResolver.Fill(parameterDecls, explicitTypeArguments, position)
                    : explicitTypeArguments;
                if (chosen.IsLocal)
                {
                    ValidateDirectCall(chosen, arguments, namedArguments, position);
                    return EmitValidatedGenericCall(chosen, chosen.CSharpName, arguments, namedArguments,
                        position, effectiveTypeArguments);
                }

                return EmitValidatedGenericCall(chosen, _globalPrefix + chosen.CSharpName, arguments,
                    namedArguments, position, effectiveTypeArguments);
            }
        }

        var resolvedFunctions = FindFunctions(name);
        var resolvedFunction = resolvedFunctions.Count > 0 ? resolvedFunctions[0] : null;
        if (resolvedFunction is { IsLocal: true })
        {
            ValidateDirectCall(resolvedFunction, arguments, namedArguments, position);
            if (resolvedFunction.GenericParameterDecls?.Any(static p => p.DefaultType is not null) == true)
                return EmitInferredGenericCall(resolvedFunction, resolvedFunction.CSharpName, arguments,
                    namedArguments, position);
            var localCall = $"{resolvedFunction.CSharpName}({EmitCallArguments(arguments, namedArguments, position)})";
            return resolvedFunction.IsAsync && !ContainsYield(resolvedFunction.Body)
                ? $"global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTask({localCall})"
                : localCall;
        }

        if (_currentClassName is not null && _classes.TryGetValue(_currentClassName, out var currentClass) &&
            TryFindMember(currentClass, name, out var currentField, out var currentMethod, out var currentFieldOwner))
        {
            if (currentMethod is not null && currentMethod.IsStatic)
            {
                var staticMethods = CollectClassMethods(currentClass, name, true);
                if (staticMethods.Count > 1)
                {
                    return EmitMethodOverloadCall(name, position, staticMethods, arguments, namedArguments,
                        staticMethod => $"{_globalPrefix}{staticMethod.CSharpMethodName}");
                }

                return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                       $"{_globalPrefix}{currentMethod.CSharpMethodName}(" +
                       $"{EmitCallArguments(arguments, namedArguments, position)}))";
            }

            if (currentMethod is not null && !currentMethod.IsStatic)
            {
                return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                       $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.InvokeInstance(this, " +
                       $"{CSharpLiteralEncoder.String(name)}, {EmitPositionalArray(arguments)}, " +
                       $"{PositionExpression(position)}, {_managerExpression}, {EmitNamedArray(namedArguments)}, " +
                       $"{CallerClassNameExpression()}, {CallerClassChainExpression()}))";
            }

            if (currentField is not null)
            {
                var fieldAccess = currentField.IsStatic
                    ? StaticFieldReadExpression(currentFieldOwner, currentField)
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
            if (function.GenericParameterDecls?.Any(static p => p.DefaultType is not null) == true)
                return EmitInferredGenericCall(function, target, arguments, namedArguments, position);
            var directCall = $"{target}({EmitCallArguments(arguments, namedArguments, position)})";
            return function.IsAsync && !ContainsYield(function.Body)
                ? $"global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTask({directCall})"
                : directCall;
        }

        // 省略全部类型实参且均有默认类型：按默认特化构造，默认类型同样须满足 where 约束。
        if (arguments.Count == 0 && namedArguments is not { Count: > 0 } &&
            TryResolveNamedClass(new LangId(name, position: position), out var defaultClass, out var defaultSymbol) &&
            defaultClass is { IsClass: true, IsUnion: false } &&
            defaultClass.Node.Syntax.GenericParameters is { Count: > 0 } defaultParameters &&
            defaultParameters.All(static parameter => parameter.DefaultType is not null))
        {
            var factory = defaultSymbol is not null
                ? ProviderMember(defaultSymbol, "__new_" + defaultSymbol.Name)
                : $"{_globalPrefix}{defaultClass.FactoryName}";
            return EmitGenericConstructorCall(defaultClass, factory, arguments, [],
                Old8Lang.TypeSystem.GenericDefaultResolver.Fill(defaultParameters, [], position),
                position, skipRequiredValidation, null);
        }

        if (_imports.Functions.TryGetValue(name, out var importedFunction))
        {
            return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                   ProviderMember(importedFunction, "__fn_" + importedFunction.Name) + "(" +
                   $"{EmitCallArguments(arguments, namedArguments, position)}))";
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
