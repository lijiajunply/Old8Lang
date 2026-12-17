using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Bytecode.Core;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// 惰性序列全局函数（Where/Select/SelectMany/Take/Skip/ToList/Any/Fold/ForEach）的公共基类。
/// 解释器侧回调按当前作用域执行；IL/VM 侧共用 <see cref="NativeLazySequenceRuntime"/>，
/// 每个后端只注入自己的调用与来源枚举钩子。
/// </summary>
public abstract class LazySequenceFunctionBase : BaseGlobalFunction
{
    protected virtual LazySequenceOperationDescriptor? Operation => null;

    public override string[]? ParameterNames => Operation is { } operation ? ["source", .. operation.ParameterNames] : null;
    public override int MinParameterCount => Operation is { } operation ? operation.MinParameterCount + 1 : 0;
    public override int MaxParameterCount => Operation is { } operation ? operation.MaxParameterCount + 1 : -1;
    public override string? Documentation => Operation?.Documentation;

    protected static FuncLangValue RequireFunction(LangValueType value, SourcePosition position, string name) =>
        LazySequenceLanguageRuntime.RequireFunction(value, position, name);

    protected static int RequireCount(LangValueType value, SourcePosition position, string name) =>
        LazySequenceLanguageRuntime.RequireCount(value, position, name);

    protected static bool RequireBool(LangValueType value, SourcePosition position, string name) =>
        LazySequenceLanguageRuntime.RequireBool(value, position, name);

    protected static int ToIntCount(object? value, string name) =>
        LazySequenceLanguageRuntime.ToIntCount(value, name);

    protected static IEnumerable<LangValueType> EnumerateSource(LangValueType source, VariateManager manager) =>
        LazySequenceLanguageRuntime.EnumerateSource(source, manager);

/// <summary>按源码顺序求值实参并装箱，供 IL 调用原生实现。</summary>
    protected static void EmitRawParameters(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        foreach (var parameter in parameters)
        {
            parameter.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var parameterType = parameter.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (parameterType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, parameterType);
            }
        }
    }

    protected static Func<object?, object?[], object?> VmInvoker()
    {
        var vm = VMContext.CurrentVM
                 ?? throw new InvalidOperationException("虚拟机上下文未初始化");
        return (callable, arguments) => vm.CallFunctionObject(callable, arguments);
    }

    protected static Func<object?, IEnumerable<object?>?> VmSourceEnumerator()
    {
        var vm = VMContext.CurrentVM
                 ?? throw new InvalidOperationException("虚拟机上下文未初始化");
        return source => vm.EnumerateSequenceSource(source);
    }
}

/// <summary>Where(source, predicate)：惰性筛选。</summary>
public sealed class LazyWhereFunction : LazySequenceFunctionBase
{
    public override string[] Names => ["Where"];
    protected override LazySequenceOperationDescriptor Operation => LazySequenceCatalog.Where;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var predicate = RequireFunction(values[1], position, "Where");
        return new LazySequenceLangValue(
            () => LazySequenceOperations.Filter(
                () => EnumerateSource(values[0], manager),
                item => RequireBool(predicate.Run(manager, [item]), position, "Where")),
            position,
            LazySequenceLanguageRuntime.IsFiniteSource(values[0]));
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(LazyWhereFunction).GetMethod(nameof(Build))!);
    }

    public static NativeLazySequenceValue Build(object? source, object? predicate) =>
        NativeLazySequenceRuntime.Where(source, predicate);

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(NativeLazySequenceValue);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeLazySequenceRuntime.Where(arguments[0], arguments[1], VmInvoker(), VmSourceEnumerator());
}

