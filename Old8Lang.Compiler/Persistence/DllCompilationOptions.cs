namespace Old8Lang.Compiler.Persistence;

/// <summary>
/// CLI DLL 输出类型
/// </summary>
public enum DllOutputKind
{
    /// <summary>可执行 CLI 程序集（包含 PE EntryPoint，可直接通过 dotnet &lt;out&gt;.dll 运行）</summary>
    ConsoleApplication,

    /// <summary>类库程序集（导出顶层静态方法与用户定义类，供 C# 等 .NET 语言引用）</summary>
    ClassLibrary
}

/// <summary>
/// 将 Old8Lang 源码编译为持久化 .NET CLI DLL 的配置选项
/// </summary>
public sealed class DllCompilationOptions
{
    /// <summary>输出 .dll 路径（必填；使用 <see cref="OutputStream"/> 时可留空语义占位）</summary>
    public required string OutputPath { get; init; }

    /// <summary>非空时把生成的 PE 字节写入该流而不落盘（用于内存级 ECMA-335 校验）。</summary>
    public Stream? OutputStream { get; init; }

    /// <summary>程序集名称（默认取 OutputPath 不含扩展名的文件名）</summary>
    public string? AssemblyName { get; init; }

    /// <summary>输出类型（默认 ConsoleApplication）</summary>
    public DllOutputKind OutputKind { get; init; } = DllOutputKind.ConsoleApplication;

    /// <summary>导出入口类的命名空间（为空时放在全局命名空间）</summary>
    public string? Namespace { get; init; }

    /// <summary>承载顶层代码与顶层函数的静态类名（默认 Old8Program）</summary>
    public string EntryClassName { get; init; } = "Old8Program";

    /// <summary>是否生成 .runtimeconfig.json（ConsoleApplication 默认 true）</summary>
    public bool GenerateRuntimeConfig { get; init; } = true;

    /// <summary>是否生成 .deps.json（默认 true）</summary>
    public bool GenerateDepsJson { get; init; } = true;

    /// <summary>是否将运行期所需的 Old8Lang.Runtime.dll 等依赖复制到输出目录（默认 true）</summary>
    public bool CopyRuntimeDependencies { get; init; } = true;

    /// <summary>目标框架标识（默认 net10.0）</summary>
    public string TargetFramework { get; init; } = "net10.0";

    /// <summary>
    /// 是否为 ConsoleApplication 入口发射 DSL 宿主引导（含插件依赖解析）。
    /// </summary>
    public bool EmitDslBootstrap { get; init; }

    /// <summary>
    /// 嵌入产物的 DSL 插件包依赖；运行时按此在新进程解析已还原包。
    /// </summary>
    public IReadOnlyList<Runtime.Dsl.DslPluginDependency> DslDependencies { get; init; } = [];

    /// <summary>可选 IL 引擎选择；为空时由 O8_IL_ENGINE / 默认引擎决定。</summary>
    public Old8Lang.Runtime.Contracts.IlEngineKind? Engine { get; init; }

    /// <summary>是否启用 Roslyn 编译缓存（L1/L2）；CLI --no-cache 关闭。</summary>
    public bool UseCache { get; init; } = true;

    /// <summary>是否启用 Roslyn L2 磁盘缓存。</summary>
    public bool UseDiskCache { get; init; } = true;
}

/// <summary>
/// 持久化 CLI DLL 编译结果
/// </summary>
public sealed class DllCompilationResult
{
    public bool Success { get; init; }
    public string DllPath { get; init; } = "";
    public string? RuntimeConfigPath { get; init; }
    public string? DepsJsonPath { get; init; }
    public string EntryTypeFullName { get; init; } = "";
    public List<string> ExportedFunctions { get; init; } = [];
    public List<string> ExportedClasses { get; init; } = [];
    public List<string> CopiedDependencies { get; init; } = [];
    public string? ErrorMessage { get; init; }
}
