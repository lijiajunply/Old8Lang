using Old8Lang.Runtime;
using Old8Lang.App.Services;
using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.App.Commands;

/// <summary>
/// old8lang new - 原生项目模板命令族
/// </summary>
public sealed class NewCommand : ICommand
{
    public string Name => "new";
    public string Description => "从内置或已安装模板创建 Old8Lang 项目";

    public string Help => """
        用法:
          old8lang new list [--json]
          old8lang new <短名> --help
          old8lang new <短名> [-n <名称>] [-o <目录>] [模板参数...]
          old8lang new install <本地模板目录或包ID[@版本]> [-r <仓库地址>] [-k <API密钥>]
          old8lang new uninstall <包ID>
          old8lang new update [包ID] [-k <API密钥>]

        公共选项:
          -n, --name <名称>       指定项目名称（默认由目标目录末段推导）
          -o, --output <目录>     指定输出目录（默认当前目录或 ./<名称>）
          -h, --help              显示帮助信息

        常用示例:
          old8lang new list
          old8lang new console -n HelloWorld
          old8lang new console -n Calculator --tests -o ./examples/calculator
          old8lang new library -n MyMathLib
          old8lang new webapi -n HelloApi --port 8080 --tests
          old8lang new install ./company-templates
          old8lang new install Company.Templates
          old8lang new install Company.Templates@1.2.0
          old8lang new update Company.Templates
          old8lang new update
          old8lang new uninstall Company.Templates
        """;

    private readonly TemplatePackageService _service;

    public NewCommand(TemplatePackageService? service = null)
    {
        _service = service ?? new TemplatePackageService();
    }

    public int Execute(string[] args)
    {
        try
        {
            if (args.Length == 0 || IsHelpToken(args[0]))
            {
                ExecutionOutput.WriteLine(Help);
                return 0;
            }

            var sub = args[0];
            var rest = args.Skip(1).ToArray();

            return sub.ToLowerInvariant() switch
            {
                "help" => ExecuteHelp(rest),
                "list" => ExecuteList(rest),
                "install" => ExecuteInstall(rest),
                "uninstall" => ExecuteUninstall(rest),
                "update" => ExecuteUpdate(rest),
                _ => ExecuteCreate(sub, rest)
            };
        }
        catch (TemplateException ex)
        {
            CommandHelper.PrintError(ex.Message);
            return 1;
        }
        catch (Exception ex)
        {
            CommandHelper.PrintError($"模板命令执行失败: {ex.Message}");
            return 1;
        }
    }

    private int ExecuteHelp(string[] args)
    {
        if (args.Length == 0)
        {
            ExecutionOutput.WriteLine(Help);
            return 0;
        }

        var catalog = _service.CreateCatalog();
        var entry = catalog.FindByShortName(args[0]);
        if (entry is null)
        {
            CommandHelper.PrintError($"未知模板短名 '{args[0]}'。运行 'old8lang new list' 查看可用模板。");
            return 1;
        }

        PrintTemplateHelp(entry);
        return 0;
    }

