using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.LangParser;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Visitor;

public partial class CompilerVisitor
{
    private void EmitErrorObjectArray(IReadOnlyList<LangExpression> arguments)
    {
        ilGenerator.Emit(OpCodes.Ldc_I4, arguments.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < arguments.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            var argument = arguments[index];
            argument.Accept(this);
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }
    }

    private void EmitErrorNamedArguments(IReadOnlyList<NamedArgument> namedArguments,
        out IReadOnlyList<LangExpression> values)
    {
        var valueList = new List<LangExpression>(namedArguments.Count);
        for (var index = 0; index < namedArguments.Count; index++)
            valueList.Add(namedArguments[index].Value);
        values = valueList;

        ilGenerator.Emit(OpCodes.Ldc_I4, namedArguments.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        for (var index = 0; index < namedArguments.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Ldstr, namedArguments[index].Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }
    }

    private void EmitErrorConstructCall(string typeName, IReadOnlyList<LangExpression> positional,
        IReadOnlyList<NamedArgument> named, SourcePosition position)
    {
        ilGenerator.Emit(OpCodes.Ldstr, typeName);
        EmitErrorObjectArray(positional);
        EmitErrorNamedArguments(named, out var namedValues);
        EmitErrorObjectArray(namedValues);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.ConstructFromArgs),
                [typeof(string), typeof(object[]), typeof(string[]), typeof(object[]), typeof(int),
                    typeof(int), typeof(string)])!);
    }

    private void EmitErrorStaticCall(string owner, string method, IReadOnlyList<LangExpression> positional,
        IReadOnlyList<NamedArgument> named, SourcePosition position)
    {
        ilGenerator.Emit(OpCodes.Ldstr, owner);
        ilGenerator.Emit(OpCodes.Ldstr, method);
        EmitErrorObjectArray(positional);
        EmitErrorNamedArguments(named, out var namedValues);
        EmitErrorObjectArray(namedValues);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.InvokeStaticFromArgs),
                [typeof(string), typeof(string), typeof(object[]), typeof(string[]), typeof(object[]),
                    typeof(int), typeof(int), typeof(string)])!);
    }

    private static bool TryGetErrorStaticCall(LangExpression? originalRight, LangExpression? normalizedRight,
        out string method, out IReadOnlyList<LangExpression> positional,
        out IReadOnlyList<NamedArgument> named, out SourcePosition position)
    {
        if (normalizedRight is Instance instance)
        {
            method = instance.Id.IdName;
            positional = instance.Ids;
            named = instance.NamedArgs;
            position = instance.Position;
            return true;
        }

        if (normalizedRight is FunctionCallExpression functionCall &&
            functionCall.FunctionExpression is LangId methodId)
        {
            method = methodId.IdName;
            positional = functionCall.Arguments;
            named = functionCall.NamedArguments;
            position = functionCall.Position;
            return true;
        }

        if (originalRight is FunctionCallExpression originalCall &&
            originalCall.FunctionExpression is LangId originalMethodId)
        {
            method = originalMethodId.IdName;
            positional = originalCall.Arguments;
            named = originalCall.NamedArguments;
            position = originalCall.Position;
            return true;
        }

        method = string.Empty;
        positional = [];
        named = [];
        position = default;
        return false;
    }

    private bool TryEmitErrorStaticCall(Operation operation, LangExpression? normalizedRight,
        out Type resultType)
    {
        resultType = typeof(object);
        if (operation.Opera is not (LangTokenType.Dot or LangTokenType.QuestionDot) ||
            operation.Left is not LangId ownerId ||
            !LangErrorStaticApi.IsStaticOwner(ownerId.IdName) ||
            LangErrorBridge.IsUserShadowed(local, ownerId.IdName))
            return false;

        if (!TryGetErrorStaticCall(operation.Right, normalizedRight, out var method,
                out var positional, out var named, out var position))
            return false;

        EmitErrorStaticCall(ownerId.IdName, method, positional, named,
            position.Line > 0 ? position : operation.Position);
        return true;
    }

    private void EmitCatchTypeMatch(LocalBuilder exceptionLocal, string exceptionType, Label nextCatchLabel)
    {
        ilGenerator.Emit(OpCodes.Ldloc, exceptionLocal);
        ilGenerator.Emit(OpCodes.Ldstr, exceptionType);
        if (local.ClassVar.TryGetValue(exceptionType, out var expectedType))
        {
            ilGenerator.Emit(OpCodes.Ldtoken, expectedType);
            ilGenerator.Emit(OpCodes.Call,
                typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Ldnull);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(ExceptionHelper).GetMethod(nameof(ExceptionHelper.IsMatchWithType))!);
        ilGenerator.Emit(OpCodes.Brfalse, nextCatchLabel);
    }

    private void EmitCatchClauseTypeMatch(LocalBuilder exceptionLocal, CatchClause clause, Label nextCatchLabel)
    {
        if (clause.Types.Count == 0)
            return;

        if (clause.Types.Any(type =>
                string.IsNullOrEmpty(type.Name) || type.Name == "Exception" || type.Name == "Old8Exception"))
            return;

        if (clause.Types.Count == 1)
        {
            EmitCatchTypeMatch(exceptionLocal, clause.Types[0].Name, nextCatchLabel);
            return;
        }

        var matchedLabel = ilGenerator.DefineLabel();
        foreach (var catchType in clause.Types)
        {
            ilGenerator.Emit(OpCodes.Ldloc, exceptionLocal);
            ilGenerator.Emit(OpCodes.Ldstr, catchType.Name);
            if (local.ClassVar.TryGetValue(catchType.Name, out var expectedType))
            {
                ilGenerator.Emit(OpCodes.Ldtoken, expectedType);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldnull);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(ExceptionHelper).GetMethod(nameof(ExceptionHelper.IsMatchWithType))!);
            ilGenerator.Emit(OpCodes.Brtrue, matchedLabel);
        }

        ilGenerator.Emit(OpCodes.Br, nextCatchLabel);
        ilGenerator.MarkLabel(matchedLabel);
    }

    internal static void EmitGlobalHandlerCleanup(ILGenerator generator)
    {
        generator.Emit(OpCodes.Call,
            typeof(LangErrorRuntime).GetMethod(nameof(LangErrorRuntime.ClearHandlers))!);
    }

    private void EmitSaveHandlerDepth(ILGenerator generator, LocalBuilder depthLocal)
    {
        generator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.GetHandlerDepth))!);
        generator.Emit(OpCodes.Stloc, depthLocal);
    }

    private void EmitPrepareCatchEntry(ILGenerator generator, LocalBuilder exceptionLocal,
        LocalBuilder captureLocal, LocalBuilder boundLocal, LocalBuilder depthLocal,
        SourcePosition position)
    {
        var notInternalSignal = generator.DefineLabel();
        generator.Emit(OpCodes.Ldloc, exceptionLocal);
        generator.Emit(OpCodes.Call,
            typeof(LangErrorRuntime).GetMethod(nameof(LangErrorRuntime.IsInternalControlSignal),
                [typeof(Exception)])!);
        generator.Emit(OpCodes.Brfalse, notInternalSignal);
        generator.Emit(OpCodes.Rethrow);
        generator.MarkLabel(notInternalSignal);

        generator.Emit(OpCodes.Ldloc, depthLocal);
        generator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.TrimHandlers))!);

        generator.Emit(OpCodes.Ldloc, exceptionLocal);
        generator.Emit(OpCodes.Ldc_I4, position.Line);
        generator.Emit(OpCodes.Ldc_I4, position.Column);
        generator.Emit(OpCodes.Ldstr, position.FileName ?? string.Empty);
        generator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CaptureExceptionForHandler),
                [typeof(Exception), typeof(int), typeof(int), typeof(string)])!);
        generator.Emit(OpCodes.Stloc, captureLocal);

        generator.Emit(OpCodes.Ldloc, exceptionLocal);
        generator.Emit(OpCodes.Call,
            typeof(ExceptionWrapper).GetMethod(nameof(ExceptionWrapper.Bind))!);
        generator.Emit(OpCodes.Stloc, boundLocal);
    }

    private void EmitPushHandlerState(ILGenerator generator, LocalBuilder boundLocal,
        LocalBuilder captureLocal, LocalBuilder depthLocal)
    {
        generator.Emit(OpCodes.Ldloc, boundLocal);
        generator.Emit(OpCodes.Ldloc, captureLocal);
        generator.Emit(OpCodes.Ldloc, depthLocal);
        generator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.PushHandler))!);
    }

    private void EmitPopHandlerState(ILGenerator generator)
    {
        generator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.PopHandler))!);
    }

    private void EmitBusinessBindInstance(LocalBuilder instanceLocal)
    {
        ilGenerator.Emit(OpCodes.Ldloc, instanceLocal);
        ilGenerator.Emit(OpCodes.Call,
            typeof(BusinessErrorRuntime).GetMethod(nameof(BusinessErrorRuntime.BindBusinessInstance))!);
    }

    private void EmitBusinessEnsureInitialized(LocalBuilder instanceLocal, SourcePosition position)
    {
        ilGenerator.Emit(OpCodes.Ldloc, instanceLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(BusinessErrorRuntime).GetMethod(nameof(BusinessErrorRuntime.EnsureInitializedAt))!);
    }

    private void EmitBusinessDefaultInitialization(LocalBuilder instanceLocal,
        IReadOnlyList<LangExpression> positional, IReadOnlyList<NamedArgument> named,
        SourcePosition position)
    {
        ilGenerator.Emit(OpCodes.Ldloc, instanceLocal);
        EmitErrorObjectArray(positional);
        EmitErrorNamedArguments(named, out var namedValues);
        EmitErrorObjectArray(namedValues);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(BusinessErrorRuntime).GetMethod(
                nameof(BusinessErrorRuntime.InitializeDefaultBusiness))!);
    }

    private void EmitBusinessNamedConstruction(Instance node, Type classType)
    {
        var namedArgs = node.NamedArgs ?? new List<NamedArgument>();
        var totalArgs = node.Ids.Count + namedArgs.Count;

        var ctor = classType.GetConstructor(Type.EmptyTypes)
                   ?? throw new CompilerException($"类 '{node.Id.IdName}' 缺少无参数构造函数", node.Position);
        ilGenerator.Emit(OpCodes.Newobj, ctor);
        var localA = ilGenerator.DeclareLocal(classType);
        ilGenerator.Emit(OpCodes.Stloc, localA);
        EmitBusinessBindInstance(localA);

        List<MethodInfo> candidates;
        try
        {
            candidates = [.. classType
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(method => method.Name == "init")];
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            candidates = [];
        }

        var init = candidates.FirstOrDefault(method =>
            {
                var ps = method.GetParameters();
                return ps.Length >= totalArgs &&
                       namedArgs.All(na => ps.Any(p => p.Name == na.Name)) &&
                       (ps.Length == totalArgs ||
                        local.TryGetClassMethodDefaults(classType, "init", ps.Length, out _));
            })
            ?? candidates.FirstOrDefault(method => method.GetParameters().Length == totalArgs);

        if (init is null)
        {
            if (candidates.Count > 0)
            {
                var sample = candidates[0].GetParameters();
                foreach (var namedArg in namedArgs)
                {
                    if (namedArgs.Count(na => na.Name == namedArg.Name) > 1)
                        throw new ArgumentError(namedArg.Position, $"命名参数 '{namedArg.Name}' 重复指定");
                    if (!sample.Any(parameter => parameter.Name == namedArg.Name))
                        throw new ArgumentError(namedArg.Position,
                            $"函数 'init' 没有名为 '{namedArg.Name}' 的参数");
                }

                throw new ArgumentError(node.Position,
                    $"函数 'init' 的实参数量不匹配：期望 {sample.Length} 个，实际 {totalArgs} 个");
            }

            EmitBusinessDefaultInitialization(localA, node.Ids, namedArgs, node.Position);
        }
        else
        {
            var parameters = init.GetParameters();
            var reordered = new LangExpression?[parameters.Length];
            for (var i = 0; i < node.Ids.Count && i < reordered.Length; i++)
                reordered[i] = node.Ids[i];

            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var namedArg in namedArgs)
            {
                if (!seenNames.Add(namedArg.Name))
                    throw new ArgumentError(namedArg.Position, $"命名参数 '{namedArg.Name}' 重复指定");
                var index = Array.FindIndex(parameters, p => p.Name == namedArg.Name);
                if (index < 0)
                    throw new ArgumentError(namedArg.Position,
                        $"函数 'init' 没有名为 '{namedArg.Name}' 的参数");
                if (reordered[index] is not null)
                    throw new ArgumentError(namedArg.Position,
                        $"参数 '{namedArg.Name}' 已经通过位置参数提供，不能重复指定");
                reordered[index] = namedArg.Value;
            }

            local.TryGetClassMethodDefaults(classType, "init", parameters.Length, out var defaults);
            for (var i = 0; i < parameters.Length; i++)
            {
                reordered[i] ??= defaults is not null && i < defaults.Length ? defaults[i] : null;
                if (reordered[i] is null)
                    throw new ArgumentError(node.Position,
                        $"函数 'init' 的必需参数 '{parameters[i].Name ?? $"参数{i}"}' (第{i + 1}个参数) 未提供值");
            }

            ilGenerator.Emit(OpCodes.Ldloc, localA);
            for (var i = 0; i < reordered.Length; i++)
            {
                var argument = reordered[i]!;
                argument.Accept(this);
                var argumentType = argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                IlTypeCoercion.Emit(ilGenerator, argumentType, parameters[i].ParameterType);
            }

            ilGenerator.Emit(OpCodes.Callvirt, init);
            if (init.ReturnType != typeof(void))
                ilGenerator.Emit(OpCodes.Pop);
            EmitBusinessEnsureInitialized(localA, node.Position);
        }

        ilGenerator.Emit(OpCodes.Ldloc, localA);
    }
}
