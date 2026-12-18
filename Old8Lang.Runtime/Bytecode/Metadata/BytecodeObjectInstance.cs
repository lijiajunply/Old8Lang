using System.Runtime.CompilerServices;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.Bytecode.Metadata;

/// <summary>
/// 字节码对象实例 - 用于虚拟机中存储类实例数据。
/// 将非热路径的字典/Mixin/接口视图收纳到惰性 <see cref="ExtraState"/>，
/// 并在 1~2 字段的常见小对象上通过内联子类消除额外的 <c>VmValue[]</c> 堆分配。
/// </summary>
public class BytecodeObjectInstance
{
    private sealed class ExtraState
    {
        public string? ClassNameOverride;
        public Dictionary<string, object?>? Fields;
        public List<string>? Mixins;
        public List<string>? Interfaces;
    }

    private ExtraState? _extra;

    /// <summary>类名</summary>
    public string ClassName
    {
        get => _extra?.ClassNameOverride ?? Metadata?.Name ?? string.Empty;
        set
        {
            if (Metadata != null && string.Equals(Metadata.Name, value, StringComparison.Ordinal) && _extra?.ClassNameOverride == null)
            {
                return;
            }

            GetOrCreateExtra().ClassNameOverride = value;
        }
    }

    internal ClassMetadata? Metadata { get; init; }

    internal ClassInstanceLayout? Layout { get; }

    internal VmValue[]? FieldSlots { get; }

    internal virtual int SlotCount => FieldSlots?.Length ?? 0;

    internal bool HasFieldsDictionary => _extra?.Fields != null;

    public BytecodeObjectInstance(string className)
    {
        _extra = new ExtraState { ClassNameOverride = className };
    }