/// <summary>Select(source, selector)：惰性投影。</summary>
public sealed class LazySelectFunction : LazySequenceFunctionBase
{
    public override string[] Names => ["Select"];
    protected override LazySequenceOperationDescriptor Operation => LazySequenceCatalog.Select;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var selector = RequireFunction(values[1], position, "Select");
        return new LazySequenceLangValue(
            () => LazySequenceOperations.Project(
                () => EnumerateSource(values[0], manager),
                item => selector.Run(manager, [item])),
            position,
            LazySequenceLanguageRuntime.IsFiniteSource(values[0]));
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(LazySelectFunction).GetMethod(nameof(Build))!);
    }

    public static NativeLazySequenceValue Build(object? source, object? selector) =>
        NativeLazySequenceRuntime.Select(source, selector);

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(NativeLazySequenceValue);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeLazySequenceRuntime.Select(arguments[0], arguments[1], VmInvoker(), VmSourceEnumerator());
}

/// <summary>SelectMany(source, selector)：惰性展开。</summary>
public sealed class LazySelectManyFunction : LazySequenceFunctionBase
{
    public override string[] Names => ["SelectMany"];
    protected override LazySequenceOperationDescriptor Operation => LazySequenceCatalog.SelectMany;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var selector = RequireFunction(values[1], position, "SelectMany");
        return new LazySequenceLangValue(
            () => LazySequenceOperations.Flatten(
                () => EnumerateSource(values[0], manager),
                item => EnumerateSource(selector.Run(manager, [item]), manager)),
            position,
            LazySequenceLanguageRuntime.IsFiniteSource(values[0]));
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(LazySelectManyFunction).GetMethod(nameof(Build))!);
    }

    public static NativeLazySequenceValue Build(object? source, object? selector) =>
        NativeLazySequenceRuntime.SelectMany(source, selector);

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(NativeLazySequenceValue);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeLazySequenceRuntime.SelectMany(arguments[0], arguments[1], VmInvoker(), VmSourceEnumerator());
}

/// <summary>Take(source, count)：最多取前 count 项；0 不触碰上游，负数调用时报错。</summary>
public sealed class LazyTakeFunction : LazySequenceFunctionBase
{
    public override string[] Names => ["Take"];
    protected override LazySequenceOperationDescriptor Operation => LazySequenceCatalog.Take;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var count = RequireCount(values[1], position, "Take");
        if (count < 0)
        {
            throw new ArgumentError(position, "Take 的 count 不能为负数");
        }

        return new LazySequenceLangValue(
            () => LazySequenceOperations.Take(() => EnumerateSource(values[0], manager), count),
            position,
            LazySequenceLanguageRuntime.IsFiniteSource(values[0]));
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(LazyTakeFunction).GetMethod(nameof(Build))!);
    }

    public static NativeLazySequenceValue Build(object? source, object? count) =>
        NativeLazySequenceRuntime.Take(source, ToIntCount(count, "Take"));

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(NativeLazySequenceValue);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeLazySequenceRuntime.Take(arguments[0], ToIntCount(arguments[1], "Take"), VmSourceEnumerator());
}

/// <summary>Skip(source, count)：跳过前 count 项；负数调用时报错。</summary>
public sealed class LazySkipFunction : LazySequenceFunctionBase
{
    public override string[] Names => ["Skip"];
    protected override LazySequenceOperationDescriptor Operation => LazySequenceCatalog.Skip;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var count = RequireCount(values[1], position, "Skip");
        if (count < 0)
        {
            throw new ArgumentError(position, "Skip 的 count 不能为负数");
        }

        return new LazySequenceLangValue(
            () => LazySequenceOperations.Skip(() => EnumerateSource(values[0], manager), count),
            position,
            LazySequenceLanguageRuntime.IsFiniteSource(values[0]));
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(LazySkipFunction).GetMethod(nameof(Build))!);
    }

    public static NativeLazySequenceValue Build(object? source, object? count) =>
        NativeLazySequenceRuntime.Skip(source, ToIntCount(count, "Skip"));

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(NativeLazySequenceValue);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeLazySequenceRuntime.Skip(arguments[0], ToIntCount(arguments[1], "Skip"), VmSourceEnumerator());
}

