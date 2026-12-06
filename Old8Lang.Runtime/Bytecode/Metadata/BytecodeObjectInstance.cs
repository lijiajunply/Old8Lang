using System.Runtime.CompilerServices;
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

    public override string ToString()
    {
        return $"{ClassName} instance";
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
