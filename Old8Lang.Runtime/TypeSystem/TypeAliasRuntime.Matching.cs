using Old8Lang.AST;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.TypeSystem;

/// <summary>类型别名的布尔匹配入口：供 is、类型模式与 record 更新复用声明约束。</summary>
public static partial class TypeAliasRuntime
{
    /// <summary>值是否满足注解中的别名、字面量、精化与强类型约束。</summary>
    public static bool SatisfiesAnnotation(string annotation, object? value)
    {
        try
        {
            ValidateValueAt(annotation, IlValueBridge.Wrap(value), new SourcePosition());
            return true;
        }
        catch (TypeError)
        {
            return false;
        }
    }

    /// <summary>
    /// 按 <c>is</c> 语义匹配类型别名；<paramref name="typeName"/> 不是别名时返回 <c>null</c>。
    /// 底层是单一类型名时交回 <paramref name="matchesBase"/>，使别名与直接书写底层类型的结果一致。
    /// </summary>
    internal static bool? MatchInstance(string typeName, object? value, Func<string, bool> matchesBase)
    {
        if (!Aliases.TryGetValue(typeName, out var info)) return null;
        var constrained = info.IsDistinct || info.Refinement is not null || info.Literals.Count > 0 ||
                          RequiresRuntimeValidation(info.TargetType);
        var baseType = ExpandAnnotation(typeName).Trim();
        var isSimpleBase = baseType.All(static ch => char.IsLetterOrDigit(ch) || ch == '_');
        if ((constrained || !isSimpleBase) && !SatisfiesAnnotation(typeName, value)) return false;
        return info.IsDistinct || !isSimpleBase || matchesBase(baseType);
    }
}
