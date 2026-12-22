using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.String;

/// <summary>
/// String.Replace 方法 - 替换字符串
/// </summary>
public class StringReplaceMethod : BaseInstanceMethod
{
    public override string[] Names => ["Replace", "replace"];
    public override Type TargetType => typeof(StringLangValue);
    public override string[] ParameterNames => ["oldValue", "newValue"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var str = (StringLangValue)instance;
        var oldValue = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var newValue = parameters[1].Accept(RuntimeVisitors.CreateInterpreter(manager));

        if (oldValue is not StringLangValue oldStr)
        {
            throw new TypeError(position, $"Replace 方法的第一个参数必须是字符串类型，但实际是 {oldValue.GetType().Name}");
        }

        if (newValue is not StringLangValue newStr)
        {
            throw new TypeError(position, $"Replace 方法的第二个参数必须是字符串类型，但实际是 {newValue.GetType().Name}");
        }

        return new StringLangValue(str.Value.Replace(oldStr.Value, newStr.Value));
    }

    /// <summary>
    /// 辅助方法：替换字符串
    /// </summary>
    public static string ReplaceHelper(LangValueType strValue, LangValueType oldValueValue, LangValueType newValueValue)
    {
        return IlHelperGuards.String(strValue).Value.Replace(IlHelperGuards.String(oldValueValue).Value, IlHelperGuards.String(newValueValue).Value);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is string str && arguments.Length >= 2 &&
            arguments[0] is string oldValue && arguments[1] is string newValue)
        {
            return str.Replace(oldValue, newValue);
        }

        throw new ArgumentException("实例和参数必须是 string 类型");
    }
}
