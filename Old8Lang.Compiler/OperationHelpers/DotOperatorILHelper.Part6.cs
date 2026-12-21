using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime;
using System.Collections;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.LangParser;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;
static partial class DotOperatorILHelper
{
    internal static bool TryEmitSpreadConstructorCall(Type classType, Instance node,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        var candidates = CollectSpreadMethodCandidates("init", classType, local, false);
        if (candidates.Count == 0)
            return false;

        var ctor = classType.GetConstructor(Type.EmptyTypes);
        if (ctor is null)
            return false;

        ilGenerator.Emit(OpCodes.Newobj, ctor);
        var receiverLocal = ilGenerator.DeclareLocal(classType);
        ilGenerator.Emit(OpCodes.Stloc, receiverLocal);

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(Old8Lang.Execution.CallSpreadRuntime)
            .GetMethod(nameof(Old8Lang.Execution.CallSpreadRuntime.AddArgument))!;
        foreach (var argument in node.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                CompilerVisitor.EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                CompilerVisitor.EmitBoxedArgument(argument, ilGenerator, local);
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
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, namedArgs[i].Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            CompilerVisitor.EmitBoxedArgument(namedArgs[i].Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet([.. candidates]);
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        if (classType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, classType);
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
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.InvokeInitGuarded))!);
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        ilGenerator.Emit(OpCodes.Call,
            typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                nameof(Old8Lang.Execution.ObjectInitializerRuntime.ValidateRequired))!);
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        return true;
    }

    private static List<IlSpreadCallRuntime.Candidate> CollectSpreadMethodCandidates(
        string methodName, Type? leftType, LocalManager local, bool isStaticCall)
    {
        var candidates = new List<IlSpreadCallRuntime.Candidate>();

        if (leftType is TypeBuilder buildingType)
        {
            Type? current = buildingType;
            while (current is TypeBuilder currentBuilder)
            {
                if (local.BuildingClassMethods.TryGetValue(currentBuilder, out var pendingMethods))
                {
                    foreach (var pending in pendingMethods)
                    {
                        if (pending.Name != methodName || pending.IsStatic != isStaticCall)
                            continue;
                        AddPendingCandidate(candidates, pending, currentBuilder, local);
                    }
                }
                current = currentBuilder.BaseType;
            }

            if (current is not null && current != typeof(object))
                AddCompletedMethodCandidates(candidates, current, methodName, local, isStaticCall);
            return candidates;
        }

        if (leftType is not null && leftType != typeof(object))
            AddCompletedMethodCandidates(candidates, leftType, methodName, local, isStaticCall);
        return candidates;
    }

    private static void AddPendingCandidate(List<IlSpreadCallRuntime.Candidate> candidates, PendingClassMethod pending,
        TypeBuilder declaringType, LocalManager local)
    {
        var paramCount = pending.ParameterTypes.Length;
        var hasDefault = new bool[paramCount];
        var defaults = new object?[paramCount];
        if (local.TryGetClassMethodDefaults(declaringType, pending.Name, paramCount, out var defaultExpressions))
        {
            for (var i = 0; i < paramCount; i++)
            {
                var expression = defaultExpressions[i];
                if (expression is null)
                    continue;
                if (!CompilerVisitor.TryEvaluateSpreadDefault(expression, out var value))
                    throw new InvalidOperationError(
                        new SourcePosition(), $"IL 模式实参展开暂不支持非常量默认参数 '{pending.ParameterNames[i]}'");
                hasDefault[i] = true;
                defaults[i] = value;
            }
        }

        candidates.Add(new IlSpreadCallRuntime.Candidate(
            pending.Name, pending.ParameterTypes, pending.ParameterNames, hasDefault, defaults,
            FindParamsIndex(pending.ParameterTypes), pending.IsStatic, null, declaringType, pending.ReturnType));
    }

    private static void AddCompletedMethodCandidates(List<IlSpreadCallRuntime.Candidate> candidates, Type type,
        string methodName, LocalManager local, bool isStaticCall)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        foreach (var method in type.GetMethods(flags))
        {
            if (method.Name != methodName || method.IsStatic != isStaticCall)
                continue;
            var parameters = method.GetParameters();
            if (parameters.Any(parameter => parameter.ParameterType.IsByRef))
                continue;

            var parameterTypes = parameters.Select(parameter => parameter.ParameterType).ToArray();
            var parameterNames = parameters.Select((parameter, index) =>
                string.IsNullOrEmpty(parameter.Name) ? $"arg{index}" : parameter.Name!).ToArray();
            var hasDefault = new bool[parameters.Length];
            var defaults = new object?[parameters.Length];
            if (local.TryGetClassMethodDefaults(type, methodName, parameters.Length, out var defaultExpressions))
            {
                for (var i = 0; i < parameters.Length; i++)
                {
                    var expression = defaultExpressions[i];
                    if (expression is null)
                        continue;
                    if (!CompilerVisitor.TryEvaluateSpreadDefault(expression, out var value))
                        throw new InvalidOperationError(
                            new SourcePosition(), $"IL 模式实参展开暂不支持非常量默认参数 '{parameterNames[i]}'");
                    hasDefault[i] = true;
                    defaults[i] = value;
                }
            }

            candidates.Add(new IlSpreadCallRuntime.Candidate(
                methodName, parameterTypes, parameterNames, hasDefault, defaults,
                FindParamsIndex(parameterTypes), method.IsStatic, method, type, method.ReturnType));
        }
    }

    private static int FindParamsIndex(Type[] parameterTypes)
    {
        for (var i = 0; i < parameterTypes.Length; i++)
        {
            if (parameterTypes[i].GetCustomAttribute<ParamArrayAttribute>() is not null)
                return i;
        }
        return -1;
    }
}
 
