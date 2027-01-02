namespace Old8Lang.Bytecode;

/// <summary>
/// 字节码反序列化资源上限。默认不限制以兼容现有本地工具；浏览器宿主使用 <see cref="BrowserStrict"/>。
/// </summary>
public sealed class BytecodeReadOptions
{
    /// <summary>浏览器严格模式：4 MB 文件、1 MB 字符串、64 层嵌套与指令/元数据总量硬上限。</summary>
    public static BytecodeReadOptions BrowserStrict { get; } = new()
    {
        MaxFileBytes = 4 * 1024 * 1024,
        MaxConstantPoolEntries = 65_536,
        MaxStringBytes = 1024 * 1024,
        MaxCollectionEntries = 65_536,
        MaxRecursionDepth = 64,
        MaxFunctions = 2_048,
        MaxTotalInstructions = 1_000_000,
        MaxInstructionsPerFunction = 200_000,
        MaxParameters = 1_024,
        MaxExceptionEntries = 4_096,
        MaxGlobals = 8_192,
        MaxDependencies = 512,
        MaxExports = 8_192,
        MaxSymbolsPerDependency = 2_048
    };

    public long MaxFileBytes { get; init; } = long.MaxValue;
    public int MaxConstantPoolEntries { get; init; } = int.MaxValue;
    public int MaxStringBytes { get; init; } = int.MaxValue;
    public int MaxCollectionEntries { get; init; } = int.MaxValue;
    public int MaxRecursionDepth { get; init; } = int.MaxValue;
    public int MaxFunctions { get; init; } = int.MaxValue;
    public int MaxTotalInstructions { get; init; } = int.MaxValue;
    public int MaxInstructionsPerFunction { get; init; } = int.MaxValue;
    public int MaxParameters { get; init; } = int.MaxValue;
    public int MaxExceptionEntries { get; init; } = int.MaxValue;
    public int MaxGlobals { get; init; } = int.MaxValue;
    public int MaxDependencies { get; init; } = int.MaxValue;
    public int MaxExports { get; init; } = int.MaxValue;
    public int MaxSymbolsPerDependency { get; init; } = int.MaxValue;
}
