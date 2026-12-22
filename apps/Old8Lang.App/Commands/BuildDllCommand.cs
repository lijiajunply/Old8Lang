using System.Diagnostics;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.ProjectManagement;
using Old8Lang.Runtime.Dsl;

namespace Old8Lang.App.Commands;

/// <summary>
/// 将 Old8Lang 源码编译为标准 .NET CLI .dll 程序集（可执行或类库）
/// </summary>
public class BuildDllCommand : ICommand
{
    public string Name => "build-dll";
    public string Description => "通过 IL 后端将 .old8/.ol 源码编译为标准 .NET CLI .dll 程序集";

    public string Help =>
        "使用: Old8Lang.App build-dll <输入文件.old8> [选项]\n" +
        "别名: -dll, compile-dll\n\n" +
        "选项:\n" +
        "  -o, --output <路径>      输出 .dll 文件路径（默认同目录 <文件名>.dll）\n" +
        "  --name <名称>            程序集名称（默认取输出文件名）\n" +
        "  --type <exe|lib>         输出类型：exe（默认，带入口点可用 dotnet 运行）或 lib（类库）\n" +
        "  --namespace <命名空间>   导出入口类的命名空间\n" +
        "  --entry-class <类名>     承载顶层代码的静态类名（默认 Old8Program）\n" +
        "  --no-runtimeconfig       不生成 .runtimeconfig.json\n" +
        "  --no-deps                不生成 .deps.json\n" +
        "  --no-copy-runtime        不复制 Old8Lang.Runtime.dll 等运行期依赖\n" +
        "  -D <SYMBOL>              定义预编译符号\n" +
        "  --no-cache               关闭 Roslyn L1/L2 编译缓存\n\n" +
        "示例:\n" +
        "  Old8Lang.App build-dll app.old8 -o dist/app.dll\n" +
        "  dotnet dist/app.dll\n" +
        "  Old8Lang.App build-dll math.old8 --type lib --namespace MyLib --entry-class MathApi -o dist/MyLib.dll";

