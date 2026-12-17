using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Visitor;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>IsNullOrEmpty / IsNullOrWhiteSpace：只接受 string 或 null。</summary>
public sealed class CommonStringNullCheckFunction : BaseGlobalFunction
{
    private readonly string _name;
    private readonly bool _whiteSpace;

    public CommonStringNullCheckFunction(string name, bool whiteSpace)
    {
        _name = name;
        _whiteSpace = whiteSpace;
    }

    public override string[] Names => [_name];
    public override string[]? ParameterNames => ["value"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager,
        SourcePosition position)
    {
        var value = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        return new BoolLangValue(Check(value, position, _whiteSpace));
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator,
        LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(parameters[0], ilGenerator, local);
        ilGenerator.Emit(OpCodes.Ldc_I4, _whiteSpace ? 1 : 0);
        var helper = typeof(CommonStringNullCheckFunction).GetMethod(nameof(CheckIl),
            BindingFlags.Public | BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) =>
        typeof(bool);

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        var value = arguments.Length > 0 ? arguments[0] : null;
        if (value is null) return true;
        if (value is string s) return _whiteSpace ? string.IsNullOrWhiteSpace(s) : s.Length == 0;
        throw new TypeError(new SourcePosition(), $"{_name} 只接受 string 或 null，实际得到 {value.GetType().Name}");
    }

    public static bool CheckIl(LangValueType? value, int whiteSpace) =>
        Check(value, new SourcePosition(), whiteSpace != 0);

    private static bool Check(LangValueType? value, SourcePosition position, bool whiteSpace = false) =>
        CheckCore(value, whiteSpace, position);

    private static bool CheckCore(LangValueType? value, bool whiteSpace, SourcePosition position)
    {
        if (value is null or NullLangValue) return true;
        if (value is StringLangValue text)
            return whiteSpace ? string.IsNullOrWhiteSpace(text.Value) : text.Value.Length == 0;
        throw new TypeError(position, $"{(whiteSpace ? "IsNullOrWhiteSpace" : "IsNullOrEmpty")} 只接受 string 或 null，实际得到 {value.TypeToString()}");
    }
}