    private int ExecuteList(string[] args)
    {
        if (args.Any(IsHelpToken))
        {
            ExecutionOutput.WriteLine("用法: old8lang new list [--json]\n列出所有内置与已安装的项目模板（离线，按短名排序）。");
            return 0;
        }

        var asJson = false;
        foreach (var arg in args)
        {
            if (arg == "--json")
            {
                asJson = true;
            }
            else
            {
                CommandHelper.PrintError($"'new list' 不接受额外参数: '{arg}'。用法: old8lang new list [--json]");
                return 1;
            }
        }

        var catalog = _service.CreateCatalog();
        if (asJson)
        {
            var payload = new
            {
                templates = catalog.Entries.Select(entry => new
                {
                    shortName = entry.Descriptor.ShortName,
                    name = entry.Descriptor.Name,
                    description = entry.Descriptor.Description,
                    source = entry.SourceDisplayName,
                    sourceKind = entry.SourceKind.ToString(),
                    packageId = entry.PackageId,
                    version = entry.Version,
                    runtimeRequirement = entry.Descriptor.RuntimeRequirement ?? string.Empty,
                    parameters = entry.Descriptor.Parameters.Values.Select(p => new
                    {
                        name = p.Name,
                        type = p.Type.ToString().ToLowerInvariant(),
                        @default = p.DefaultValue,
                        description = p.Description,
                        min = p.Min,
                        max = p.Max,
                        choices = p.Choices
                    }).ToArray()
                }).ToArray(),
                warnings = catalog.Warnings
            };

            ExecutionOutput.WriteLine(System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true
            }));
            return 0;
        }

        PrintCatalogWarnings(catalog);

        ExecutionOutput.WriteLine("可用项目模板:");
        ExecutionOutput.WriteLine();
        ExecutionOutput.WriteLine($"{"短名",-18} {"来源",-6} {"版本",-10} {"包 ID",-30} 描述");
        ExecutionOutput.WriteLine(new string('-', 90));

        foreach (var entry in catalog.Entries)
        {
            ExecutionOutput.WriteLine(
                $"{entry.Descriptor.ShortName,-18} {entry.SourceDisplayName,-6} {entry.Version,-10} {entry.PackageId,-30} {entry.Descriptor.Description}");
        }

        return 0;
    }

    private int ExecuteInstall(string[] args)
    {
        if (args.Length == 0 || args.Any(IsHelpToken))
        {
            ExecutionOutput.WriteLine("""
                用法: old8lang new install <本地模板目录或包ID[@精确版本]> [选项]
                将本地模板目录（按快照）或远程受信任模板包安装到用户模板仓库。

                选项:
                  -r, --registry <地址>   指定远程模板包仓库地址（覆盖环境变量与全局配置，忽略当前项目配置）
                  -k, --api-key <密钥>    指定访问远程源的 API 密钥
                  -h, --help              显示帮助信息
                """);
            return args.Length == 0 ? 1 : 0;
        }

        string? specifier = null;
        string? registryOverride = null;
        string? apiKeyOverride = null;
        var seenRegistry = false;
        var seenApiKey = false;

        for (int i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (token is "-r" or "--registry")
            {
                if (seenRegistry)
                {
                    throw new TemplateException("参数 '-r/--registry' 不能重复传入。");
                }
                if (i + 1 >= args.Length || IsInstallOptionToken(args[i + 1]))
                {
                    throw new TemplateException($"参数 '{token}' 缺少值。示例: old8lang new install Company.Templates --registry https://package.old8lang.site");
                }

                registryOverride = args[++i];
                seenRegistry = true;
                continue;
            }

            if (token.StartsWith("--registry=", StringComparison.Ordinal))
            {
                if (seenRegistry)
                {
                    throw new TemplateException("参数 '-r/--registry' 不能重复传入。");
                }

                registryOverride = token["--registry=".Length..];
                if (string.IsNullOrEmpty(registryOverride))
                {
                    throw new TemplateException("参数 '--registry' 缺少值。");
                }

                seenRegistry = true;
                continue;
            }

            if (token is "-k" or "--api-key")
            {
                if (seenApiKey)
                {
                    throw new TemplateException("参数 '-k/--api-key' 不能重复传入。");
                }
                if (i + 1 >= args.Length || IsInstallOptionToken(args[i + 1]))
                {
                    throw new TemplateException($"参数 '{token}' 缺少值。");
                }

                apiKeyOverride = args[++i];
                seenApiKey = true;
                continue;
            }

            if (token.StartsWith("--api-key=", StringComparison.Ordinal))
            {
                if (seenApiKey)
                {
                    throw new TemplateException("参数 '-k/--api-key' 不能重复传入。");
                }

                apiKeyOverride = token["--api-key=".Length..];
                if (string.IsNullOrEmpty(apiKeyOverride))
                {
                    throw new TemplateException("参数 '--api-key' 缺少值。");
                }

                seenApiKey = true;
                continue;
            }

            if (token.StartsWith('-'))
            {
                throw new TemplateException($"'new install' 未知选项 '{token}'。运行 'old8lang new install --help' 查看用法。");
            }

            if (specifier is not null)
            {
                throw new TemplateException($"'new install' 仅接受一个来源参数，发现多余参数 '{token}'。");
            }

            specifier = token;
        }

        if (string.IsNullOrWhiteSpace(specifier))
        {
            throw new TemplateException("缺少模板包来源参数。示例: old8lang new install ./my-templates 或 old8lang new install Company.Templates");
        }

        var result = _service.Install(specifier, Directory.GetCurrentDirectory(), registryOverride, apiKeyOverride);
        if (result.AlreadyInstalled)
        {
            CommandHelper.PrintInfo($"模板包 '{result.PackageId}@{result.Version}' 已安装且内容一致，无需重复安装。");
        }
        else if (!string.IsNullOrEmpty(result.UpgradedFromVersion))
        {
            var action = result.IsDowngrade ? "回退" : "更新";
            CommandHelper.PrintSuccess(
                $"已将模板包 '{result.PackageId}' 从 {result.UpgradedFromVersion} {action}为 {result.Version}。");
        }
        else
        {
            CommandHelper.PrintSuccess($"已安装模板包 '{result.PackageId}@{result.Version}'。");
        }

        ExecutionOutput.WriteLine($"  包含模板: {string.Join(", ", result.ShortNames)}");
        return 0;
    }

    private int ExecuteUninstall(string[] args)
    {
        if (args.Length == 0 || args.Any(IsHelpToken))
        {
            ExecutionOutput.WriteLine("用法: old8lang new uninstall <包ID>\n卸载已安装的用户模板包（内置模板不可卸载）。");
            return args.Length == 0 ? 1 : 0;
        }

        if (args.Length > 1)
        {
            CommandHelper.PrintError($"'new uninstall' 仅接受一个包 ID 参数，发现多余参数 '{args[1]}'。");
            return 1;
        }

        var removed = _service.Uninstall(args[0]);
        CommandHelper.PrintSuccess($"已卸载模板包 '{removed.PackageId}@{removed.Version}'（移除模板: {string.Join(", ", removed.ShortNames)}）。");
        return 0;
    }

    private int ExecuteUpdate(string[] args)
    {
        if (args.Any(IsHelpToken))
        {
            ExecutionOutput.WriteLine("""
                用法: old8lang new update [包ID] [选项]
                从原始远程源更新已安装的模板包；省略包 ID 时逐包独立更新并汇总结果。
                本地源模板包请重新执行 'old8lang new install <目录>'。

                选项:
                  -k, --api-key <密钥>    指定访问远程源的 API 密钥
                  -h, --help              显示帮助信息
                """);
            return 0;
        }

        string? targetId = null;
        string? apiKeyOverride = null;
        var seenApiKey = false;

        for (int i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (token is "-k" or "--api-key")
            {
                if (seenApiKey)
                {
                    throw new TemplateException("参数 '-k/--api-key' 不能重复传入。");
                }
                if (i + 1 >= args.Length || IsInstallOptionToken(args[i + 1]))
                {
                    throw new TemplateException($"参数 '{token}' 缺少值。");
                }

                apiKeyOverride = args[++i];
                seenApiKey = true;
                continue;
            }

            if (token.StartsWith("--api-key=", StringComparison.Ordinal))
            {
                if (seenApiKey)
                {
                    throw new TemplateException("参数 '-k/--api-key' 不能重复传入。");
                }

                apiKeyOverride = token["--api-key=".Length..];
                if (string.IsNullOrEmpty(apiKeyOverride))
                {
                    throw new TemplateException("参数 '--api-key' 缺少值。");
                }

                seenApiKey = true;
                continue;
            }

            if (token.StartsWith('-'))
            {
                throw new TemplateException($"'new update' 未知选项 '{token}'。运行 'old8lang new update --help' 查看用法。");
            }

            if (targetId is not null)
            {
                throw new TemplateException($"'new update' 最多接受一个包 ID 参数，发现多余参数 '{token}'。");
            }

            targetId = token;
        }

        var results = _service.Update(targetId, apiKeyOverride);
        if (results.Count == 0)
        {
            CommandHelper.PrintInfo("当前未安装任何用户模板包。");
            return 0;
        }

        var hasFailure = false;
        foreach (var (_, success, message) in results)
        {
            if (success)
            {
                CommandHelper.PrintSuccess(message);
            }
            else
            {
                hasFailure = true;
                CommandHelper.PrintError(message);
            }
        }

        return hasFailure ? 1 : 0;
    }

    private int ExecuteCreate(string shortName, string[] args)
    {
        if (shortName.StartsWith('-'))
        {
            CommandHelper.PrintError($"未知选项 '{shortName}'。运行 'old8lang new --help' 查看用法。");
            return 1;
        }

        var catalog = _service.CreateCatalog();
        PrintCatalogWarnings(catalog);

        var entry = catalog.FindByShortName(shortName);
        if (entry is null)
        {
            var available = string.Join(", ", catalog.Entries.Select(e => e.Descriptor.ShortName));
            CommandHelper.PrintError($"未知模板短名 '{shortName}'。可用模板: {available}。示例: old8lang new console -n HelloWorld");
            return 1;
        }

        if (args.Any(IsHelpToken))
        {
            PrintTemplateHelp(entry);
            return 0;
        }

        var (nameOption, outputOption, rawParams) = ParseCreateArguments(entry.Descriptor, args);
        var plan = TemplatePlanner.Plan(entry, new TemplateGenerationOptions
        {
            ProjectName = nameOption,
            OutputDirectory = outputOption,
            WorkingDirectory = Directory.GetCurrentDirectory(),
            RawParameters = rawParams
        });

        var writeResult = TemplateWriter.Write(plan);

        CommandHelper.PrintSuccess($"已使用模板 '{entry.Descriptor.ShortName}' 创建项目 '{plan.ProjectName}'！");
        ExecutionOutput.WriteLine($"  目标目录: {writeResult.TargetDirectory}");

        var enabledParams = plan.ResolvedParameters
            .Select(kv => $"{kv.Key}={kv.Value}")
            .ToList();
        if (enabledParams.Count > 0)
        {
            ExecutionOutput.WriteLine($"  模板参数: {string.Join(", ", enabledParams)}");
        }

        ExecutionOutput.WriteLine();
        ExecutionOutput.WriteLine("下一步:");
        var currentFull = Path.GetFullPath(Directory.GetCurrentDirectory());
        if (!string.Equals(currentFull, writeResult.TargetDirectory, StringComparison.Ordinal))
        {
            var relDir = Path.GetRelativePath(currentFull, writeResult.TargetDirectory);
            var cdTarget = relDir.Contains(' ') ? $"\"{relDir}\"" : relDir;
            ExecutionOutput.WriteLine($"  cd {cdTarget}");
        }

        if (plan.ScriptNames.Contains("test"))
        {
            ExecutionOutput.WriteLine("  old8lang run test");
        }

        if (plan.ScriptNames.Contains("build"))
        {
            ExecutionOutput.WriteLine("  old8lang run build");
        }

        if (plan.ScriptNames.Contains("start"))
        {
            ExecutionOutput.WriteLine("  old8lang run start");
        }

        return 0;
    }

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
