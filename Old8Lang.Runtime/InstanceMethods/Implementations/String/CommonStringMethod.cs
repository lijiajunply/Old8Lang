using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Visitor;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.InstanceMethods.Implementations.String;

public enum CommonStringReturnKind
{
    String,
    Bool,
    List,
    Object,
    Tuple
}

public enum CommonStringArgKind
{
    None,
    String,
    Int
}

/// <summary>D8/D9 字符串实例方法的共享实现；解释器、IL、VM 统一走 CommonTextRuntime。</summary>
public sealed class CommonStringMethod : BaseInstanceMethod
{
    private readonly string _name;
    private readonly CommonStringArgKind _argKind;
    private readonly CommonStringReturnKind _returnKind;

    public CommonStringMethod(string name, CommonStringArgKind argKind, CommonStringReturnKind returnKind)
    {
        _name = name;
        _argKind = argKind;
        _returnKind = returnKind;
    }

    public override string[] Names =>
        [_name, char.ToLowerInvariant(_name[0]) + _name[1..]];

    public override Type TargetType => typeof(StringLangValue);
    public override string[]? ParameterNames => _argKind switch
    {
        CommonStringArgKind.String => [_name switch
        {
            "EqualsIgnoreCase" or "ContainsIgnoreCase" => "other",
            "RemovePrefix" => "prefix",
            "RemoveSuffix" => "suffix",
            "SubstringBefore" or "SubstringAfter" => "sep",
            _ => "value"
        }],
        CommonStringArgKind.Int => [_name == "Truncate" ? "maxLength" : "count"],
        _ => null
    };
    public override int MinParameterCount => _argKind == CommonStringArgKind.None ? 0 : 1;
    public override int MaxParameterCount => MinParameterCount;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var arg = parameters.Count > 0 ? parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager)) : null;
        return StringMethodsRuntime.Invoke(_name, (StringLangValue)instance, arg, position);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
        if (parameters.Count > 0)
            IlValueBridge.EmitLoadWrapped(parameters[0], ilGenerator, local);
        else
            ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Ldstr, _name);

        var helperName = _returnKind switch
        {
            CommonStringReturnKind.String => nameof(StringMethodsRuntime.InvokeString),
            CommonStringReturnKind.Bool => nameof(StringMethodsRuntime.InvokeBool),
            CommonStringReturnKind.List => nameof(StringMethodsRuntime.InvokeList),
            CommonStringReturnKind.Object => nameof(StringMethodsRuntime.InvokeObject),
            CommonStringReturnKind.Tuple => nameof(StringMethodsRuntime.InvokeTuple),
            _ => throw new InvalidOperationException()
        };
        var helper = typeof(StringMethodsRuntime).GetMethod(helperName, BindingFlags.Public | BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return _returnKind switch
        {
            CommonStringReturnKind.String => typeof(string),
            CommonStringReturnKind.Bool => typeof(bool),
            CommonStringReturnKind.List => typeof(ListLangValue),
            CommonStringReturnKind.Object => typeof(object),
            CommonStringReturnKind.Tuple => typeof(TupleLangValue),
            _ => typeof(object)
        };
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var receiver = instance as string ?? throw new ArgumentException("实例必须是 string 类型");
        var arg = arguments.Length > 0 ? WrapVmArgument(arguments[0]) : null;
        var result = StringMethodsRuntime.Invoke(_name, StringLangValue.Create(receiver), arg, new SourcePosition());
        return _returnKind switch
        {
            CommonStringReturnKind.String => ((StringLangValue)result).Value,
            CommonStringReturnKind.Bool => ((BoolLangValue)result).Value,
            CommonStringReturnKind.List => IlValueBridge.Unwrap(result),
            CommonStringReturnKind.Object => IlValueBridge.Unwrap(result),
            CommonStringReturnKind.Tuple => result,
            _ => IlValueBridge.Unwrap(result)
        };
    }

    private LangValueType? WrapVmArgument(object? value)
    {
        switch (_argKind)
        {
            case CommonStringArgKind.String:
                return value switch
                {
                    string text => new StringLangValue(text),
                    StringLangValue langString => langString,
                    _ => throw new TypeError(new SourcePosition(), $"{_name} 方法的参数必须是字符串类型")
                };
            case CommonStringArgKind.Int:
                return value switch
                {
                    int number => new IntLangValue(number),
                    long number => new IntLangValue((int)number),
                    IntLangValue langInt => langInt,
                    _ => throw new TypeError(new SourcePosition(), $"{_name} 方法的参数必须是整数类型")
                };
            default:
                return null;
        }
    }
}

