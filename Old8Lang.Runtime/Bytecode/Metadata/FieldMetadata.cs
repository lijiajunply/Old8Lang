namespace Old8Lang.Bytecode.Metadata;

/// <summary>
/// 字段元数据
/// </summary>
public class FieldMetadata
{
    /// <summary>字段名称</summary>
    public string Name { get; set; } = "";

    /// <summary>访问修饰符</summary>
    public AccessModifier AccessModifier { get; set; } = AccessModifier.Public;

    /// <summary>是否是静态字段</summary>
    public bool IsStatic { get; set; }

    /// <summary>字段类型名称（可选，用于类型提示）</summary>
    public string? TypeName { get; set; }

    /// <summary>字段默认值延迟到运行期求值的元数据标记。</summary>
    public const int DeferredFieldInitializerMarker = -2;

    /// <summary>默认值在常量池中的索引（-1表示无默认值）</summary>
    public int DefaultValueIndex { get; set; } = -1;

    /// <summary>默认值是否为 null</summary>
    public bool IsDefaultNull { get; set; }

    /// <summary>
    /// 写入二进制流
    /// </summary>
    public void WriteTo(BinaryWriter writer)
    {
        writer.Write(Name);
        writer.Write((byte)AccessModifier);
        writer.Write(IsStatic);
        writer.Write(TypeName ?? "");
        writer.Write(DefaultValueIndex);
        writer.Write(IsDefaultNull);
    }

    /// <summary>
    /// 从二进制流读取
    /// </summary>
    public static FieldMetadata ReadFrom(BinaryReader reader)
    {
        var field = new FieldMetadata
        {
            Name = BytecodeReadScope.ReadString(reader, "元数据字符串"),
            AccessModifier = (AccessModifier)reader.ReadByte(),
            IsStatic = reader.ReadBoolean()
        };

        var typeName = BytecodeReadScope.ReadString(reader, "元数据字符串");
        field.TypeName = string.IsNullOrEmpty(typeName) ? null : typeName;
        field.DefaultValueIndex = reader.ReadInt32();
        field.IsDefaultNull = reader.ReadBoolean();

        return field;
    }

    public override string ToString()
    {
        var modifiers = new List<string>();
        if (AccessModifier != AccessModifier.Public)
            modifiers.Add(AccessModifier.ToString().ToLowerInvariant());
        if (IsStatic)
            modifiers.Add("static");

        var modifierStr = modifiers.Count > 0 ? string.Join(" ", modifiers) + " " : "";
        var typeStr = TypeName != null ? $":{TypeName}" : "";
        return $"{modifierStr}{Name}{typeStr}";
    }
}

