using System.Reflection;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 类型合并规则：把多个分支或多个调用点推断出的 CLR 类型合并成一个可发射的类型。
/// </summary>
/// <remarks>
/// 该类的规则是 IL 后端「分支汇合」与「多调用点参数合并」的唯一入口，
/// 避免约束收集器与求解器各自维护一份不一致的实现。
/// 规则：
/// <list type="bullet">
/// <item>空集合 → <see cref="void"/>；</item>
/// <item>忽略不可达分支（<see cref="void"/> 表示无值返回，如 throw 之后的 return；无正常出口标记不承载值）；</item>
/// <item>全部相同 → 该类型（若同时存在 void 分支则退化为 object）；</item>
/// <item>全部数值 → 提升到 <see cref="double"/> 或 <see cref="int"/>；</item>
/// <item>全部引用类型 → 沿 BaseType 找公共基类，找不到用 object；</item>
/// <item>值类型与引用类型混合 → object；</item>
/// <item>其余情况 → object。</item>
/// </list>
/// </remarks>
public static class TypeUnifier
{
    /// <summary>
    /// 合并一组类型，返回可安全承载所有分支值的 CLR 类型。
    /// </summary>
    /// <remarks>
    /// 无正常出口分支（<see cref="NoNormalExitType"/>）不承载值，不参与合并：
    /// 过滤后全部为空时保留标记本身，其余情况按下方既有规则处理其余分支。
    /// </remarks>
    public static Type FindCommonType(IEnumerable<Type?> types)
    {
        var all = types.Where(t => t is not null).Cast<Type>().ToList();

        var rest = all.Where(t => !NoNormalExitType.Is(t)).ToList();
        if (rest.Count == 0)
            return all.Count == 0 ? typeof(void) : NoNormalExitType.Value;

        var sawVoid = rest.Any(t => t == typeof(void));
        var candidates = rest.Where(t => t != typeof(void)).ToList();

        if (candidates.Count == 0)
            return typeof(void);

        if (candidates.All(t => t == candidates[0]))
            return sawVoid ? typeof(object) : candidates[0];

        // 存在无值分支（void）又有值分支时，只能用 object 承载。
        if (sawVoid)
            return typeof(object);

        if (candidates.All(IsNumericType))
            return PromoteNumeric(candidates);

        // 值类型与引用类型混合（例如 int 与 string）只能退化为 object。
        if (candidates.Any(t => t.IsValueType) && candidates.Any(t => !t.IsValueType))
            return typeof(object);

        if (candidates.All(t => !t.IsValueType))
        {
            Type? common = null;
            foreach (var candidate in candidates)
            {
                common = common is null ? candidate : FindCommonBaseClass(common, candidate);
                if (common is null)
                {
                    // 公共基类退化成 null 后不能再拿下一个类型当起点，否则结果会比某个分支更窄。
                    break;
                }
            }

            return common ?? typeof(object);
        }

        return typeof(object);
    }

    /// <summary>
    /// 合并一组逻辑类型：数值提升、相同类型折叠，其余保留为联合类型。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="FindCommonType(IEnumerable{Type})"/> 不同，这里不做「值 + 引用 → object」的
    /// 物理退化：逻辑类型的作用是保留 <c>int | string</c> 这类静态信息，
    /// 真正发射 IL 时再由 <see cref="ClrTypeLowering"/> 下沉。
    /// </remarks>
    public static ITypeInfo FindLogicalCommonType(IEnumerable<ITypeInfo?> types)
    {
        var all = types.Where(type => type is not null).Cast<ITypeInfo>().ToList();
        var sawVoid = all.Any(type => type is VoidTypeInfo);
        var members = all.Where(type => type is not VoidTypeInfo).ToList();

        if (members.Count == 0)
        {
            return VoidTypeInfo.Instance;
        }

        if (members.All(member => member.Name == members[0].Name))
        {
            return sawVoid ? AnyTypeInfo.Instance : members[0];
        }

        if (sawVoid)
        {
            return AnyTypeInfo.Instance;
        }

        // 数值类型按 CLR 规则提升（int | double → double），不保留联合。
        if (members.All(member => IsNumericName(member.Name)))
        {
            return members
                .OrderByDescending(member => NumericRank(member.Name))
                .First();
        }

        // {T, null} 折叠成可空类型。
        var nonNull = members.Where(member => member is not NullTypeInfo).ToList();
        if (nonNull.Count == 1 && members.Count > nonNull.Count)
        {
            return new NullableTypeInfo(nonNull[0]);
        }

        return UnionTypeInfo.Create(members);
    }

    private static bool IsNumericName(string name) => NumericRank(name) > 0;

    private static int NumericRank(string name)
    {
        return name switch
        {
            "int" or "char" or "long" or "short" or "byte" => 1,
            "float" or "double" => 2,
            _ => 0
        };
    }

    /// <summary>
    /// 合并两个类型；任一为 null 时返回另一个。
    /// </summary>
    public static Type FindCommonType(Type? left, Type? right)
    {
        if (left is null) return right ?? typeof(void);
        if (right is null) return left;
        return FindCommonType([left, right]);
    }

    /// <summary>
    /// 沿继承链查找两个引用类型的公共基类；接口与无公共基类的情况返回 null。
    /// </summary>
    public static Type? FindCommonBaseClass(Type left, Type right)
    {
        if (left == right)
            return left;

        if (left.IsAssignableFrom(right))
            return left;

        if (right.IsAssignableFrom(left))
            return right;

        for (var candidate = left.BaseType; candidate is not null; candidate = candidate.BaseType)
        {
            if (candidate.IsAssignableFrom(right))
                return candidate;
        }

        return null;
    }

    /// <summary>
    /// 是否为数值类型（可用于数值提升）。
    /// </summary>
    public static bool IsNumericType(Type type)
    {
        return type == typeof(int) || type == typeof(double) || type == typeof(float) ||
               type == typeof(long) || type == typeof(short) || type == typeof(byte) ||
               type == typeof(sbyte) || type == typeof(uint) || type == typeof(ulong) ||
               type == typeof(ushort) || type == typeof(char) || type == typeof(decimal);
    }

    /// <summary>
    /// 数值提升：出现 double/float/decimal 时提升为 double，否则出现 long 时为 long，其余为 int。
    /// </summary>
    private static Type PromoteNumeric(IReadOnlyList<Type> types)
    {
        if (types.Any(t => t == typeof(double) || t == typeof(float) || t == typeof(decimal)))
            return typeof(double);

        if (types.Any(t => t == typeof(long) || t == typeof(ulong)))
            return typeof(long);

        return typeof(int);
    }

    /// <summary>
    /// 生成一个能承载该类型的返回默认值的类型；<see cref="void"/> 保持 void。
    /// </summary>
    public static Type NormalizeReturnType(Type? type)
    {
        if (type is null || type == typeof(void))
            return typeof(void);

        return type;
    }
}
