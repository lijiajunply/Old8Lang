using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;

namespace Old8Lang.Bytecode;

public partial class BytecodeFile
{
    /// <summary>
    /// 从二进制流读取
    /// </summary>
    public static BytecodeFile ReadFrom(BinaryReader reader, BytecodeReadOptions? options = null)
    {
        if (options is not null && reader.BaseStream.CanSeek &&
            reader.BaseStream.Length - reader.BaseStream.Position > options.MaxFileBytes)
            throw new InvalidDataException($"字节码文件超过上限 {options.MaxFileBytes} 字节");

        using var readScope = BytecodeReadScope.Push(options);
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
        bool hasDefaultInitializerMetadata;
        if (majorVersion == LegacyMajorVersion && minorVersion == LegacyMinorVersion)
        {
            legacyFormat = true;
            hasClassRecordMetadata = false;
            hasClassUnionMetadata = false;
            hasContractMetadata = false;
            hasDefaultInitializerMetadata = false;
        }
        else if (majorVersion == ReadOnly20MajorVersion && minorVersion == ReadOnly20MinorVersion)
        {
            legacyFormat = false;
            hasClassRecordMetadata = false;
            hasClassUnionMetadata = false;
            hasContractMetadata = false;
            hasDefaultInitializerMetadata = false;
        }
        else if (majorVersion == ReadOnly21MajorVersion && minorVersion == ReadOnly21MinorVersion)
        {
            legacyFormat = false;
            hasClassRecordMetadata = true;
            hasClassUnionMetadata = false;
            hasContractMetadata = false;
            hasDefaultInitializerMetadata = false;
        }
        else if (majorVersion == ReadOnly22MajorVersion && minorVersion == ReadOnly22MinorVersion)
        {
            legacyFormat = false;
            hasClassRecordMetadata = true;
            hasClassUnionMetadata = true;
            hasContractMetadata = false;
            hasDefaultInitializerMetadata = false;
        }
        else if (majorVersion == ReadOnly23MajorVersion && minorVersion == ReadOnly23MinorVersion)
        {
            legacyFormat = false;
            hasClassRecordMetadata = true;
            hasClassUnionMetadata = true;
            hasContractMetadata = true;
            hasDefaultInitializerMetadata = false;
        }
        else if (majorVersion == MajorVersion &&
                 minorVersion is MinorVersion or ReadOnly26MinorVersion or ReadOnly25MinorVersion or ReadOnly24MinorVersion)
        {
            legacyFormat = false;
            hasClassRecordMetadata = true;
            hasClassUnionMetadata = true;
            hasContractMetadata = true;
            hasDefaultInitializerMetadata = true;
        }
        else
        {
            throw new InvalidDataException(
                $"不兼容的字节码版本: {majorVersion}.{minorVersion} " +
                $"(支持: {MajorVersion}.{MinorVersion} 当前格式，" +
                $"{MajorVersion}.{ReadOnly26MinorVersion}、" +
                $"{MajorVersion}.{ReadOnly25MinorVersion}、" +
                $"{MajorVersion}.{ReadOnly24MinorVersion}、" +
                $"{ReadOnly23MajorVersion}.{ReadOnly23MinorVersion}、" +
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
        BytecodeReadScope.CheckCount(globalCount, options?.MaxGlobals ?? int.MaxValue, "全局变量");
        for (int i = 0; i < globalCount; i++)
            bytecodeFile.GlobalVariables.Add(BytecodeReadScope.ReadString(reader, "全局变量名"));

        // 函数列表
        int funcCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(funcCount, options?.MaxFunctions ?? int.MaxValue, "函数");
        for (int i = 0; i < funcCount; i++)
            bytecodeFile.Functions.Add(FunctionMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata, hasDefaultInitializerMetadata));

        // 类列表
        int classCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(classCount, options?.MaxFunctions ?? int.MaxValue, "类");
        for (int i = 0; i < classCount; i++)
        {
            var loadedClass = ClassMetadata.ReadFrom(reader, legacyFormat, hasClassRecordMetadata, hasClassUnionMetadata, hasContractMetadata, hasDefaultInitializerMetadata);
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
        BytecodeReadScope.CheckCount(interfaceCount, options?.MaxFunctions ?? int.MaxValue, "接口");
        for (int i = 0; i < interfaceCount; i++)
            bytecodeFile.Interfaces.Add(InterfaceMetadata.ReadFrom(reader));

        // Mixin列表
        int mixinCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(mixinCount, options?.MaxFunctions ?? int.MaxValue, "Mixin");
        for (int i = 0; i < mixinCount; i++)
            bytecodeFile.Mixins.Add(MixinMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata, hasDefaultInitializerMetadata));

        // 扩展方法列表
        int extensionCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(extensionCount, options?.MaxFunctions ?? int.MaxValue, "扩展");
        for (int i = 0; i < extensionCount; i++)
            bytecodeFile.Extensions.Add(ExtensionMetadata.ReadFrom(reader, legacyFormat, hasContractMetadata, hasDefaultInitializerMetadata));

        // 入口点
        bytecodeFile.EntryPointIndex = reader.ReadInt32();

        // 模块名称（可选）
        bool hasModuleName = reader.ReadBoolean();
        if (hasModuleName)
            bytecodeFile.ModuleName = BytecodeReadScope.ReadString(reader, "元数据字符串");

        // 模块依赖
        int dependencyCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(dependencyCount, options?.MaxDependencies ?? int.MaxValue, "模块依赖");
        for (int i = 0; i < dependencyCount; i++)
        {
            var dependency = new ModuleDependency(BytecodeReadScope.ReadString(reader, "元数据字符串"))
            {
                ImportAll = reader.ReadBoolean(),
                ModuleAlias = BytecodeReadScope.ReadString(reader, "元数据字符串")
            };

            if (string.IsNullOrEmpty(dependency.ModuleAlias))
                dependency.ModuleAlias = null;

            // 导入符号列表
            bool hasImportedSymbols = reader.ReadBoolean();
            if (hasImportedSymbols)
            {
                int symbolCount = reader.ReadInt32();
                BytecodeReadScope.CheckCount(symbolCount, options?.MaxSymbolsPerDependency ?? int.MaxValue, "导入符号");
                dependency.ImportedSymbols = [];
                for (int j = 0; j < symbolCount; j++)
                {
                    string originalName = BytecodeReadScope.ReadString(reader, "元数据字符串");
                    string alias = BytecodeReadScope.ReadString(reader, "元数据字符串");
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
            BytecodeReadScope.CheckCount(exportCount, options?.MaxExports ?? int.MaxValue, "导出符号");
            bytecodeFile.Exports = new Dictionary<string, ExportedSymbol>();
            for (int i = 0; i < exportCount; i++)
            {
                string name = BytecodeReadScope.ReadString(reader, "元数据字符串");
                var type = (ExportedSymbolType)reader.ReadInt32();
                int metadataIndex = reader.ReadInt32();
                bytecodeFile.Exports[name] = new ExportedSymbol(name, type, null, metadataIndex);
            }
        }

        // 调试信息（可选）
        bool hasDebugInfo = reader.ReadBoolean();
        if (hasDebugInfo)
            bytecodeFile.DebugInfo = DebugInfo.ReadFrom(reader);

        if (majorVersion == MajorVersion &&
            minorVersion is MinorVersion or ReadOnly26MinorVersion or ReadOnly25MinorVersion)
        {
            var symbolCount = reader.ReadInt32();
            BytecodeReadScope.CheckCount(symbolCount, BytecodeReadScope.Options?.MaxCollectionEntries ?? 100_000, "预编译符号");
            for (var i = 0; i < symbolCount; i++)
                bytecodeFile.PreprocessorSymbols.Add(BytecodeReadScope.ReadString(reader, "元数据字符串"));
        }

        if (majorVersion == MajorVersion && minorVersion >= MinorVersion)
            bytecodeFile.ReadReboundFunctions(reader);

        if (majorVersion == MajorVersion &&
            minorVersion is ReadOnly25MinorVersion or ReadOnly24MinorVersion)
        {
            NormalizeLegacyDeferredFieldMarkers(bytecodeFile);
        }

        if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
            bytecodeFile.TypeAliases = ReadAliasSnapshots(reader);
        if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
            InstructionPositionSection.Read(reader, bytecodeFile);

        bytecodeFile.ValidateStructure();
        return bytecodeFile;
    }
}
