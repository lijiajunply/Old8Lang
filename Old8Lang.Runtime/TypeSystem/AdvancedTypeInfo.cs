using System.Collections.Concurrent;
using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 联合类型：一个值可能属于多个成员类型（int | string）。
/// 成员会扁平化并去重；只有一个成员时由 <see cref="Create"/> 折叠回该成员。
/// </summary>
public sealed class UnionTypeInfo : ITypeInfo
{
    /// <summary>
    /// 联合成员类型。
    /// </summary>
    public IReadOnlyList<ITypeInfo> Members { get; }

    public string Name { get; }

    public bool IsClassType => false;

    public ITypeInfo? BaseType { get; }

    public UnionTypeInfo(IReadOnlyList<ITypeInfo> members)
    {
        var flattened = new List<ITypeInfo>();
        foreach (var member in members)
        {
            if (member is UnionTypeInfo union)
            {
                flattened.AddRange(union.Members);
            }
            else if (member is not VoidTypeInfo)
            {
                flattened.Add(member);
            }
        }

        Members = flattened
            .GroupBy(member => member.Name, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();

        Name = string.Join(" | ", Members.Select(member => member.Name));
        BaseType = null;
    }

    /// <summary>
    /// 创建联合类型；单成员直接返回该成员，空集合返回 void。
    /// </summary>
    public static ITypeInfo Create(IEnumerable<ITypeInfo> members)
    {
        var list = members.ToList();
        var flattened = list
            .SelectMany(member => member is UnionTypeInfo union ? union.Members : [member])
            .Where(member => member is not VoidTypeInfo)
            .GroupBy(member => member.Name, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();

        return flattened.Count switch
        {
            0 => VoidTypeInfo.Instance,
            1 => flattened[0],
            _ => new UnionTypeInfo(flattened)
        };
    }

    /// <summary>
    /// 去掉指定成员后的剩余类型；没有剩余则返回 void。
    /// </summary>
    public ITypeInfo Without(string memberName)
    {
        return Create(Members.Where(member => !string.Equals(member.Name, memberName, StringComparison.Ordinal)));
    }

    public bool IsCompatibleWith(ITypeInfo other)
    {
        if (other.Name == Name) return true;
        if (other is AnyTypeInfo || other is NullTypeInfo) return true;
        return Members.Any(member => member.IsCompatibleWith(other));
    }

    public ConcurrentDictionary<string, LangValueType> GetMembers(VariateManager manager) => [];

    public override string ToString() => Name;
}

/// <summary>
/// 可空类型：基础类型加上 null。
/// </summary>
public sealed class NullableTypeInfo(ITypeInfo underlyingType) : ITypeInfo
{
    /// <summary>
    /// 非 null 时的基础类型。
    /// </summary>
    public ITypeInfo UnderlyingType { get; } = underlyingType;

    public string Name { get; } = underlyingType.Name + "?";

    public bool IsClassType => UnderlyingType.IsClassType;

    public ITypeInfo? BaseType => UnderlyingType.BaseType;

    public bool IsCompatibleWith(ITypeInfo other)
    {
        if (other is NullTypeInfo or AnyTypeInfo) return true;
        if (other is NullableTypeInfo nullable) return UnderlyingType.IsCompatibleWith(nullable.UnderlyingType);
        return UnderlyingType.IsCompatibleWith(other);
    }

    public ConcurrentDictionary<string, LangValueType> GetMembers(VariateManager manager) =>
        UnderlyingType.GetMembers(manager);

    public override string ToString() => Name;
}

/// <summary>
/// null 字面量的类型。
/// </summary>
public sealed class NullTypeInfo : ITypeInfo
{
    public static NullTypeInfo Instance { get; } = new();

    private NullTypeInfo()
    {
    }

    public string Name => "null";

    public bool IsClassType => false;

    public ITypeInfo? BaseType => null;

    public bool IsCompatibleWith(ITypeInfo other)
    {
        return other is not VoidTypeInfo;
    }

    public ConcurrentDictionary<string, LangValueType> GetMembers(VariateManager manager) => [];

    public override string ToString() => Name;
}

/// <summary>
/// void 类型（没有返回值的表达式、空分支）。
/// </summary>
public sealed class VoidTypeInfo : ITypeInfo
{
    public static VoidTypeInfo Instance { get; } = new();

    private VoidTypeInfo()
    {
    }

    public string Name => "void";

    public bool IsClassType => false;

    public ITypeInfo? BaseType => null;

    public bool IsCompatibleWith(ITypeInfo other) => other is VoidTypeInfo;

    public ConcurrentDictionary<string, LangValueType> GetMembers(VariateManager manager) => [];

    public override string ToString() => Name;
}

/// <summary>
/// 动态类型（任何值）。
/// </summary>
public sealed class AnyTypeInfo : ITypeInfo
{
    public static AnyTypeInfo Instance { get; } = new();

    private AnyTypeInfo()
    {
    }

    public string Name => "any";

    public bool IsClassType => false;

    public ITypeInfo? BaseType => null;

    public bool IsCompatibleWith(ITypeInfo other) => true;

    public ConcurrentDictionary<string, LangValueType> GetMembers(VariateManager manager) => [];

    public override string ToString() => Name;
}
