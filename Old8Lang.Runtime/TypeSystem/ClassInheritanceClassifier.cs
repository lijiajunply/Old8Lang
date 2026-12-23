using Old8Lang.AST.Statement;
using Old8Lang.Error;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 冒号继承列表中符号的实际声明种类。
/// </summary>
public enum InheritableSymbolKind
{
    /// <summary>当前作用域中不存在该符号。</summary>
    Unknown = 0,

    /// <summary>普通类或抽象类（可作为单基类）。</summary>
    Class = 1,

    /// <summary>接口（可多实现）。</summary>
    Interface = 2,

    /// <summary>Mixin（可多混入）。</summary>
    Mixin = 3,

    /// <summary>已存在但不可继承的符号（如枚举、函数、变量、内置原始类型等）。</summary>
    NonInheritable = 4
}

/// <summary>
/// 上下文符号查找器返回的符号描述。
/// </summary>
public readonly record struct ResolvedInheritableSymbol(
    InheritableSymbolKind Kind,
    string CanonicalName,
    bool IsGeneric = false,
    int GenericParameterCount = 0);

/// <summary>
/// 按实际符号种类分类后的类继承关系视图（保留同类源码顺序）。
/// </summary>
public sealed record ClassifiedClassInheritance(
    string? ParentClassName,
    List<string>? ParentGenericTypeParameters,
    List<string> ImplementsNames,
    List<string> MixinNames);

/// <summary>
/// 冒号继承列表的共享分类与校验服务（位于 Runtime，供三端复用且不持有跨宿主状态）。
/// </summary>
public static class ClassInheritanceClassifier
{
    /// <summary>
    /// 常见内置原始/不可继承类型名，用于辅助各后端将内建类型名识别为不可继承而非未知。
    /// </summary>
    public static bool IsBuiltinNonInheritableName(string name) =>
        name is "int" or "double" or "string" or "bool" or "char" or "void" or "any" or "null"
            or "list" or "array" or "dict" or "tuple" or "object" or "function";

    /// <summary>
    /// 根据上下文符号查找结果，对类头的冒号继承列表进行分类与校验。
    /// </summary>
    public static ClassifiedClassInheritance Classify(
        ClassSyntax syntax,
        Func<string, ResolvedInheritableSymbol> symbolResolver)
    {
        if (!syntax.UsesColonInheritance)
        {
            return new ClassifiedClassInheritance(
                syntax.ParentClassName,
                syntax.ParentGenericTypeParameters is not null ? [.. syntax.ParentGenericTypeParameters] : null,
                [.. syntax.ImplementsNames],
                [.. syntax.MixinNames]);
        }

        string? parentClassName = null;
        List<string>? parentGenericTypeParameters = null;
        List<string> implementsNames = [];
        List<string> mixinNames = [];
        var seenCanonicalNames = new HashSet<string>(StringComparer.Ordinal);
        var hasGenericParameters = syntax.GenericParameters is { Count: > 0 };

        foreach (var reference in syntax.BaseTypeReferences)
        {
            if (string.Equals(reference.Name, syntax.ClassName, StringComparison.Ordinal))
            {
                throw new TypeError(reference.Position,
                    $"检测到循环继承：类 '{syntax.ClassName}' 直接或间接继承了自身");
            }

            var resolved = symbolResolver(reference.Name);
            var canonicalName = string.IsNullOrEmpty(resolved.CanonicalName)
                ? reference.Name
                : resolved.CanonicalName;

            switch (resolved.Kind)
            {
                case InheritableSymbolKind.Unknown:
                    throw new TypeError(reference.Position,
                        $"类 '{syntax.ClassName}' 的冒号继承列表中包含未知类型 '{reference.Name}'");

                case InheritableSymbolKind.NonInheritable:
                    throw new TypeError(reference.Position,
                        $"类型 '{reference.Name}' 不可作为类 '{syntax.ClassName}' 的基类、接口或 mixin 继承");

                case InheritableSymbolKind.Class:
                    if (syntax.IsInterface)
                    {
                        throw new TypeError(reference.Position,
                            $"接口 '{syntax.ClassName}' 只能继承接口，不能继承类 '{reference.Name}'");
                    }
                    if (syntax.IsMixin)
                    {
                        throw new TypeError(reference.Position,
                            $"mixin '{syntax.ClassName}' 只能继承 mixin，不能继承类 '{reference.Name}'");
                    }
                    if (!seenCanonicalNames.Add(canonicalName))
                    {
                        throw new TypeError(reference.Position,
                            $"类 '{syntax.ClassName}' 的冒号继承列表中重复出现类型 '{reference.Name}'");
                    }

                    if (parentClassName is not null)
                    {
                        throw new TypeError(reference.Position,
                            $"类 '{syntax.ClassName}' 不能继承多个基类：已指定 '{parentClassName}'，不能再继承 '{reference.Name}'");
                    }

                    parentClassName = reference.Name;

                    if (reference.GenericTypeArguments is { Count: > 0 } typeArgs)
                    {
                        if (!hasGenericParameters)
                        {
                            throw new TypeError(reference.Position,
                                $"非泛型类不能直接继承泛型父类的特化形态（: {reference.Name}<...>）；" +
                                $"请让子类声明类型参数（例如 class {syntax.ClassName}<T> : {reference.Name}<T>），" +
                                "或改为继承非泛型父类");
                        }

                        parentGenericTypeParameters = [.. typeArgs];
                    }
                    else if (hasGenericParameters && resolved.IsGeneric)
                    {
                        parentGenericTypeParameters = [.. syntax.GenericParameters!.Select(parameter => parameter.Name)];
                    }

                    break;

                case InheritableSymbolKind.Interface:
                    if (syntax.IsMixin)
                    {
                        throw new TypeError(reference.Position,
                            $"mixin '{syntax.ClassName}' 只能继承 mixin，不能继承接口 '{reference.Name}'");
                    }
                    if (!seenCanonicalNames.Add(canonicalName))
                    {
                        throw new TypeError(reference.Position,
                            $"类 '{syntax.ClassName}' 的冒号继承列表中重复出现接口 '{reference.Name}'");
                    }

                    if (reference.GenericTypeArguments is { Count: > 0 })
                    {
                        throw new TypeError(reference.Position,
                            $"接口 '{reference.Name}' 暂不支持泛型类型实参，不能在冒号继承列表中使用 '{reference.Name}<...>'");
                    }

                    implementsNames.Add(reference.Name);
                    break;

                case InheritableSymbolKind.Mixin:
                    if (syntax.IsInterface)
                    {
                        throw new TypeError(reference.Position,
                            $"接口 '{syntax.ClassName}' 只能继承接口，不能继承 mixin '{reference.Name}'");
                    }
                    if (!seenCanonicalNames.Add(canonicalName))
                    {
                        throw new TypeError(reference.Position,
                            $"类 '{syntax.ClassName}' 的冒号继承列表中重复出现 mixin '{reference.Name}'");
                    }

                    if (reference.GenericTypeArguments is { Count: > 0 })
                    {
                        throw new TypeError(reference.Position,
                            $"mixin '{reference.Name}' 暂不支持泛型类型实参，不能在冒号继承列表中使用 '{reference.Name}<...>'");
                    }

                    mixinNames.Add(reference.Name);
                    break;

                default:
                    throw new TypeError(reference.Position,
                        $"无法识别类型 '{reference.Name}' 的继承种类");
            }
        }

        return new ClassifiedClassInheritance(
            parentClassName,
            parentGenericTypeParameters,
            implementsNames,
            mixinNames);
    }
}
