using Old8Lang.ProjectManagement;
using Old8Lang.Semantic;

namespace Old8Lang.App.Commands;

/// <summary>
/// 无执行语义检查命令：只读取源码并运行只读静态分析，不加载插件、不执行脚本/静态初始化/外部进程、不写文件。
/// </summary>
public class CheckCommand : ICommand
{
    public string Name => "check";
    public string Description => "对文件、目录或项目执行不执行脚本的静态语义检查";
    public string Help => "使用: Old8Lang.App check <文件|目录>... [--type-check <dynamic|checked|strict>] [--target <f|il|vm>]";

    public int Execute(string[] args)
    {
        var parsed = TypeCheckCli.Parse(args);
        if (parsed.MissingValue)
        {
            Console.WriteLine($"错误: {TypeCheckCli.ArgumentName} 缺少取值，可选值: {string.Join(" / ", TypeCheckConfig.ValidValues)}");
            return 1;
        }

        if (parsed.MissingTargetValue)
        {
            Console.WriteLine("错误: --target 缺少取值，可选值: f / il / vm");
            return 1;
        }
        if (parsed.InvalidTargetValue)
        {
            Console.WriteLine("错误: --target 取值无效，可选值: f / il / vm");
            return 1;
        }

        if (parsed.RemainingArgs.Length == 0)
        {
            Console.WriteLine("错误: 缺少检查目标");
            Console.WriteLine(Help);
            return 1;
        }

        var targets = new List<string>();
        foreach (var raw in parsed.RemainingArgs)
        {
            if (Directory.Exists(raw))
            {
                targets.AddRange(EnumerateSourceFiles(raw));
            }
            else if (File.Exists(raw))
            {
                targets.Add(raw);
            }
            else
            {
                Console.WriteLine($"错误: 未找到检查目标: {raw}");
                return 1;
            }
        }

        if (targets.Count == 0)
        {
            Console.WriteLine("错误: 未找到可检查的 .old8 或 .ol 文件");
            return 1;
        }

        var hasErrors = false;
        foreach (var file in targets.Distinct(StringComparer.Ordinal))
        {
            string source;
            try
            {
                source = File.ReadAllText(file);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Old8Lang] {file}(1:0): error O8-IO-001: 无法读取文件: {ex.Message}");
                hasErrors = true;
                continue;
            }

            var explicitTarget = !string.IsNullOrWhiteSpace(parsed.TargetValue);
            var mode = explicitTarget ? TypeCheckCli.MapMode(parsed.TargetValue!) : ResolveModeForFile(file);
            var result = TypeCheckCli.AnalyzeFile(
                file,
                source,
                mode,
                parsed.OverrideValue,
                typeInferenceEnabled: true,
                legacyNoTypeCheck: parsed.HasLegacyNoTypeCheck,
                explicitTargetRequested: explicitTarget);
            TypeCheckCli.WriteDiagnostics(result, Console.Out, file);
            if (result.HasErrors || result.TypeCheck.CliOverrideInvalid)
            {
                hasErrors = true;
            }
        }

        return hasErrors ? 1 : 0;
    }

    private static IEnumerable<string> EnumerateSourceFiles(string directory)
    {
        var root = Path.GetFullPath(directory);
        var stack = new Stack<string>();
        stack.Push(root);
        var results = new List<string>();
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(current);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is ".old8" or ".ol")
                {
                    results.Add(file);
                }
            }

            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(current);
            }
            catch
            {
                continue;
            }

            foreach (var child in children)
            {
                var name = Path.GetFileName(child);
                if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                stack.Push(child);
            }
        }

        results.Sort(StringComparer.Ordinal);
        return results;
    }

    private static SemanticTargetMode ResolveModeForFile(string file)
    {
        var projectRoot = ProjectConfig.FindProjectRoot(Path.GetDirectoryName(Path.GetFullPath(file)) ?? Environment.CurrentDirectory);
        if (projectRoot is null) return SemanticTargetMode.Interpreter;
        var config = ProjectConfig.LoadFromDirectory(projectRoot);
        var runtime = config?.Old8Lang?.Runtime?.Trim().ToLowerInvariant();
        return runtime switch
        {
            "il" or "compiler" => SemanticTargetMode.Il,
            "vm" or "bytecode" => SemanticTargetMode.Vm,
            _ => SemanticTargetMode.Interpreter
        };
    }
}
