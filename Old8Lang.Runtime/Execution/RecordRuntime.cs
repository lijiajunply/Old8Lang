using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.CompilerServices;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Syntax;
using Old8Lang.Runtime.Contracts;
using Old8Lang.TypeSystem;

namespace Old8Lang.Runtime;

/// <summary>
/// 绑定后的 record 类型描述：声明身份对象 + 主字段（按声明顺序）。
/// 泛型特化复制同一身份对象，但每个实例的泛型实参另行参与相等判断。
/// </summary>
public sealed class RecordTypeInfo(object identity, IReadOnlyList<RecordFieldSyntax> fields)
{
    public object Identity { get; } = identity;
    public IReadOnlyList<RecordFieldSyntax> Fields { get; } = fields;
}

/// <summary>
/// record 在解释器 / IL / 虚拟机之间共享的相等、哈希、打印和 with 复制规则。
/// </summary>
public static partial class RecordRuntime
{
    private const int MaxPrintDepth = 12;
    private static readonly ConditionalWeakTable<Type, RecordTypeInfo> IlRecords = new();
    private static readonly object IlRecordsGate = new();

    public static RecordTypeInfo CreateTypeInfo(IReadOnlyList<RecordFieldSyntax> fields) =>
        new(new object(), fields);

    public static void RegisterIlRecord(Type type, IReadOnlyList<RecordFieldSyntax> fields)
    {
        var info = CreateTypeInfo(fields);
        lock (IlRecordsGate)
        {
            IlRecords.Remove(type);
            IlRecords.Add(type, info);
        }
    }

    public static bool TryGetIlRecord(Type type, out RecordTypeInfo info)
    {
        if (IlRecords.TryGetValue(type, out info!))
            return true;
        // 持久化产物在独立 AssemblyLoadContext/进程中加载时没有编译期静态登记；
        // union 的标签与声明身份由 IlUnionMetadataAttribute 持久化，据此恢复隐藏记录字段视图，
        // 使相等/哈希/打印/JSON 往返在持久化产物中与内存编译产物/解释器/VM 一致。
        if (!UnionRuntime.TryGetIlUnion(type, out var unionInfo))
        {
            info = null!;
            return false;
        }

        var fields = new List<RecordFieldSyntax>
        {
            new(UnionRuntimeSyntax.TagFieldName, "string", default)
        };
        var maxArity = unionInfo.Tags.Count == 0 ? 0 : unionInfo.Tags.Max(tag => tag.Fields.Count);
        for (var i = 0; i < maxArity; i++)
            fields.Add(new RecordFieldSyntax(UnionRuntimeSyntax.ArgFieldName(i), "any", default));
        info = new RecordTypeInfo(unionInfo.Identity, fields);
        lock (IlRecordsGate)
        {
            if (!IlRecords.TryGetValue(type, out var existing))
            {
                IlRecords.Add(type, info);
            }
            else
            {
                info = existing;
            }
        }
        return true;
    }

    public static string BackingName(string propertyName) => PropertyRuntime.BackingFieldName(propertyName);

    /// <summary>声明身份、记录声明与泛型实参相同且所有主字段相等。</summary>
    public static bool Equals(AnyLangValue left, LangValueType? right)
    {
        if (right is not AnyLangValue other || ReferenceEquals(left, other))
            return right is AnyLangValue && ReferenceEquals(left, right);
        if (left.Metadata.RecordType is not { } leftType || other.Metadata.RecordType is not { } rightType)
            return false;
        if (!ReferenceEquals(leftType.Identity, rightType.Identity))
            return false;
        if (!GenericArgumentsEqual(left, other))
            return false;
        var fields = leftType.Fields;
        if (fields.Count != rightType.Fields.Count)
            return false;
        for (var i = 0; i < fields.Count; i++)
        {
            var name = fields[i].Name;
            var a = left.InstanceData.TryGetValue(BackingName(name), out var av) ? av : NullLangValue.Instance;
            var b = other.InstanceData.TryGetValue(BackingName(name), out var bv) ? bv : NullLangValue.Instance;
            if (!FieldValuesEqual(a, b))
                return false;
        }
        return true;
    }

