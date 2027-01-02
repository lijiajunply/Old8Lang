using Old8Lang.Error.Enhanced;

namespace Old8Lang.Bytecode.Metadata;

/// <summary>
/// 访问修饰符枚举
/// </summary>
public enum AccessModifier : byte
{
    /// <summary>公共访问</summary>
    Public = 0,

    /// <summary>私有访问</summary>
    Private = 1,

    /// <summary>受保护访问</summary>
    Protected = 2
}

/// <summary>
/// 方法元数据
/// </summary>
public class MethodMetadata
{
    /// <summary>方法名称</summary>
    public string Name { get; set; } = "";

    /// <summary>访问修饰符</summary>
    public AccessModifier AccessModifier { get; set; } = AccessModifier.Public;

    /// <summary>是否是静态方法</summary>
    public bool IsStatic { get; set; }

    /// <summary>是否是抽象方法</summary>
    public bool IsAbstract { get; set; }

    /// <summary>是否是虚方法</summary>
    public bool IsVirtual { get; set; }

    /// <summary>函数元数据</summary>
    public FunctionMetadata Function { get; set; } = new();

    /// <summary>
    /// 写入二进制流
    /// </summary>
    public void WriteTo(BinaryWriter writer, bool includeContractMetadata = true,
        bool includeDefaultInitializerMetadata = true)
    {
        writer.Write(Name);
        writer.Write((byte)AccessModifier);
        writer.Write(IsStatic);
        writer.Write(IsAbstract);
        writer.Write(IsVirtual);
        Function.WriteTo(writer, includeContractMetadata, includeDefaultInitializerMetadata);
    }

    /// <summary>
    /// 从二进制流读取
    /// </summary>
    public static MethodMetadata ReadFrom(BinaryReader reader, bool legacyFormat = false,
        bool hasContractMetadata = false, bool hasDefaultInitializerMetadata = false)
    {
        var method = new MethodMetadata
        {
            Name = BytecodeReadScope.ReadString(reader, "元数据字符串"),
            AccessModifier = (AccessModifier)reader.ReadByte(),
            IsStatic = reader.ReadBoolean(),
            IsAbstract = reader.ReadBoolean(),
            IsVirtual = reader.ReadBoolean(),
            Function = FunctionMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata, hasDefaultInitializerMetadata)
        };

        return method;
    }

    public override string ToString()
    {
        var modifiers = new List<string>();
        if (AccessModifier != AccessModifier.Public)
            modifiers.Add(AccessModifier.ToString().ToLowerInvariant());
        if (IsStatic)
            modifiers.Add("static");
        if (IsAbstract)
            modifiers.Add("abstract");
        if (IsVirtual)
            modifiers.Add("virtual");

        var modifierStr = modifiers.Count > 0 ? string.Join(" ", modifiers) + " " : "";
        return $"{modifierStr}func {Name}({string.Join(", ", Function.Parameters)})";
    }
}

/// <summary>union 标签负载字段元数据。</summary>
public class UnionTagFieldMetadata
{
    public string Name { get; set; } = "";
    public string TypeName { get; set; } = "";

    public void WriteTo(BinaryWriter writer)
    {
        writer.Write(Name);
        writer.Write(TypeName);
    }

    public static UnionTagFieldMetadata ReadFrom(BinaryReader reader) => new()
    {
        Name = BytecodeReadScope.ReadString(reader, "元数据字符串"),
        TypeName = BytecodeReadScope.ReadString(reader, "元数据字符串")
    };
}

/// <summary>union 标签元数据。</summary>
public class UnionTagMetadata
{
    public string Name { get; set; } = "";
    public List<UnionTagFieldMetadata> Fields { get; set; } = [];

    public void WriteTo(BinaryWriter writer)
    {
        writer.Write(Name);
        writer.Write(Fields.Count);
        foreach (var field in Fields)
            field.WriteTo(writer);
    }