/// <summary>ToList(source)：立即消费为列表。</summary>
public sealed class LazyToListFunction : LazySequenceFunctionBase
{
    public override string[] Names => ["ToList"];
    protected override LazySequenceOperationDescriptor Operation => LazySequenceCatalog.ToList;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var items = LazySequenceOperations.ToList(() => EnumerateSource(values[0], manager));
        return new ListLangValue(items, null, position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(LazyToListFunction).GetMethod(nameof(Build))!);
    }

    public static List<object?> Build(object? source) => NativeLazySequenceRuntime.ToList(source);

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(List<object?>);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeLazySequenceRuntime.ToList(arguments[0], VmSourceEnumerator());
}

/// <summary>Any(source, predicate?)：立即判断是否存在匹配项，命中即结束。</summary>
public sealed class LazyAnyFunction : LazySequenceFunctionBase
{
    public override string[] Names => ["Any"];
    protected override LazySequenceOperationDescriptor Operation => LazySequenceCatalog.Any;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var predicate = values.Count > 1 ? RequireFunction(values[1], position, "Any") : null;
        var result = LazySequenceOperations.Any(
            () => EnumerateSource(values[0], manager),
            predicate is null
                ? null
                : item => RequireBool(predicate.Run(manager, [item]), position, "Any"));
        return new BoolLangValue(result, position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(LazyAnyFunction).GetMethod(
            parameters.Count == 1 ? nameof(BuildNoPredicate) : nameof(BuildWithPredicate))!);
    }

    public static bool Build(object? source, object? predicate) =>
        NativeLazySequenceRuntime.Any(source, predicate);

    public static bool BuildNoPredicate(object? source) =>
        NativeLazySequenceRuntime.Any(source, null);

    public static bool BuildWithPredicate(object? source, object? predicate)
    {
        if (predicate is null)
        {
            throw new TypeError(new SourcePosition(), "类型不匹配: Any 的回调必须是函数，但得到 null");
        }

        return NativeLazySequenceRuntime.Any(source, predicate);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(bool);

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        if (arguments.Length == 1)
        {
            return NativeLazySequenceRuntime.Any(arguments[0], null, VmInvoker(), VmSourceEnumerator());
        }

        if (arguments[1] is null)
        {
            throw new TypeError(new SourcePosition(), "类型不匹配: Any 的回调必须是函数，但得到 null");
        }

        return NativeLazySequenceRuntime.Any(arguments[0], arguments[1], VmInvoker(), VmSourceEnumerator());
    }
}

/// <summary>Fold(source, accumulator)：按输入顺序聚合，空序列报错。</summary>
public sealed class LazyFoldFunction : LazySequenceFunctionBase
{
    public override string[] Names => ["Fold"];
    protected override LazySequenceOperationDescriptor Operation => LazySequenceCatalog.Fold;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var accumulator = RequireFunction(values[1], position, "Fold");
        return LazySequenceOperations.Fold(
            () => EnumerateSource(values[0], manager),
            (current, item) => accumulator.Run(manager, [current, item]),
            position);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(LazyFoldFunction).GetMethod(nameof(Build))!);
    }

    public static object? Build(object? source, object? accumulator) =>
        NativeLazySequenceRuntime.Fold(source, accumulator);

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(object);

    protected override object? ExecuteInVMInternal(object?[] arguments) =>
        NativeLazySequenceRuntime.Fold(
            arguments[0], arguments[1], VmInvoker(), VmSourceEnumerator());
}

/// <summary>ForEach(source, action)：立即按顺序消费并执行动作。</summary>
public sealed class LazyForEachFunction : LazySequenceFunctionBase
{
    public override string[] Names => ["ForEach"];
    protected override LazySequenceOperationDescriptor Operation => LazySequenceCatalog.ForEach;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        var action = RequireFunction(values[1], position, "ForEach");
        LazySequenceOperations.ForEach(
            () => EnumerateSource(values[0], manager),
            item => action.Run(manager, [item]));
        return VoidLangValue.Instance;
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        EmitRawParameters(parameters, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(LazyForEachFunction).GetMethod(nameof(Build))!);
    }

    public static void Build(object? source, object? action) =>
        NativeLazySequenceRuntime.ForEach(source, action);

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(void);

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        NativeLazySequenceRuntime.ForEach(arguments[0], arguments[1], VmInvoker(), VmSourceEnumerator());
        return null;
    }
}
