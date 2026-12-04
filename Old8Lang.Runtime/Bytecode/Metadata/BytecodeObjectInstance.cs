using Old8Lang.Bytecode.Core;

namespace Old8Lang.Bytecode.Metadata;

/// <summary>
/// 字节码对象实例 - 用于虚拟机中存储类实例数据
/// </summary>
public class BytecodeObjectInstance
{
    private Dictionary<string, object?>? _fields;
    private List<string>? _mixins;
    private List<string>? _interfaces;

    /// <summary>类名</summary>
    public string ClassName { get; set; }

    internal ClassMetadata? Metadata { get; init; }

    internal ClassInstanceLayout? Layout { get; }

    internal VmValue[]? FieldSlots { get; }

    internal bool HasFieldsDictionary => _fields != null;

    public BytecodeObjectInstance(string className)
    {
        ClassName = className;
    }

    internal BytecodeObjectInstance(ClassMetadata metadata, ClassInstanceLayout layout, VmValue[]? fieldSlots)
    {
        ClassName = metadata.Name;
        Metadata = metadata;
        Layout = layout;
        FieldSlots = fieldSlots;
    }

    /// <summary>
    /// 字段值字典（兼容公开视图）。
    /// 热路径未访问此属性时不分配 <see cref="Dictionary{TKey, TValue}"/>；
    /// 首次访问时从 <see cref="FieldSlots"/> 物化，之后与槽位保持同步。
    /// </summary>
    public Dictionary<string, object?> Fields
    {
        get
        {
            if (_fields != null)
            {
                return _fields;
            }

            if (Layout != null && FieldSlots != null)
            {
                var names = Layout.FieldNames;
                var dict = new Dictionary<string, object?>(names.Length, StringComparer.Ordinal);
                for (int i = 0; i < names.Length; i++)
                {
                    dict[names[i]] = FieldSlots[i].ToObject();
                }

                _fields = dict;
                return dict;
            }

            _fields = new Dictionary<string, object?>();
            return _fields;
        }
        set => _fields = value;
    }

    /// <summary>应用的Mixin列表（按需物化）</summary>
    public List<string> Mixins
    {
        get
        {
            if (_mixins != null)
            {
                return _mixins;
            }

            _mixins = Layout is { Mixins.Length: > 0 }
                ? new List<string>(Layout.Mixins)
                : [];
            return _mixins;
        }
        set => _mixins = value;
    }

    /// <summary>实现的接口列表（按需物化）</summary>
    public List<string> Interfaces
    {
        get
        {
            if (_interfaces != null)
            {
                return _interfaces;
            }

            _interfaces = Layout is { Interfaces.Length: > 0 }
                ? new List<string>(Layout.Interfaces)
                : [];
            return _interfaces;
        }
        set => _interfaces = value;
    }

    internal bool HasMixins => _mixins != null ? _mixins.Count > 0 : Layout is { Mixins.Length: > 0 };

    internal IReadOnlyList<string> FastMixins =>
        _mixins != null ? _mixins : (Layout?.Mixins ?? Array.Empty<string>());

    internal bool TryGetFieldVmValue(string fieldName, out VmValue value)
    {
        if (_fields != null)
        {
            if (_fields.TryGetValue(fieldName, out var objVal))
            {
                value = VmValue.FromObject(objVal);
                return true;
            }

            value = default;
            return false;
        }

        if (Layout != null && FieldSlots != null && Layout.TryGetSlotIndex(fieldName, out int slotIndex))
        {
            value = FieldSlots[slotIndex];
            return true;
        }

        value = default;
        return false;
    }

    internal bool HasField(string fieldName)
    {
        if (_fields != null)
        {
            return _fields.ContainsKey(fieldName);
        }

        return Layout != null && Layout.TryGetSlotIndex(fieldName, out _);
    }

    internal void SetFieldSlotValue(int slotIndex, string fieldName, VmValue value)
    {
        if (FieldSlots != null && (uint)slotIndex < (uint)FieldSlots.Length)
        {
            FieldSlots[slotIndex] = value;
        }

        if (_fields != null)
        {
            _fields[fieldName] = value.ToObject();
        }
    }

    internal bool TrySetFieldVmValue(string fieldName, VmValue value)
    {
        if (Layout != null && FieldSlots != null && Layout.TryGetSlotIndex(fieldName, out int slotIndex))
        {
            FieldSlots[slotIndex] = value;
            if (_fields != null)
            {
                _fields[fieldName] = value.ToObject();
            }

            return true;
        }

        if (_fields != null && _fields.ContainsKey(fieldName))
        {
            _fields[fieldName] = value.ToObject();
            return true;
        }

        return false;
    }

    public override string ToString()
    {
        return $"{ClassName} instance";
    }
}
