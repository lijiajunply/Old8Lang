using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Old8Lang.ProjectManagement.Templates;

/// <summary>
/// 模板生成选项
/// </summary>
public sealed class TemplateGenerationOptions
{
    public string? ProjectName { get; init; }
    public string? OutputDirectory { get; init; }
    public string WorkingDirectory { get; init; } = Directory.GetCurrentDirectory();
    public IReadOnlyDictionary<string, string?> RawParameters { get; init; } =
        new Dictionary<string, string?>(StringComparer.Ordinal);
    public string Version { get; init; } = "1.0.0";
    public string? DescriptionOverride { get; init; }
    public string? AuthorOverride { get; init; }
    public string? LicenseOverride { get; init; }
    public string? MainOverride { get; init; }
    public string? Old8LangVersionOverride { get; init; }
    public bool AllowExistingNonEmptyDirectory { get; init; }
    public bool PreserveExistingFiles { get; init; }
}

/// <summary>
/// 规划后的待输出文件
/// </summary>
public sealed record PlannedFile(string RelativePath, byte[] Content, bool IsText);

/// <summary>
/// 规划后的完整生成方案
/// </summary>
public sealed record TemplateGenerationPlan
{
    public required TemplateEntry Template { get; init; }
    public required string ProjectName { get; init; }
    public required string TargetDirectory { get; init; }
    public required IReadOnlyDictionary<string, object> ResolvedParameters { get; init; }
    public required IReadOnlyList<string> Directories { get; init; }
    public required IReadOnlyList<PlannedFile> Files { get; init; }
    public required bool AllowExistingNonEmptyDirectory { get; init; }
    public required bool PreserveExistingFiles { get; init; }
    public string? MainEntry { get; init; }
    public IReadOnlyList<string> ScriptNames { get; init; } = [];
}

