using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.Bytes;

/// <summary>Bytes 对象方法的注册与执行桥接，解释器、IL 与虚拟机共享同一实现。</summary>
public sealed class BytesInstanceMethod : BaseInstanceMethod
{
    private readonly string[] _names;
    private readonly string[]? _parameterNames;
    private readonly int _minParameterCount;
    private readonly int _maxParameterCount;
    private readonly Type _returnType;

    public BytesInstanceMethod(string[] names, int minParameterCount, int maxParameterCount, Type returnType,
        string[]? parameterNames = null)
    {
        _names = names;
        _minParameterCount = minParameterCount;
        _maxParameterCount = maxParameterCount;
        _returnType = returnType;
        _parameterNames = parameterNames;
    }

    public override string[] Names => _names;
    public override Type TargetType => typeof(BytesLangValue);
    public override string[]? ParameterNames => _parameterNames;
    public override int MinParameterCount => _minParameterCount;
    public override int MaxParameterCount => _maxParameterCount;
    public override Type? DeclaredReturnType => _returnType;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var bytes = (BytesLangValue)instance;
        var arguments = EvaluateParameters(parameters, manager);
        return bytes.InvokeMethod(PrimaryName, arguments, position);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters) =>
        _returnType == typeof(object) ? typeof(LangValueType) : _returnType;

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var bytes = (BytesLangValue)instance!;
        var languageArguments = new List<LangValueType>(arguments.Length);
        foreach (var argument in arguments)
            languageArguments.Add(argument is LangValueType value ? value : LangValueType.ObjToValue(argument));

        var result = bytes.InvokeMethod(PrimaryName, languageArguments, new SourcePosition());
        return result switch
        {
            VoidLangValue or NullLangValue => null,
            IntLangValue intValue => intValue.Value,
            DoubleLangValue doubleValue => doubleValue.Value,
            BoolLangValue boolValue => boolValue.Value,
            StringLangValue stringValue => stringValue.Value,
            CharLangValue charValue => charValue.Value,
            BytesLangValue bytesValue => bytesValue,
            ListLangValue listValue => listValue,
            _ => IlValueBridge.Unwrap(result)
        };
    }

    public static void RegisterAll(InstanceMethodRegistry registry)
    {
        var valueType = typeof(LangValueType);
        registry.Register(new BytesInstanceMethod(["Concat", "concat"], 1, 1, valueType, ["other"]));
        registry.Register(new BytesInstanceMethod(["Slice", "slice"], 2, 3, valueType, ["start", "end", "step"]));
        registry.Register(new BytesInstanceMethod(["ToUtf8String", "ToUtf8", "toutf8", "toutf8string"],
            0, 0, typeof(string)));
        registry.Register(new BytesInstanceMethod(["ToHex", "tohex"], 0, 0, typeof(string)));
        registry.Register(new BytesInstanceMethod(["ToBase64", "tobase64"], 0, 0, typeof(string)));
        registry.Register(new BytesInstanceMethod(["ToList", "toList", "tolist"], 0, 0, valueType));
    }
}
