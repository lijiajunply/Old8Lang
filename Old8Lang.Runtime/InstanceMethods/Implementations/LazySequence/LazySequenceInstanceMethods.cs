using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.InstanceMethods.Implementations.LazySequence;

/// <summary>惰性序列实例方法的公共基类与 IL 发射辅助。</summary>
public abstract class LazySequenceInstanceMethodBase : BaseInstanceMethod, IIlNativeValueInstanceMethod,
    IIlNamedArgumentSourceOrderInstanceMethod
{
    protected readonly LazySequenceOperationDescriptor Descriptor;
    private readonly Type _targetType;

    protected LazySequenceInstanceMethodBase(LazySequenceOperationDescriptor descriptor, Type targetType)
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
        "Where" or "Select" or "SelectMany" or "Take" or "Skip" => typeof(NativeLazySequenceValue),
        "ToList" => typeof(List<object?>),
        "Any" => typeof(bool),
        "Fold" => typeof(object),
        "ForEach" => typeof(VoidLangValue),
        _ => typeof(NativeLazySequenceValue)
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
        typeof(LazySequenceInstanceRuntime).GetMethod(nameof(LazySequenceInstanceRuntime.InvokeNamedSourceOrder))!;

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

/// <summary>AsLazy：将允许的同步来源转换为惰性序列；在惰性序列上幂等。</summary>
public sealed class AsLazyInstanceMethod(LazySequenceOperationDescriptor descriptor, Type targetType)
    : LazySequenceInstanceMethodBase(descriptor, targetType)
{
    protected override LangValueType ExecuteInternal(
        LangValueType instance,
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        if (instance is LazySequenceLangValue lazy) return lazy;
        return new LazySequenceLangValue(
            () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager),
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
            typeof(LazySequenceInstanceRuntime).GetMethod(nameof(LazySequenceInstanceRuntime.AsLazy))!);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is NativeLazySequenceValue lazy) return lazy;
        return LazySequenceInstanceRuntime.AsLazyVm(instance);
    }
}

/// <summary>Where/Select/SelectMany/Take/Skip/ToList/Any/Fold/ForEach 的惰性序列实例方法。</summary>
public sealed class LazySequenceOperationInstanceMethod(LazySequenceOperationDescriptor descriptor, Type targetType)
    : LazySequenceInstanceMethodBase(descriptor, targetType)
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
            case "Where":
            {
                var predicate = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "Where");
                return new LazySequenceLangValue(
                    () => LazySequenceOperations.Filter(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager),
                        item => LazySequenceLanguageRuntime.RequireBool(
                            predicate.Run(manager, [item]), position, "Where")),
                    position);
            }
            case "Select":
            {
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "Select");
                return new LazySequenceLangValue(
                    () => LazySequenceOperations.Project(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager),
                        item => selector.Run(manager, [item])),
                    position);
            }
            case "SelectMany":
            {
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "SelectMany");
                return new LazySequenceLangValue(
                    () => LazySequenceOperations.Flatten(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager),
                        item => LazySequenceLanguageRuntime.EnumerateSource(
                            selector.Run(manager, [item]), manager)),
                    position);
            }
            case "Take":
            {
                var count = LazySequenceLanguageRuntime.RequireCount(values[0], position, "Take");
                if (count < 0) throw new ArgumentError(position, "Take 的 count 不能为负数");
                return new LazySequenceLangValue(
                    () => LazySequenceOperations.Take(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager), count),
                    position);
            }
            case "Skip":
            {
                var count = LazySequenceLanguageRuntime.RequireCount(values[0], position, "Skip");
                if (count < 0) throw new ArgumentError(position, "Skip 的 count 不能为负数");
                return new LazySequenceLangValue(
                    () => LazySequenceOperations.Skip(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager), count),
                    position);
            }
            case "ToList":
            {
                var items = LazySequenceOperations.ToList(
                    () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager));
                return new ListLangValue(items, null, position);
            }
            case "Any":
            {
                if (values.Count == 0)
                {
                    var any = LazySequenceOperations.Any(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager), null);
                    return new BoolLangValue(any, position);
                }

                var predicate = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "Any");
                var result = LazySequenceOperations.Any(
                    () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager),
                    item => LazySequenceLanguageRuntime.RequireBool(
                        predicate.Run(manager, [item]), position, "Any"));
                return new BoolLangValue(result, position);
            }
            case "Fold":
            {
                var accumulator = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "Fold");
                return LazySequenceOperations.Fold(
                    () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager),
                    (current, item) => accumulator.Run(manager, [current, item]),
                    position);
            }
            case "ForEach":
            {
                var action = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "ForEach");
                LazySequenceOperations.ForEach(
                    () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager),
                    item => action.Run(manager, [item]));
                return VoidLangValue.Instance;
            }
            default:
                throw new InvalidOperationException($"未知的惰性序列操作: {Descriptor.Name}");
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
            "Where" => nameof(LazySequenceInstanceRuntime.Where),
            "Select" => nameof(LazySequenceInstanceRuntime.Select),
            "SelectMany" => nameof(LazySequenceInstanceRuntime.SelectMany),
            "Take" => nameof(LazySequenceInstanceRuntime.Take),
            "Skip" => nameof(LazySequenceInstanceRuntime.Skip),
            "ToList" => nameof(LazySequenceInstanceRuntime.ToList),
            "Any" => parameters.Count == 0
                ? nameof(LazySequenceInstanceRuntime.AnyNoPredicate)
                : nameof(LazySequenceInstanceRuntime.AnyPredicate),
            "Fold" => nameof(LazySequenceInstanceRuntime.Fold),
            "ForEach" => nameof(LazySequenceInstanceRuntime.ForEach),
            _ => throw new InvalidOperationException($"未知的惰性序列操作: {Descriptor.Name}")
        };
        ilGenerator.Emit(OpCodes.Call,
            typeof(LazySequenceInstanceRuntime).GetMethod(methodName)!);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        return Descriptor.Name switch
        {
            "Where" => LazySequenceInstanceRuntime.WhereVm(instance, arguments[0]),
            "Select" => LazySequenceInstanceRuntime.SelectVm(instance, arguments[0]),
            "SelectMany" => LazySequenceInstanceRuntime.SelectManyVm(instance, arguments[0]),
            "Take" => LazySequenceInstanceRuntime.TakeVm(instance, arguments[0]),
            "Skip" => LazySequenceInstanceRuntime.SkipVm(instance, arguments[0]),
            "ToList" => LazySequenceInstanceRuntime.ToListVm(instance),
            "Any" => arguments.Length == 0
                ? LazySequenceInstanceRuntime.AnyNoPredicateVm(instance)
                : LazySequenceInstanceRuntime.AnyPredicateVm(instance, arguments[0]),
            "Fold" => LazySequenceInstanceRuntime.FoldVm(instance, arguments[0]),
            "ForEach" => LazySequenceInstanceRuntime.ForEachVm(instance, arguments[0]),
            _ => throw new InvalidOperationException($"未知的惰性序列操作: {Descriptor.Name}")
        };
    }
}