    public static UnionTagMetadata ReadFrom(BinaryReader reader)
    {
        var tag = new UnionTagMetadata { Name = BytecodeReadScope.ReadString(reader, "元数据字符串") };
        var count = reader.ReadInt32();
        BytecodeReadScope.CheckCount(count, BytecodeReadScope.Options?.MaxCollectionEntries ?? 100_000, "union 标签字段");
        for (var i = 0; i < count; i++)
            tag.Fields.Add(UnionTagFieldMetadata.ReadFrom(reader));
        return tag;
    }
}

/// <summary>记录主字段元数据（按声明顺序）。</summary>
public class RecordFieldMetadata
{
    public string Name { get; set; } = "";
    public string TypeName { get; set; } = "";

    public void WriteTo(BinaryWriter writer)
    {
        writer.Write(Name);
        writer.Write(TypeName);
    }

    public static RecordFieldMetadata ReadFrom(BinaryReader reader) => new()
    {
        Name = BytecodeReadScope.ReadString(reader, "元数据字符串"),
        TypeName = BytecodeReadScope.ReadString(reader, "元数据字符串")
    };
}

/// <summary>
/// 类元数据
/// </summary>
public class ClassMetadata
{
    /// <summary>类名</summary>
    public string Name { get; set; } = "";

    /// <summary>父类名（可选）</summary>
    public string? BaseClassName { get; set; }

    /// <summary>实现的接口列表</summary>
    public List<string> InterfaceNames { get; set; } = [];

    /// <summary>实现的接口列表（新字段，与InterfaceNames保持一致）</summary>
    public List<string> ImplementsInterfaces { get; set; } = [];

    /// <summary>混入的Mixin列表</summary>
    public List<string> Mixins { get; set; } = [];

    /// <summary>实例字段列表</summary>
    public List<FieldMetadata> Fields { get; set; } = [];

    /// <summary>实例方法列表</summary>
    public List<MethodMetadata> Methods { get; set; } = [];

    /// <summary>静态字段列表</summary>
    public List<FieldMetadata> StaticFields { get; set; } = [];

    /// <summary>静态方法列表</summary>
    public List<MethodMetadata> StaticMethods { get; set; } = [];

    /// <summary>是否是接口</summary>
    public bool IsInterface { get; set; }

    /// <summary>是否是抽象类</summary>
    public bool IsAbstract { get; set; }

    /// <summary>是否是Mixin</summary>
    public bool IsMixin { get; set; }

    /// <summary>是否是 record 声明</summary>
    public bool IsRecord { get; set; }

    /// <summary>是否为闭合可辨识联合类型。</summary>
    public bool IsUnion { get; set; }

    /// <summary>union 标签集合（闭合声明）。</summary>
    public List<UnionTagMetadata> UnionTags { get; set; } = [];

    /// <summary>泛型特化时保留的 union 声明名（稳定名义身份）。</summary>
    public string? UnionDeclarationName { get; set; }

    /// <summary>record 主字段（按声明顺序）</summary>
    public List<RecordFieldMetadata> RecordFields { get; set; } = [];

    /// <summary>类在常量池中的索引</summary>
    public int ClassIndex { get; set; } = -1;

    /// <summary>
    /// 静态字段的运行时值存储
    /// key: 字段名
    /// value: 字段值
    /// </summary>
    public Dictionary<string, object?> StaticFieldValues { get; set; } = new();

    private volatile bool _staticFieldsInitialized;

    /// <summary>线程安全读取静态字段值。</summary>
    public object? GetStaticFieldValue(string name)
    {
        lock (StaticFieldValues) return StaticFieldValues[name];
    }

    /// <summary>线程安全尝试读取静态字段值。</summary>
    public bool TryGetStaticFieldValue(string name, out object? value)
    {
        lock (StaticFieldValues) return StaticFieldValues.TryGetValue(name, out value);
    }

    /// <summary>线程安全写入静态字段值。</summary>
    public void SetStaticFieldValue(string name, object? value)
    {
        lock (StaticFieldValues) StaticFieldValues[name] = value;
    }

