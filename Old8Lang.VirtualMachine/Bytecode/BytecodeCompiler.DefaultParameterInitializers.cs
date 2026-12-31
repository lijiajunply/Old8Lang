using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Runtime;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    /// <summary>单个形参默认值的编译结果：常量直接填值，非常量记录初始化函数索引。</summary>
    public readonly record struct PreparedParameterDefault(object? ConstantValue, int InitializerIndex);

    /// <summary>
    /// 准备形参默认值：标量字面量保持常量快路径，其余表达式编译成无参初始化函数，
    /// 调用时仅在缺省该实参时求值。函数类型注解落成的伪默认值不参与。
    /// </summary>
    public PreparedParameterDefault PrepareParameterDefault(
        string ownerName,
        int parameterIndex,
        LangExpression? expression,
        List<string>? capturedVars = null,
        IReadOnlyList<string>? initializerParameters = null,
        IReadOnlyList<string>? initializerParameterTypes = null)
    {
        if (expression is null || IsFunctionTypeAnnotation(expression))
            return new PreparedParameterDefault(null, -1);

        if (TryEvaluateScalarDefaultConstant(expression, out var constantValue))
            return new PreparedParameterDefault(constantValue ?? FunctionMetadata.NullDefaultSentinel, -1);

        var body = new BlockStatement([new ReturnStatement(expression, expression.Position)], expression.Position);
        var initializerName =
            $"<default:{ownerName}#{parameterIndex}@{_bytecodeFile.Functions.Count}>";
        var initializer = CompileFunction(
            initializerName,
            initializerParameters is null ? [] : [.. initializerParameters],
            initializerParameterTypes is null ? [] : [.. initializerParameterTypes],
            [],
            body,
            paramsParameterIndex: -1,
            capturedVars: capturedVars,
            returnType: "",
            declarationPosition: expression.Position);
        return new PreparedParameterDefault(null, GetFunctionIndex(initializer));
    }


    /// <summary>
    /// 为函数/方法的一组形参准备默认值表与初始化函数索引表（方法实例形参可在首位插入 this 槽）。
    /// </summary>
    public (List<object?> Values, List<int> Indices) PrepareParameterDefaults(
        string ownerName,
        IReadOnlyList<LangId>? ids,
        List<string>? capturedVars = null,
        bool includeReceiverParameter = false,
        string receiverType = "")
    {
        var values = new List<object?>();
        var indices = new List<int>();
        if (includeReceiverParameter)
        {
            values.Add(null);
            indices.Add(-1);
        }

        if (ids is null)
            return (values, indices);

        var offset = includeReceiverParameter ? 1 : 0;
        for (var i = 0; i < ids.Count; i++)
        {
            var prepared = PrepareParameterDefault(
                ownerName,
                i + offset,
                ids[i].DefaultValue,
                capturedVars,
                includeReceiverParameter ? ["this"] : null,
                includeReceiverParameter ? [receiverType] : null);
            values.Add(prepared.ConstantValue);
            indices.Add(prepared.InitializerIndex);
        }

        return (values, indices);
    }

    private static bool TryEvaluateScalarDefaultConstant(LangExpression expression, out object? value)
    {
        switch (expression)
        {
            case ScalarLiteralExpression literal:
                return TryScalarValue(ScalarLiteralRuntimeValueFactory.Create(literal), out value);
            case IntLangValue intValue:
                value = intValue.Value;
                return true;
            case DoubleLangValue doubleValue:
                value = doubleValue.Value;
                return true;
            case StringLangValue stringValue:
                value = stringValue.Value;
                return true;
            case BoolLangValue boolValue:
                value = boolValue.Value;
                return true;
            case CharLangValue charValue:
                value = charValue.Value;
                return true;
            case NullLangValue:
                value = null;
                return true;
            default:
                value = null;
                return false;
        }
    }

    private static bool TryScalarValue(LangValueType value, out object? result)
    {
        switch (value)
        {
            case IntLangValue intValue:
                result = intValue.Value;
                return true;
            case DoubleLangValue doubleValue:
                result = doubleValue.Value;
                return true;
            case StringLangValue stringValue:
                result = stringValue.Value;
                return true;
            case BoolLangValue boolValue:
                result = boolValue.Value;
                return true;
            case CharLangValue charValue:
                result = charValue.Value;
                return true;
            case NullLangValue:
                result = null;
                return true;
            default:
                result = null;
                return false;
        }
    }
}
