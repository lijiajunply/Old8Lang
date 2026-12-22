using System.Reflection.Emit;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>NestedIndexAccess 的 IL 元组字段访问辅助（含超过 7 元的 Rest 递归展开）。</summary>
internal static class NestedIndexAccessIlHelper
{
    internal static void LoadValueTupleField(NestedIndexAccess node, ILGenerator ilGenerator, Type tupleType, int index)
    {
        if (index < 0)
        {
            throw new InvalidOperationError(node, $"元组索引不能为负数: {index}");
        }

        // 如果索引在前 7 个元素范围内
        if (index < 7)
        {
            var fieldName = node.GetValueTupleFieldName(index);
            var fieldInfo = tupleType.GetField(fieldName);
            if (fieldInfo != null)
            {
                ilGenerator.Emit(OpCodes.Ldfld, fieldInfo);
                return;
            }

            throw new InvalidOperationError(node, $"找不到元组字段: {fieldName}");
        }

        // 如果索引超过 7，需要递归访问 Rest 字段
        var restField = tupleType.GetField("Rest");
        if (restField == null)
        {
            throw new InvalidOperationError(node, $"元组索引越界: {index}，当前元组类型: {tupleType.Name}");
        }

        // 加载 Rest 字段
        ilGenerator.Emit(OpCodes.Ldfld, restField);

        // 递归加载 Rest 中的字段
        var restType = restField.FieldType;
        if (restType.FullName?.StartsWith("System.ValueTuple") == true)
        {
            LoadValueTupleField(node, ilGenerator, restType, index - 7);
        }
        else
        {
            throw new InvalidOperationError(node, $"Rest 字段类型不是 ValueTuple: {restType.Name}");
        }
    }
}
