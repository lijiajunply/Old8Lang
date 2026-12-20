using Old8Lang.Bytecode.Core;

namespace Old8Lang.Bytecode.Metadata;

/// <summary>
/// 预计算的字节码类实例扁平布局，用于：
/// 1. O(1) 槽位化字段读写（避免 <see cref="Dictionary{TKey, TValue}"/> 哈希查找与值类型装箱）；
/// 2. 零集合分配的对象实例化（复用预计算默认槽位模板、接口列表与 Mixin 列表）；
/// 3. 零分配的类继承/接口/Mixin 类型匹配（<see cref="IsAssignableTo"/>）。
/// </summary>
internal sealed class ClassInstanceLayout
{
    public readonly ClassMetadata Class;
    public readonly string[] FieldNames;
    public readonly Dictionary<string, int> FieldSlotByName;
    public readonly VmValue[] DefaultSlots;
    public readonly object?[] RawDefaultObjects;
    public readonly int[] MutableDefaultSlotIndices;
    public readonly string[] Interfaces;
    public readonly string[] Mixins;
    public readonly string[] AssignableTypeNames;

    /// <summary>
    /// 非常量字段默认值的运行期求值计划（由虚拟机在首次分配实例时填充）。
    /// null 表示尚未确定；虚拟机用私有哨兵对象标记「已确定且无需运行期求值」。
    /// </summary>
    internal object? DeferredFieldDefaultsPlan { get; set; }

    /// <summary>
    /// 继承链上是否存在 init 专用属性 setter：只有这类类在构造阶段需要维护属性初始化守卫。
    /// </summary>
    public bool RequiresPropertyInitGuard { get; set; }

    /// <summary>
    /// 需要检查「缺少必填属性」的槽位下标；空表示该类没有 required 标记字段。
    /// </summary>
    public int[] RequiredMarkerSlotIndices { get; set; } = [];

    public ClassInstanceLayout(
        ClassMetadata classMetadata,
        string[] fieldNames,
        Dictionary<string, int> fieldSlotByName,
        VmValue[] defaultSlots,
        object?[] rawDefaultObjects,
        int[] mutableDefaultSlotIndices,
        string[] interfaces,
        string[] mixins,
        string[] assignableTypeNames)
    {
        Class = classMetadata;
        FieldNames = fieldNames;
        FieldSlotByName = fieldSlotByName;
        DefaultSlots = defaultSlots;
        RawDefaultObjects = rawDefaultObjects;
        MutableDefaultSlotIndices = mutableDefaultSlotIndices;
        Interfaces = interfaces;
        Mixins = mixins;
        AssignableTypeNames = assignableTypeNames;
    }

    public int FieldCount => FieldNames.Length;

    public bool TryGetSlotIndex(string fieldName, out int slotIndex) =>
        FieldSlotByName.TryGetValue(fieldName, out slotIndex);

    public bool IsAssignableTo(string typeName)
    {
        var names = AssignableTypeNames;
        for (int i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], typeName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