public static class StringMethodsRuntime
{
    public static LangValueType Invoke(string operation, StringLangValue instance, LangValueType? arg,
        SourcePosition position)
    {
        var text = instance.Value;
        switch (operation)
        {
            case "ToIntOrNull":
            {
                var value = CommonTextRuntime.ParseIntOrNull(text);
                return value is null ? NullLangValue.Instance : new IntLangValue(value.Value, position);
            }
            case "ToDoubleOrNull":
            {
                var value = CommonTextRuntime.ParseDoubleOrNull(text);
                return value is null ? NullLangValue.Instance : new DoubleLangValue(value.Value, position);
            }
            case "ToBoolOrNull":
            {
                var value = CommonTextRuntime.ParseBoolOrNull(text);
                return value is null ? NullLangValue.Instance : new BoolLangValue(value.Value, position);
            }
            case "TryToInt":
            {
                var value = CommonTextRuntime.ParseIntOrNull(text);
                return CreateTuple(value is not null, value is null ? NullLangValue.Instance : new IntLangValue(value.Value, position));
            }
            case "TryToDouble":
            {
                var value = CommonTextRuntime.ParseDoubleOrNull(text);
                return CreateTuple(value is not null, value is null ? NullLangValue.Instance : new DoubleLangValue(value.Value, position));
            }
            case "TryToBool":
            {
                var value = CommonTextRuntime.ParseBoolOrNull(text);
                return CreateTuple(value is not null, value is null ? NullLangValue.Instance : new BoolLangValue(value.Value, position));
            }
            case "IsBlank":
                return new BoolLangValue(CommonTextRuntime.IsBlank(text), position);
            case "EqualsIgnoreCase":
                return new BoolLangValue(string.Equals(text, RequireString(arg, operation, position),
                    StringComparison.OrdinalIgnoreCase), position);
            case "ContainsIgnoreCase":
                return new BoolLangValue(text.Contains(RequireString(arg, operation, position),
                    StringComparison.OrdinalIgnoreCase), position);
            case "RemovePrefix":
                return new StringLangValue(CommonTextRuntime.RemovePrefix(text, RequireString(arg, operation, position)), position);
            case "RemoveSuffix":
                return new StringLangValue(CommonTextRuntime.RemoveSuffix(text, RequireString(arg, operation, position)), position);
            case "SubstringBefore":
                return new StringLangValue(CommonTextRuntime.SubstringBefore(text, RequireString(arg, operation, position), position), position);
            case "SubstringAfter":
                return new StringLangValue(CommonTextRuntime.SubstringAfter(text, RequireString(arg, operation, position), position), position);
            case "Lines":
                return new ListLangValue(CommonTextRuntime.Lines(text)
                    .Select(line => (LangValueType)new StringLangValue(line, position)).ToList(), position: position);
            case "Indent":
                return new StringLangValue(CommonTextRuntime.Indent(text, RequireInt(arg, operation, position), position), position);
            case "Truncate":
                return new StringLangValue(CommonTextRuntime.Truncate(text, RequireInt(arg, operation, position), position), position);
            default:
                throw new InvalidOperationException($"未知字符串操作: {operation}");
        }
    }

    public static string InvokeString(LangValueType instance, LangValueType? arg, string operation) =>
        ((StringLangValue)Invoke(operation, RequireReceiver(instance), arg, new SourcePosition())).Value;

    public static bool InvokeBool(LangValueType instance, LangValueType? arg, string operation) =>
        ((BoolLangValue)Invoke(operation, RequireReceiver(instance), arg, new SourcePosition())).Value;

    public static ListLangValue InvokeList(LangValueType instance, LangValueType? arg, string operation) =>
        (ListLangValue)Invoke(operation, RequireReceiver(instance), arg, new SourcePosition());

    public static object? InvokeObject(LangValueType instance, LangValueType? arg, string operation)
    {
        var result = Invoke(operation, RequireReceiver(instance), arg, new SourcePosition());
        return result is NullLangValue ? null : IlValueBridge.Unwrap(result);
    }

    public static TupleLangValue InvokeTuple(LangValueType instance, LangValueType? arg, string operation) =>
        (TupleLangValue)Invoke(operation, RequireReceiver(instance), arg, new SourcePosition());

    private static StringLangValue RequireReceiver(LangValueType instance) =>
        instance as StringLangValue ?? throw new ArgumentException("实例必须是 string 类型");

    private static string RequireString(LangValueType? arg, string operation, SourcePosition position) =>
        arg is StringLangValue s
            ? s.Value
            : throw new TypeError(position, $"{operation} 方法的参数必须是字符串类型");

    private static int RequireInt(LangValueType? arg, string operation, SourcePosition position) =>
        arg is IntLangValue i
            ? i.Value
            : throw new TypeError(position, $"{operation} 方法的参数必须是整数类型");

    private static TupleLangValue CreateTuple(bool success, LangValueType value)
    {
        var tuple = new TupleLangValue([new BoolLangValue(success), value]);
        tuple.ItemValues.Add(new BoolLangValue(success));
        tuple.ItemValues.Add(value);
        return tuple;
    }
}
