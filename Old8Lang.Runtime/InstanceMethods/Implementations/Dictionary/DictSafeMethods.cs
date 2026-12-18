using System.Collections;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Visitor;
using Old8Lang.Bytecode.Core;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.VM;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.Dictionary;

internal static class DictionarySafeRuntime
{
    public static bool TryFind(DictionaryLangValue dict, LangValueType key, out LangValueType value)
    {
        foreach (var (k, v) in dict.Value)
        {
            if (k.Equal(key))
            {
                value = v;
                return true;
            }
        }

        value = NullLangValue.Instance;
        return false;
    }

    public static TupleLangValue CreateTuple(bool found, LangValueType value)
    {
        var tuple = new TupleLangValue([new BoolLangValue(found), value]);
        tuple.ItemValues.Add(new BoolLangValue(found));
        tuple.ItemValues.Add(value);
        return tuple;
    }

    public static TupleLangValue CreateVmTuple(bool found, object? value)
    {
        var wrapped = value is null ? NullLangValue.Instance : IlValueBridge.Wrap(value);
        return CreateTuple(found, wrapped);
    }
}

public sealed class DictGetOrNullMethod : BaseInstanceMethod
{
    public override string[] Names => ["GetOrNull", "getOrNull"];
    public override Type TargetType => typeof(DictionaryLangValue);
    public override string[] ParameterNames => ["key"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var dict = (DictionaryLangValue)instance;
        var key = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        return DictionarySafeRuntime.TryFind(dict, key, out var value) ? value : NullLangValue.Instance;
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position) =>
        IlNativeCollectionBridge.EmitBridgeCall(this, instance, parameters, ilGenerator, local);

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        typeof(object);

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is DictionaryLangValue langDict && arguments.Length > 0)
        {
            var key = IlValueBridge.Wrap(arguments[0]);
            return DictionarySafeRuntime.TryFind(langDict, key, out var found)
                ? IlValueBridge.Unwrap(found)
                : null;
        }

        if (instance is Dictionary<object, object> dict && arguments.Length > 0)
        {
            var key = arguments[0];
            if (key is null) throw new ArgumentNullException(nameof(arguments), "字典键不能为 null");
            lock (dict)
            {
                return dict.TryGetValue(key, out var value) ? value : null;
            }
        }

        throw new ArgumentException("实例必须是 Dictionary 类型");
    }
}

public sealed class DictTryGetValueMethod : BaseInstanceMethod
{
    public override string[] Names => ["TryGetValue", "tryGetValue"];
    public override Type TargetType => typeof(DictionaryLangValue);
    public override string[] ParameterNames => ["key"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var dict = (DictionaryLangValue)instance;
        var key = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        return DictionarySafeRuntime.TryFind(dict, key, out var value)
            ? DictionarySafeRuntime.CreateTuple(true, value)
            : DictionarySafeRuntime.CreateTuple(false, NullLangValue.Instance);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position) =>
        IlNativeCollectionBridge.EmitBridgeCall(this, instance, parameters, ilGenerator, local);

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        typeof(TupleLangValue);

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is DictionaryLangValue langDict && arguments.Length > 0)
        {
            var key = IlValueBridge.Wrap(arguments[0]);
            return DictionarySafeRuntime.TryFind(langDict, key, out var found)
                ? DictionarySafeRuntime.CreateTuple(true, found)
                : DictionarySafeRuntime.CreateTuple(false, NullLangValue.Instance);
        }

        if (instance is Dictionary<object, object> dict && arguments.Length > 0)
        {
            var key = arguments[0];
            if (key is null) throw new ArgumentNullException(nameof(arguments), "字典键不能为 null");
            lock (dict)
            {
                return dict.TryGetValue(key, out var value)
                    ? DictionarySafeRuntime.CreateVmTuple(true, value)
                    : DictionarySafeRuntime.CreateVmTuple(false, null);
            }
        }

        throw new ArgumentException("实例必须是 Dictionary 类型");
    }
}

