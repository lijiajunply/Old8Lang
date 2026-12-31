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

    /// <summary>字段名 → 声明该实例字段的类或 Mixin 及其字节码文件，用于查找运行期默认值初始化函数。</summary>
    internal Dictionary<string, DeferredFieldOwner> DeferredFieldOwners { get; set; } =
        new(StringComparer.Ordinal);

    /// <summary>
    /// 继承链上是否存在 init 专用属性 setter：只有这类类在构造阶段需要维护属性初始化守卫。
    /// </summary>
    public bool RequiresPropertyInitGuard { get; set; }

    /// <summary>
    /// 需要检查「缺少必填属性」的槽位下标；空表示该类没有 required 标记字段。
    /// </summary>
    public int[] RequiredMarkerSlotIndices { get; set; } = [];

    /// <summary>
    /// 从子类到基类的类元数据；只供序列化等读取公开成员的功能使用。
    /// </summary>
    public IReadOnlyList<ClassMetadata> Hierarchy { get; init; } = [];

    /// <summary>
    /// 继承链上声明的公开实例成员，首次使用时计算，不影响实例创建。
    /// </summary>
    public PublicMembers Public => field ??= new PublicMembers(Hierarchy);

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

/// <summary>延迟字段默认值的精确声明者：类名/Mixin 引用与其所属字节码文件。</summary>
internal sealed record DeferredFieldOwner(
    string OwnerName,
    string SourceName,
    BytecodeFile File,
    FieldMetadata Field,
    MixinMetadata? Mixin);

/// <summary>
/// 类的公开实例成员：从基类到子类排列，同名成员以最靠近子类的声明为准
/// </summary>
internal sealed class PublicMembers
{
    private readonly HashSet<string> _declaredFields;

    public PublicMembers(IReadOnlyList<ClassMetadata> hierarchy)
    {
        _declaredFields = [.. hierarchy.SelectMany(type => type.Fields).Select(field => field.Name)];
        FieldNames = Collect(hierarchy, static type => type.Fields
            .Select(field => (field.Name, field.AccessModifier == AccessModifier.Public && !field.IsStatic)));
        PropertyNames = Collect(hierarchy, static type => type.Methods
            .Where(method => method.Name.StartsWith(AST.PropertyRuntime.GetterPrefix, StringComparison.Ordinal))
            .Select(method => (method.Name[AST.PropertyRuntime.GetterPrefix.Length..],
                method.AccessModifier == AccessModifier.Public && !method.IsStatic)));
    }

    public string[] FieldNames { get; }

    public string[] PropertyNames { get; }

    /// <summary>字段是否在继承链中声明（不论访问级别）；混入的字段返回 <c>false</c></summary>
    public bool Declares(string fieldName) => _declaredFields.Contains(fieldName);

    private static string[] Collect(
        IReadOnlyList<ClassMetadata> hierarchy,
        Func<ClassMetadata, IEnumerable<(string Name, bool IsPublic)>> select)
    {
        var visibility = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var (name, isPublic) in hierarchy.SelectMany(select))
        {
            visibility.TryAdd(name, isPublic);
        }

        return
        [
            .. hierarchy.Reverse().SelectMany(select).Select(member => member.Name)
                .Distinct(StringComparer.Ordinal).Where(name => visibility[name])
        ];
    }
}
