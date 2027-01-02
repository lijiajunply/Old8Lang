namespace Old8Lang.Bytecode.Metadata;

/// <summary>
/// Mixin 元数据
/// </summary>
public class MixinMetadata
{
    /// <summary>Mixin 名称</summary>
    public string Name { get; set; } = "";

    /// <summary>方法列表（包含实现）</summary>
    public List<MethodMetadata> Methods { get; set; } = [];

    /// <summary>字段列表（实例字段及默认值）</summary>
    public List<FieldMetadata> Fields { get; set; } = [];

    /// <summary>父 Mixin 名称列表</summary>
    public List<string> Mixins { get; set; } = [];

    /// <summary>
    /// 写入二进制流
    /// </summary>
    public void WriteTo(BinaryWriter writer)
    {
        writer.Write(Name);

        // 方法列表
        writer.Write(Methods.Count);
        foreach (var method in Methods)
            method.WriteTo(writer);

        // 字段列表
        writer.Write(Fields.Count);
        foreach (var field in Fields)
            field.WriteTo(writer);

        // 父 Mixin 列表
        writer.Write(Mixins.Count);
        foreach (var mixinName in Mixins)
            writer.Write(mixinName);
    }

    /// <summary>
    /// 从二进制流读取
    /// </summary>
    public static MixinMetadata ReadFrom(BinaryReader reader, bool legacyFormat = false,
        bool hasContractMetadata = false, bool hasDefaultInitializerMetadata = false)
    {
        var mixinMetadata = new MixinMetadata
        {
            Name = BytecodeReadScope.ReadString(reader, "元数据字符串")
        };

        // 方法列表
        int methodCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(methodCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "methodCount");
        for (int i = 0; i < methodCount; i++)
            mixinMetadata.Methods.Add(MethodMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata, hasDefaultInitializerMetadata));

        // 字段列表
        int fieldCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(fieldCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "fieldCount");
        for (int i = 0; i < fieldCount; i++)
            mixinMetadata.Fields.Add(FieldMetadata.ReadFrom(reader));

        // 父 Mixin 列表
        int mixinCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(mixinCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "mixinCount");
        for (int i = 0; i < mixinCount; i++)
            mixinMetadata.Mixins.Add(BytecodeReadScope.ReadString(reader, "元数据字符串"));

        return mixinMetadata;
    }

    public override string ToString()
    {
        return $"mixin {Name} {{ {Methods.Count} methods }}";
    }
}
