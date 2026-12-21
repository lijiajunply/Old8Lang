using System.Collections;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;
partial class CompilerVisitor
{
    private static Type InferGenericSpreadArgumentType(LangExpression argument, LocalManager local)
    {
        if (argument is SpreadElementExpression spread)
        {
            argument = spread.Expression;
            IReadOnlyList<LangExpression>? elements = argument switch
            {
                ArrayLiteralExpression array => array.Elements,
                ListLiteralExpression list => list.Elements,
                ArrayLangValue array => array.Values,
                ListLangValue list => list.Value,
                _ => null
            };
            if (elements is { Count: > 0 })
            {
                Type? common = null;
                foreach (var element in elements)
                {
                    var elementType = element.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (common is null)
                        common = elementType;
                    else
                    {
                        common = TypeUnifier.FindCommonType(common, elementType);
                        if (common == typeof(object))
                            break;
                    }
                }
                return common ?? typeof(object);
            }

            var collectionType = argument.Accept(new TypeInferenceVisitor(local));
            if (collectionType is { IsArray: true })
                return collectionType.GetElementType() ?? typeof(object);
            return typeof(object);
        }

        return argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
    }

    private void EmitGenericSpreadCall(IReadOnlyList<LangExpression> arguments, IReadOnlyList<NamedArgument>? namedArgs,
        SourcePosition position, string funcName, Dictionary<string, Type> typeMapping)
    {
        var genericFunc = local.GenericFunctions[funcName];
        var specializedMethod = GenericMethodSpecializer.CreateSpecialization(genericFunc, typeMapping, local);
        var parameterIds = genericFunc.Ids ?? [];
        var methodParameters = specializedMethod.GetParameters();
        if (methodParameters.Length != parameterIds.Count)
        {
            throw new InvalidOperationError(position,
                $"泛型函数 '{funcName}' 特化后的形参与声明不一致");
        }

        var parameterTypes = methodParameters.Select(parameter => parameter.ParameterType).ToArray();
        var parameterNames = parameterIds.Select(parameter => parameter.IdName).ToArray();
        var paramsIndex = parameterIds.FindIndex(parameter => parameter.IsParams);
        var hasDefault = new bool[parameterIds.Count];
        var defaults = new object?[parameterIds.Count];
        for (var i = 0; i < parameterIds.Count; i++)
        {
            if (parameterIds[i].IsParams)
                continue;
            if (parameterIds[i].DefaultValue is null)
                continue;
            if (!TryEvaluateSpreadDefault(parameterIds[i].DefaultValue!, out var value))
            {
                throw new InvalidOperationError(parameterIds[i].Position,
                    $"IL 模式实参展开暂不支持非常量默认参数 '{parameterIds[i].IdName}'");
            }
            hasDefault[i] = true;
            defaults[i] = value;
        }

        var candidate = new IlSpreadCallRuntime.Candidate(
            funcName, specializedMethod, parameterTypes, parameterNames, hasDefault, defaults, paramsIndex);

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(CallSpreadRuntime).GetMethod(nameof(CallSpreadRuntime.AddArgument))!;
        foreach (var argument in arguments)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var named = namedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, named.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);

        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, named.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);

        for (var i = 0; i < named.Count; i++)
        {
            var namedArg = named[i];
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, namedArg.Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);

            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            EmitBoxedArgument(namedArg.Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet([candidate]);
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.Invoke))!);

        var returnType = specializedMethod.ReturnType;
        if (returnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
            EmitVoidValueInstance(ilGenerator);
        }
        else if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else if (returnType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }
    }

    private static List<IlSpreadCallRuntime.Candidate> BuildSpreadCandidates(string name, LocalManager local)
    {
        var candidates = new List<IlSpreadCallRuntime.Candidate>();
        foreach (var (key, parameters) in local.FuncParameters)
        {
            if (key != name && !key.StartsWith($"{name}$", StringComparison.Ordinal))
                continue;
            if (!local.DelegateVar.TryGetValue(key, out var method))
                continue;

            var methodParameters = method.GetParameters();
            if (methodParameters.Length != parameters.Count)
                continue;

            var parameterTypes = methodParameters.Select(parameter => parameter.ParameterType).ToArray();
            var parameterNames = parameters.Select(parameter => parameter.IdName).ToArray();
            var paramsIndex = parameters.FindIndex(parameter => parameter.IsParams);
            var hasDefault = new bool[parameters.Count];
            var defaults = new object?[parameters.Count];

            for (var i = 0; i < parameters.Count; i++)
            {
                if (parameters[i].IsParams)
                    continue;
                if (parameters[i].DefaultValue is null)
                    continue;
                if (!TryEvaluateSpreadDefault(parameters[i].DefaultValue!, out var value))
                {
                    throw new InvalidOperationError(parameters[i].Position,
                        $"IL 模式实参展开暂不支持非常量默认参数 '{parameters[i].IdName}'");
                }
                hasDefault[i] = true;
                defaults[i] = value;
            }

            candidates.Add(new IlSpreadCallRuntime.Candidate(
                name, method, parameterTypes, parameterNames, hasDefault, defaults, paramsIndex));
        }

        return candidates;
    }

    internal static bool TryEvaluateSpreadDefault(LangExpression expression, out object? value)
    {
        switch (expression)
        {
            case IntLangValue intValue:
                value = intValue.Value;
                return true;
            case DoubleLangValue doubleValue:
                value = doubleValue.Value;
                return true;
            case StringLangValue stringValue:
                value = stringValue.Value;
                return true;
            case BoolLangValue boolValue:
                value = boolValue.Value;
                return true;
            case NullLangValue:
                value = null;
                return true;
            case CharLangValue charValue:
                value = charValue.Value;
                return true;
            case Old8Lang.Syntax.ILiteralSyntax literal:
                value = literal.LiteralValue;
                return true;
            default:
                value = null;
                return false;
        }
    }

    private void EmitSpreadFunctionCall(Instance node, List<IlSpreadCallRuntime.Candidate> candidates,
        ILGenerator ilGenerator, LocalManager local)
    {
        var position = node.Position;

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(CallSpreadRuntime).GetMethod(nameof(CallSpreadRuntime.AddArgument))!;
        foreach (var argument in node.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var namedArgs = node.NamedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);

        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);

        for (var i = 0; i < namedArgs.Count; i++)
        {
            var named = namedArgs[i];
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, named.Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);

            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            EmitBoxedArgument(named.Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet([.. candidates]);
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.Invoke))!);

        var returnTypes = candidates.Select(candidate => candidate.ReturnType).Distinct().ToArray();
        var returnType = returnTypes.Length == 1 ? returnTypes[0] : typeof(object);
        if (returnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
            EmitVoidValueInstance(ilGenerator);
        }
        else if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else if (returnType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }
    }

    internal static void EmitVoidValueIfMethodReturnsVoid(ILGenerator ilGenerator, MethodInfo method)
    {
        if (method.ReturnType == typeof(void))
        {
            EmitVoidValueInstance(ilGenerator);
        }
    }

    internal static void EmitVoidValueInstance(ILGenerator ilGenerator)
    {
        ilGenerator.Emit(OpCodes.Ldsfld,
            typeof(VoidLangValue).GetField(nameof(VoidLangValue.Instance))!);
    }

    internal static void EmitBoxedArgument(LangExpression argument, ILGenerator ilGenerator, LocalManager local)
    {
        argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argumentType = argument.Accept(new TypeInferenceVisitor(local));
        if (argumentType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argumentType);
        }
    }

    private static Type EmitInvokeFunctionValueCallTyped(
        ILGenerator ilGenerator,
        LocalManager local,
        Instance node)
    {
        EmitInvokeFunctionValueCall(ilGenerator, local, node.Ids);
        if (!new TypeInferenceVisitor(local).TryGetDeclaredFunctionReturnType(node, out var returnType) ||
            returnType == typeof(object) ||
            returnType == typeof(void) ||
            returnType == typeof(VoidLangValue))
        {
            return typeof(object);
        }

        if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }

        return returnType;
    }

    private static void EmitInvokeFunctionValueCall(ILGenerator ilGenerator, LocalManager local, List<LangExpression> args)
    {
        switch (args.Count)
        {
            case 0:
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue0))!);
                return;
            case 1:
                EmitBoxedArgument(args[0], ilGenerator, local);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue1))!);
                return;
            case 2:
                EmitBoxedArgument(args[0], ilGenerator, local);
                EmitBoxedArgument(args[1], ilGenerator, local);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue2))!);
                return;
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, args.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < args.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            EmitBoxedArgument(args[index], ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue))!);
    }

    public object? VisitLangListItem(LangListItem node)
    {
        if (node.IsSafe)
        {
            EmitSafeListItem(node);
            return null;
        }

        EmitLangListItemCore(node);
        return null;
    }
}
 