    /// <summary>线程安全判断是否存在该静态字段。</summary>
    public bool HasStaticField(string name)
    {
        lock (StaticFieldValues) return StaticFieldValues.ContainsKey(name);
    }

    /// <summary>运行期标记：本类的静态字段初始化函数是否已执行（不序列化）。</summary>
    public bool StaticFieldsInitialized
    {
        get => _staticFieldsInitialized;
        set => _staticFieldsInitialized = value;
    }

    /// <summary>泛型类型参数映射（用于泛型类实例化）</summary>
    /// <remarks>例如: Container&lt;int?> 时为 {"T": "int"}</remarks>
    public Dictionary<string, string>? GenericTypeMapping { get; set; }

    /// <summary>类声明位置（2.0 起写入 .o8c）</summary>
    public SourcePosition DeclarationPosition { get; set; }

    /// <summary>是否声明了显式 init（2.0 起写入 .o8c）</summary>
    public bool HasExplicitInit { get; set; }

    /// <summary>显式 init 的声明位置（2.0 起写入 .o8c）</summary>
    public SourcePosition InitPosition { get; set; }

    /// <summary>类直接声明的成员位置（2.0 起写入 .o8c）</summary>
    public Dictionary<string, SourcePosition> DeclaredMemberPositions { get; set; } =
        new(StringComparer.Ordinal);

    /// <summary>业务异常类型登记结果；null 表示尚未解析（仅运行期使用，不写入 .o8c）</summary>
    public bool? IsBusinessExceptionClass { get; set; }

    /// <summary>业务异常类型登记信息（仅运行期使用，不写入 .o8c）</summary>
    public BusinessErrorInfo? BusinessInfo { get; set; }

    /// <summary>类型不变量契约（2.3 起随字节码持久化）。</summary>
    public Runtime.Contracts.BoundClassContract? Contract { get; set; }

    /// <summary>union 声明身份（运行期使用，泛型特化与声明共享；不写入 .o8c）</summary>
    public object UnionIdentity { get; set; } = new();

    /// <summary>union 泛型特化的类型实参名（按声明顺序，运行期使用）</summary>
    public List<string> UnionTypeArguments { get; set; } = [];

    /// <summary>
    /// 写入二进制流
    /// </summary>
    public void WriteTo(BinaryWriter writer, bool includeUnionMetadata = true,
        bool includeContractMetadata = true, bool includeDefaultInitializerMetadata = true)
    {
        // 基本信息
        writer.Write(Name);
        writer.Write(BaseClassName ?? "");

        // 接口列表
        writer.Write(InterfaceNames.Count);
        foreach (var interfaceName in InterfaceNames)
            writer.Write(interfaceName);

        // 实现的接口列表
        writer.Write(ImplementsInterfaces.Count);
        foreach (var interfaceName in ImplementsInterfaces)
            writer.Write(interfaceName);

        // 混入的 Mixin 列表
        writer.Write(Mixins.Count);
        foreach (var mixinName in Mixins)
            writer.Write(mixinName);

        // 实例字段
        writer.Write(Fields.Count);
        foreach (var field in Fields)
            field.WriteTo(writer);

        // 实例方法
        writer.Write(Methods.Count);
        foreach (var method in Methods)
            method.WriteTo(writer, includeContractMetadata, includeDefaultInitializerMetadata);

        // 静态字段
        writer.Write(StaticFields.Count);
        foreach (var field in StaticFields)
            field.WriteTo(writer);

        // 静态方法
        writer.Write(StaticMethods.Count);
        foreach (var method in StaticMethods)
            method.WriteTo(writer, includeContractMetadata, includeDefaultInitializerMetadata);

        // 类型标志
        writer.Write(IsInterface);
        writer.Write(IsAbstract);
        writer.Write(IsMixin);
        writer.Write(ClassIndex);

        // 泛型类型映射
        if (GenericTypeMapping == null)
        {
            writer.Write(0);
        }
        else
        {
            writer.Write(GenericTypeMapping.Count);
            foreach (var kvp in GenericTypeMapping)
            {
                writer.Write(kvp.Key);
                writer.Write(kvp.Value);
            }
        }

        // 2.0：业务异常判定所需的声明信息
        writer.Write(HasExplicitInit);
        SourcePositionSerializer.Write(writer, DeclarationPosition);
        SourcePositionSerializer.Write(writer, InitPosition);
        writer.Write(DeclaredMemberPositions.Count);
        foreach (var (memberName, memberPosition) in DeclaredMemberPositions)
        {
            writer.Write(memberName);
            SourcePositionSerializer.Write(writer, memberPosition);
        }

        writer.Write(IsRecord);
        writer.Write(RecordFields.Count);
        foreach (var field in RecordFields)
            field.WriteTo(writer);

        // 2.2：union 声明、泛型类型实参与标签元数据
        if (includeUnionMetadata)
        {
            writer.Write(IsUnion);
            writer.Write(UnionDeclarationName ?? "");
            writer.Write(UnionTypeArguments.Count);
            foreach (var typeArgument in UnionTypeArguments)
                writer.Write(typeArgument);
            writer.Write(UnionTags.Count);
            foreach (var tag in UnionTags)
                tag.WriteTo(writer);
        }

        // 2.3：类型不变量契约
        if (includeContractMetadata)
            writer.Write(Runtime.Contracts.ContractCodec.SerializeClassContract(Contract) ?? string.Empty);
    }

