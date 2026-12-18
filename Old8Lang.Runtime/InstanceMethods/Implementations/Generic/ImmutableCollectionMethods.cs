using System.Collections;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Visitor;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.InstanceMethods.Implementations.Generic;

public sealed class ListToImmutableMethod : BaseInstanceMethod, IIlNativeValueInstanceMethod
{
    public override string[] Names => ["ToImmutableList", "toImmutableList"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type? DeclaredReturnType => typeof(ListLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;
        return list.ToImmutable();
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
        var helper = typeof(ListToImmutableMethod).GetMethod(nameof(ToImmutableListHelper),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    public static ListLangValue ToImmutableListHelper(LangValueType instance)
    {
        if (instance is not ListLangValue list)
            throw new ArgumentException($"实例必须是列表类型，实际是 {instance.GetType().Name}");
        return list.ToImmutable();
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        typeof(ListLangValue);

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is ListLangValue langList)
            return langList.ToImmutable();

        if (instance is IList list)
        {
            var items = list.Cast<object?>().Select(IlValueBridge.Wrap).ToList();
            return new ListLangValue(items).ToImmutable();
        }

        throw new ArgumentException("实例必须是 List 类型");
    }
}

public sealed class DictionaryToImmutableMethod : BaseInstanceMethod, IIlNativeValueInstanceMethod
{
    public override string[] Names => ["ToImmutableDictionary", "toImmutableDictionary"];
    public override Type TargetType => typeof(DictionaryLangValue);
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type? DeclaredReturnType => typeof(DictionaryLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var dict = (DictionaryLangValue)instance;
        return dict.ToImmutable();
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
        var helper = typeof(DictionaryToImmutableMethod).GetMethod(nameof(ToImmutableDictionaryHelper),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    public static DictionaryLangValue ToImmutableDictionaryHelper(LangValueType instance)
    {
        if (instance is not DictionaryLangValue dict)
            throw new ArgumentException($"实例必须是字典类型，实际是 {instance.GetType().Name}");
        return dict.ToImmutable();
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        typeof(DictionaryLangValue);

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is DictionaryLangValue langDict)
            return langDict.ToImmutable();

        if (instance is IDictionary)
        {
            var wrapped = IlValueBridge.Wrap(instance);
            if (wrapped is DictionaryLangValue dict)
                return dict.ToImmutable();
        }

        throw new ArgumentException("实例必须是 Dictionary 类型");
    }
}

public sealed class ListSetItemMethod : BaseInstanceMethod
{
    public override string[] Names => ["SetItem", "setItem"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[] ParameterNames => ["index", "value"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;
        var index = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var value = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));
        if (index is not IntLangValue intIndex)
            throw new TypeError(position, "IntValue", index.GetType().Name);
        if (list.IsImmutable)
            return list.SetItemImmutable(intIndex.Value, value);
        list.Set(intIndex, value);
        return new VoidLangValue();
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position) =>
        IlNativeCollectionBridge.EmitBridgeCall(this, instance, parameters, ilGenerator, local);

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        typeof(LangValueType);

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (arguments.Length < 2)
            throw new ArgumentException("SetItem 需要 index 与 value");

        if (instance is ListLangValue langList)
        {
            var index = arguments[0] is int i ? i : Convert.ToInt32(arguments[0]);
            var value = IlValueBridge.Wrap(arguments[1]);
            if (langList.IsImmutable)
                return langList.SetItemImmutable(index, value);
            langList.Set(new IntLangValue(index), value);
            return null;
        }

        if (instance is IList list)
        {
            var index = arguments[0] is int i ? i : Convert.ToInt32(arguments[0]);
            if (index < 0) index += list.Count;
            if (index < 0 || index >= list.Count)
                throw new IndexError(new SourcePosition(), index, list.Count);
            list[index] = arguments[1];
            return null;
        }

        throw new ArgumentException("实例必须是 List 类型");
    }
}

public sealed class DictionarySetItemMethod : BaseInstanceMethod
{
    public override string[] Names => ["SetItem", "setItem"];
    public override Type TargetType => typeof(DictionaryLangValue);
    public override string[] ParameterNames => ["key", "value"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var dict = (DictionaryLangValue)instance;
        var key = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var value = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));
        if (dict.IsImmutable)
            return dict.SetItemImmutable(key, value);
        dict.Set(key, value);
        return new VoidLangValue();
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position) =>
        IlNativeCollectionBridge.EmitBridgeCall(this, instance, parameters, ilGenerator, local);

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        typeof(LangValueType);

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (arguments.Length < 2)
            throw new ArgumentException("SetItem 需要 key 与 value");
        if (arguments[0] is null)
            throw new ArgumentNullException(nameof(arguments), "字典键不能为 null");

        if (instance is DictionaryLangValue langDict)
        {
            var key = IlValueBridge.Wrap(arguments[0]);
            var value = IlValueBridge.Wrap(arguments[1]);
            if (langDict.IsImmutable)
                return langDict.SetItemImmutable(key, value);
            langDict.Set(key, value);
            return null;
        }

        if (instance is IDictionary dict)
        {
            dict[arguments[0]!] = arguments[1];
            return null;
        }

        throw new ArgumentException("实例必须是 Dictionary 类型");
    }
}
