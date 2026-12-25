using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode;

using ModuleSystem;

/// <summary>
/// 字节码文件(.o8c)
/// </summary>
public class BytecodeFile
{
    // 魔数: "OLD8" (0x4F4C4438)
    private const uint MagicNumber = 0x4F4C4438;

    // 文件格式版本
    // 1.1: FunctionMetadata 增加 IsDecorated 字段（装饰器函数的调用必须走全局绑定）
    // 1.2: FunctionMetadata 增加 NeedsClosureEnvironment 字段
    //      （嵌套具名函数捕获外层局部变量后，调用同样必须走绑定以取得闭包环境）
    // 2.0: 异常语法/API 增强。字节码含旧 VM 不认识的 __error_* 原生调用与异常分发语义，
    //      ClassMetadata 追加业务异常声明信息，FunctionMetadata 追加声明位置。
    //      1.x 加载器会以主版本不匹配拒绝 2.0；新加载器仍可读取 1.2。
    // 2.1: 第二阶段语言演进。ClassMetadata 追加 IsRecord/RecordFields，OpCode 追加 CallSpread；
    //      2.0 加载器无法解析这些字段/指令，2.1 加载器兼容读取 1.2 与 2.0。
    // 2.2: 第四阶段 union 声明。ClassMetadata 追加 IsUnion/UnionDeclarationName/UnionTags；
    //      2.2 加载器兼容只读 1.2、2.0、2.1。
    // 2.3: 函数规约与类型不变量。FunctionMetadata/ClassMetadata 追加契约元数据（JSON），
    //      旧 2.2 加载器按版本拒绝 2.3；2.3 加载器兼容读取 1.2、2.0、2.1、2.2。
    private const ushort MajorVersion = 2;
    private const ushort MinorVersion = 3;
    private const ushort ReadOnly22MajorVersion = 2;
    private const ushort ReadOnly22MinorVersion = 2;
    private const ushort ReadOnly21MajorVersion = 2;
    private const ushort ReadOnly21MinorVersion = 1;
    private const ushort LegacyMajorVersion = 1;
    private const ushort LegacyMinorVersion = 2;
    private const ushort ReadOnly20MajorVersion = 2;
    private const ushort ReadOnly20MinorVersion = 0;

    /// <summary>常量池</summary>
    public ConstantPool ConstantPool { get; set; } = new();

    /// <summary>全局变量名称列表</summary>
    public List<string> GlobalVariables { get; set; } = [];

    /// <summary>函数列表</summary>
    public List<FunctionMetadata> Functions { get; set; } = [];

    /// <summary>类列表</summary>
    public List<ClassMetadata> Classes { get; set; } = [];

    /// <summary>接口列表</summary>
    public List<InterfaceMetadata> Interfaces { get; set; } = [];

    /// <summary>Mixin列表</summary>
    public List<MixinMetadata> Mixins { get; set; } = [];

    /// <summary>扩展方法列表</summary>
    public List<ExtensionMetadata> Extensions { get; set; } = [];

    /// <summary>调试信息（可选）</summary>
    public DebugInfo? DebugInfo { get; set; }

    /// <summary>入口点函数索引</summary>
    public int EntryPointIndex { get; set; } = -1;

    // ===== 模块系统字段 =====

    /// <summary>模块名称（如果是模块）</summary>
    public string? ModuleName { get; set; }

    /// <summary>模块依赖列表</summary>
    public List<ModuleDependency> Dependencies { get; set; } = [];

    /// <summary>导出符号表</summary>
    public Dictionary<string, ExportedSymbol>? Exports { get; set; }

    /// <summary>
    /// 编译该字节码的源文件路径（不入字节码文件，不参与序列化）。
    /// 虚拟机用它把 `import "./x.old8"` 解析到源文件所在目录，与解释器/IL 一致；
    /// 从 .o8c 读回的字节码没有此信息，此时按虚拟机的基础目录解析。
    /// </summary>
    public string? SourceFilePath { get; set; }

    /// <summary>
    /// 类型别名表快照：随字节码写出，恢复执行前重新登记，避免跨进程或清空登记表后别名校验失效。
    /// 无别名且指令没有源位置时不写入尾部扩展，保持既有 2.3 字节布局。
    /// </summary>
    public List<TypeSystem.TypeAliasRuntime.AliasInfo> TypeAliases { get; set; } = [];

    /// <summary>
    /// 保存到文件
    /// </summary>
    public void SaveToFile(string filePath)
    {
        using var fileStream = File.Create(filePath);
        using var writer = new BinaryWriter(fileStream);

        WriteTo(writer);
    }