    /// <summary>
    /// 从二进制流读取
    /// </summary>
    public static ClassMetadata ReadFrom(BinaryReader reader, bool legacyFormat = false,
        bool hasRecordMetadata = false, bool hasUnionMetadata = false, bool hasContractMetadata = false,
        bool hasDefaultInitializerMetadata = false)
    {
        var classMetadata = new ClassMetadata
        {
            Name = BytecodeReadScope.ReadString(reader, "元数据字符串")
        };

        // 父类名
        var baseClassName = BytecodeReadScope.ReadString(reader, "元数据字符串");
        classMetadata.BaseClassName = string.IsNullOrEmpty(baseClassName) ? null : baseClassName;

        // 接口列表
        int interfaceCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(interfaceCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "interfaceCount");
        for (int i = 0; i < interfaceCount; i++)
            classMetadata.InterfaceNames.Add(BytecodeReadScope.ReadString(reader, "元数据字符串"));

        // 实现的接口列表
        int implInterfaceCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(implInterfaceCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "implInterfaceCount");
        for (int i = 0; i < implInterfaceCount; i++)
            classMetadata.ImplementsInterfaces.Add(BytecodeReadScope.ReadString(reader, "元数据字符串"));

        // 混入的 Mixin 列表
        int mixinCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(mixinCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "mixinCount");
        for (int i = 0; i < mixinCount; i++)
            classMetadata.Mixins.Add(BytecodeReadScope.ReadString(reader, "元数据字符串"));

        // 实例字段
        int fieldCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(fieldCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "fieldCount");
        for (int i = 0; i < fieldCount; i++)
            classMetadata.Fields.Add(FieldMetadata.ReadFrom(reader));

        // 实例方法
        int methodCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(methodCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "methodCount");
        for (int i = 0; i < methodCount; i++)
            classMetadata.Methods.Add(MethodMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata, hasDefaultInitializerMetadata));

        // 静态字段
        int staticFieldCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(staticFieldCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "staticFieldCount");
        for (int i = 0; i < staticFieldCount; i++)
            classMetadata.StaticFields.Add(FieldMetadata.ReadFrom(reader));

