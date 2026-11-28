namespace Old8Lang.TypeSystem;

/// <summary>
/// 把逻辑类型（<see cref="ITypeInfo"/>）下沉成 IL 发射需要的 CLR 类型。
/// </summary>
/// <remarks>
/// IL 的槽位只有 CLR 类型：联合类型、可空类型、null、any 都无法直接表示，
/// 统一下沉为 object；泛型集合仍使用运行时容器类型（list → List&lt;object&gt;），
/// 逻辑元素类型只保留在 <see cref="Old8Lang.Compiler.CodeGeneration.LocalManager.LogicalVarTypes"/> 里。
/// </remarks>
public static class ClrTypeLowering
{
    /// <summary>
    /// 逻辑类型转换成 CLR 类型。
    /// </summary>
    public static Type ToClrType(ITypeInfo? typeInfo)
    {
        return typeInfo switch
        {
            null => typeof(object),
            VoidTypeInfo => typeof(void),
            NullTypeInfo => typeof(object),
            AnyTypeInfo => typeof(object),
            UnionTypeInfo => typeof(object),
            NullableTypeInfo => typeof(object),
            PrimitiveTypeInfo primitive => FromPrimitiveName(primitive.Name),
            GenericTypeInfo generic => FromGeneric(generic),
            _ => typeof(object)
        };
    }

    /// <summary>
    /// CLR 类型转换成逻辑类型（原生类型按语言类型名，其余按类名）。
    /// </summary>
    public static ITypeInfo FromClrType(Type? type)
    {
        if (type is null || type == typeof(void))
        {
            return VoidTypeInfo.Instance;
        }

        if (type == typeof(int)) return new PrimitiveTypeInfo("int");
        if (type == typeof(double)) return new PrimitiveTypeInfo("double");
        if (type == typeof(string)) return new PrimitiveTypeInfo("string");
        if (type == typeof(bool)) return new PrimitiveTypeInfo("bool");
        if (type == typeof(char)) return new PrimitiveTypeInfo("char");
        if (type == typeof(object)) return AnyTypeInfo.Instance;
        if (type == typeof(List<object>)) return new PrimitiveTypeInfo("list");
        if (type == typeof(object[])) return new PrimitiveTypeInfo("array");
        if (type == typeof(Dictionary<object, object>)) return new PrimitiveTypeInfo("dictionary");

        return new ClassTypeInfo(type.Name);
    }

    private static Type FromPrimitiveName(string name)
    {
        return name switch
        {
            "int" => typeof(int),
            "double" => typeof(double),
            "string" => typeof(string),
            "bool" => typeof(bool),
            "char" => typeof(char),
            "void" => typeof(void),
            "object" => typeof(object),
            "list" => typeof(List<object>),
            "array" => typeof(object[]),
            "dict" or "dictionary" => typeof(Dictionary<object, object>),
            _ => typeof(object)
        };
    }

    private static Type FromGeneric(GenericTypeInfo generic)
    {
        var baseName = generic.Name;
        var angle = baseName.IndexOf('<');
        if (angle >= 0)
        {
            baseName = baseName[..angle];
        }

        return baseName switch
        {
            "list" => typeof(List<object>),
            "array" => typeof(object[]),
            "dict" or "dictionary" => typeof(Dictionary<object, object>),
            _ => typeof(object)
        };
    }
}
