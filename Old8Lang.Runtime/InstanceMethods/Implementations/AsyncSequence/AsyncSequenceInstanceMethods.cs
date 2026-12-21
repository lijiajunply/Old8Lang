using System.Reflection.Emit;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.InstanceMethods.Implementations.AsyncSequence;

/// <summary>异步序列实例方法的公共基类与 IL 发射辅助。</summary>
public abstract class AsyncSequenceInstanceMethodBase : BaseInstanceMethod, IIlNativeValueInstanceMethod,
    IIlNamedArgumentSourceOrderInstanceMethod
{
    protected readonly AsyncSequenceOperationDescriptor Descriptor;
    private readonly Type _targetType;

    protected AsyncSequenceInstanceMethodBase(AsyncSequenceOperationDescriptor descriptor, Type targetType)
    {
        Descriptor = descriptor;
        _targetType = targetType;
    }

    public override string[] Names => [Descriptor.Name];
    public override Type TargetType => _targetType;
    public override string[]? ParameterNames => Descriptor.ParameterNames;
    public override int MinParameterCount => Descriptor.MinParameterCount;
    public override int MaxParameterCount => Descriptor.MaxParameterCount;
    public override string? Documentation => Descriptor.Documentation;
    public override Type? DeclaredReturnType => Descriptor.Name switch
    {
        "AsAsync" or "ParallelMap" or "Buffer" or "WithCancellation" => typeof(NativeAsyncSequenceValue),
        "ToListAsync" or "ForEachAsync" => typeof(Task<object?>),
        _ => typeof(NativeAsyncSequenceValue)
    };

    protected static void EmitRawValue(LangExpression expression, ILGenerator ilGenerator, LocalManager local)
    {
        expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var expressionType = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (expressionType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, expressionType);
        }
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        DeclaredReturnType ?? typeof(object);

    protected virtual System.Reflection.MethodInfo NamedSourceOrderInvoker =>
        typeof(AsyncSequenceInstanceRuntime).GetMethod(nameof(AsyncSequenceInstanceRuntime.InvokeNamedSourceOrder))!;

    public void GenerateIlWithNamedArguments(
        LangExpression receiver,
        Instance invocation,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        var argumentCount = invocation.Ids.Count + invocation.NamedArgs.Count;
        var receiverLocal = ilGenerator.DeclareLocal(typeof(object));
        EmitRawValue(receiver, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Stloc, receiverLocal);

        var valuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, argumentCount);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, valuesLocal);

        var index = 0;
        foreach (var argument in invocation.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, valuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, index++);
            EmitRawValue(argument, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        foreach (var namedArgument in invocation.NamedArgs)
        {
            ilGenerator.Emit(OpCodes.Ldloc, valuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, index++);
            EmitRawValue(namedArgument.Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var namesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, invocation.NamedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namesLocal);
        for (var i = 0; i < invocation.NamedArgs.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, namesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, invocation.NamedArgs[i].Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        ilGenerator.Emit(OpCodes.Ldstr, Descriptor.Name);
        ilGenerator.Emit(OpCodes.Ldc_I4, invocation.Ids.Count);
        ilGenerator.Emit(OpCodes.Ldloc, valuesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namesLocal);
        ilGenerator.Emit(OpCodes.Call, NamedSourceOrderInvoker);

        var returnType = DeclaredReturnType ?? typeof(object);
        if (returnType == typeof(object))
        {
            return;
        }

        if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }
    }
}

/// <summary>AsAsync：将允许的同步/异步来源转换为异步序列；在异步序列上幂等。</summary>
public sealed class AsAsyncInstanceMethod(AsyncSequenceOperationDescriptor descriptor, Type targetType)
    : AsyncSequenceInstanceMethodBase(descriptor, targetType)
{
    protected override LangValueType ExecuteInternal(
        LangValueType instance,
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        if (instance is AsyncSequenceLangValue asyncSequence) return asyncSequence;
        return new AsyncSequenceLangValue(
            token => AsyncSequenceLanguageRuntime.EnumerateSourceAsync(instance, manager, token),
            position);
    }

    protected override void GenerateIlInternal(
        LangExpression instance,
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawValue(instance, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call,
            typeof(AsyncSequenceInstanceRuntime).GetMethod(nameof(AsyncSequenceInstanceRuntime.AsAsync))!);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is NativeAsyncSequenceValue asyncSequence) return asyncSequence;
        return AsyncSequenceInstanceRuntime.AsAsyncVm(instance);
    }
}

