using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端 record 实例的运行期辅助：值相等、哈希/打印与 with 复制。
/// 只处理原生 C# 值与 <see cref="IlClassInstance"/>，不执行 AST。
/// </summary>
public static class IlRecordIntrinsics
{
    public static object? With(object? target, string[] names, object?[] values, SourcePosition position)
    {
        if (target is not IlClassInstance { IsRecordInstance: true })
        {
            throw new InvalidOperationError(position, "with 左值必须是 record 实例");
        }

        var clone = RecordRuntime.CloneIlRecord(target, position);
        return RecordRuntime.ApplyIlRecordUpdates(clone, names, values, position);
    }

    public static bool FieldEquals(object? left, object? right)
    {
        left = Normalize(left);
        right = Normalize(right);
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        if (left is IlClassInstance leftInstance)
        {
            if (leftInstance.IsRecordInstance || leftInstance.IsUnionInstance)
            {
                return leftInstance.Equals(right);
            }

            return ReferenceEquals(left, right);
        }

        if (right is IlClassInstance)
        {
            return false;
        }

        if (left is LangValueType leftLang && right is LangValueType rightLang)
        {
            return leftLang.GetType() == rightLang.GetType() && leftLang.Equal(rightLang);
        }

        if (left is LangValueType || right is LangValueType)
        {
            return false;
        }

        if (IsReferenceContainer(left) || IsReferenceContainer(right))
        {
            return ReferenceEquals(left, right);
        }

        return left.GetType() == right.GetType() && left.Equals(right);
    }

    public static string RecordToString(IlClassInstance instance)
    {
        var fields = instance.RecordFields;
        if (fields is null)
        {
            return instance.ClassName;
        }

        var parts = new List<string>(fields.Count);
        foreach (var field in fields)
        {
            var value = ReadField(instance, field.Name);
            parts.Add($"{field.Name}: {VMValueFormatter.FormatValueForDisplay(value)}");
        }

        return $"{instance.ClassName}({string.Join(", ", parts)})";
    }

    public static object? ReadField(IlClassInstance instance, string name) =>
        instance.TryGetField(PropertyRuntime.BackingFieldName(name), out var value) ? value : null;

    private static object? Normalize(object? value)
    {
        return value switch
        {
            NullLangValue => null,
            BoolLangValue boolValue => boolValue.Value,
            IntLangValue intValue => intValue.Value,
            DoubleLangValue doubleValue => doubleValue.Value,
            StringLangValue stringValue => stringValue.Value,
            CharLangValue charValue => charValue.Value,
            _ => value
        };
    }

    private static bool IsReferenceContainer(object? value) =>
        value is ILangList or IList or IDictionary or Array;
}