    internal BytecodeObjectInstance(ClassMetadata metadata, ClassInstanceLayout layout, VmValue[]? fieldSlots)
    {
        Metadata = metadata;
        Layout = layout;
        FieldSlots = fieldSlots;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal virtual VmValue GetSlotUnchecked(int slotIndex) => FieldSlots![slotIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal virtual void SetSlotUnchecked(int slotIndex, VmValue value) => FieldSlots![slotIndex] = value;

    private ExtraState GetOrCreateExtra() => _extra ??= new ExtraState();

    /// <summary>
    /// 字段值字典（兼容公开视图）。
    /// 热路径未访问此属性时不分配 <see cref="Dictionary{TKey, TValue}"/>；
    /// 首次访问时从槽位物化，之后与槽位保持同步。
    /// </summary>
    public Dictionary<string, object?> Fields
    {
        get
        {
            if (_extra?.Fields is { } existing)
            {
                return existing;
            }

            var extra = GetOrCreateExtra();
            if (Layout != null && SlotCount > 0)
            {
                var names = Layout.FieldNames;
                var dict = new Dictionary<string, object?>(names.Length, StringComparer.Ordinal);
                for (int i = 0; i < names.Length; i++)
                {
                    dict[names[i]] = GetSlotUnchecked(i).ToObject();
                }

                extra.Fields = dict;
                return dict;
            }

            extra.Fields = new Dictionary<string, object?>();
            return extra.Fields;
        }
        set => GetOrCreateExtra().Fields = value;
    }

    /// <summary>应用的Mixin列表（按需物化）</summary>
    public List<string> Mixins
    {
        get
        {
            if (_extra?.Mixins is { } existing)
            {
                return existing;
            }

            var extra = GetOrCreateExtra();
            extra.Mixins = Layout is { Mixins.Length: > 0 }
                ? new List<string>(Layout.Mixins)
                : [];
            return extra.Mixins;
        }
        set => GetOrCreateExtra().Mixins = value;
    }

    /// <summary>实现的接口列表（按需物化）</summary>
    public List<string> Interfaces
    {
        get
        {
            if (_extra?.Interfaces is { } existing)
            {
                return existing;
            }

            var extra = GetOrCreateExtra();
            extra.Interfaces = Layout is { Interfaces.Length: > 0 }
                ? new List<string>(Layout.Interfaces)
                : [];
            return extra.Interfaces;
        }
        set => GetOrCreateExtra().Interfaces = value;
    }

    internal bool HasMixins => _extra?.Mixins != null ? _extra.Mixins.Count > 0 : Layout is { Mixins.Length: > 0 };

    internal IReadOnlyList<string> FastMixins =>
        _extra?.Mixins != null ? _extra.Mixins : (Layout?.Mixins ?? Array.Empty<string>());

    internal bool TryGetFieldVmValue(string fieldName, out VmValue value)
    {
        var fields = _extra?.Fields;
        if (fields != null)
        {
            if (fields.TryGetValue(fieldName, out var objVal))
            {
                value = VmValue.FromObject(objVal);
                return true;
            }

            value = default;
            return false;
        }

        if (Layout != null && SlotCount > 0 && Layout.TryGetSlotIndex(fieldName, out int slotIndex))
        {
            value = GetSlotUnchecked(slotIndex);
            return true;
        }

        value = default;
        return false;
    }

    internal bool HasField(string fieldName)
    {
        var fields = _extra?.Fields;
        if (fields != null)
        {
            return fields.ContainsKey(fieldName);
        }

        return Layout != null && Layout.TryGetSlotIndex(fieldName, out _);
    }

    internal void SetFieldSlotValue(int slotIndex, string fieldName, VmValue value)
    {
        if ((uint)slotIndex < (uint)SlotCount)
        {
            SetSlotUnchecked(slotIndex, value);
        }

        if (_extra?.Fields is { } fields)
        {
            fields[fieldName] = value.ToObject();
        }
    }

    internal bool TrySetFieldVmValue(string fieldName, VmValue value)
    {
        if (Layout != null && SlotCount > 0 && Layout.TryGetSlotIndex(fieldName, out int slotIndex))
        {
            SetSlotUnchecked(slotIndex, value);
            if (_extra?.Fields is { } existingFields)
            {
                existingFields[fieldName] = value.ToObject();
            }

            return true;
        }

        if (_extra?.Fields is { } fields && fields.ContainsKey(fieldName))
        {
            fields[fieldName] = value.ToObject();
            return true;
        }

        return false;
    }

    internal BytecodeObjectInstance CloneForRecord()
    {
        var clone = new BytecodeObjectInstance(Metadata!, Layout!, new VmValue[SlotCount]);
        for (int i = 0; i < SlotCount; i++)
            clone.SetSlotUnchecked(i, GetSlotUnchecked(i));
        if (_extra is not null)
        {
            var extra = clone.GetOrCreateExtra();
            extra.ClassNameOverride = _extra.ClassNameOverride;
            if (_extra.Fields is { } fields)
                extra.Fields = new Dictionary<string, object?>(fields, StringComparer.Ordinal);
            if (_extra.Mixins is { } mixins)
                extra.Mixins = new List<string>(mixins);
            if (_extra.Interfaces is { } interfaces)
                extra.Interfaces = new List<string>(interfaces);
        }
        return clone;
    }

    internal void SetRecordField(string fieldName, VmValue value)
    {
        if (TrySetFieldVmValue(fieldName, value))
            return;
        Fields[fieldName] = value.ToObject();
    }

    public override string ToString()
    {
        if (Metadata is { IsRecord: true })
            return FormatRecord(new HashSet<object>(ReferenceEqualityComparer.Instance), 0);
        return $"{ClassName} instance";
    }

    internal string FormatRecord(HashSet<object> seen, int depth)
    {
        var metadata = Metadata;
        if (metadata is not { IsRecord: true })
            return $"{ClassName} instance";
        if (depth >= 12)
            return $"<{metadata.Name} ...>";
        if (!seen.Add(this))
            return $"<{metadata.Name} ...>";

        try
        {
            var builder = new StringBuilder();
            if (metadata.IsUnion &&
                Old8Lang.Execution.UnionRuntime.TryGetUnionParts(this, out var unionClass,
                    out var unionTag, out var unionTags, out var unionPayload))
            {
                builder.Append(unionClass).Append('.').Append(unionTag);
                var tagDef = unionTags.FirstOrDefault(tag => tag.Name == unionTag);
                var arity = tagDef?.Fields.Count ?? 0;
                if (arity > 0)
                {
                    builder.Append('(');
                    for (var index = 0; index < arity; index++)
                    {
                        if (index > 0) builder.Append(", ");
                        var payloadValue = index < unionPayload.Count ? unionPayload[index] : null;
                        builder.Append(FormatRecordValueText(payloadValue, seen, depth + 1));
                    }
                    builder.Append(')');
                }
                return builder.ToString();
            }
            builder.Append(metadata.Name).Append('(');
            for (int i = 0; i < metadata.RecordFields.Count; i++)
            {
                if (i > 0) builder.Append(", ");
                var fieldName = metadata.RecordFields[i].Name;
                builder.Append(fieldName).Append(": ");
                object? value = null;
                TryGetFieldVmValue(PropertyRuntime.BackingFieldName(fieldName), out var vmValue);
                if (Layout != null && SlotCount > 0 && Layout.TryGetSlotIndex(PropertyRuntime.BackingFieldName(fieldName), out _))
                    value = vmValue.ToObject();
                else if (Fields.TryGetValue(PropertyRuntime.BackingFieldName(fieldName), out var raw))
                    value = raw;
                FormatRecordValue(builder, value, seen, depth + 1);
            }

            builder.Append(')');
            return builder.ToString();
        }
        finally
        {
            seen.Remove(this);
        }
    }

    private static void FormatRecordValue(StringBuilder builder, object? value, HashSet<object> seen, int depth)
    {
        builder.Append(FormatRecordValueText(value, seen, depth));
    }

    private static string FormatRecordValueText(object? value, HashSet<object> seen, int depth)
    {
        if (depth > 12)
            return "...";
        switch (value)
        {
            case null:
                return "null";
            case string text:
                return $"\"{text.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
            case bool flag:
                return flag ? "true" : "false";
            case BytecodeObjectInstance { Metadata: { IsRecord: true } } nested:
                return nested.FormatRecord(seen, depth);
            case System.Collections.IDictionary dict:
                if (!seen.Add(value)) return "{...}";
                try
                {
                    var entries = new List<string>();
                    foreach (System.Collections.DictionaryEntry entry in dict)
                        entries.Add($"{FormatRecordValueText(entry.Key, seen, depth + 1)}: {FormatRecordValueText(entry.Value, seen, depth + 1)}");
                    return "{" + string.Join(", ", entries) + "}";
                }
                finally
                {
                    seen.Remove(value);
                }
            case System.Collections.IEnumerable sequence:
                if (!seen.Add(value)) return "[...]";
                try
                {
                    var items = new List<string>();
                    foreach (var item in sequence)
                        items.Add(FormatRecordValueText(item, seen, depth + 1));
                    return "[" + string.Join(", ", items) + "]";
                }
                finally
                {
                    seen.Remove(value);
                }
            case Old8Lang.AST.Expression.LangValueType lang:
                return lang.ToString();
            default:
                return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "null";
        }
    }

    public override bool Equals(object? obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj is not BytecodeObjectInstance other) return false;
        if (Metadata is not { IsRecord: true } leftMeta ||
            other.Metadata is not { IsRecord: true } rightMeta)
            return false;
        if (leftMeta.IsUnion || rightMeta.IsUnion)
        {
            if (!leftMeta.IsUnion || !rightMeta.IsUnion) return false;
            if (!UnionIdentityEquals(leftMeta.UnionIdentity, rightMeta.UnionIdentity)) return false;
            if (!leftMeta.UnionTypeArguments.SequenceEqual(rightMeta.UnionTypeArguments, StringComparer.Ordinal))
                return false;
            if (!Old8Lang.Execution.UnionRuntime.TryGetUnionParts(this, out _, out var leftTag,
                    out _, out var leftPayload) ||
                !Old8Lang.Execution.UnionRuntime.TryGetUnionParts(other, out _, out var rightTag,
                    out _, out var rightPayload))
                return false;
            if (!string.Equals(leftTag, rightTag, StringComparison.Ordinal)) return false;
            if (leftPayload.Count != rightPayload.Count) return false;
            for (var i = 0; i < leftPayload.Count; i++)
            {
                if (!RecordFieldEquals(leftPayload[i], rightPayload[i]))
                    return false;
            }
            return true;
        }
        if (!ReferenceEquals(leftMeta, rightMeta)) return false;
        if (leftMeta.RecordFields.Count != rightMeta.RecordFields.Count) return false;

        foreach (var field in leftMeta.RecordFields)
        {
            var backing = PropertyRuntime.BackingFieldName(field.Name);
            Fields.TryGetValue(backing, out var leftValue);
            other.Fields.TryGetValue(backing, out var rightValue);
            if (!RecordFieldEquals(leftValue, rightValue))
                return false;
        }

        return true;
    }

    private static bool UnionIdentityEquals(object left, object right) =>
        ReferenceEquals(left, right) ||
        (left is string leftText && right is string rightText
            ? string.Equals(leftText, rightText, StringComparison.Ordinal)
            : Equals(left, right));

    private static bool RecordFieldEquals(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        if (left is BytecodeObjectInstance { Metadata: { IsRecord: true } } ||
            right is BytecodeObjectInstance { Metadata: { IsRecord: true } })
            return left is BytecodeObjectInstance leftRecord &&
                   leftRecord.Metadata is { IsRecord: true } &&
                   leftRecord.Equals(right);
        if (left.GetType() != right.GetType()) return false;
        if (left is string or bool or char or byte or sbyte or short or ushort or
            int or uint or long or ulong or float or double or decimal or EnumLangValue)
            return left.Equals(right);
        return ReferenceEquals(left, right);
    }

    public override int GetHashCode()
    {
        if (Metadata is not { IsRecord: true } metadata)
            return base.GetHashCode();

        var hash = new HashCode();
        if (metadata.IsUnion &&
            Old8Lang.Execution.UnionRuntime.TryGetUnionParts(this, out _, out var unionTag,
                out _, out var unionPayload))
        {
            hash.Add(metadata.UnionIdentity is string identityText
                ? StringComparer.Ordinal.GetHashCode(identityText)
                : RuntimeHelpers.GetHashCode(metadata.UnionIdentity));
            foreach (var typeArgument in metadata.UnionTypeArguments)
                hash.Add(StringComparer.Ordinal.GetHashCode(typeArgument));
            hash.Add(StringComparer.Ordinal.GetHashCode(unionTag));
            foreach (var payload in unionPayload)
                hash.Add(RecordFieldHash(payload));
            return hash.ToHashCode();
        }
        hash.Add(RuntimeHelpers.GetHashCode(metadata));
        foreach (var field in metadata.RecordFields)
        {
            object? value = null;
            if (Layout != null && SlotCount > 0 &&
                Layout.TryGetSlotIndex(PropertyRuntime.BackingFieldName(field.Name), out var slot))
                value = GetSlotUnchecked(slot).ToObject();
            else
                Fields.TryGetValue(PropertyRuntime.BackingFieldName(field.Name), out value);
            hash.Add(RecordFieldHash(value));
        }
        return hash.ToHashCode();
    }

    private static int RecordFieldHash(object? value)
    {
        return value switch
        {
            null => 0,
            string s => StringComparer.Ordinal.GetHashCode(s),
            bool b => b ? 1 : 0,
            int i => i,
            long l => l.GetHashCode(),
            double d => d.GetHashCode(),
            char c => c.GetHashCode(),
            EnumLangValue e => HashCode.Combine(e.EnumTypeName, e.Value),
            BytecodeObjectInstance { Metadata: { IsRecord: true } } nested => nested.GetHashCode(),
            _ => RuntimeHelpers.GetHashCode(value)
        };
    }
}

internal sealed class Inline1BytecodeObjectInstance(
    ClassMetadata metadata,
    ClassInstanceLayout layout,
    VmValue slot0)
    : BytecodeObjectInstance(metadata, layout, null)
{
    private VmValue _slot0 = slot0;

    internal override int SlotCount => 1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal override VmValue GetSlotUnchecked(int slotIndex) => _slot0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal override void SetSlotUnchecked(int slotIndex, VmValue value) => _slot0 = value;
}

internal sealed class Inline2BytecodeObjectInstance(
    ClassMetadata metadata,
    ClassInstanceLayout layout,
    VmValue slot0,
    VmValue slot1)
    : BytecodeObjectInstance(metadata, layout, null)
{
    private VmValue _slot0 = slot0;
    private VmValue _slot1 = slot1;

    internal override int SlotCount => 2;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal override VmValue GetSlotUnchecked(int slotIndex) => slotIndex == 0 ? _slot0 : _slot1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal override void SetSlotUnchecked(int slotIndex, VmValue value)
    {
        if (slotIndex == 0)
        {
            _slot0 = value;
        }
        else
        {
            _slot1 = value;
        }
    }
}