/// <summary>ParallelMap/Buffer/WithCancellation/ToListAsync/ForEachAsync 的异步序列实例方法。</summary>
public sealed class AsyncSequenceOperationInstanceMethod(AsyncSequenceOperationDescriptor descriptor, Type targetType)
    : AsyncSequenceInstanceMethodBase(descriptor, targetType)
{
    protected override LangValueType ExecuteInternal(
        LangValueType instance,
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        switch (Descriptor.Name)
        {
            case "ParallelMap":
            {
                var callback = AsyncSequenceLanguageRuntime.RequireAsyncFunction(values[0], position, "ParallelMap");
                var concurrency = AsyncSequenceLanguageRuntime.RequirePositiveCount(values[1], position, "concurrency");
                var capacity = AsyncSequenceLanguageRuntime.RequirePositiveCount(values[2], position, "capacity");
                var ordered = AsyncSequenceLanguageRuntime.RequireBool(values[3], position, "ordered");
                var invoke = AsyncSequenceLanguageRuntime.InterpreterCallback(callback, manager, position, "ParallelMap");
                return new AsyncSequenceLangValue(
                    token => AsyncSequenceRuntime.ParallelMap(
                        inner => AsyncSequenceLanguageRuntime.EnumerateSourceAsync(instance, manager, inner),
                        invoke,
                        concurrency,
                        capacity,
                        ordered)(token),
                    position);
            }
            case "Buffer":
            {
                var capacity = AsyncSequenceLanguageRuntime.RequirePositiveCount(values[0], position, "capacity");
                return new AsyncSequenceLangValue(
                    token => AsyncSequenceRuntime.Buffer(
                        inner => AsyncSequenceLanguageRuntime.EnumerateSourceAsync(instance, manager, inner),
                        capacity)(token),
                    position);
            }
            case "WithCancellation":
            {
                var externalToken = AsyncSequenceLanguageRuntime.ToCancellationToken(values[0], position);
                return new AsyncSequenceLangValue(
                    token => AsyncSequenceRuntime.WithCancellation(
                        inner => AsyncSequenceLanguageRuntime.EnumerateSourceAsync(instance, manager, inner),
                        externalToken)(token),
                    position);
            }
            case "ToListAsync":
            {
                var task = AsyncSequenceRuntime.ToListAsync(
                    token => AsyncSequenceLanguageRuntime.EnumerateSourceAsync(instance, manager, token));
                return new TaskLangValue(
                    AsyncSequenceLanguageRuntime.ToListLangTask(task, position), default, position);
            }
            case "ForEachAsync":
            {
                var action = AsyncSequenceLanguageRuntime.RequireAsyncFunction(values[0], position, "ForEachAsync");
                var task = AsyncSequenceRuntime.ForEachAsync(
                    token => AsyncSequenceLanguageRuntime.EnumerateSourceAsync(instance, manager, token),
                    AsyncSequenceLanguageRuntime.InterpreterCallback(action, manager, position, "ForEachAsync"));
                return new TaskLangValue(
                    AsyncSequenceLanguageRuntime.ToVoidLangTask(task), default, position);
            }
            default:
                throw new InvalidOperationException($"未知的异步序列操作: {Descriptor.Name}");
        }
    }

    protected override void GenerateIlInternal(
        LangExpression instance,
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawValue(instance, ilGenerator, local);
        foreach (var parameter in parameters)
        {
            EmitRawValue(parameter, ilGenerator, local);
        }

        var methodName = Descriptor.Name switch
        {
            "ParallelMap" => nameof(AsyncSequenceInstanceRuntime.ParallelMap),
            "Buffer" => nameof(AsyncSequenceInstanceRuntime.Buffer),
            "WithCancellation" => nameof(AsyncSequenceInstanceRuntime.WithCancellation),
            "ToListAsync" => nameof(AsyncSequenceInstanceRuntime.ToListAsync),
            "ForEachAsync" => nameof(AsyncSequenceInstanceRuntime.ForEachAsync),
            _ => throw new InvalidOperationException($"未知的异步序列操作: {Descriptor.Name}")
        };
        ilGenerator.Emit(OpCodes.Call,
            typeof(AsyncSequenceInstanceRuntime).GetMethod(methodName)!);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        return Descriptor.Name switch
        {
            "ParallelMap" => AsyncSequenceInstanceRuntime.ParallelMapVm(
                instance, arguments[0], arguments[1], arguments[2], arguments[3]),
            "Buffer" => AsyncSequenceInstanceRuntime.BufferVm(instance, arguments[0]),
            "WithCancellation" => AsyncSequenceInstanceRuntime.WithCancellationVm(instance, arguments[0]),
            "ToListAsync" => AsyncSequenceInstanceRuntime.ToListAsyncVm(instance),
            "ForEachAsync" => AsyncSequenceInstanceRuntime.ForEachAsyncVm(instance, arguments[0]),
            _ => throw new InvalidOperationException($"未知的异步序列操作: {Descriptor.Name}")
        };
    }
}