    public static bool GenericArgumentsEqual(AnyLangValue left, AnyLangValue right)
    {
        var a = left.TypeArgumentMapping;
        var b = right.TypeArgumentMapping;
        if (a is null && b is null) return true;
        if (a is null || b is null || a.Count != b.Count) return false;
        foreach (var (key, value) in a)
        {
            if (!b.TryGetValue(key, out var other) || !string.Equals(value.Name, other.Name, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    public static bool FieldValuesEqual(LangValueType? a, LangValueType? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null or NullLangValue || b is null or NullLangValue)
            return (a is null or NullLangValue) && (b is null or NullLangValue);
        if (a is AnyLangValue va)
            return va.Metadata.IsRecord ? va.Equal(b) : ReferenceEquals(a, b);
        if (b is AnyLangValue) return false;
        if (IsScalarValue(a) && IsScalarValue(b))
            return a.GetType() == b.GetType() && a.Equal(b);
        if (IsMutableReferenceValue(a) || IsMutableReferenceValue(b))
            return ReferenceEquals(a, b);
        if (a is ILangList || b is ILangList)
            return ReferenceEquals(a, b);
        return a.Equal(b);
    }

    private static bool IsScalarValue(LangValueType value) => value is
        IntLangValue or DoubleLangValue or StringLangValue or BoolLangValue or CharLangValue;

    private static bool IsMutableReferenceValue(LangValueType value) => value is
        ListLangValue or DictionaryLangValue or ArrayLangValue or TupleLangValue or
        LazySequenceLangValue;

    public static int Hash(AnyLangValue value)
    {
        var type = value.Metadata.RecordType;
        if (type is null) return RuntimeHelpers.GetHashCode(value);
        unchecked
        {
            var hash = RuntimeHelpers.GetHashCode(type.Identity) * 397;
            if (value.TypeArgumentMapping is { Count: > 0 } mapping)
            {
                foreach (var (key, arg) in mapping.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    hash = hash * 31 + StringComparer.Ordinal.GetHashCode(key + ":" + arg.Name);
            }
            foreach (var field in type.Fields)
            {
                var fieldValue = value.InstanceData.TryGetValue(BackingName(field.Name), out var v)
                    ? v : NullLangValue.Instance;
                hash = hash * 31 + FieldHash(fieldValue);
            }
            return hash;
        }
    }

    public static int FieldHash(LangValueType? value)
    {
        if (value is null or NullLangValue) return 0;
        if (value is AnyLangValue record && record.Metadata.IsRecord)
            return Hash(record);
        if (IsScalarValue(value))
        {
            return value switch
            {
                IntLangValue i => i.Value.GetHashCode(),
                DoubleLangValue d => d.Value.GetHashCode(),
                StringLangValue s => s.Value.GetHashCode(StringComparison.Ordinal),
                BoolLangValue b => b.Value.GetHashCode(),
                CharLangValue c => c.Value.GetHashCode(),
                _ => value.GetHashCode()
            };
        }
        if (IsMutableReferenceValue(value) || value is ILangList || value is AnyLangValue)
            return RuntimeHelpers.GetHashCode(value);
        return value.GetHashCode();
    }

    public static string Print(AnyLangValue value)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        return PrintAny(value, 0, visited);
    }

    private static string PrintAny(AnyLangValue value, int depth, HashSet<object> visited)
    {
        if (value.Metadata.IsUnion && UnionRuntime.TryGetUnionParts(value, out var unionClass,
                out var unionTag, out var unionTags, out var unionPayload))
        {
            if (depth > MaxPrintDepth || !visited.Add(value))
                return $"<{unionClass} ...>";
            try
            {
                var tagDef = unionTags.FirstOrDefault(t => t.Name == unionTag);
                var arity = tagDef?.Fields.Count ?? 0;
                var builder = new StringBuilder();
                builder.Append(unionClass).Append('.').Append(unionTag);
                if (arity > 0)
                {
                    builder.Append('(');
                    for (var i = 0; i < arity; i++)
                    {
                        if (i > 0) builder.Append(", ");
                        builder.Append(FormatUnionPayload(i < unionPayload.Count ? unionPayload[i] : NullLangValue.Instance,
                            depth + 1, visited));
                    }
                    builder.Append(')');
                }
                return builder.ToString();
            }
            finally
            {
                visited.Remove(value);
            }
        }
        if (value.Metadata.RecordType is not { } type)
            return value.ToDisplayString();
        if (depth > MaxPrintDepth || !visited.Add(value))
            return $"<{value.Metadata.ClassName} ...>";
        try
        {
            var builder = new StringBuilder();
            builder.Append(value.Metadata.ClassName).Append('(');
            for (var i = 0; i < type.Fields.Count; i++)
            {
                if (i > 0) builder.Append(", ");
                var field = type.Fields[i];
                builder.Append(field.Name).Append(": ");
                var fieldValue = value.InstanceData.TryGetValue(BackingName(field.Name), out var v)
                    ? v : NullLangValue.Instance;
                builder.Append(FormatInterpreterValue(fieldValue, depth + 1, visited));
            }
            builder.Append(')');
            return builder.ToString();
        }
        finally
        {
            visited.Remove(value);
        }
    }

    private static string FormatInterpreterValue(LangValueType value, int depth, HashSet<object> visited)
    {
        if (value is AnyLangValue { Metadata.IsRecord: true } record)
            return PrintAny(record, depth, visited);
        if (depth > MaxPrintDepth)
            return "...";
        if (value is DictionaryLangValue dictionary)
        {
            if (!visited.Add(dictionary)) return "{...}";
            try
            {
                return "{" + string.Join(", ", dictionary.Value.Select(pair =>
                    $"{FormatInterpreterValue(pair.Key, depth + 1, visited)}: {FormatInterpreterValue(pair.Value, depth + 1, visited)}")) + "}";
            }
            finally
            {
                visited.Remove(dictionary);
            }
        }
        if (value is StringLangValue text)
            return text.ToString();
        if (value is ILangList list)
        {
            if (!visited.Add(value)) return "[...]";
            try
            {
                return "[" + string.Join(", ", list.GetItems().Select(item =>
                    FormatInterpreterValue(item, depth + 1, visited))) + "]";
            }
            finally
            {
                visited.Remove(value);
            }
        }
        return value.ToString();
    }


    private static string FormatUnionPayload(object? value, int depth, HashSet<object> visited)
    {
        if (value is null or NullLangValue)
            return "null";
        if (value is LangValueType lang)
            return FormatInterpreterValue(lang, depth, visited);
        if (value is string text)
            return new StringLangValue(text).ToString();
        if (UnionRuntime.TryGetUnionParts(value, out var className, out var tagName, out _, out _))
            return $"{className}.{tagName}";
        return value.ToString() ?? "null";
    }

    /// <summary>按主字段声明顺序暂存 record 解构值；项数必须与模式一致。</summary>
    public static bool TryGetRecordPositionalItems(object? value, out IReadOnlyList<object?> items, out string? typeName)
    {
        items = [];
        typeName = null;
        switch (value)
        {
            case AnyLangValue { Metadata.IsRecord: true } record:
                typeName = record.Metadata.ClassName;
                items = [.. record.Metadata.RecordType!.Fields.Select(f =>
                    (object?)(record.InstanceData.TryGetValue(BackingName(f.Name), out var v) ? v : NullLangValue.Instance))];
                return true;
            case BytecodeObjectInstance { Metadata.IsRecord: true } vmRecord:
                typeName = vmRecord.Metadata.Name;
                items = [.. vmRecord.Metadata.RecordFields.Select(f =>
                {
                    var backing = BackingName(f.Name);
                    if (vmRecord.TryGetFieldVmValue(backing, out var vmValue))
                        return vmValue.ToObject();
                    return vmRecord.Fields.TryGetValue(backing, out var raw) ? raw : null;
                })];
                return true;
            case LangObject ilObject when TryGetIlRecord(ilObject.GetType(), out var ilInfo):
                typeName = ilObject.GetType().Name;
                items = [.. ilInfo.Fields.Select(f => ReadIlRecordField(ilObject, f.Name))];
                return true;
            case Old8Lang.Runtime.IlSupport.IlClassInstance { IsRecordInstance: true } ilRecord:
                return IlRecordInstanceRuntimeHelper.TryGetPositionalItems(ilRecord, out items, out typeName);
            default:
                return false;
        }
    }

    /// <summary>获取 record 的主字段名与类型（按声明顺序）；非 record 返回 null。</summary>
    public static IReadOnlyList<(string Name, string Type)>? GetRecordFieldDefinitions(object? value)
    {
        switch (value)
        {
            case AnyLangValue { Metadata.IsRecord: true } record:
                return record.Metadata.RecordType?.Fields.Select(f => (f.Name, f.Type)).ToArray() ?? [];
            case BytecodeObjectInstance { Metadata.IsRecord: true } vmRecord:
                return [.. vmRecord.Metadata.RecordFields.Select(f => (f.Name, f.TypeName))];
            case LangObject ilObject when TryGetIlRecord(ilObject.GetType(), out var ilInfo):
                return [.. ilInfo.Fields.Select(f => (f.Name, f.Type))];
            case Old8Lang.Runtime.IlSupport.IlClassInstance { IsRecordInstance: true } ilRecord:
                return IlRecordInstanceRuntimeHelper.GetFieldDefinitions(ilRecord);
            default:
                return null;
        }
    }

    public static bool IsRecordValue(object? value) => GetRecordFieldDefinitions(value) is not null;

    /// <summary>按公开主字段名读取 record 字段（用于对象模式解构）。</summary>
    public static bool TryGetRecordField(object? target, string fieldName, out object? value)
    {
        value = null;
        switch (target)
        {
            case AnyLangValue { Metadata.IsRecord: true } record:
                if (record.Metadata.RecordType is not { } type ||
                    !type.Fields.Any(f => string.Equals(f.Name, fieldName, StringComparison.Ordinal)))
                    return false;
                value = record.InstanceData.TryGetValue(BackingName(fieldName), out var iv) ? iv : NullLangValue.Instance;
                return true;
            case BytecodeObjectInstance { Metadata.IsRecord: true } vmRecord:
                if (!vmRecord.Metadata.RecordFields.Any(f => string.Equals(f.Name, fieldName, StringComparison.Ordinal)))
                    return false;
                var backing = BackingName(fieldName);
                if (vmRecord.TryGetFieldVmValue(backing, out var vmValue))
                    value = vmValue.ToObject();
                else if (vmRecord.Fields.TryGetValue(backing, out var raw))
                    value = raw;
                else
                    value = null;
                return true;
            case LangObject ilObject when TryGetIlRecord(ilObject.GetType(), out var ilInfo):
                if (!ilInfo.Fields.Any(f => string.Equals(f.Name, fieldName, StringComparison.Ordinal)))
                    return false;
                value = ReadIlRecordField(ilObject, fieldName);
                return true;
            case Old8Lang.Runtime.IlSupport.IlClassInstance { IsRecordInstance: true } ilRecord:
                return IlRecordInstanceRuntimeHelper.TryGetField(ilRecord, fieldName, out value);
            default:
                return false;
        }
    }

    private static object? ReadIlRecordField(LangObject instance, string fieldName)
    {
        var type = instance.GetType();
        var backing = type.GetField(BackingName(fieldName),
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.FlattenHierarchy);
        if (backing is not null)
            return backing.GetValue(instance);
        var getter = type.GetMethod(PropertyRuntime.GetterPrefix + fieldName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
        if (getter is not null)
            return getter.Invoke(instance, null);
        return null;
    }

    public static void ValidateUpdateName(IReadOnlyList<RecordFieldSyntax> fields, string name, SourcePosition position)
    {
        if (!fields.Any(f => string.Equals(f.Name, name, StringComparison.Ordinal)))
            throw new InvalidOperationError(position, $"record 不存在可更新的主字段 '{name}'（不允许更新计算属性或未知成员）");
    }

    public static bool MatchesDeclaredType(string? typeName, object? value)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return true;
        // 别名、字面量、精化与强类型字段须与构造时采用同一套约束校验。
        if (TypeAliasRuntime.MayRequireValidation(typeName))
            return TypeAliasRuntime.SatisfiesAnnotation(typeName, value);
        var normalized = typeName.Trim();
        var nullable = normalized.EndsWith('?');
        if (nullable) normalized = normalized[..^1].Trim();
        if (value is null or NullLangValue)
            return nullable || normalized.ToLowerInvariant() is "any" or "object" or "dynamic" or "void" or "null";
        if (normalized.ToLowerInvariant() is "any" or "object" or "dynamic" or "") return true;
        var unwrapped = value switch
        {
            IntLangValue i => i.Value,
            DoubleLangValue d => d.Value,
            StringLangValue s => s.Value,
            BoolLangValue b => b.Value,
            CharLangValue c => c.Value,
            NullLangValue => null,
            _ => value
        };
        return normalized.ToLowerInvariant() switch
        {
            "int" or "int32" or "integer" or "long" or "int64" or "short" or "byte" =>
                unwrapped is byte or sbyte or short or ushort or int or uint or long or ulong,
            "double" or "float" or "number" or "decimal" =>
                unwrapped is float or double or decimal or byte or sbyte or short or ushort or int or uint or long or ulong,
            "string" or "str" => unwrapped is string,
            "bool" or "boolean" => unwrapped is bool,
            "char" => unwrapped is char,
            _ => true
        };
    }

    public static AnyLangValue CloneInterpreterRecord(LangValueType target, SourcePosition position)
    {
        if (target is not AnyLangValue source || !source.Metadata.IsRecord)
            throw new InvalidOperationError(position, "with 左值必须是 record 实例");
        var clone = new AnyLangValue(source.ClassId, source.Metadata, source.Position)
        {
            TypeArgumentMapping = source.TypeArgumentMapping
        };
        foreach (var (key, value) in source.InstanceData)
            clone.InstanceData[key] = value;
        clone.InstanceScope.Interpreter = source.InstanceScope.Interpreter;
        clone.InstanceScope.StandardLibraries = source.InstanceScope.StandardLibraries;
        clone.InstanceScope.AddImportInfoRange(source.InstanceScope.ImportInfos);
        return clone;
    }

    public static AnyLangValue ApplyInterpreterRecordUpdates(
        AnyLangValue clone,
        IReadOnlyList<(string Name, LangValueType Value, SourcePosition Position)> updates)
    {
        var fields = clone.Metadata.RecordType?.Fields ?? [];
        foreach (var update in updates)
        {
            ValidateUpdateName(fields, update.Name, update.Position);
            var field = fields.First(f => string.Equals(f.Name, update.Name, StringComparison.Ordinal));
            if (!MatchesDeclaredType(field.Type, update.Value))
                throw new InvalidOperationError(update.Position,
                    $"record 字段 '{update.Name}' 类型为 {field.Type}，不能更新为 {update.Value.GetType().Name}");
        }
        foreach (var update in updates)
            clone.InstanceData[BackingName(update.Name)] = update.Value;
        ValidateInterpreterRecordInvariants(clone, updates.Count > 0 ? updates[^1].Position : clone.Position);
        return clone;
    }



    public static object CloneIlRecord(object? target) => CloneIlRecord(target, new SourcePosition());

    public static object ApplyIlRecordUpdates(object clone, string[] names, object?[] values) =>
        ApplyIlRecordUpdates(clone, names, values, new SourcePosition());

    public static object CloneVmRecord(object? target) => CloneVmRecord(target, new SourcePosition());

    public static object ApplyVmRecordUpdates(object clone, object?[] nameValuePairs) =>
        ApplyVmRecordUpdates(clone, nameValuePairs, new SourcePosition());

    public static object CloneIlRecord(object? target, SourcePosition position)
    {
        if (target is Old8Lang.Runtime.IlSupport.IlClassInstance { IsRecordInstance: true } ilRecord)
            return ilRecord.CloneRecord();
        if (target is not LangObject langObject || !IlRecords.TryGetValue(target.GetType(), out _))
            throw new InvalidOperationError(position, "with 左值必须是 record 实例");
        var cloneMethod = typeof(object).GetMethod("MemberwiseClone",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        return cloneMethod.Invoke(langObject, null)!;
    }

    public static object ApplyIlRecordUpdates(object clone, string[] names, object?[] values, SourcePosition position)
    {
        if (clone is Old8Lang.Runtime.IlSupport.IlClassInstance { IsRecordInstance: true } ilRecord)
            return IlRecordInstanceRuntimeHelper.ApplyUpdates(ilRecord, names, values, position);
        if (clone is not LangObject || !IlRecords.TryGetValue(clone.GetType(), out var info))
            throw new InvalidOperationError(position, "with 左值必须是 record 实例");
        for (int i = 0; i < names.Length; i++)
        {
            if (!info.Fields.Any(f => string.Equals(f.Name, names[i], StringComparison.Ordinal)))
                throw new InvalidOperationError(position, $"record 不存在可更新的主字段 '{names[i]}'（不允许更新计算属性或未知成员）");
            var field = info.Fields.First(f => string.Equals(f.Name, names[i], StringComparison.Ordinal));
            if (!MatchesDeclaredType(field.Type, values[i]))
                throw new InvalidOperationError(position, $"record 字段 '{names[i]}' 类型为 {field.Type}，不能更新为 {values[i]?.GetType().Name ?? "null"}");
        }
        for (int i = 0; i < names.Length; i++)
        {
            var backing = clone.GetType().GetField(BackingName(names[i]),
                BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic);
            if (backing is null)
                throw new InvalidOperationError(position, $"record 主字段 '{names[i]}' 缺少隐藏存储");
            var value = values[i];
            if (value is LangValueType langValue)
            {
                value = langValue switch
                {
                    NullLangValue => null,
                    IntLangValue iv => iv.Value,
                    DoubleLangValue dv => dv.Value,
                    StringLangValue sv => sv.Value,
                    BoolLangValue bv => bv.Value,
                    CharLangValue cv => cv.Value,
                    _ => langValue
                };
            }
            if (value is not null && backing.FieldType != typeof(object) && !backing.FieldType.IsInstanceOfType(value))
                value = Convert.ChangeType(value, Nullable.GetUnderlyingType(backing.FieldType) ?? backing.FieldType,
                    System.Globalization.CultureInfo.InvariantCulture);
            backing.SetValue(clone, value);
        }
        ValidateIlRecordInvariants(clone);
        return clone;
    }

    internal static void ValidateIlRecordInvariants(object clone)
    {
        var method = clone.GetType().GetMethod("__checkInvariant",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (method is null)
            return;
        try
        {
            method.Invoke(clone, null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }

    public static object CloneVmRecord(object? target, SourcePosition position)
    {
        if (target is not BytecodeObjectInstance { Metadata: { IsRecord: true } } record)
            throw new InvalidOperationError(position, "with 左值必须是 record 实例");
        return record.CloneForRecord();
    }

    public static object ApplyVmRecordUpdates(object clone, object?[] nameValuePairs, SourcePosition position)
    {
        if (clone is not BytecodeObjectInstance { Metadata: { IsRecord: true } metadata } record)
            throw new InvalidOperationError(position, "with 左值必须是 record 实例");
        if (nameValuePairs.Length % 2 != 0)
            throw new InvalidOperationError(position, "record with 更新参数不完整");
        for (int i = 0; i < nameValuePairs.Length; i += 2)
        {
            var name = nameValuePairs[i]?.ToString() ?? "";
            if (!metadata.RecordFields.Any(f => string.Equals(f.Name, name, StringComparison.Ordinal)))
                throw new InvalidOperationError(position, $"record 不存在可更新的主字段 '{name}'（不允许更新计算属性或未知成员）");
            var field = metadata.RecordFields.First(f => string.Equals(f.Name, name, StringComparison.Ordinal));
            if (!MatchesDeclaredType(field.TypeName, nameValuePairs[i + 1]))
                throw new InvalidOperationError(position, $"record 字段 '{name}' 类型为 {field.TypeName}，不能更新为 {nameValuePairs[i + 1]?.GetType().Name ?? "null"}");
        }
        for (int i = 0; i < nameValuePairs.Length; i += 2)
        {
            var name = nameValuePairs[i]?.ToString() ?? "";
            record.SetRecordField(BackingName(name), VmValue.FromObject(nameValuePairs[i + 1]));
        }
        ValidateVmRecordInvariants(record, position);
        return record;
    }



    /// <summary>IL LangObject record 相等（反射按已登记的主字段名读取隐藏存储）。</summary>
    public static bool LangObjectEquals(LangObject left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (right is null || right is not LangObject other) return false;
        var leftType = left.GetType();
        if (!IlRecords.TryGetValue(leftType, out var info)) return false;
        if (other.GetType() != leftType) return false;
        foreach (var field in info.Fields)
        {
            var a = GetIlBackingValue(left, field.Name);
            var b = GetIlBackingValue(other, field.Name);
            if (!IlFieldEquals(a, b)) return false;
        }
        return true;
    }

    public static int LangObjectHash(LangObject value)
    {
        var type = value.GetType();
        if (!IlRecords.TryGetValue(type, out var info)) return RuntimeHelpers.GetHashCode(value);
        unchecked
        {
            var hash = type.GUID.GetHashCode() * 397;
            foreach (var field in info.Fields)
                hash = hash * 31 + IlFieldHash(GetIlBackingValue(value, field.Name));
            return hash;
        }
    }

    public static string LangObjectToString(LangObject value)
    {
        var type = value.GetType();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (UnionRuntime.TryGetUnionParts(value, out var unionClass, out var unionTag, out var unionTags,
                out var unionPayload))
            return FormatIlUnion(value, unionClass, unionTag, unionTags, unionPayload, 0, visited);
        if (!IlRecords.TryGetValue(type, out var info))
            return value.ToString() ?? type.Name;
        return PrintIl(value, type, info, 0, visited);
    }

    private static string FormatIlUnion(
        LangObject value,
        string unionClass,
        string unionTag,
        IReadOnlyList<UnionTagSyntax> unionTags,
        IReadOnlyList<object?> unionPayload,
        int depth,
        HashSet<object> visited)
    {
        if (depth > MaxPrintDepth || !visited.Add(value))
            return $"<{unionClass} ...>";
        try
        {
            var tagDef = unionTags.FirstOrDefault(t => t.Name == unionTag);
            var arity = tagDef?.Fields.Count ?? 0;
            var builder = new StringBuilder();
            builder.Append(unionClass).Append('.').Append(unionTag);
            if (arity > 0)
            {
                builder.Append('(');
                for (var i = 0; i < arity; i++)
                {
                    if (i > 0) builder.Append(", ");
                    builder.Append(FormatIlUnionPayload(i < unionPayload.Count ? unionPayload[i] : null,
                        depth + 1, visited));
                }
                builder.Append(')');
            }
            return builder.ToString();
        }
        finally
        {
            visited.Remove(value);
        }
    }

    private static string PrintIl(LangObject value, Type type, RecordTypeInfo info, int depth, HashSet<object> visited)
    {
        if (UnionRuntime.TryGetUnionParts(value, out var unionClass, out var unionTag, out var unionTags,
                out var unionPayload))
            return FormatIlUnion(value, unionClass, unionTag, unionTags, unionPayload, depth, visited);
        if (depth > MaxPrintDepth || !visited.Add(value))
            return $"<{type.Name} ...>";
        try
        {
            var builder = new StringBuilder();
            builder.Append(type.Name).Append('(');
            for (var i = 0; i < info.Fields.Count; i++)
            {
                if (i > 0) builder.Append(", ");
                var field = info.Fields[i];
                builder.Append(field.Name).Append(": ");
                var fieldValue = GetIlBackingValue(value, field.Name);
                if (fieldValue is LangObject nested && IlRecords.TryGetValue(nested.GetType(), out var nestedInfo))
                    builder.Append(PrintIl(nested, nested.GetType(), nestedInfo, depth + 1, visited));
                else
                    builder.Append(FormatIlValue(fieldValue, depth + 1, visited));
            }
            builder.Append(')');
            return builder.ToString();
        }
        finally
        {
            visited.Remove(value);
        }
    }

    private static string FormatIlUnionPayload(object? value, int depth, HashSet<object> visited)
    {
        if (value is null or NullLangValue) return "null";
        if (UnionRuntime.TryGetUnionParts(value, out var unionClass, out var unionTag, out _, out _))
            return $"{unionClass}.{unionTag}";
        return FormatIlValue(value, depth, visited);
    }

    private static string FormatIlValue(object? value, int depth, HashSet<object> visited)
    {
        if (depth > MaxPrintDepth)
            return "...";
        switch (value)
        {
            case null:
                return "null";
            case string text:
                return $"\"{text.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
            case bool flag:
                return flag ? "true" : "false";
            case LangObject obj when IlRecords.TryGetValue(obj.GetType(), out var nestedInfo):
                return PrintIl(obj, obj.GetType(), nestedInfo, depth, visited);
            case LangValueType lang:
                return FormatInterpreterValue(lang, depth, visited);
            case System.Collections.IDictionary dict:
                if (!visited.Add(value)) return "{...}";
                try
                {
                    var entries = new List<string>();
                    foreach (System.Collections.DictionaryEntry entry in dict)
                        entries.Add($"{FormatIlValue(entry.Key, depth + 1, visited)}: {FormatIlValue(entry.Value, depth + 1, visited)}");
                    return "{" + string.Join(", ", entries) + "}";
                }
                finally
                {
                    visited.Remove(value);
                }
            case System.Collections.IEnumerable sequence:
                if (!visited.Add(value)) return "[...]";
                try
                {
                    var items = new List<string>();
                    foreach (var item in sequence)
                        items.Add(FormatIlValue(item, depth + 1, visited));
                    return "[" + string.Join(", ", items) + "]";
                }
                finally
                {
                    visited.Remove(value);
                }
            case LangObject obj:
                return obj.ToString() ?? obj.GetType().Name;
            default:
                return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "null";
        }
    }

    private static object? GetIlBackingValue(LangObject value, string propertyName)
    {
        var type = value.GetType();
        var field = type.GetField(BackingName(propertyName),
            BindingFlags.Instance | BindingFlags.Public |
            BindingFlags.NonPublic);
        return field?.GetValue(value);
    }

    private static bool IlFieldEquals(object? a, object? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        if (a is LangObject leftObject && b is LangObject rightObject)
            return IlRecords.TryGetValue(leftObject.GetType(), out _) &&
                   IlRecords.TryGetValue(rightObject.GetType(), out _) &&
                   LangObjectEquals(leftObject, rightObject);
        if (a is LangObject || b is LangObject) return false;
        if (a is string || b is string)
            return a is string leftText && b is string rightText &&
                   string.Equals(leftText, rightText, StringComparison.Ordinal);
        if (a is System.Collections.IEnumerable || b is System.Collections.IEnumerable)
            return ReferenceEquals(a, b);
        if (a is LangValueType la) return la.Equal(LangValueType.ObjToValue(b));
        if (b is LangValueType lb) return LangValueType.ObjToValue(a).Equal(lb);
        return Equals(a, b);
    }

    private static int IlFieldHash(object? value)
    {
        if (value is null) return 0;
        if (value is LangObject obj)
            return IlRecords.TryGetValue(obj.GetType(), out _) ? LangObjectHash(obj) : RuntimeHelpers.GetHashCode(obj);
        if (value is string text)
            return text.GetHashCode(StringComparison.Ordinal);
        if (value is System.Collections.IEnumerable)
            return RuntimeHelpers.GetHashCode(value);
        if (value is LangValueType lang)
            return FieldHash(lang);
        return value.GetHashCode();
    }
}
