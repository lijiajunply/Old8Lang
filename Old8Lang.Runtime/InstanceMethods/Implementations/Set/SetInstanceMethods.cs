using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.Set;

/// <summary>Set 对象方法的注册与执行桥接，解释器、IL 与虚拟机共享同一实现。</summary>
public sealed class SetInstanceMethod : BaseInstanceMethod
{
    private readonly string[] _names;
    private readonly string[]? _parameterNames;
    private readonly int _minParameterCount;
    private readonly int _maxParameterCount;
    private readonly Type _returnType;

    public SetInstanceMethod(string[] names, int minParameterCount, int maxParameterCount, Type returnType,
        string[]? parameterNames = null)
    {
        _names = names;
        _minParameterCount = minParameterCount;
        _maxParameterCount = maxParameterCount;
        _returnType = returnType;
        _parameterNames = parameterNames;
    }

    public override string[] Names => _names;
    public override Type TargetType => typeof(SetLangValue);
    public override string[]? ParameterNames => _parameterNames;
    public override int MinParameterCount => _minParameterCount;
    public override int MaxParameterCount => _maxParameterCount;
    public override Type? DeclaredReturnType => _returnType;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var set = (SetLangValue)instance;
        var arguments = EvaluateParameters(parameters, manager);
        return set.InvokeMethod(PrimaryName, arguments, position);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters) =>
        _returnType == typeof(object) ? typeof(LangValueType) : _returnType;

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var set = (SetLangValue)instance!;
        var languageArguments = new List<LangValueType>(arguments.Length);
        foreach (var argument in arguments)
            languageArguments.Add(argument is LangValueType value ? value : LangValueType.ObjToValue(argument));

        var result = set.InvokeMethod(PrimaryName, languageArguments, new SourcePosition());
        return result switch
        {
            VoidLangValue or NullLangValue => null,
            IntLangValue intValue => intValue.Value,
            DoubleLangValue doubleValue => doubleValue.Value,
            BoolLangValue boolValue => boolValue.Value,
            StringLangValue stringValue => stringValue.Value,
            CharLangValue charValue => charValue.Value,
            SetLangValue setValue => setValue,
            _ => IlValueBridge.Unwrap(result)
        };
    }

    public static void RegisterAll(InstanceMethodRegistry registry)
    {
        var voidType = typeof(void);
        var valueType = typeof(LangValueType);
        registry.Register(new SetInstanceMethod(["Add", "add"], 1, 1, typeof(bool), ["item"]));
        registry.Register(new SetInstanceMethod(["Remove", "remove"], 1, 1, typeof(bool), ["item"]));
        registry.Register(new SetInstanceMethod(["Contains", "contains"], 1, 1, typeof(bool), ["item"]));
        registry.Register(new SetInstanceMethod(["Clear", "clear"], 0, 0, voidType));
        registry.Register(new SetInstanceMethod(["Count", "count"], 0, 0, typeof(int)));
        registry.Register(new SetInstanceMethod(["ToList", "toList", "tolist"], 0, 0, valueType));
        registry.Register(new SetInstanceMethod(["Union", "union"], 1, 1, valueType, ["other"]));
        registry.Register(new SetInstanceMethod(["Intersect", "intersect"], 1, 1, valueType, ["other"]));
        registry.Register(new SetInstanceMethod(["Except", "except"], 1, 1, valueType, ["other"]));
        registry.Register(new SetInstanceMethod(["SymmetricExcept", "symmetricExcept", "symmetricexcept"],
            1, 1, valueType, ["other"]));
        registry.Register(new SetInstanceMethod(["IsSubsetOf", "isSubsetOf", "issubsetof"],
            1, 1, typeof(bool), ["other"]));
        registry.Register(new SetInstanceMethod(["IsSupersetOf", "isSupersetOf", "issupersetof"],
            1, 1, typeof(bool), ["other"]));
    }
}
