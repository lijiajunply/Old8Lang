using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode;

using ModuleSystem;

/// <summary>
/// 字节码文件(.o8c)
/// </summary>
public partial class BytecodeFile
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
    // 2.4: 非常量默认参数。FunctionMetadata 追加默认值初始化函数索引表，
    //      旧 2.3 加载器按版本拒绝 2.4；2.4 加载器兼容读取 1.2、2.0、2.1、2.2、2.3（只读）。
    private const ushort MajorVersion = 2;
    // 2.5: 保存模块加载所需的入口预定义符号；兼容读取 2.4 及更早版本。
    // 2.6: 运行期初始化静态字段/Mixin 字段与非标量字段默认值，显式默认 null 单独标记；
    //      旧 2.5 加载器按版本拒绝 2.6，2.6 加载器兼容只读 2.5 及更早版本。
    // 2.7: 追加被重绑定函数名清单（含嵌套作用域重绑定标记），供调用解析绕过静态直连。
    private const ushort MinorVersion = 7;
    private const ushort ReadOnly26MinorVersion = 6;
    private const ushort ReadOnly25MinorVersion = 5;
    private const ushort ReadOnly24MinorVersion = 4;
    private const ushort ReadOnly23MajorVersion = 2;
    private const ushort ReadOnly23MinorVersion = 3;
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

    /// <summary>运行时导入模块时使用的入口预定义符号。</summary>
    public List<string> PreprocessorSymbols { get; set; } = [];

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

        // 2.6 起固定写入预定义符号段（可为空）
        writer.Write(PreprocessorSymbols.Count);
        foreach (var symbol in PreprocessorSymbols)
            writer.Write(symbol);

        // 2.7 追加被重绑定函数名（按名字去重，保留是否存在嵌套作用域重绑定）
        WriteReboundFunctions(writer);

        // 尾部扩展依次为别名快照与指令源位置；有后者而无别名时写入数量 0
        var hasPositions = InstructionPositionSection.IsNeeded(this);
        if (hasPositions || TypeAliases is { Count: > 0 })
            WriteAliasSnapshots(writer, TypeAliases);
        if (hasPositions)
            InstructionPositionSection.Write(writer, this);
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