    public int Execute(string[] args)
    {
        if (args.Length < 1 || args[0] is "-h" or "--help")
        {
            ExecutionOutput.WriteLine(Help);
            return args.Length < 1 ? 1 : 0;
        }

        var inputFile = args[0];
        if (!File.Exists(inputFile))
        {
            ExecutionOutput.WriteLine($"错误: 输入文件不存在: {inputFile}");
            return 1;
        }

        var ext = Path.GetExtension(inputFile).ToLowerInvariant();
        if (ext is not ".old8" and not ".ol")
        {
            ExecutionOutput.WriteLine($"错误: 不支持的文件扩展名 '{ext}'，仅支持 .old8 和 .ol 文件");
            return 1;
        }

        string? outputPath = null;
        string? assemblyName = null;
        var outputKind = DllOutputKind.ConsoleApplication;
        string? ns = null;
        string entryClass = "Old8Program";
        bool generateRuntimeConfig = true;
        bool generateDepsJson = true;
        bool copyRuntime = true;
        var noCache = false;
        var symbols = new List<string>();

        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o":
                case "--output":
                    if (i + 1 >= args.Length)
                    {
                        ExecutionOutput.WriteLine("错误: -o/--output 缺少路径参数");
                        return 1;
                    }
                    outputPath = args[++i];
                    break;

                case "--name":
                    if (i + 1 >= args.Length)
                    {
                        ExecutionOutput.WriteLine("错误: --name 缺少程序集名称参数");
                        return 1;
                    }
                    assemblyName = args[++i];
                    break;

                case "--type":
                    if (i + 1 >= args.Length)
                    {
                        ExecutionOutput.WriteLine("错误: --type 缺少参数（exe 或 lib）");
                        return 1;
                    }
                    var typeArg = args[++i].ToLowerInvariant();
                    outputKind = typeArg switch
                    {
                        "exe" or "console" or "app" => DllOutputKind.ConsoleApplication,
                        "lib" or "library" or "dll" => DllOutputKind.ClassLibrary,
                        _ => throw new ArgumentException($"不支持的输出类型: {typeArg}（仅支持 exe 或 lib）")
                    };
                    break;

                case "--namespace":
                    if (i + 1 >= args.Length)
                    {
                        ExecutionOutput.WriteLine("错误: --namespace 缺少命名空间参数");
                        return 1;
                    }
                    ns = args[++i];
                    break;

                case "--entry-class":
                    if (i + 1 >= args.Length)
                    {
                        ExecutionOutput.WriteLine("错误: --entry-class 缺少类名参数");
                        return 1;
                    }
                    entryClass = args[++i];
                    break;

                case "--no-runtimeconfig":
                    generateRuntimeConfig = false;
                    break;

                case "--no-deps":
                    generateDepsJson = false;
                    break;

                case "--no-copy-runtime":
                    copyRuntime = false;
                    break;

                case "-D":
                    if (i + 1 < args.Length)
                    {
                        symbols.Add(args[++i]);
                    }
                    break;

                case "--no-cache":
                    noCache = true;
                    break;
                default:
                    ExecutionOutput.WriteLine($"错误: 未知选项 '{args[i]}'");
                    ExecutionOutput.WriteLine(Help);
                    return 1;
            }
        }

        outputPath ??= Path.ChangeExtension(Path.GetFullPath(inputFile), ".dll");
        if (!outputPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            outputPath += ".dll";
        }

        var sourceCode = Apis.FromFile(inputFile);
        var preprocessorSymbols = new PreprocessorSymbols(symbols);
        var containsDsl = LangTokenizer.TokenizeWithDirectives(sourceCode, preprocessorSymbols)
            .tokens.Any(token => token.Type == LangTokenType.RawDslBlock);
        var emitDslBootstrap = containsDsl && outputKind == DllOutputKind.ConsoleApplication;

        IReadOnlyList<DslPluginDependency> dslDependencies = [];
        if (emitDslBootstrap)
        {
            try
            {
                dslDependencies = ResolveDslDependencies(inputFile);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                ExecutionOutput.WriteLine($"错误: DSL 插件配置无效: {e.Message}");
                return 1;
            }
        }

        var options = new DllCompilationOptions
        {
            OutputPath = outputPath,
            AssemblyName = assemblyName,
            OutputKind = outputKind,
            Namespace = ns,
            EntryClassName = entryClass,
            GenerateRuntimeConfig = generateRuntimeConfig,
            GenerateDepsJson = generateDepsJson,
            CopyRuntimeDependencies = copyRuntime,
            EmitDslBootstrap = emitDslBootstrap,
            DslDependencies = dslDependencies,
            UseCache = !noCache,
            UseDiskCache = !noCache
        };

        var sw = Stopwatch.StartNew();
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(sourceCode, inputFile, preprocessorSymbols);
        var result = PersistedIlCompiler.CompileToDll(ast, options, interpreter, inputFile);
        sw.Stop();

        if (!result.Success)
        {
            ExecutionOutput.WriteLine($"编译 CLI DLL 失败: {result.ErrorMessage}");
            return 1;
        }

        ExecutionOutput.WriteLine($"✅ CLI DLL 编译成功 ({sw.Elapsed.TotalMilliseconds:F1} ms)");
        ExecutionOutput.WriteLine($"   输出程序集: {result.DllPath}");
        ExecutionOutput.WriteLine($"   入口类型:   {result.EntryTypeFullName}");
        ExecutionOutput.WriteLine($"   输出模式:   {(outputKind == DllOutputKind.ConsoleApplication ? "ConsoleApplication (exe)" : "ClassLibrary (lib)")}");
        if (result.RuntimeConfigPath is not null)
        {
            ExecutionOutput.WriteLine($"   运行配置:   {result.RuntimeConfigPath}");
        }
        if (result.DepsJsonPath is not null)
        {
            ExecutionOutput.WriteLine($"   依赖清单:   {result.DepsJsonPath}");
        }
        if (result.ExportedFunctions.Count > 0)
        {
            ExecutionOutput.WriteLine($"   导出函数:   {string.Join(", ", result.ExportedFunctions)}");
        }
        if (result.ExportedClasses.Count > 0)
        {
            ExecutionOutput.WriteLine($"   导出类:     {string.Join(", ", result.ExportedClasses)}");
        }
        if (outputKind == DllOutputKind.ConsoleApplication)
        {
            ExecutionOutput.WriteLine($"   运行方式:   dotnet \"{result.DllPath}\"");
        }

        return 0;
    }

    private static IReadOnlyList<DslPluginDependency> ResolveDslDependencies(string inputFile)
    {
        var sourceDirectory = Path.GetDirectoryName(Path.GetFullPath(inputFile))
                              ?? Environment.CurrentDirectory;
        var projectRoot = ProjectConfig.FindProjectRoot(sourceDirectory);
        if (projectRoot is null)
        {
            return [];
        }

        var config = ProjectConfig.LoadFromDirectory(projectRoot);
        if (config is null || config.Old8Lang.Plugins.Count == 0)
        {
            return [];
        }

        var dependencies = new List<DslPluginDependency>();
        foreach (var plugin in config.Old8Lang.Plugins)
        {
            var reference = config.References.FirstOrDefault(item =>
                string.Equals(item.PackageId, plugin.PackageId, StringComparison.Ordinal));
            if (reference is null)
            {
                throw new InvalidOperationException(
                    $"DSL 插件包 '{plugin.PackageId}' 未在项目 References 中声明版本。");
            }

            dependencies.Add(new DslPluginDependency(
                plugin.PackageId,
                reference.Version,
                plugin.EntryAssembly,
                plugin.EntryType));
        }

        return dependencies;
    }
}
