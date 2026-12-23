using Old8Lang.AST;
using Old8Lang.Error;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime;

internal static class IlRecordInstanceRuntimeHelper
{
    public static bool TryGetPositionalItems(IlClassInstance record,
        out IReadOnlyList<object?> items, out string? typeName)
    {
        typeName = record.ClassName;
        var fields = record.RecordFields ?? [];
        items = [.. fields.Select(field => IlRecordIntrinsics.ReadField(record, field.Name))];
        return true;
    }

    public static IReadOnlyList<(string Name, string Type)> GetFieldDefinitions(IlClassInstance record) =>
        [.. (record.RecordFields ?? []).Select(field => (field.Name, field.Type))];

    public static bool TryGetField(IlClassInstance record, string fieldName, out object? value)
    {
        var fields = record.RecordFields;
        if (fields is null || !fields.Any(field => string.Equals(field.Name, fieldName, StringComparison.Ordinal)))
        {
            value = null;
            return false;
        }

        value = IlRecordIntrinsics.ReadField(record, fieldName);
        return true;
    }

    public static object ApplyUpdates(IlClassInstance clone, string[] names, object?[] values,
        SourcePosition position)
    {
        var fields = clone.RecordFields ?? [];
        for (var index = 0; index < names.Length; index++)
        {
            var field = fields.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, names[index], StringComparison.Ordinal));
            if (!fields.Any(candidate => string.Equals(candidate.Name, names[index], StringComparison.Ordinal)))
            {
                throw new InvalidOperationError(position,
                    $"record 不存在可更新的主字段 '{names[index]}'（不允许更新计算属性或未知成员）");
            }

            if (!RecordRuntime.MatchesDeclaredType(field.Type, values[index]))
            {
                throw new InvalidOperationError(position,
                    $"record 字段 '{names[index]}' 类型为 {field.Type}，不能更新为 {values[index]?.GetType().Name ?? "null"}");
            }
        }

        for (var index = 0; index < names.Length; index++)
        {
            if (!clone.TrySetField(PropertyRuntime.BackingFieldName(names[index]), values[index]))
            {
                throw new InvalidOperationError(position, $"record 主字段 '{names[index]}' 缺少隐藏存储");
            }
        }

        RecordRuntime.ValidateIlRecordInvariants(clone);
        return clone;
    }
}
