using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.AST.Statement;

namespace Old8Lang.AST.Expression.AnyValues;

/// <summary>
/// 类型元数据 - 存储类定义信息（类似C#的Type）
/// 与实例数据完全分离，所有实例共享同一份元数据
/// </summary>
public class ClassMetadata(
    string className,
    string? parentClassName = null,
    List<string>? interfaceNames = null,
    List<string>? mixinNames = null,
    bool isInterface = false,
    bool isAbstract = false,
    bool isMixin = false,
    bool isRecord = false,
    RecordTypeInfo? recordType = null,
    bool isUnion = false,
    List<UnionTagSyntax>? unionTags = null,
    object? unionIdentity = null,
    IReadOnlyList<string>? unionTypeArguments = null)
{
    /// <summary>
    /// 类名
    /// </summary>
    public string ClassName { get; } = className;

    /// <summary>
    /// 父类名称（单一继承）
    /// </summary>
    public string? ParentClassName { get; } = parentClassName;

    /// <summary>生成此元数据的类型模板（用于解析声明处捕获的父类模板）。</summary>
    internal TypeTemplate? SourceTemplate { get; set; }

    /// <summary>
    /// 接口名称列表
    /// </summary>
    public List<string> InterfaceNames { get; } = interfaceNames ?? [];

    /// <summary>
    /// Mixin 名称列表
    /// </summary>
    public List<string> MixinNames { get; } = mixinNames ?? [];

    /// <summary>
    /// 方法查找表（类似 C# 的 VTable）
    /// 预计算所有方法的查找信息，实现 O(1) 查找
    /// </summary>
    public MethodTable MethodTable { get; } = new();

    /// <summary>
    /// 字段定义表
    /// 存储所有实例字段的定义信息
    /// </summary>
    public FieldDefinitionTable FieldTable { get; } = new();

    /// <summary>
    /// 静态成员存储
    /// 所有实例共享的静态数据
    /// </summary>
    public Dictionary<string, LangValueType> StaticMembers { get; } = new();

    /// <summary>
    /// 静态成员名集合（字段与方法，含沿继承链继承的静态成员）
    /// 静态成员不进入实例的 MethodTable / FieldTable，反射判断成员是否存在时单独查看这里
    /// </summary>
    public HashSet<string> StaticMemberNames { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 类是否为接口
    /// </summary>
    public bool IsInterface { get; } = isInterface;

    /// <summary>
    /// 类是否为抽象类
    /// </summary>
    public bool IsAbstract { get; } = isAbstract;

    /// <summary>
    /// 类是否为 Mixin
    /// </summary>
    public bool IsMixin { get; } = isMixin;

    /// <summary>是否为 record 声明。</summary>
    public bool IsRecord { get; } = isRecord;

    /// <summary>记录类型身份与主字段描述；非 record 为 null。</summary>
    public RecordTypeInfo? RecordType { get; } = recordType;

    /// <summary>是否为闭合可辨识联合声明。</summary>
    public bool IsUnion { get; } = isUnion;

    /// <summary>联合标签集合（闭合声明）。</summary>
    public List<UnionTagSyntax> UnionTags { get; } = unionTags ?? [];

    /// <summary>类型声明身份（跨泛型特化共享、按模块声明隔离）。</summary>
    public object UnionIdentity { get; } = unionIdentity ?? new object();

    /// <summary>当前泛型特化的类型实参名（按声明顺序）。</summary>
    public IReadOnlyList<string> UnionTypeArguments { get; } = unionTypeArguments ?? [];

    /// <summary>类型不变量契约（仅带 invariant 的普通类）。</summary>
    public Runtime.Contracts.BoundClassContract? Contract { get; internal set; }

    /// <summary>
    /// 继承深度缓存
    /// 用于优化继承链遍历
    /// </summary>
    internal int? InheritanceDepth;

    /// <summary>
    /// 获取继承深度（0表示无父类，1表示直接继承，以此类推）
    /// </summary>
    public int GetInheritanceDepth(VariateManager manager)
    {
        if (InheritanceDepth.HasValue)
            return InheritanceDepth.Value;

        if (ParentClassName is null)
        {
            InheritanceDepth = 0;
            return 0;
        }

        // 递归计算继承深度
        var parent = SourceTemplate?.ResolveParentTemplate(manager) ??
                     manager.ResolveTypeTemplate(ParentClassName);
        if (parent is { Metadata: not null } parentTemplate)
        {
            InheritanceDepth = 1 + parentTemplate.Metadata.GetInheritanceDepth(manager);
            return InheritanceDepth.Value;
        }

        InheritanceDepth = 0;
        return 0;
    }

    /// <summary>
    /// 判断是否可以赋值给指定类型（继承关系检查）
    /// </summary>
    public bool IsAssignableTo(ClassMetadata targetType, VariateManager manager)
    {
        var targetName = targetType.ClassName;

        // 自身声明：同一类型、直接 implements 的接口、直接 with 的 Mixin
        if ((ClassName == targetName && (SourceTemplate is null || targetType.SourceTemplate is null ||
             Equals(SourceTemplate.DeclarationIdentity, targetType.SourceTemplate.DeclarationIdentity))) ||
            InterfaceNames.Contains(targetName) ||
            MixinNames.Contains(targetName))
        {
            return true;
        }

        // 沿父类名链查模板声明。这里不能沿用父类的 Metadata 属性：
        // 父类元数据是懒构建的，未构建时 `Metadata is not null` 判定会漏掉
        // 「接口由父类实现」的情况，导致 `child is IInterface` 的结果取决于
        // 父类元数据是否恰好已被先前的检查触发构建。
        var parentName = ParentClassName;
        while (parentName is not null)
        {
            if (parentName == targetName)
            {
                return true;
            }

            var parentTemplate = parentName == SourceTemplate?.ParentClassName
                ? SourceTemplate.ResolveParentTemplate(manager)
                : manager.ResolveTypeTemplate(parentName);
            if (parentTemplate is null)
            {
                return false;
            }

            if (parentTemplate.ClassName == targetName ||
                parentTemplate.ImplementsNames.Contains(targetName) ||
                parentTemplate.MixinNames.Contains(targetName))
            {
                return true;
            }

            parentName = parentTemplate.ParentClassName;
        }

        return false;
    }
}