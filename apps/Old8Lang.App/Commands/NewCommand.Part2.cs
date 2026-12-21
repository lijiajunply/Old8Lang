using Old8Lang.Runtime;
using Old8Lang.App.Services;
using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.App.Commands;

/// <summary>Partial implementation split from NewCommand.</summary>
public sealed partial class NewCommand
{

    private static (string? Name, string? Output, Dictionary<string, string?> Parameters) ParseCreateArguments(
        TemplateDescriptor descriptor,
        string[] args)
    {
        string? nameOption = null;
        string? outputOption = null;
        var seenName = false;
        var seenOutput = false;
        var rawParams = new Dictionary<string, string?>(StringComparer.Ordinal);

        for (int i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (token is "-n" or "--name")
            {
                if (seenName)
                {
                    throw new TemplateException("参数 '-n/--name' 不能重复传入。");
                }
                if (i + 1 >= args.Length || IsOptionLike(args[i + 1]))
                {
                    throw new TemplateException($"参数 '{token}' 缺少值。示例: old8lang new {descriptor.ShortName} -n MyApp");
                }

                nameOption = args[++i];
                seenName = true;
                continue;
            }

            if (token.StartsWith("--name=", StringComparison.Ordinal))
            {
                if (seenName)
                {
                    throw new TemplateException("参数 '-n/--name' 不能重复传入。");
                }

                nameOption = token["--name=".Length..];
                if (string.IsNullOrEmpty(nameOption))
                {
                    throw new TemplateException($"参数 '--name' 缺少值。示例: old8lang new {descriptor.ShortName} -n MyApp");
                }
                seenName = true;
                continue;
            }

            if (token is "-o" or "--output")
            {
                if (seenOutput)
                {
                    throw new TemplateException("参数 '-o/--output' 不能重复传入。");
                }
                if (i + 1 >= args.Length || IsOptionLike(args[i + 1]))
                {
                    throw new TemplateException($"参数 '{token}' 缺少值。示例: old8lang new {descriptor.ShortName} -o ./my-app");
                }

                outputOption = args[++i];
                seenOutput = true;
                continue;
            }

            if (token.StartsWith("--output=", StringComparison.Ordinal))
            {
                if (seenOutput)
                {
                    throw new TemplateException("参数 '-o/--output' 不能重复传入。");
                }

                outputOption = token["--output=".Length..];
                if (string.IsNullOrEmpty(outputOption))
                {
                    throw new TemplateException($"参数 '--output' 缺少值。示例: old8lang new {descriptor.ShortName} -o ./my-app");
                }
                seenOutput = true;
                continue;
            }

            if (token.StartsWith("--", StringComparison.Ordinal) && token.Length > 2)
            {
                var eqIndex = token.IndexOf('=');
                var paramName = eqIndex > 0 ? token[2..eqIndex] : token[2..];
                var inlineValue = eqIndex > 0 ? token[(eqIndex + 1)..] : null;

                if (!descriptor.Parameters.TryGetValue(paramName, out var paramDef))
                {
                    var supported = descriptor.Parameters.Count == 0
                        ? "（此模板无附加参数）"
                        : string.Join(", ", descriptor.Parameters.Keys.Select(k => $"--{k}"));
                    throw new TemplateException(
                        $"未知参数 '--{paramName}'。模板 '{descriptor.ShortName}' 可用参数: {supported}。运行 'old8lang new {descriptor.ShortName} --help' 查看详情。");
                }

                if (rawParams.ContainsKey(paramName))
                {
                    throw new TemplateException($"模板参数 '--{paramName}' 不能重复传入。");
                }

                if (paramDef.Type == TemplateParameterType.Bool)
                {
                    rawParams[paramName] = inlineValue;
                }
                else
                {
                    if (inlineValue is not null)
                    {
                        rawParams[paramName] = inlineValue;
                    }
                    else
                    {
                        if (i + 1 >= args.Length || IsOptionLike(args[i + 1]))
                        {
                            throw new TemplateException(
                                $"参数 '--{paramName}' 缺少值。示例: old8lang new {descriptor.ShortName} --{paramName} {paramDef.DefaultValue}");
                        }

                        rawParams[paramName] = args[++i];
                    }
                }

                continue;
            }

            throw new TemplateException(
                $"无法识别的参数 '{token}'。示例: old8lang new {descriptor.ShortName} -n MyApp -o ./my-app");
        }

        return (nameOption, outputOption, rawParams);
    }

    private static void PrintTemplateHelp(TemplateEntry entry)
    {
        var d = entry.Descriptor;
        ExecutionOutput.WriteLine($"{d.Name} ({d.ShortName})");
        ExecutionOutput.WriteLine($"  描述: {d.Description}");
        ExecutionOutput.WriteLine($"  来源: {entry.SourceDisplayName} ({entry.PackageId}@{entry.Version})");
        if (!string.IsNullOrWhiteSpace(d.RuntimeRequirement))
        {
            ExecutionOutput.WriteLine($"  运行要求: {d.RuntimeRequirement}");
        }

        ExecutionOutput.WriteLine();
        ExecutionOutput.WriteLine($"用法: old8lang new {d.ShortName} [-n <名称>] [-o <目录>] [模板参数...]");
        ExecutionOutput.WriteLine();
        ExecutionOutput.WriteLine("公共选项:");
        ExecutionOutput.WriteLine("  -n, --name <名称>       项目名称（默认从目标目录推导）");
        ExecutionOutput.WriteLine("  -o, --output <目录>     输出目录（默认当前目录或 ./<名称>）");
        ExecutionOutput.WriteLine("  -h, --help              显示此帮助");

        if (d.Parameters.Count > 0)
        {
            ExecutionOutput.WriteLine();
            ExecutionOutput.WriteLine("模板参数:");
            foreach (var param in d.Parameters.Values)
            {
                var rangeHint = param.Type switch
                {
                    TemplateParameterType.Int when param.Min.HasValue || param.Max.HasValue
                        => $" (范围: {param.Min}..{param.Max}, 默认: {param.DefaultValue})",
                    TemplateParameterType.String when param.Choices.Count > 0
                        => $" (可选值: {string.Join("|", param.Choices)}, 默认: {param.DefaultValue})",
                    TemplateParameterType.Bool
                        => $" (开关，默认: {(bool)param.DefaultValue})",
                    _ => $" (默认: {param.DefaultValue})"
                };

                var flag = param.Type == TemplateParameterType.Bool
                    ? $"--{param.Name}"
                    : $"--{param.Name} <{param.Type.ToString().ToLowerInvariant()}>";
                ExecutionOutput.WriteLine($"  {flag,-24} {param.Description}{rangeHint}");
            }
        }

        ExecutionOutput.WriteLine();
        ExecutionOutput.WriteLine("示例:");
        ExecutionOutput.WriteLine($"  old8lang new {d.ShortName} -n MyApp");
        if (d.Parameters.ContainsKey("tests"))
        {
            ExecutionOutput.WriteLine($"  old8lang new {d.ShortName} -n MyApp --tests");
        }
    }

    private static void PrintCatalogWarnings(TemplateCatalog catalog)
    {
        foreach (var warning in catalog.Warnings)
        {
            CommandHelper.PrintWarning(warning);
        }
    }

    private static bool IsHelpToken(string token) =>
        token is "-h" or "--help";

    private static bool IsInstallOptionToken(string token) =>
        token.StartsWith("--", StringComparison.Ordinal) ||
        token is "-r" or "-k" or "-h";

    private static bool IsOptionLike(string token) =>
        token.StartsWith("--", StringComparison.Ordinal) ||
        token is "-n" or "-o" or "-h";
}
