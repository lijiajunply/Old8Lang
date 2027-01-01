using Old8Lang.Hosting;
using Old8Lang.ProjectManagement;
using Old8Lang.Semantic;

namespace Old8Lang.App.Commands;

/// <summary>
/// 无执行语义检查命令：只读取源码并运行只读静态分析，不加载插件、不执行脚本/静态初始化/外部进程、不写文件。
/// </summary>
public class CheckCommand : ICommand
{
    private const string ExplainPerformanceOption = "--explain-performance";

    public string Name => "check";
    public string Description => "对文件、目录或项目执行不执行脚本的静态语义检查";
    public string Help =>
        "使用: Old8Lang.App check <文件|目录>... [--type-check <dynamic|checked|strict>] [--target <f|il|vm>] [--emit-contracts <json文件>] [--explain-performance]\n" +
        "  --explain-performance 需同时显式指定 --target il 或 --target vm，只输出静态性能提示与覆盖范围，不运行脚本";

    public int Execute(string[] args)
    {
        string? emitContractsPath = null;
        var explainPerformance = false;
        string? explainPerformanceError = null;
        var remainingArgs = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--emit-contracts")
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    ExecutionOutput.WriteLine("错误: --emit-contracts 缺少输出文件路径");
                    return 1;
                }

                emitContractsPath = args[++i];
                continue;
            }

            if (arg.StartsWith("--emit-contracts=", StringComparison.Ordinal))
            {
                emitContractsPath = arg["--emit-contracts=".Length..];
                if (string.IsNullOrWhiteSpace(emitContractsPath))
                {
                    ExecutionOutput.WriteLine("错误: --emit-contracts 缺少输出文件路径");
                    return 1;
                }

                continue;
            }

            if (arg == ExplainPerformanceOption)
            {
                if (explainPerformance)
                    explainPerformanceError ??= $"错误: {ExplainPerformanceOption} 重复指定";
                explainPerformance = true;
                continue;
            }

            if (arg.StartsWith(ExplainPerformanceOption + "=", StringComparison.Ordinal))
            {
                explainPerformance = true;
                explainPerformanceError ??= $"错误: {ExplainPerformanceOption} 不接受取值";
                continue;
            }

            remainingArgs.Add(arg);
        }

        var parsed = TypeCheckCli.Parse([.. remainingArgs]);
        if (explainPerformance && explainPerformanceError is not null)
        {
            ExecutionOutput.WriteLine(explainPerformanceError);
            ExecutionOutput.WriteLine(Help);
            return 1;
        }

        if (explainPerformance)
        {
            var targetError = parsed.MissingTargetValue
                ? "错误: --target 缺少取值；--explain-performance 需要显式 --target il 或 --target vm"
                : parsed.InvalidTargetValue
                    ? "错误: --target 取值无效；--explain-performance 仅支持 --target il 或 --target vm"
                    : parsed.HasDuplicateTarget
                        ? "错误: --target 重复指定"
                        : parsed.TargetValue is not ("il" or "vm")
                            ? parsed.TargetValue is null
                                ? "错误: 缺少显式目标；--explain-performance 需要 --target il 或 --target vm"
                                : $"错误: --target {parsed.TargetValue} 不提供性能提示；--explain-performance 仅支持 --target il 或 --target vm"
                            : null;
            if (targetError is not null)
            {
                ExecutionOutput.WriteLine(targetError);
                ExecutionOutput.WriteLine(Help);
                return 1;
            }
        }

        if (parsed.MissingValue)
        {
            ExecutionOutput.WriteLine($"错误: {TypeCheckCli.ArgumentName} 缺少取值，可选值: {string.Join(" / ", TypeCheckConfig.ValidValues)}");
            return 1;
        }

        if (parsed.MissingTargetValue)
        {
            ExecutionOutput.WriteLine("错误: --target 缺少取值，可选值: f / il / vm");
            return 1;
        }
        if (parsed.InvalidTargetValue)
        {
            ExecutionOutput.WriteLine("错误: --target 取值无效，可选值: f / il / vm");
            return 1;
        }

        if (parsed.RemainingArgs.Length == 0)
        {
            ExecutionOutput.WriteLine("错误: 缺少检查目标");
            ExecutionOutput.WriteLine(Help);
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
                ExecutionOutput.WriteLine($"错误: 未找到检查目标: {raw}");
                return 1;
            }
        }

        if (targets.Count == 0)
        {
            ExecutionOutput.WriteLine("错误: 未找到可检查的 .old8 或 .ol 文件");
            return 1;
        }

        var hasErrors = false;
        var exportSources = new List<Runtime.Contracts.ContractExportSource>();
        var orderedTargets = explainPerformance
            ? targets
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(file => file.Replace('\\', '/'), StringComparer.Ordinal)
            : targets.Distinct(StringComparer.Ordinal);
        var performanceTarget = parsed.TargetValue == "il"
            ? PerformanceDiagnosticTarget.Il
            : PerformanceDiagnosticTarget.Vm;
        foreach (var file in orderedTargets)
        {
            string source;
            try
            {
                source = File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                ExecutionOutput.WriteLine($"[Old8Lang] {file}(1:0): error O8-IO-001: 无法读取文件: {ex.Message}");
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
            TypeCheckCli.WriteDiagnostics(result, ExecutionOutput.Out, file);
            if (explainPerformance)
            {
                WritePerformanceExplanation(performanceTarget, result, file);
            }

            if (result.HasErrors || result.TypeCheck.CliOverrideInvalid)
            {
                hasErrors = true;
            }

            if (emitContractsPath is not null)
            {
                string? projectRoot = null;
                try
                {
                    projectRoot = ProjectConfig.FindProjectRoot(
                        Path.GetDirectoryName(Path.GetFullPath(file)) ?? Environment.CurrentDirectory);
                }
                catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                    // 无法定位项目根时退回到当前工作目录相对路径。
                }

                exportSources.Add(new Runtime.Contracts.ContractExportSource(file, source, projectRoot));
            }
        }

        if (emitContractsPath is not null)
        {
            if (hasErrors)
            {
                return 1;
            }

            string json;
            try
            {
                json = Runtime.Contracts.ContractJsonExporter.ExportMany(exportSources);
            }
            catch (Error.Old8Exception ex)
            {
                var path = exportSources.Count == 1 ? exportSources[0].FilePath : string.Empty;
                var displayPath = string.IsNullOrEmpty(path) ? "<contract>" : path;
                ExecutionOutput.WriteLine(
                    $"[Old8Lang] {displayPath}({Math.Max(1, ex.Position.Line)}:{Math.Max(0, ex.Position.Column)}): error {StaticDiagnosticCodes.ContractDeclarationInvalid}: {ex.Message}");
                return 1;
            }
            catch (Exception ex) when (ex is Error.Old8Exception or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
            {
                ExecutionOutput.WriteLine($"[Old8Lang] 导出契约失败: {ex.Message}");
                return 1;
            }

            if (!TryWriteAllTextAtomically(emitContractsPath, json, out var writeError))
            {
                ExecutionOutput.WriteLine($"错误: 无法写入契约导出文件 '{emitContractsPath}': {writeError}");
                return 1;
            }
        }

        return hasErrors ? 1 : 0;
    }

    private static void WritePerformanceExplanation(
        PerformanceDiagnosticTarget target,
        StaticSemanticResult result,
        string file)
    {
        var targetName = target == PerformanceDiagnosticTarget.Il ? "il" : "vm";
        PerformanceDiagnosticReport report;
        try
        {
            report = PerformanceDiagnosticsComposition.Collect(target, [result]);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            ExecutionOutput.WriteLine(
                $"[performance] 报告不完整：{targetName} 性能提示生成失败（{ex.GetType().Name}: {ex.Message}）");
            return;
        }

        foreach (var hint in report.Hints)
        {
            var path = DisplayUriPath(hint.Range.Uri, file);
            var line = Math.Max(1, hint.Range.Line);
            var column = Math.Max(0, hint.Range.Column);
            ExecutionOutput.WriteLine($"{path}({line}:{column}) [{targetName} {hint.ReasonId}] {hint.Detail}");
            if (!string.IsNullOrWhiteSpace(hint.Advice))
                ExecutionOutput.WriteLine($"  {hint.Advice}");
        }

        if (report.Coverage.Count == 0)
        {
            ExecutionOutput.WriteLine(
                $"[performance] target={targetName} coverage=incomplete rules=none path={DisplayUriPath(result.Uri, file)} detail=报告未收集");
            return;
        }

        foreach (var scope in report.Coverage)
        {
            var status = scope.Status switch
            {
                PerformanceCoverageStatus.Complete => "complete",
                PerformanceCoverageStatus.Limited => "limited",
                _ => "not-analyzed"
            };
            var rules = scope.RulesApplied ? "applied" : "none";
            ExecutionOutput.WriteLine(
                $"[performance] target={targetName} coverage={status} rules={rules} path={DisplayUriPath(scope.Uri, file)} detail={scope.Detail}");
        }
    }

    private static string DisplayUriPath(string uri, string fallbackPath)
    {
        if (uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return new Uri(uri).LocalPath;
            }
            catch (Exception ex) when (ex is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
                // 回退到检查文件路径。
            }
        }

        return !string.IsNullOrWhiteSpace(fallbackPath) ? fallbackPath : uri;
    }

    private static bool TryWriteAllTextAtomically(string targetPath, string content, out string? error)
    {
        string? tempPath = null;
        try
        {
            var fullPath = Path.GetFullPath(targetPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                error = "目标目录不存在";
                return false;
            }

            tempPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(tempPath, content, new System.Text.UTF8Encoding(false));
            File.Move(tempPath, fullPath, overwrite: true);
            tempPath = null;
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (tempPath is not null)
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                    // 清理失败不影响原文件保护
                }
            }
        }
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
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