        // 静态方法
        int staticMethodCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(staticMethodCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "staticMethodCount");
        for (int i = 0; i < staticMethodCount; i++)
            classMetadata.StaticMethods.Add(MethodMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata, hasDefaultInitializerMetadata));

        // 类型标志
        classMetadata.IsInterface = reader.ReadBoolean();
        classMetadata.IsAbstract = reader.ReadBoolean();
        classMetadata.IsMixin = reader.ReadBoolean();
        classMetadata.ClassIndex = reader.ReadInt32();

        // 泛型类型映射
        int genericTypeMappingCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(genericTypeMappingCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "genericTypeMappingCount");
        if (genericTypeMappingCount > 0)
        {
            classMetadata.GenericTypeMapping = new Dictionary<string, string>();
            for (int i = 0; i < genericTypeMappingCount; i++)
            {
                string key = BytecodeReadScope.ReadString(reader, "元数据字符串");
                string value = BytecodeReadScope.ReadString(reader, "元数据字符串");
                classMetadata.GenericTypeMapping[key] = value;
            }
        }

        if (!legacyFormat)
        {
            classMetadata.HasExplicitInit = reader.ReadBoolean();
            classMetadata.DeclarationPosition = SourcePositionSerializer.Read(reader);
            classMetadata.InitPosition = SourcePositionSerializer.Read(reader);

            int declaredMemberCount = reader.ReadInt32();

            BytecodeReadScope.CheckCount(declaredMemberCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "declaredMemberCount");
            for (int i = 0; i < declaredMemberCount; i++)
            {
                var memberName = BytecodeReadScope.ReadString(reader, "元数据字符串");
                classMetadata.DeclaredMemberPositions[memberName] = SourcePositionSerializer.Read(reader);
            }

            if (hasRecordMetadata)
            {
                classMetadata.IsRecord = reader.ReadBoolean();
                int recordFieldCount = reader.ReadInt32();
                BytecodeReadScope.CheckCount(recordFieldCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "recordFieldCount");
                for (int i = 0; i < recordFieldCount; i++)
                    classMetadata.RecordFields.Add(RecordFieldMetadata.ReadFrom(reader));
            }

            if (hasUnionMetadata)
            {
                classMetadata.IsUnion = reader.ReadBoolean();
                var declarationName = BytecodeReadScope.ReadString(reader, "元数据字符串");
                classMetadata.UnionDeclarationName = string.IsNullOrEmpty(declarationName) ? null : declarationName;
                int unionTypeArgumentCount = reader.ReadInt32();
                BytecodeReadScope.CheckCount(unionTypeArgumentCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "unionTypeArgumentCount");
                for (int i = 0; i < unionTypeArgumentCount; i++)
                    classMetadata.UnionTypeArguments.Add(BytecodeReadScope.ReadString(reader, "元数据字符串"));
                int unionTagCount = reader.ReadInt32();
                BytecodeReadScope.CheckCount(unionTagCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "unionTagCount");
                for (int i = 0; i < unionTagCount; i++)
                    classMetadata.UnionTags.Add(UnionTagMetadata.ReadFrom(reader));
            }

            if (hasContractMetadata)
            {
                var contractJson = BytecodeReadScope.ReadString(reader, "元数据字符串");
                classMetadata.Contract =
                    Runtime.Contracts.ContractCodec.DeserializeClassContract(contractJson);
            }
        }

        return classMetadata;
    }

    public override string ToString()
    {
        var typePrefix = IsInterface ? "interface" :
                        IsMixin ? "mixin" :
                        IsAbstract ? "abstract class" : "class";

        var inheritance = new List<string>();
        if (BaseClassName != null)
            inheritance.Add($"extends {BaseClassName}");
        if (InterfaceNames.Count > 0)
            inheritance.Add($"implements {string.Join(", ", InterfaceNames)}");

        var inheritanceStr = inheritance.Count > 0 ? " " + string.Join(" ", inheritance) : "";

        var stats = new List<string>();
        if (Fields.Count > 0)
            stats.Add($"{Fields.Count} fields");
        if (Methods.Count > 0)
            stats.Add($"{Methods.Count} methods");
        if (StaticFields.Count > 0)
            stats.Add($"{StaticFields.Count} static fields");
        if (StaticMethods.Count > 0)
            stats.Add($"{StaticMethods.Count} static methods");

        var statsStr = stats.Count > 0 ? $" [{string.Join(", ", stats)}]" : "";

        return $"{typePrefix} {Name}{inheritanceStr}{statsStr}";
    }
}