    /// <summary>
    /// 从文件加载
    /// </summary>
    public static BytecodeFile LoadFromFile(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"字节码文件不存在: {filePath}");

        using var fileStream = File.OpenRead(filePath);
        using var reader = new BinaryReader(fileStream);

        return ReadFrom(reader);
    }

    /// <summary>
    /// 写入二进制流
    /// </summary>
    public void WriteTo(BinaryWriter writer)
    {
        // 魔数
        writer.Write(MagicNumber);

        // 版本号
        writer.Write(MajorVersion);
        writer.Write(MinorVersion);

        // 常量池
        ConstantPool.WriteTo(writer);

        // 全局变量
        writer.Write(GlobalVariables.Count);
        foreach (var globalVar in GlobalVariables)
            writer.Write(globalVar);

        // 函数列表
        writer.Write(Functions.Count);
        foreach (var function in Functions)
            function.WriteTo(writer);

        // 类列表
        writer.Write(Classes.Count);
        foreach (var classMetadata in Classes)
            classMetadata.WriteTo(writer);

        // 接口列表
        writer.Write(Interfaces.Count);
        foreach (var interfaceMetadata in Interfaces)
            interfaceMetadata.WriteTo(writer);

        // Mixin列表
        writer.Write(Mixins.Count);
        foreach (var mixinMetadata in Mixins)
            mixinMetadata.WriteTo(writer);

        // 扩展方法列表
        writer.Write(Extensions.Count);
        foreach (var extensionMetadata in Extensions)
            extensionMetadata.WriteTo(writer);

        // 入口点
        writer.Write(EntryPointIndex);

        // 模块名称（可选）
        bool hasModuleName = !string.IsNullOrEmpty(ModuleName);
        writer.Write(hasModuleName);
        if (hasModuleName)
            writer.Write(ModuleName!);

        // 模块依赖
        writer.Write(Dependencies.Count);
        foreach (var dependency in Dependencies)
        {
            writer.Write(dependency.ModuleName);
            writer.Write(dependency.ImportAll);
            writer.Write(dependency.ModuleAlias ?? string.Empty);

            // 导入符号列表
            bool hasImportedSymbols = dependency.ImportedSymbols != null;
            writer.Write(hasImportedSymbols);
            if (hasImportedSymbols)
            {
                writer.Write(dependency.ImportedSymbols!.Count);
                foreach (var symbol in dependency.ImportedSymbols)
                {
                    writer.Write(symbol.OriginalName);
                    writer.Write(symbol.Alias ?? string.Empty);
                }
            }
        }

        // 导出符号表（可选）
        bool hasExports = Exports is { Count: > 0 };
        writer.Write(hasExports);
        if (hasExports)
        {
            writer.Write(Exports!.Count);
            foreach (var export in Exports)
            {
                writer.Write(export.Key);
                writer.Write((int)export.Value.Type);
                writer.Write(export.Value.MetadataIndex);
            }
        }

        // 调试信息（可选）
        bool hasDebugInfo = DebugInfo != null;
        writer.Write(hasDebugInfo);
        if (hasDebugInfo)
            DebugInfo!.WriteTo(writer);

        // 尾部扩展依次为别名快照与指令源位置；有后者而无别名时写入数量 0
        var hasPositions = InstructionPositionSection.IsNeeded(this);
        if (hasPositions || TypeAliases is { Count: > 0 })
            WriteAliasSnapshots(writer, TypeAliases);
        if (hasPositions)
            InstructionPositionSection.Write(writer, this);
    }

    private static void WriteAliasSnapshots(BinaryWriter writer, IReadOnlyList<TypeSystem.TypeAliasRuntime.AliasInfo> aliases)
    {
        writer.Write(aliases.Count);
        foreach (var info in aliases)
        {
            writer.Write(string.IsNullOrEmpty(info.Key) ? info.Name : info.Key);
            writer.Write(info.Name);
            writer.Write(info.TypeParameters.Count);
            foreach (var parameter in info.TypeParameters) writer.Write(parameter);
            writer.Write(info.TargetType);
            writer.Write(info.Literals.Count);
            foreach (var literal in info.Literals)
            {
                writer.Write((int)literal.Kind);
                writer.Write(literal.Value?.GetType().Name ?? string.Empty);
                writer.Write(literal.Value?.ToString() ?? string.Empty);
                writer.Write(literal.Position.Line);
                writer.Write(literal.Position.Column);
                writer.Write(literal.Position.FileName ?? string.Empty);
            }
            writer.Write(info.BroadTypes.Count);
            foreach (var broad in info.BroadTypes) writer.Write(broad);
            writer.Write(info.Refinement is not null);
            if (info.Refinement is not null) writer.Write(TypeSystem.TypeAliasRuntime.FormatRefinement(info.Refinement));
            writer.Write(info.IsDistinct);
            writer.Write(info.BaseType ?? string.Empty);
            writer.Write(info.Identity);
            writer.Write(info.Position.Line);
            writer.Write(info.Position.Column);
            writer.Write(info.Position.FileName ?? string.Empty);
        }
    }

    private static List<TypeSystem.TypeAliasRuntime.AliasInfo> ReadAliasSnapshots(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > 100_000)
            throw new InvalidDataException($"无效的类型别名快照数量: {count}");
        var aliases = new List<TypeSystem.TypeAliasRuntime.AliasInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var key = reader.ReadString();
            var name = reader.ReadString();
            var typeParameterCount = reader.ReadInt32();
            if (typeParameterCount is < 0 or > 1_000)
                throw new InvalidDataException($"无效的类型参数数量: {typeParameterCount}");
            var typeParameters = new List<string>(typeParameterCount);
            for (var index = 0; index < typeParameterCount; index++)
                typeParameters.Add(reader.ReadString());

            var targetType = reader.ReadString();
            var literalCount = reader.ReadInt32();
            if (literalCount is < 0 or > 10_000)
                throw new InvalidDataException($"无效的字面量约束数量: {literalCount}");
            var literals = new List<Old8Lang.AST.Statement.TypeAliasLiteralConstraint>(literalCount);
            for (var index = 0; index < literalCount; index++)
            {
                var kind = (Old8Lang.Syntax.LiteralKind)reader.ReadInt32();
                var valueType = reader.ReadString();
                var valueText = reader.ReadString();
                var literalPosition = new SourcePosition(reader.ReadInt32(), reader.ReadInt32(),
                    EmptyToNull(reader.ReadString()));
                object? value = kind switch
                {
                    Old8Lang.Syntax.LiteralKind.Int => int.Parse(valueText, System.Globalization.CultureInfo.InvariantCulture),
                    Old8Lang.Syntax.LiteralKind.Bool => bool.Parse(valueText),
                    Old8Lang.Syntax.LiteralKind.String => valueText,
                    _ => valueText
                };
                _ = valueType;
                literals.Add(new Old8Lang.AST.Statement.TypeAliasLiteralConstraint(kind, value, literalPosition));
            }

            var broadCount = reader.ReadInt32();
            if (broadCount is < 0 or > 10_000)
                throw new InvalidDataException($"无效的基础类型约束数量: {broadCount}");
            var broadTypes = new List<string>(broadCount);
            for (var index = 0; index < broadCount; index++)
                broadTypes.Add(reader.ReadString());

            var hasRefinement = reader.ReadBoolean();
            var refinementText = hasRefinement ? reader.ReadString() : null;
            var isDistinct = reader.ReadBoolean();
            var baseTypeText = reader.ReadString();
            var identity = reader.ReadString();
            var position = new SourcePosition(reader.ReadInt32(), reader.ReadInt32(),
                EmptyToNull(reader.ReadString()));
            var refinement = refinementText is not null
                ? TypeSystem.TypeAliasRuntime.ParseRefinement(refinementText, position)
                : null;
            aliases.Add(new TypeSystem.TypeAliasRuntime.AliasInfo(
                name, typeParameters, targetType, literals, broadTypes, refinement, isDistinct,
                string.IsNullOrEmpty(baseTypeText) ? null : baseTypeText, identity, position)
            {
                Key = key
            });
        }

        return aliases;
    }

    private static string? EmptyToNull(string text) => string.IsNullOrEmpty(text) ? null : text;

    /// <summary>
    /// 从二进制流读取
    /// </summary>
    public static BytecodeFile ReadFrom(BinaryReader reader)
    {
        // 验证魔数
        uint magic = reader.ReadUInt32();
        if (magic != MagicNumber)
            throw new InvalidDataException($"无效的字节码文件格式: 魔数不匹配 (期望: 0x{MagicNumber:X}, 实际: 0x{magic:X})");

        // 读取版本号
        ushort majorVersion = reader.ReadUInt16();
        ushort minorVersion = reader.ReadUInt16();

        // 元数据按字段顺序定长写入：旧文件缺少新增字段，不能按新布局解析；
        // 未知版本也不猜测布局，直接拒绝。1.2 与 2.0 由本加载器按各自旧布局兼容读取。
        bool legacyFormat;
        bool hasClassRecordMetadata;
        bool hasClassUnionMetadata;
        bool hasContractMetadata;
        if (majorVersion == LegacyMajorVersion && minorVersion == LegacyMinorVersion)
        {
            legacyFormat = true;
            hasClassRecordMetadata = false;
            hasClassUnionMetadata = false;
            hasContractMetadata = false;
        }
        else if (majorVersion == ReadOnly20MajorVersion && minorVersion == ReadOnly20MinorVersion)
        {
            legacyFormat = false;
            hasClassRecordMetadata = false;
            hasClassUnionMetadata = false;
            hasContractMetadata = false;
        }
        else if (majorVersion == ReadOnly21MajorVersion && minorVersion == ReadOnly21MinorVersion)
        {
            legacyFormat = false;
            hasClassRecordMetadata = true;
            hasClassUnionMetadata = false;
            hasContractMetadata = false;
        }
        else if (majorVersion == ReadOnly22MajorVersion && minorVersion == ReadOnly22MinorVersion)
        {
            legacyFormat = false;
            hasClassRecordMetadata = true;
            hasClassUnionMetadata = true;
            hasContractMetadata = false;
        }
        else if (majorVersion == MajorVersion && minorVersion == MinorVersion)
        {
            legacyFormat = false;
            hasClassRecordMetadata = true;
            hasClassUnionMetadata = true;
            hasContractMetadata = true;
        }
        else
        {
            throw new InvalidDataException(
                $"不兼容的字节码版本: {majorVersion}.{minorVersion} " +
                $"(支持: {MajorVersion}.{MinorVersion} 当前格式，" +
                $"{ReadOnly22MajorVersion}.{ReadOnly22MinorVersion}、" +
                $"{ReadOnly21MajorVersion}.{ReadOnly21MinorVersion}、" +
                $"{ReadOnly20MajorVersion}.{ReadOnly20MinorVersion} 与 " +
                $"{LegacyMajorVersion}.{LegacyMinorVersion} 只读兼容；请用当前版本重新编译)");
        }

        var bytecodeFile = new BytecodeFile
        {
            // 常量池
            ConstantPool = ConstantPool.ReadFrom(reader)
        };

        // 全局变量
        int globalCount = reader.ReadInt32();
        for (int i = 0; i < globalCount; i++)
            bytecodeFile.GlobalVariables.Add(reader.ReadString());

        // 函数列表
        int funcCount = reader.ReadInt32();
        for (int i = 0; i < funcCount; i++)
            bytecodeFile.Functions.Add(FunctionMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata));

        // 类列表
        int classCount = reader.ReadInt32();
        for (int i = 0; i < classCount; i++)
        {
            var loadedClass = ClassMetadata.ReadFrom(reader, legacyFormat, hasClassRecordMetadata, hasClassUnionMetadata, hasContractMetadata);
            if (loadedClass.IsUnion)
            {
                loadedClass.UnionIdentity = Execution.UnionRuntime.CreateDeclarationIdentity(
                    loadedClass.DeclarationPosition,
                    loadedClass.UnionDeclarationName ?? loadedClass.Name);
            }
            bytecodeFile.Classes.Add(loadedClass);
        }

        // 接口列表
        int interfaceCount = reader.ReadInt32();
        for (int i = 0; i < interfaceCount; i++)
            bytecodeFile.Interfaces.Add(InterfaceMetadata.ReadFrom(reader));

        // Mixin列表
        int mixinCount = reader.ReadInt32();
        for (int i = 0; i < mixinCount; i++)
            bytecodeFile.Mixins.Add(MixinMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata));

        // 扩展方法列表
        int extensionCount = reader.ReadInt32();
        for (int i = 0; i < extensionCount; i++)
            bytecodeFile.Extensions.Add(ExtensionMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata));

        // 入口点
        bytecodeFile.EntryPointIndex = reader.ReadInt32();

        // 模块名称（可选）
        bool hasModuleName = reader.ReadBoolean();
        if (hasModuleName)
            bytecodeFile.ModuleName = reader.ReadString();

        // 模块依赖
        int dependencyCount = reader.ReadInt32();
        for (int i = 0; i < dependencyCount; i++)
        {
            var dependency = new ModuleDependency(reader.ReadString())
            {
                ImportAll = reader.ReadBoolean(),
                ModuleAlias = reader.ReadString()
            };

            if (string.IsNullOrEmpty(dependency.ModuleAlias))
                dependency.ModuleAlias = null;

            // 导入符号列表
            bool hasImportedSymbols = reader.ReadBoolean();
            if (hasImportedSymbols)
            {
                int symbolCount = reader.ReadInt32();
                dependency.ImportedSymbols = [];
                for (int j = 0; j < symbolCount; j++)
                {
                    string originalName = reader.ReadString();
                    string alias = reader.ReadString();
                    dependency.ImportedSymbols.Add(new ImportedSymbol(
                        originalName,
                        string.IsNullOrEmpty(alias) ? null : alias
                    ));
                }
            }

            bytecodeFile.Dependencies.Add(dependency);
        }

        // 导出符号表（可选）
        bool hasExports = reader.ReadBoolean();
        if (hasExports)
        {
            int exportCount = reader.ReadInt32();
            bytecodeFile.Exports = new Dictionary<string, ExportedSymbol>();
            for (int i = 0; i < exportCount; i++)
            {
                string name = reader.ReadString();
                var type = (ExportedSymbolType)reader.ReadInt32();
                int metadataIndex = reader.ReadInt32();
                bytecodeFile.Exports[name] = new ExportedSymbol(name, type, null, metadataIndex);
            }
        }

        // 调试信息（可选）
        bool hasDebugInfo = reader.ReadBoolean();
        if (hasDebugInfo)
            bytecodeFile.DebugInfo = DebugInfo.ReadFrom(reader);

        if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
            bytecodeFile.TypeAliases = ReadAliasSnapshots(reader);
        if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
            InstructionPositionSection.Read(reader, bytecodeFile);

        bytecodeFile.ValidateStructure();
        return bytecodeFile;
    }

    /// <summary>
    /// 执行前拒绝越界的元数据，避免损坏文件在解释循环中才以索引异常暴露。
    /// </summary>
    private void ValidateStructure()
    {
        foreach (var function in Functions)
            ValidateFunction(function, ModuleName ?? "<main>");

        foreach (var classMetadata in Classes)
        {
            foreach (var method in classMetadata.Methods)
                ValidateFunction(method.Function, classMetadata.Name);
            foreach (var method in classMetadata.StaticMethods)
                ValidateFunction(method.Function, classMetadata.Name);
        }

        foreach (var mixin in Mixins)
        {
            foreach (var method in mixin.Methods)
                ValidateFunction(method.Function, mixin.Name);
        }

        foreach (var extension in Extensions)
        {
            foreach (var method in extension.Methods)
                ValidateFunction(method, extension.TargetTypeName);
        }
    }

    private static void ValidateFunction(FunctionMetadata function, string owner)
    {
        int instructionCount = function.Instructions.Count;
        foreach (var entry in function.ExceptionTable)
        {
            var valid = entry.TryStart >= 0 &&
                        entry.TryEnd >= entry.TryStart &&
                        entry.TryEnd <= instructionCount &&
                        (entry.CatchStart == -1
                            ? entry.CatchEnd == -1
                            : entry.CatchStart >= 0 &&
                              entry.CatchStart < instructionCount &&
                              entry.CatchEnd >= entry.CatchStart &&
                              entry.CatchEnd <= instructionCount) &&
                        (entry.FinallyStart == -1
                            ? entry.FinallyEnd == -1
                            : entry.FinallyStart >= 0 &&
                              entry.FinallyStart < instructionCount &&
                              entry.FinallyEnd >= entry.FinallyStart &&
                              entry.FinallyEnd <= instructionCount);

            if (!valid)
            {
                throw new InvalidDataException(
                    $"无效的异常表条目: {owner}.{function.Name} " +
                    $"[try {entry.TryStart}..{entry.TryEnd}, catch {entry.CatchStart}..{entry.CatchEnd}, " +
                    $"finally {entry.FinallyStart}..{entry.FinallyEnd}]，指令数 {instructionCount}");
            }
        }
    }

    /// <summary>
    /// 获取入口点函数
    /// </summary>
    public FunctionMetadata? GetEntryPoint()
    {
        if (EntryPointIndex < 0 || EntryPointIndex >= Functions.Count)
            return null;

        return Functions[EntryPointIndex];
    }

    /// <summary>
    /// 根据名称查找函数
    /// </summary>
    public FunctionMetadata? FindFunction(string name)
    {
        return Functions.FirstOrDefault(f => f.Name == name);
    }

    public override string ToString()
    {
        var parts = new List<string>
        {
            $"{Functions.Count} functions",
            $"{Classes.Count} classes",
            $"{Interfaces.Count} interfaces",
            $"{Mixins.Count} mixins",
            $"{Extensions.Count} extensions",
            $"{ConstantPool.Count} constants",
            $"{GlobalVariables.Count} globals"
        };

        if (DebugInfo != null)
            parts.Add("with debug info");

        return $"BytecodeFile[{string.Join(", ", parts)}]";
    }
}