public sealed class DictTryAddMethod : BaseInstanceMethod
{
    public override string[] Names => ["TryAdd", "tryAdd"];
    public override Type TargetType => typeof(DictionaryLangValue);
    public override string[] ParameterNames => ["key", "value"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var dict = (DictionaryLangValue)instance;
        dict.EnsureMutable("TryAdd");
        var key = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var value = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));
        if (DictionarySafeRuntime.TryFind(dict, key, out _))
            return new BoolLangValue(false);

        dict.Value.Add((key, value));
        return new BoolLangValue(true);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position) =>
        IlNativeCollectionBridge.EmitBridgeCall(this, instance, parameters, ilGenerator, local);

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        typeof(bool);

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is DictionaryLangValue langDict && arguments.Length > 1)
        {
            langDict.EnsureMutable("TryAdd");
            var key = IlValueBridge.Wrap(arguments[0]);
            var value = IlValueBridge.Wrap(arguments[1]);
            if (key is NullLangValue) throw new ArgumentNullException(nameof(arguments), "字典键不能为 null");
            lock (langDict)
            {
                if (DictionarySafeRuntime.TryFind(langDict, key, out _))
                    return new BoolLangValue(false);
                langDict.Value.Add((key, value));
                return new BoolLangValue(true);
            }
        }

        if (instance is Dictionary<object, object> dict && arguments.Length > 1)
        {
            var key = arguments[0];
            if (key is null) throw new ArgumentNullException(nameof(arguments), "字典键不能为 null");
            lock (dict)
            {
                if (dict.ContainsKey(key)) return false;
                dict[key] = arguments[1]!;
                return true;
            }
        }

        throw new ArgumentException("实例必须是 Dictionary 类型");
    }
}

public sealed class DictTryRemoveMethod : BaseInstanceMethod
{
    public override string[] Names => ["TryRemove", "tryRemove"];
    public override Type TargetType => typeof(DictionaryLangValue);
    public override string[] ParameterNames => ["key"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var dict = (DictionaryLangValue)instance;
        dict.EnsureMutable("TryRemove");
        var key = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var index = dict.Value.FindIndex(x => x.Key.Equal(key));
        if (index < 0)
            return DictionarySafeRuntime.CreateTuple(false, NullLangValue.Instance);

        var oldValue = dict.Value[index].Value;
        dict.Value.RemoveAt(index);
        return DictionarySafeRuntime.CreateTuple(true, oldValue);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position) =>
        IlNativeCollectionBridge.EmitBridgeCall(this, instance, parameters, ilGenerator, local);

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        typeof(TupleLangValue);

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is DictionaryLangValue langDict && arguments.Length > 0)
        {
            langDict.EnsureMutable("TryRemove");
            var key = IlValueBridge.Wrap(arguments[0]);
            if (key is NullLangValue) throw new ArgumentNullException(nameof(arguments), "字典键不能为 null");
            lock (langDict)
            {
                var index = langDict.Value.FindIndex(x => x.Key.Equal(key));
                if (index < 0)
                    return DictionarySafeRuntime.CreateTuple(false, NullLangValue.Instance);
                var oldValue = langDict.Value[index].Value;
                langDict.Value.RemoveAt(index);
                return DictionarySafeRuntime.CreateTuple(true, oldValue);
            }
        }

        if (instance is Dictionary<object, object> dict && arguments.Length > 0)
        {
            var key = arguments[0];
            if (key is null) throw new ArgumentNullException(nameof(arguments), "字典键不能为 null");
            lock (dict)
            {
                if (!dict.TryGetValue(key, out var value))
                    return DictionarySafeRuntime.CreateVmTuple(false, null);
                dict.Remove(key);
                return DictionarySafeRuntime.CreateVmTuple(true, value);
            }
        }

        throw new ArgumentException("实例必须是 Dictionary 类型");
    }
}

