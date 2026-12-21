using System.Reflection.Emit;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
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
        "Where" or "Select" or "SelectMany" or "Take" or "Skip" or "DistinctBy" or "WhereNotNull"
            or "SelectNotNull" or "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending"
            => typeof(NativeLazySequenceValue),
        "ToList" => typeof(List<object?>),
        "Any" => typeof(bool),
        "Fold" or "MinBy" or "MaxBy" or "CountBy" or "ToDictionary" or "ToLookup" or "Sum" => typeof(object),
        "ForEach" => typeof(VoidLangValue),
        "Random" => typeof(object),
        "Shuffle" => typeof(List<object?>),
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
            position,
            LazySequenceLanguageRuntime.IsFiniteSource(instance));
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
                    position,
                    LazySequenceLanguageRuntime.IsFiniteSource(instance));
            }
            case "Select":
            {
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "Select");
                return new LazySequenceLangValue(
                    () => LazySequenceOperations.Project(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager),
                        item => selector.Run(manager, [item])),
                    position,
                    LazySequenceLanguageRuntime.IsFiniteSource(instance));
            }
            case "SelectMany":
            {
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "SelectMany");
                return new LazySequenceLangValue(
                    () => LazySequenceOperations.Flatten(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager),
                        item => LazySequenceLanguageRuntime.EnumerateSource(
                            selector.Run(manager, [item]), manager)),
                    position,
                    LazySequenceLanguageRuntime.IsFiniteSource(instance));
            }
            case "Take":
            {
                var count = LazySequenceLanguageRuntime.RequireCount(values[0], position, "Take");
                if (count < 0) throw new ArgumentError(position, "Take 的 count 不能为负数");
                return new LazySequenceLangValue(
                    () => LazySequenceOperations.Take(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager), count),
                    position,
                    LazySequenceLanguageRuntime.IsFiniteSource(instance));
            }
            case "Skip":
            {
                var count = LazySequenceLanguageRuntime.RequireCount(values[0], position, "Skip");
                if (count < 0) throw new ArgumentError(position, "Skip 的 count 不能为负数");
                return new LazySequenceLangValue(
                    () => LazySequenceOperations.Skip(
                        () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager), count),
                    position,
                    LazySequenceLanguageRuntime.IsFiniteSource(instance));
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
            case "DistinctBy":
            {
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "DistinctBy");
                return new LazySequenceLangValue(
                    () => DistinctByIterator(instance, selector, manager),
                    position,
                    LazySequenceLanguageRuntime.IsFiniteSource(instance));
            }
            case "MinBy":
            case "MaxBy":
            {
                var isMax = Descriptor.Name == "MaxBy";
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, Descriptor.Name);
                using var enumerator = LazySequenceLanguageRuntime.EnumerateSource(instance, manager).GetEnumerator();
                if (!enumerator.MoveNext())
                    throw new InvalidOperationError(position, "无法对空序列进行聚合操作");
                var bestItem = enumerator.Current;
                var bestKey = selector.Run(manager, [bestItem]);
                while (enumerator.MoveNext())
                {
                    var item = enumerator.Current;
                    var key = selector.Run(manager, [item]);
                    var cmp = LazyOrderedSequenceLangValue.CompareKeys(key, bestKey);
                    if ((isMax && cmp > 0) || (!isMax && cmp < 0))
                    {
                        bestItem = item;
                        bestKey = key;
                    }
                }
                return bestItem;
            }
            case "OrderBy":
            case "OrderByDescending":
            {
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, Descriptor.Name);
                return new LazyOrderedSequenceLangValue(
                    instance, [(selector, Descriptor.Name == "OrderByDescending")], manager, position);
            }
            case "ThenBy":
            case "ThenByDescending":
            {
                if (instance is not LazyOrderedSequenceLangValue ordered)
                    throw new InvalidOperationError(position,
                        $"{Descriptor.Name} 只能用于 OrderBy 返回的有序序列");
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, Descriptor.Name);
                return ordered.WithKey(selector, Descriptor.Name == "ThenByDescending");
            }
            case "CountBy":
            {
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "CountBy");
                var keys = new List<LangValueType>();
                var counts = new List<int>();
                foreach (var item in LazySequenceLanguageRuntime.EnumerateSource(instance, manager))
                {
                    var key = selector.Run(manager, [item]);
                    var index = keys.FindIndex(k => k.Equal(key));
                    if (index < 0) { keys.Add(key); counts.Add(1); }
                    else counts[index]++;
                }
                var tuples = new List<TupleLangValue>();
                for (var i = 0; i < keys.Count; i++)
                    tuples.Add(new TupleLangValue([keys[i], new IntLangValue(counts[i], position)], position));
                return new DictionaryLangValue(tuples);
            }
            case "ToDictionary":
            case "ToLookup":
            {
                var keySelector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, Descriptor.Name);
                var valueSelector = LazySequenceLanguageRuntime.RequireFunction(values[1], position, Descriptor.Name);
                var keys = new List<LangValueType>();
                var valuesByKey = new List<List<LangValueType>>();
                foreach (var item in LazySequenceLanguageRuntime.EnumerateSource(instance, manager))
                {
                    var key = keySelector.Run(manager, [item]);
                    var value = valueSelector.Run(manager, [item]);
                    var index = keys.FindIndex(k => k.Equal(key));
                    if (Descriptor.Name == "ToDictionary")
                    {
                        if (index >= 0) throw new InvalidOperationError(position, "ToDictionary 遇到重复键");
                        keys.Add(key);
                        valuesByKey.Add([value]);
                    }
                    else
                    {
                        if (index < 0) { keys.Add(key); valuesByKey.Add([]); index = keys.Count - 1; }
                        valuesByKey[index].Add(value);
                    }
                }
                var tuples = new List<TupleLangValue>();
                for (var i = 0; i < keys.Count; i++)
                {
                    LangValueType entryValue = Descriptor.Name == "ToDictionary"
                        ? valuesByKey[i][0]
                        : new ListLangValue(valuesByKey[i], null, position);
                    tuples.Add(new TupleLangValue([keys[i], entryValue], position));
                }
                return new DictionaryLangValue(tuples);
            }
            case "WhereNotNull":
                return new LazySequenceLangValue(
                    () => LazySequenceLanguageRuntime.EnumerateSource(instance, manager)
                        .Where(item => item is not NullLangValue),
                    position,
                    LazySequenceLanguageRuntime.IsFiniteSource(instance));
            case "SelectNotNull":
            {
                var selector = LazySequenceLanguageRuntime.RequireFunction(values[0], position, "SelectNotNull");
                return new LazySequenceLangValue(
                    () => SelectNotNullIterator(instance, selector, manager), position,
                    LazySequenceLanguageRuntime.IsFiniteSource(instance));
            }
            case "Sum":
            {
                FuncLangValue? selector = values.Count == 1
                    ? LazySequenceLanguageRuntime.RequireFunction(values[0], position, "Sum")
                    : null;
                LangValueType accumulator = new IntLangValue(0, position);
                foreach (var item in LazySequenceLanguageRuntime.EnumerateSource(instance, manager))
                {
                    var value = selector is null ? item : selector.Run(manager, [item]);
                    accumulator = accumulator.Plus(value);
                }
                return accumulator;
            }
            case "Random":
                return LazySequenceLanguageRuntime.Random(instance, manager, position);
            case "Shuffle":
                return LazySequenceLanguageRuntime.Shuffle(instance, manager, position);
            default:
                throw new InvalidOperationException($"未知的惰性序列操作: {Descriptor.Name}");
        }
    }

    private static IEnumerable<LangValueType> DistinctByIterator(
        LangValueType instance, FuncLangValue selector, VariateManager manager)
    {
        var seen = new List<LangValueType>();
        foreach (var item in LazySequenceLanguageRuntime.EnumerateSource(instance, manager))
        {
            var key = selector.Run(manager, [item]);
            if (seen.Any(k => k.Equal(key))) continue;
            seen.Add(key);
            yield return item;
        }
    }

    private static IEnumerable<LangValueType> SelectNotNullIterator(
        LangValueType instance, FuncLangValue selector, VariateManager manager)
    {
        foreach (var item in LazySequenceLanguageRuntime.EnumerateSource(instance, manager))
        {
            var value = selector.Run(manager, [item]);
            if (value is not NullLangValue) yield return value;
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
            "DistinctBy" => nameof(LazySequenceInstanceRuntime.DistinctBy),
            "MinBy" => nameof(LazySequenceInstanceRuntime.MinBy),
            "MaxBy" => nameof(LazySequenceInstanceRuntime.MaxBy),
            "OrderBy" => nameof(LazySequenceInstanceRuntime.OrderBy),
            "OrderByDescending" => nameof(LazySequenceInstanceRuntime.OrderByDescending),
            "ThenBy" => nameof(LazySequenceInstanceRuntime.ThenBy),
            "ThenByDescending" => nameof(LazySequenceInstanceRuntime.ThenByDescending),
            "CountBy" => nameof(LazySequenceInstanceRuntime.CountBy),
            "ToDictionary" => nameof(LazySequenceInstanceRuntime.ToDictionary),
            "ToLookup" => nameof(LazySequenceInstanceRuntime.ToLookup),
            "WhereNotNull" => nameof(LazySequenceInstanceRuntime.WhereNotNull),
            "SelectNotNull" => nameof(LazySequenceInstanceRuntime.SelectNotNull),
            "Sum" => parameters.Count == 0
                ? nameof(LazySequenceInstanceRuntime.SumNoSelector)
                : nameof(LazySequenceInstanceRuntime.SumWithSelector),
            "Random" => nameof(LazySequenceInstanceRuntime.Random),
            "Shuffle" => nameof(LazySequenceInstanceRuntime.Shuffle),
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
            "DistinctBy" => LazySequenceInstanceRuntime.DistinctByVm(instance, arguments[0]),
            "MinBy" => LazySequenceInstanceRuntime.MinByVm(instance, arguments[0]),
            "MaxBy" => LazySequenceInstanceRuntime.MaxByVm(instance, arguments[0]),
            "OrderBy" => LazySequenceInstanceRuntime.OrderByVm(instance, arguments[0]),
            "OrderByDescending" => LazySequenceInstanceRuntime.OrderByDescendingVm(instance, arguments[0]),
            "ThenBy" => LazySequenceInstanceRuntime.ThenByVm(instance, arguments[0]),
            "ThenByDescending" => LazySequenceInstanceRuntime.ThenByDescendingVm(instance, arguments[0]),
            "CountBy" => LazySequenceInstanceRuntime.CountByVm(instance, arguments[0]),
            "ToDictionary" => LazySequenceInstanceRuntime.ToDictionaryVm(instance, arguments[0], arguments[1]),
            "ToLookup" => LazySequenceInstanceRuntime.ToLookupVm(instance, arguments[0], arguments[1]),
            "WhereNotNull" => LazySequenceInstanceRuntime.WhereNotNullVm(instance),
            "SelectNotNull" => LazySequenceInstanceRuntime.SelectNotNullVm(instance, arguments[0]),
            "Sum" => arguments.Length == 0
                ? LazySequenceInstanceRuntime.SumNoSelectorVm(instance)
                : LazySequenceInstanceRuntime.SumWithSelectorVm(instance, arguments[0]),
            "Random" => LazySequenceInstanceRuntime.RandomVm(instance),
            "Shuffle" => LazySequenceInstanceRuntime.ShuffleVm(instance),
            _ => throw new InvalidOperationException($"未知的惰性序列操作: {Descriptor.Name}")
        };
    }
}