/// <summary>
/// 模板规划器：解析名称/目录/参数、求值条件、渲染文本、合并 project 配置并检查冲突
/// </summary>
public static class TemplatePlanner
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions ProjectJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static (string ProjectName, string TargetDirectory) ResolveNameAndOutput(
        string? nameOption,
        string? outputOption,
        string workingDirectory)
    {
        var baseDir = Path.GetFullPath(workingDirectory);
        string targetDir;
        string projectName;

        if (!string.IsNullOrEmpty(nameOption) && !string.IsNullOrEmpty(outputOption))
        {
            projectName = nameOption;
            targetDir = ResolveFullPath(baseDir, outputOption);
        }
        else if (!string.IsNullOrEmpty(nameOption))
        {
            projectName = nameOption;
            TemplateValidator.ValidateProjectName(projectName);
            targetDir = Path.GetFullPath(Path.Combine(baseDir, projectName));
        }
        else if (!string.IsNullOrEmpty(outputOption))
        {
            targetDir = ResolveFullPath(baseDir, outputOption);
            projectName = ExtractDirectoryLeafName(targetDir);
        }
        else
        {
            targetDir = baseDir;
            projectName = ExtractDirectoryLeafName(targetDir);
        }

        try
        {
            TemplateValidator.ValidateProjectName(projectName);
        }
        catch (TemplateException ex)
        {
            if (string.IsNullOrEmpty(nameOption))
            {
                throw new TemplateException(
                    $"无法从目标目录 '{targetDir}' 推导合法的项目名: {ex.Message} 请使用 -n <名称> 显式指定项目名。",
                    ex);
            }

            throw;
        }

        return (projectName, targetDir);
    }

    public static IReadOnlyDictionary<string, object> ResolveParameters(
        TemplateDescriptor descriptor,
        IReadOnlyDictionary<string, string?> rawParameters)
    {
        var resolved = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (name, def) in descriptor.Parameters)
        {
            resolved[name] = def.DefaultValue;
        }

        foreach (var (rawKey, rawValue) in rawParameters)
        {
            if (!descriptor.Parameters.TryGetValue(rawKey, out var def))
            {
                var supported = descriptor.Parameters.Count == 0
                    ? "（此模板无附加参数）"
                    : string.Join(", ", descriptor.Parameters.Keys.Select(k => $"--{k}"));
                throw new TemplateException(
                    $"模板 '{descriptor.ShortName}' 不支持参数 '--{rawKey}'。可用模板参数: {supported}。");
            }

            switch (def.Type)
            {
                case TemplateParameterType.Bool:
                    if (rawValue is null || rawValue.Equals("true", StringComparison.OrdinalIgnoreCase))
                    {
                        resolved[rawKey] = true;
                    }
                    else
                    {
                        throw new TemplateException(
                            $"布尔参数 '--{rawKey}' 仅用于开启选项，不接受值 '{rawValue}'。示例: old8lang new {descriptor.ShortName} --{rawKey}");
                    }
                    break;

                case TemplateParameterType.Int:
                    if (string.IsNullOrEmpty(rawValue))
                    {
                        throw new TemplateException(
                            $"参数 '--{rawKey}' 缺少整数值。示例: old8lang new {descriptor.ShortName} --{rawKey} {def.DefaultValue}");
                    }

                    if (!TryParseStrictDecimalInt(rawValue, out var intVal))
                    {
                        throw new TemplateException(
                            $"参数 '--{rawKey}' 需要十进制整数，当前值为 '{rawValue}'。示例: old8lang new {descriptor.ShortName} --{rawKey} {def.DefaultValue}");
                    }

                    if ((def.Min.HasValue && intVal < def.Min.Value) ||
                        (def.Max.HasValue && intVal > def.Max.Value))
                    {
                        var rangeText = $"{def.Min?.ToString(CultureInfo.InvariantCulture) ?? "-∞"}..{def.Max?.ToString(CultureInfo.InvariantCulture) ?? "+∞"}";
                        throw new TemplateException(
                            $"参数 '--{rawKey}' 的值 {intVal} 超出允许范围 [{rangeText}]。");
                    }

                    resolved[rawKey] = intVal;
                    break;

                case TemplateParameterType.String:
                    if (rawValue is null)
                    {
                        throw new TemplateException(
                            $"参数 '--{rawKey}' 缺少字符串值。示例: old8lang new {descriptor.ShortName} --{rawKey} {def.DefaultValue}");
                    }

                    if (def.Choices.Count > 0 && !def.Choices.Contains(rawValue, StringComparer.Ordinal))
                    {
                        throw new TemplateException(
                            $"参数 '--{rawKey}' 的值 '{rawValue}' 不在允许列表 [{string.Join(", ", def.Choices)}] 中。");
                    }

                    resolved[rawKey] = rawValue;
                    break;
            }
        }

        return resolved;
    }

    public static TemplateGenerationPlan Plan(TemplateEntry entry, TemplateGenerationOptions options)
    {
        var descriptor = entry.Descriptor;
        var (projectName, targetDir) = ResolveNameAndOutput(
            options.ProjectName,
            options.OutputDirectory,
            options.WorkingDirectory);

        var resolvedParams = ResolveParameters(descriptor, options.RawParameters);

        var description = options.DescriptionOverride ?? $"{projectName} project";
        var author = options.AuthorOverride ?? string.Empty;
        var license = options.LicenseOverride ?? "MIT";
        var mainOverride = string.IsNullOrWhiteSpace(options.MainOverride)
            ? null
            : TemplateValidator.ValidateRelativePath(options.MainOverride, "main");

        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ProjectName"] = projectName,
            ["Version"] = options.Version,
            ["Description"] = description,
            ["Author"] = author,
            ["License"] = license,
            ["Main"] = mainOverride ?? "src/main.old8"
        };
        foreach (var (paramName, paramVal) in resolvedParams)
        {
            tokens[$"param.{paramName}"] = paramVal switch
            {
                bool b => b ? "true" : "false",
                int i => i.ToString(CultureInfo.InvariantCulture),
                string s => s,
                _ => paramVal.ToString() ?? string.Empty
            };
        }

        // 1. 筛选生效的目录
        var plannedDirs = new List<string>();
        var dirKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in descriptor.Directories)
        {
            var normalized = TemplateValidator.ValidateRelativePath(dir, $"{descriptor.ShortName}.directories");
            var key = TemplateValidator.NormalizeCrossPlatformKey(normalized);
            if (!dirKeys.Add(key))
            {
                throw new TemplateException($"模板 '{descriptor.ShortName}': 目录 '{normalized}' 存在跨平台重名冲突。");
            }

            plannedDirs.Add(normalized);
        }

        // 2. 筛选生效的文件规则（先筛选非 append，再处理 append）
        var activeRules = descriptor.Files
            .Where(rule => TemplateValidator.EvaluateWhen(rule.When, resolvedParams))
            .ToList();

        var primaryFiles = new Dictionary<string, (string Path, byte[] Bytes, bool IsText, TemplateFileMode Mode)>(StringComparer.Ordinal);
        var orderedFileKeys = new List<string>();
        TemplateFileRule? projectRule = null;

        foreach (var rule in activeRules)
        {
            if (rule.Mode == TemplateFileMode.Append)
            {
                continue;
            }

            var targetPath = rule.Target;
            if (mainOverride is not null && IsPrimaryMainTarget(rule, descriptor))
            {
                targetPath = mainOverride;
            }

            var key = TemplateValidator.NormalizeCrossPlatformKey(targetPath);
            if (primaryFiles.ContainsKey(key))
            {
                throw new TemplateException(
                    $"模板 '{descriptor.ShortName}': 目标文件 '{targetPath}' 在当前参数组合下存在重复输出冲突。");
            }

            if (rule.Mode == TemplateFileMode.Project)
            {
                if (projectRule is not null)
                {
                    throw new TemplateException($"模板 '{descriptor.ShortName}': 只能存在一个 mode='project' 规则。");
                }
                projectRule = rule;
                primaryFiles[key] = (targetPath, [], true, TemplateFileMode.Project);
                orderedFileKeys.Add(key);
                continue;
            }

            if (rule.Mode == TemplateFileMode.Copy)
            {
                var bytes = entry.ContentProvider.ReadAllBytes(rule.Source);
                primaryFiles[key] = (targetPath, bytes, false, TemplateFileMode.Copy);
            }
            else // Text
            {
                var rawText = entry.ContentProvider.ReadAllText(rule.Source);
                var rendered = RenderTemplateText(rawText, tokens, $"{descriptor.ShortName}:{rule.Source}");
                primaryFiles[key] = (targetPath, Utf8NoBom.GetBytes(rendered), true, TemplateFileMode.Text);
            }

            orderedFileKeys.Add(key);
        }

        // 3. 处理 append 规则（按清单顺序追加到已选文本文件）
        foreach (var rule in activeRules)
        {
            if (rule.Mode != TemplateFileMode.Append)
            {
                continue;
            }

            var key = TemplateValidator.NormalizeCrossPlatformKey(rule.Target);
            if (!primaryFiles.TryGetValue(key, out var existing))
            {
                throw new TemplateException(
                    $"模板 '{descriptor.ShortName}': append 规则的目标文件 '{rule.Target}' 未在当前参数组合下生成。");
            }

            if (!existing.IsText || existing.Mode == TemplateFileMode.Project)
            {
                throw new TemplateException(
                    $"模板 '{descriptor.ShortName}': append 规则只能追加到 mode='text' 的目标文件，'{rule.Target}' 不是文本文件。");
            }

            var fragmentRaw = entry.ContentProvider.ReadAllText(rule.Source);
            var fragmentRendered = RenderTemplateText(fragmentRaw, tokens, $"{descriptor.ShortName}:{rule.Source}");
            var currentText = Utf8NoBom.GetString(existing.Bytes);
            var combined = CombineAppendedText(currentText, fragmentRendered);
            primaryFiles[key] = (existing.Path, Utf8NoBom.GetBytes(combined), true, existing.Mode);
        }

        // 4. 校验文件与目录的路径冲突（包含父路径冲突与大小写/Unicode 冲突）
        CheckFileAndDirectoryConflicts(descriptor.ShortName, plannedDirs, primaryFiles.Values.Select(v => v.Path));

        // 5. 处理 mode='project'（o8package.json）
        string? resolvedMain = mainOverride;
        var scriptNames = new List<string>();
        if (projectRule is not null)
        {
            var projectJsonRaw = entry.ContentProvider.ReadAllText(projectRule.Source);
            var (serializedProject, actualMain, activeScripts) = BuildProjectConfigJson(
                descriptor,
                projectRule.Source,
                projectJsonRaw,
                projectName,
                options,
                resolvedParams,
                primaryFiles.Keys.ToHashSet(StringComparer.Ordinal),
                targetDir);

            resolvedMain = actualMain;
            scriptNames.AddRange(activeScripts);

            var projKey = TemplateValidator.NormalizeCrossPlatformKey(ProjectConfig.FileName);
            primaryFiles[projKey] = (ProjectConfig.FileName, Utf8NoBom.GetBytes(serializedProject), true, TemplateFileMode.Project);
        }

        var finalFiles = orderedFileKeys
            .Select(k =>
            {
                var item = primaryFiles[k];
                return new PlannedFile(item.Path, item.Bytes, item.IsText);
            })
            .ToList();

        return new TemplateGenerationPlan
        {
            Template = entry,
            ProjectName = projectName,
            TargetDirectory = targetDir,
            ResolvedParameters = resolvedParams,
            Directories = plannedDirs,
            Files = finalFiles,
            AllowExistingNonEmptyDirectory = options.AllowExistingNonEmptyDirectory,
            PreserveExistingFiles = options.PreserveExistingFiles,
            MainEntry = resolvedMain,
            ScriptNames = scriptNames
        };
    }

    /// <summary>
    /// 单遍精确扫描渲染 {{Token}}，未知标记报错，替换结果不再递归解释
    /// </summary>
    public static string RenderTemplateText(
        string template,
        IReadOnlyDictionary<string, string> tokens,
        string sourceContext)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains("{{", StringComparison.Ordinal))
        {
            return template;
        }

        var sb = new StringBuilder(template.Length + 64);
        var pos = 0;
        while (pos < template.Length)
        {
            var start = template.IndexOf("{{", pos, StringComparison.Ordinal);
            if (start < 0)
            {
                sb.Append(template, pos, template.Length - pos);
                break;
            }

            sb.Append(template, pos, start - pos);
            var end = template.IndexOf("}}", start + 2, StringComparison.Ordinal);
            if (end < 0)
            {
                sb.Append(template, start, template.Length - start);
                break;
            }

            var tokenName = template.Substring(start + 2, end - (start + 2));
            if (string.IsNullOrWhiteSpace(tokenName) || tokenName != tokenName.Trim() || tokenName.Contains('{'))
            {
                throw new TemplateException($"{sourceContext}: 模板占位符 '{{{{{tokenName}}}}}' 格式无效。");
            }

            if (!tokens.TryGetValue(tokenName, out var replacement))
            {
                throw new TemplateException($"{sourceContext}: 未知的模板占位符 '{{{{{tokenName}}}}}'。");
            }

            sb.Append(replacement);
            pos = end + 2;
        }

        return sb.ToString();
    }

    private static (string Json, string? MainEntry, List<string> ScriptNames) BuildProjectConfigJson(
        TemplateDescriptor descriptor,
        string sourceFile,
        string rawJson,
        string projectName,
        TemplateGenerationOptions options,
        IReadOnlyDictionary<string, object> resolvedParams,
        HashSet<string> plannedFileKeys,
        string targetDir)
    {
        using var strictDoc = StrictJsonHelper.ParseStrictObject(rawJson, $"{descriptor.ShortName}:{sourceFile}");
        ProjectConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<ProjectConfig>(rawJson, ProjectJsonOptions);
        }
        catch (JsonException ex)
        {
            throw new TemplateException($"{descriptor.ShortName}:{sourceFile}: 无法解析为 ProjectConfig: {ex.Message}", ex);
        }

        if (config is null)
        {
            throw new TemplateException($"{descriptor.ShortName}:{sourceFile}: 项目配置为空。");
        }

        config.ProjectName = projectName;
        config.Version = options.Version;
        config.Description = options.DescriptionOverride ?? $"{projectName} project";
        if (options.AuthorOverride is not null)
        {
            config.Author = options.AuthorOverride;
        }
        if (options.LicenseOverride is not null)
        {
            config.License = options.LicenseOverride;
        }
        if (!string.IsNullOrWhiteSpace(options.Old8LangVersionOverride))
        {
            config.Old8Lang.Version = options.Old8LangVersionOverride;
        }

        var originalMain = config.Main;
        if (!string.IsNullOrWhiteSpace(options.MainOverride))
        {
            var customMain = TemplateValidator.ValidateRelativePath(options.MainOverride, "main");
            config.Main = customMain;
            if (!string.IsNullOrEmpty(originalMain) && !string.Equals(originalMain, customMain, StringComparison.Ordinal))
            {
                foreach (var key in config.Scripts.Keys.ToList())
                {
                    config.Scripts[key] = config.Scripts[key].Replace(originalMain, customMain, StringComparison.Ordinal);
                }
            }
        }

        // 校验基础配置中的脚本命令
        foreach (var (name, cmd) in config.Scripts)
        {
            TemplateValidator.ValidateScriptCommand(name, cmd, $"{descriptor.ShortName}:{sourceFile}");
        }

        // 合并条件脚本
        foreach (var scriptRule in descriptor.Scripts)
        {
            if (!TemplateValidator.EvaluateWhen(scriptRule.When, resolvedParams))
            {
                continue;
            }

            if (config.Scripts.ContainsKey(scriptRule.Name))
            {
                throw new TemplateException(
                    $"模板 '{descriptor.ShortName}': 脚本 '{scriptRule.Name}' 与基础配置中的脚本重名。");
            }

            config.Scripts[scriptRule.Name] = scriptRule.Command;
        }

        // 校验 main 位于项目内且存在
        if (!string.IsNullOrWhiteSpace(config.Main))
        {
            var normalizedMain = TemplateValidator.ValidateRelativePath(config.Main, $"{descriptor.ShortName}:main");
            config.Main = normalizedMain;
            var mainKey = TemplateValidator.NormalizeCrossPlatformKey(normalizedMain);
            var existsInDisk = options.PreserveExistingFiles &&
                               File.Exists(Path.Combine(targetDir, normalizedMain.Replace('/', Path.DirectorySeparatorChar)));
            if (!plannedFileKeys.Contains(mainKey) && !existsInDisk)
            {
                throw new TemplateException(
                    $"模板 '{descriptor.ShortName}': 项目入口 main='{normalizedMain}' 在生成产物中不存在。");
            }
        }

        // 校验所有脚本引用的相对 .old8 文件均存在
        foreach (var (scriptName, scriptCommand) in config.Scripts)
        {
            var parts = scriptCommand.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts.Skip(1))
            {
                if (part.StartsWith('-'))
                {
                    continue;
                }

                if (part.EndsWith(".old8", StringComparison.OrdinalIgnoreCase) ||
                    part.EndsWith(".ol", StringComparison.OrdinalIgnoreCase))
                {
                    var normalizedRef = TemplateValidator.ValidateRelativePath(part, $"{descriptor.ShortName}:scripts.{scriptName}");
                    var refKey = TemplateValidator.NormalizeCrossPlatformKey(normalizedRef);
                    var existsInDisk = options.PreserveExistingFiles &&
                                       File.Exists(Path.Combine(targetDir, normalizedRef.Replace('/', Path.DirectorySeparatorChar)));
                    if (!plannedFileKeys.Contains(refKey) && !existsInDisk)
                    {
                        throw new TemplateException(
                            $"模板 '{descriptor.ShortName}': 脚本 '{scriptName}' 引用的文件 '{normalizedRef}' 在生成产物中不存在。");
                    }
                }
            }
        }

        var json = JsonSerializer.Serialize(config, ProjectJsonOptions) + "\n";
        return (json, config.Main, config.Scripts.Keys.ToList());
    }

    private static bool IsPrimaryMainTarget(TemplateFileRule rule, TemplateDescriptor descriptor)
    {
        return rule.Target.Equals("src/main.old8", StringComparison.Ordinal) ||
               rule.Target.Equals("src/index.old8", StringComparison.Ordinal);
    }

    private static void CheckFileAndDirectoryConflicts(
        string shortName,
        IReadOnlyList<string> directories,
        IEnumerable<string> filePaths)
    {
        var allDirKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in directories)
        {
            AddPathAndAncestors(dir, allDirKeys);
        }

        var fileKeySet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in filePaths)
        {
            var fileKey = TemplateValidator.NormalizeCrossPlatformKey(file);
            fileKeySet.Add(fileKey);

            var slashIdx = file.LastIndexOf('/');
            if (slashIdx > 0)
            {
                AddPathAndAncestors(file[..slashIdx], allDirKeys);
            }
        }

        foreach (var file in filePaths)
        {
            var fileKey = TemplateValidator.NormalizeCrossPlatformKey(file);
            if (allDirKeys.Contains(fileKey))
            {
                throw new TemplateException($"模板 '{shortName}': 路径 '{file}' 同时被声明为文件和目录。");
            }
        }
    }

    private static void AddPathAndAncestors(string relativeDir, HashSet<string> target)
    {
        var segments = relativeDir.Split('/');
        var sb = new StringBuilder();
        for (int i = 0; i < segments.Length; i++)
        {
            if (i > 0) sb.Append('/');
            sb.Append(segments[i]);
            target.Add(TemplateValidator.NormalizeCrossPlatformKey(sb.ToString()));
        }
    }

    private static string CombineAppendedText(string baseText, string fragment)
    {
        if (string.IsNullOrEmpty(baseText))
        {
            return fragment;
        }

        if (baseText.EndsWith('\n'))
        {
            return baseText + "\n" + fragment.TrimStart('\r', '\n');
        }

        return baseText + "\n\n" + fragment.TrimStart('\r', '\n');
    }

    private static string ResolveFullPath(string baseDir, string outputOption)
    {
        var expanded = outputOption;
        if (expanded.StartsWith("~/", StringComparison.Ordinal) || expanded == "~")
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            expanded = expanded == "~" ? home : Path.Combine(home, expanded[2..]);
        }

        return Path.GetFullPath(Path.IsPathRooted(expanded) ? expanded : Path.Combine(baseDir, expanded));
    }

    private static string ExtractDirectoryLeafName(string fullPath)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(fullPath);
        return Path.GetFileName(trimmed);
    }

    private static bool TryParseStrictDecimalInt(string value, out int result)
    {
        result = 0;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var span = value.AsSpan();
        var start = 0;
        if (span[0] == '-')
        {
            if (span.Length == 1) return false;
            start = 1;
        }

        for (int i = start; i < span.Length; i++)
        {
            if (!char.IsAsciiDigit(span[i]))
            {
                return false;
            }
        }

        return int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);
    }
}