public sealed class DictGetOrAddMethod : BaseInstanceMethod, IIlNativeValueInstanceMethod
{
    public override string[] Names => ["GetOrAdd", "getOrAdd"];
    public override Type TargetType => typeof(DictionaryLangValue);
    public override string[] ParameterNames => ["key", "factory"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var dict = (DictionaryLangValue)instance;
        dict.EnsureMutable("GetOrAdd");
        var key = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var factoryValue = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));
        if (key is NullLangValue)
            throw new ArgumentNullException(nameof(key), "字典键不能为 null");
        if (DictionarySafeRuntime.TryFind(dict, key, out var existing))
            return existing;

        if (factoryValue is not FuncLangValue factory)
            throw new ArgumentException("GetOrAdd 的 factory 参数必须是零参函数");

        var created = factory.Run(manager, []);
        if (DictionarySafeRuntime.TryFind(dict, key, out existing))
            return existing;

        dict.Value.Add((key, created));
        return created;
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        IlValueBridge.EmitLoadWrapped(parameters[0], ilGenerator, local);
        IlValueBridge.EmitLoadWrapped(parameters[1], ilGenerator, local);
        var helper = typeof(DictGetOrAddMethod).GetMethod(nameof(GetOrAddIl),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    public static object? GetOrAddIl(object? instance, LangValueType key, LangValueType factoryValue)
    {
        if (instance is IDictionary nativeDict)
        {
            var nativeKey = IlValueBridge.Unwrap(key);
            if (nativeKey is null)
                throw new ArgumentNullException(nameof(key), "字典键不能为 null");
            lock (nativeDict)
            {
                if (nativeDict.Contains(nativeKey))
                    return nativeDict[nativeKey];
            }

            if (factoryValue is not FuncLangValue factory)
                throw new ArgumentException("GetOrAdd 的 factory 参数必须是零参函数");

            var created = IlValueBridge.Unwrap(factory.Run(new VariateManager(), []));
            lock (nativeDict)
            {
                if (nativeDict.Contains(nativeKey))
                    return nativeDict[nativeKey];
                nativeDict[nativeKey] = created;
                return created;
            }
        }

        if (instance is DictionaryLangValue langDict)
        {
            langDict.EnsureMutable("GetOrAdd");
            if (key is null or NullLangValue)
                throw new ArgumentNullException(nameof(key), "字典键不能为 null");
            if (DictionarySafeRuntime.TryFind(langDict, key, out var existing))
                return IlValueBridge.Unwrap(existing);
            if (factoryValue is not FuncLangValue factory)
                throw new ArgumentException("GetOrAdd 的 factory 参数必须是零参函数");
            var created = factory.Run(new VariateManager(), []);
            if (DictionarySafeRuntime.TryFind(langDict, key, out existing))
                return IlValueBridge.Unwrap(existing);
            langDict.Value.Add((key, created));
            return IlValueBridge.Unwrap(created);
        }

        throw new ArgumentException("实例必须是 Dictionary 类型");
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local) =>
        typeof(object);

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is DictionaryLangValue langDict && arguments.Length > 1)
        {
            langDict.EnsureMutable("GetOrAdd");
            if (arguments[0] is null)
                throw new ArgumentNullException(nameof(arguments), "字典键不能为 null");
            var key = IlValueBridge.Wrap(arguments[0]);
            if (DictionarySafeRuntime.TryFind(langDict, key, out var existing))
                return IlValueBridge.Unwrap(existing);

            var created = VMContext.CurrentVM!.CallFunctionObject(arguments[1], []);
            var createdValue = IlValueBridge.Wrap(created);
            if (DictionarySafeRuntime.TryFind(langDict, key, out existing))
                return IlValueBridge.Unwrap(existing);
            langDict.Value.Add((key, createdValue));
            return created;
        }

        if (instance is Dictionary<object, object> dict && arguments.Length > 1)
        {
            var key = arguments[0];
            if (key is null) throw new ArgumentNullException(nameof(arguments), "字典键不能为 null");
            object? existing = null;
            lock (dict)
            {
                if (dict.TryGetValue(key, out existing))
                    return existing;
            }

            var factory = arguments[1];
            var created = VMContext.CurrentVM!.CallFunctionObject(factory, []);
            lock (dict)
            {
                if (dict.TryGetValue(key, out existing))
                    return existing;
                dict[key] = created!;
                return created;
            }
        }

        throw new ArgumentException("实例必须是 Dictionary 类型");
    }
}
