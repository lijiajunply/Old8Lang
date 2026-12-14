using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Old8Lang.ProjectManagement.Templates;

/// <summary>
/// 模板清单、包清单、路径、名称与参数校验器
/// </summary>
public static class TemplateValidator
{
    public static readonly HashSet<string> ReservedSubCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "list",
        "install",
        "uninstall",
        "update",
        "help"
    };

    public static readonly HashSet<string> ReservedCliOptionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "n", "name",
        "o", "output",
        "h", "help",
        "d", "debug",
        "l", "log-level",
        "registry"
    };

    private static readonly HashSet<string> AllowedRunScriptCommands = new(StringComparer.Ordinal)
    {
        "-s", "-f", "-il", "-c", "compile", "-vm", "build-dll", "-dll", "compile-dll", "run"
    };

    private static readonly HashSet<string> WindowsReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly HashSet<string> AllowedTemplateRootFields = new(StringComparer.Ordinal)
    {
        "schemaVersion", "name", "shortName", "description", "runtimeRequirement",
        "parameters", "directories", "files", "scripts"
    };

    private static readonly HashSet<string> AllowedParameterFields = new(StringComparer.Ordinal)
    {
        "type", "default", "description", "min", "max", "choices"
    };

    private static readonly HashSet<string> AllowedFileRuleFields = new(StringComparer.Ordinal)
    {
        "source", "target", "mode", "when"
    };

    private static readonly HashSet<string> AllowedScriptRuleFields = new(StringComparer.Ordinal)
    {
        "name", "command", "when"
    };

    private static readonly HashSet<string> AllowedPackageManifestFields = new(StringComparer.Ordinal)
    {
        "schemaVersion", "packageId", "version", "author", "description", "templates"
    };

    /// <summary>
    /// 解析并严格校验单模板清单（o8template.json）
    /// </summary>
    public static TemplateDescriptor ParseAndValidateDescriptor(
        string json,
        ITemplateContentProvider? contentProvider = null,
        string sourceDescription = "o8template.json")
    {
        using var doc = StrictJsonHelper.ParseStrictObject(json, sourceDescription);
        var root = doc.RootElement;

        EnsureOnlyAllowedFields(root, AllowedTemplateRootFields, sourceDescription);

        // schemaVersion
        if (!root.TryGetProperty("schemaVersion", out var schemaElem) ||
            schemaElem.ValueKind != JsonValueKind.Number ||
            !schemaElem.TryGetInt32(out var schemaVersion))
        {
            throw new TemplateException($"{sourceDescription}: 缺少有效的整数 schemaVersion。");
        }

        if (schemaVersion != TemplateDescriptor.SupportedSchemaVersion)
        {
            throw new TemplateException(
                $"{sourceDescription}: 不支持的模板清单版本 schemaVersion={schemaVersion}（当前 CLI 仅支持 {TemplateDescriptor.SupportedSchemaVersion}，请升级 CLI）。");
        }

        var name = RequireNonEmptyString(root, "name", sourceDescription);
        var shortName = RequireNonEmptyString(root, "shortName", sourceDescription);
        ValidateShortName(shortName, sourceDescription);
        var description = RequireNonEmptyString(root, "description", sourceDescription);

        string? runtimeRequirement = null;
        if (root.TryGetProperty("runtimeRequirement", out var reqElem))
        {
            if (reqElem.ValueKind != JsonValueKind.String)
            {
                throw new TemplateException($"{sourceDescription}: runtimeRequirement 必须是字符串。");
            }
            runtimeRequirement = reqElem.GetString();
        }

        // parameters
        var parameters = new Dictionary<string, TemplateParameterDefinition>(StringComparer.Ordinal);
        if (root.TryGetProperty("parameters", out var paramsElem))
        {
            if (paramsElem.ValueKind != JsonValueKind.Object)
            {
                throw new TemplateException($"{sourceDescription}: parameters 必须是对象。");
            }

            var caseInsensitiveNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in paramsElem.EnumerateObject())
            {
                var paramName = prop.Name;
                ValidateParameterName(paramName, sourceDescription);
                if (!caseInsensitiveNames.Add(paramName))
                {
                    throw new TemplateException($"{sourceDescription}: 参数名 '{paramName}' 存在大小写冲突。");
                }

                parameters[paramName] = ParseParameterDefinition(paramName, prop.Value, sourceDescription);
            }
        }

        // directories
        var directories = new List<string>();
        if (root.TryGetProperty("directories", out var dirsElem))
        {
            if (dirsElem.ValueKind != JsonValueKind.Array)
            {
                throw new TemplateException($"{sourceDescription}: directories 必须是字符串数组。");
            }

            foreach (var item in dirsElem.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    throw new TemplateException($"{sourceDescription}: directories 中的每一项必须是字符串。");
                }

                var dir = ValidateRelativePath(item.GetString() ?? string.Empty, $"{sourceDescription}.directories");
                directories.Add(dir);
            }
        }

        // files
        var files = new List<TemplateFileRule>();
        if (!root.TryGetProperty("files", out var filesElem) || filesElem.ValueKind != JsonValueKind.Array)
        {
            throw new TemplateException($"{sourceDescription}: 缺少有效的 files 数组。");
        }

        foreach (var item in filesElem.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new TemplateException($"{sourceDescription}: files 中的每一项必须是对象。");
            }

            EnsureOnlyAllowedFields(item, AllowedFileRuleFields, $"{sourceDescription}.files");
            var source = ValidateRelativePath(RequireNonEmptyString(item, "source", $"{sourceDescription}.files"),
                $"{sourceDescription}.files.source");
            var target = ValidateRelativePath(RequireNonEmptyString(item, "target", $"{sourceDescription}.files"),
                $"{sourceDescription}.files.target");

            var mode = TemplateFileMode.Copy;
            if (item.TryGetProperty("mode", out var modeElem))
            {
                if (modeElem.ValueKind != JsonValueKind.String)
                {
                    throw new TemplateException($"{sourceDescription}: files.mode 必须是字符串。");
                }

                mode = modeElem.GetString() switch
                {
                    "copy" => TemplateFileMode.Copy,
                    "text" => TemplateFileMode.Text,
                    "append" => TemplateFileMode.Append,
                    "project" => TemplateFileMode.Project,
                    var invalid => throw new TemplateException(
                        $"{sourceDescription}: 不支持的文件模式 '{invalid}'，仅支持 copy/text/append/project。")
                };
            }

            if (mode == TemplateFileMode.Project &&
                !string.Equals(target, ProjectConfig.FileName, StringComparison.Ordinal))
            {
                throw new TemplateException(
                    $"{sourceDescription}: mode='project' 必须且仅能输出到根目录 '{ProjectConfig.FileName}'，当前为 '{target}'。");
            }

            string? when = null;
            if (item.TryGetProperty("when", out var whenElem))
            {
                if (whenElem.ValueKind != JsonValueKind.String)
                {
                    throw new TemplateException($"{sourceDescription}: files.when 必须是字符串。");
                }

                when = ValidateWhenCondition(whenElem.GetString() ?? string.Empty, parameters, $"{sourceDescription}.files[{target}]");
            }

            if (contentProvider is not null && !contentProvider.FileExists(source))
            {
                throw new TemplateException($"{sourceDescription}: 声明的模板源文件缺失: '{source}'。");
            }

            files.Add(new TemplateFileRule
            {
                Source = source,
                Target = target,
                Mode = mode,
                When = when
            });
        }

        // scripts
        var scripts = new List<TemplateScriptRule>();
        if (root.TryGetProperty("scripts", out var scriptsElem))
        {
            if (scriptsElem.ValueKind != JsonValueKind.Array)
            {
                throw new TemplateException($"{sourceDescription}: scripts 必须是数组。");
            }

            foreach (var item in scriptsElem.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new TemplateException($"{sourceDescription}: scripts 中的每一项必须是对象。");
                }

                EnsureOnlyAllowedFields(item, AllowedScriptRuleFields, $"{sourceDescription}.scripts");
                var scriptName = RequireNonEmptyString(item, "name", $"{sourceDescription}.scripts");
                var command = RequireNonEmptyString(item, "command", $"{sourceDescription}.scripts");
                ValidateScriptCommand(scriptName, command, sourceDescription);

                string? when = null;
                if (item.TryGetProperty("when", out var whenElem))
                {
                    if (whenElem.ValueKind != JsonValueKind.String)
                    {
                        throw new TemplateException($"{sourceDescription}: scripts.when 必须是字符串。");
                    }

                    when = ValidateWhenCondition(whenElem.GetString() ?? string.Empty, parameters, $"{sourceDescription}.scripts[{scriptName}]");
                }

                scripts.Add(new TemplateScriptRule
                {
                    Name = scriptName,
                    Command = command,
                    When = when
                });
            }
        }

        return new TemplateDescriptor
        {
            SchemaVersion = schemaVersion,
            Name = name,
            ShortName = shortName,
            Description = description,
            RuntimeRequirement = runtimeRequirement,
            Parameters = parameters,
            Directories = directories,
            Files = files,
            Scripts = scripts
        };
    }

    /// <summary>
    /// 解析并校验模板包清单（o8templates.json）
    /// </summary>
    public static TemplatePackageManifest ParseAndValidatePackageManifest(
        string json,
        string sourceDescription = "o8templates.json")
    {
        using var doc = StrictJsonHelper.ParseStrictObject(json, sourceDescription);
        var root = doc.RootElement;

        EnsureOnlyAllowedFields(root, AllowedPackageManifestFields, sourceDescription);

        if (!root.TryGetProperty("schemaVersion", out var schemaElem) ||
            schemaElem.ValueKind != JsonValueKind.Number ||
            !schemaElem.TryGetInt32(out var schemaVersion))
        {
            throw new TemplateException($"{sourceDescription}: 缺少有效的整数 schemaVersion。");
        }

        if (schemaVersion != TemplatePackageManifest.SupportedSchemaVersion)
        {
            throw new TemplateException(
                $"{sourceDescription}: 不支持的模板包清单版本 schemaVersion={schemaVersion}（当前 CLI 仅支持 {TemplatePackageManifest.SupportedSchemaVersion}，请升级 CLI）。");
        }

        var packageId = RequireNonEmptyString(root, "packageId", sourceDescription);
        ValidatePackageId(packageId, sourceDescription);

        var version = RequireNonEmptyString(root, "version", sourceDescription);
        ValidateStrictSemVer(version, sourceDescription);

        var author = root.TryGetProperty("author", out var authorElem) && authorElem.ValueKind == JsonValueKind.String
            ? authorElem.GetString() ?? string.Empty
            : string.Empty;
        var description = root.TryGetProperty("description", out var descElem) && descElem.ValueKind == JsonValueKind.String
            ? descElem.GetString() ?? string.Empty
            : string.Empty;

        if (!root.TryGetProperty("templates", out var templatesElem) || templatesElem.ValueKind != JsonValueKind.Array)
        {
            throw new TemplateException($"{sourceDescription}: 缺少有效的 templates 数组。");
        }

        var templates = new List<string>();
        var seenNormalized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in templatesElem.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new TemplateException($"{sourceDescription}: templates 中的每一项必须是相对目录路径。");
            }

            var path = ValidateRelativePath(item.GetString() ?? string.Empty, $"{sourceDescription}.templates");
            var norm = NormalizeCrossPlatformKey(path);
            if (!seenNormalized.Add(norm))
            {
                throw new TemplateException($"{sourceDescription}: templates 中存在重复目录 '{path}'。");
            }

            templates.Add(path);
        }

        if (templates.Count == 0)
        {
            throw new TemplateException($"{sourceDescription}: templates 至少需要包含一个模板目录。");
        }

        return new TemplatePackageManifest
        {
            SchemaVersion = schemaVersion,
            PackageId = packageId,
            Version = version,
            Author = author,
            Description = description,
            Templates = templates
        };
    }

    public static void ValidateShortName(string shortName, string context)
    {
        if (string.IsNullOrEmpty(shortName) || shortName.Length > 48)
        {
            throw new TemplateException($"{context}: shortName '{shortName}' 长度必须在 1 到 48 个字符之间。");
        }

        if (ReservedSubCommands.Contains(shortName))
        {
            throw new TemplateException($"{context}: shortName '{shortName}' 是保留子命令名，不可注册为模板。");
        }

        if (shortName[0] is < 'a' or > 'z')
        {
            throw new TemplateException($"{context}: shortName '{shortName}' 必须以小写 ASCII 字母开头。");
        }

        foreach (var ch in shortName)
        {
            var valid = ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-';
            if (!valid)
            {
                throw new TemplateException($"{context}: shortName '{shortName}' 仅允许小写 ASCII 字母、数字和连字符。");
            }
        }
    }

    public static void ValidatePackageId(string packageId, string context)
    {
        if (string.IsNullOrWhiteSpace(packageId) || packageId.Length > 128)
        {
            throw new TemplateException($"{context}: packageId '{packageId}' 无效。");
        }

        if (packageId.Contains('/') || packageId.Contains('\\'))
        {
            throw new TemplateException($"{context}: packageId '{packageId}' 不能包含路径分隔符。");
        }

        var segments = packageId.Split('.');
        foreach (var segment in segments)
        {
            if (string.IsNullOrEmpty(segment))
            {
                throw new TemplateException($"{context}: packageId '{packageId}' 不能包含空段或首尾点。");
            }

            if (WindowsReservedDeviceNames.Contains(segment))
            {
                throw new TemplateException($"{context}: packageId '{packageId}' 包含平台保留设备名 '{segment}'。");
            }

            foreach (var ch in segment)
            {
                var valid = ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-';
                if (!valid)
                {
                    throw new TemplateException($"{context}: packageId '{packageId}' 仅允许点分的字母、数字和连字符段。");
                }
            }
        }
    }

    public static (int Major, int Minor, int Patch) ParseStrictSemVer(string version, string context)
    {
        var parts = version.Split('.');
        if (parts.Length != 3)
        {
            throw new TemplateException($"{context}: 版本号 '{version}' 必须是三段数字版本（例如 1.2.0）。");
        }

        var nums = new int[3];
        for (int i = 0; i < 3; i++)
        {
            var part = parts[i];
            if (string.IsNullOrEmpty(part) || !part.All(char.IsAsciiDigit) ||
                (part.Length > 1 && part[0] == '0') ||
                !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out nums[i]))
            {
                throw new TemplateException($"{context}: 版本号 '{version}' 包含无效的数字段 '{part}'。");
            }
        }

        return (nums[0], nums[1], nums[2]);
    }

    public static void ValidateStrictSemVer(string version, string context) =>
        _ = ParseStrictSemVer(version, context);

    public static int CompareStrictSemVer(string left, string right)
    {
        var l = ParseStrictSemVer(left, "version");
        var r = ParseStrictSemVer(right, "version");
        var cmp = l.Major.CompareTo(r.Major);
        if (cmp != 0) return cmp;
        cmp = l.Minor.CompareTo(r.Minor);
        return cmp != 0 ? cmp : l.Patch.CompareTo(r.Patch);
    }

    /// <summary>
    /// 校验项目名称：允许 Unicode 字母、数字、点、连字符、下划线；拒绝空名、纯点、末尾点、路径与保留设备名
    /// </summary>
    public static void ValidateProjectName(string projectName)
    {
        if (string.IsNullOrWhiteSpace(projectName) || projectName != projectName.Trim())
        {
            throw new TemplateException($"项目名称无效: '{projectName}'。请使用 -n 指定合法名称（不含首尾空白）。");
        }

        if (projectName.Length > 128)
        {
            throw new TemplateException($"项目名称过长（最多 128 个字符）: '{projectName}'。");
        }

        if (projectName.Contains('/') || projectName.Contains('\\') || projectName.Contains(':'))
        {
            throw new TemplateException($"项目名称不能包含路径分隔符或冒号: '{projectName}'。如需指定输出路径请使用 -o。");
        }

        if (projectName.All(c => c == '.') || projectName.EndsWith('.'))
        {
            throw new TemplateException($"项目名称不能为纯点或以点结尾: '{projectName}'。");
        }

        var baseName = projectName.Split('.')[0];
        if (WindowsReservedDeviceNames.Contains(projectName) || WindowsReservedDeviceNames.Contains(baseName))
        {
            throw new TemplateException($"项目名称 '{projectName}' 是跨平台保留设备名，请更换名称。");
        }

        foreach (var ch in projectName)
        {
            var valid = char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_';
            if (!valid)
            {
                throw new TemplateException(
                    $"项目名称 '{projectName}' 包含非法字符 '{ch}'。仅允许字母、数字、点(.)、连字符(-)和下划线(_)。");
            }
        }
    }

    /// <summary>
    /// 校验并规范化相对路径（禁止绝对路径、驱动器、UNC、父级回退、空段、保留设备名）
    /// </summary>
    public static string ValidateRelativePath(string path, string context)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new TemplateException($"{context}: 相对路径不能为空。");
        }

        if (path.Contains('\0'))
        {
            throw new TemplateException($"{context}: 路径包含空字符。");
        }

        if (path.StartsWith('/') || path.StartsWith('\\') ||
            (path.Length >= 2 && path[1] == ':') ||
            Path.IsPathRooted(path))
        {
            throw new TemplateException($"{context}: 禁止使用绝对路径或驱动器路径: '{path}'。");
        }

        var normalized = path.Replace('\\', '/');
        var rawSegments = normalized.Split('/');
        foreach (var seg in rawSegments)
        {
            if (string.IsNullOrEmpty(seg))
            {
                throw new TemplateException($"{context}: 路径包含空段或首尾斜杠: '{path}'。");
            }

            if (seg is "." or "..")
            {
                throw new TemplateException($"{context}: 路径禁止包含 '.' 或 '..': '{path}'。");
            }

            if (seg.Contains(':'))
            {
                throw new TemplateException($"{context}: 路径段禁止包含冒号: '{path}'。");
            }

            var baseSeg = seg.Split('.')[0];
            if (WindowsReservedDeviceNames.Contains(seg) || WindowsReservedDeviceNames.Contains(baseSeg))
            {
                throw new TemplateException($"{context}: 路径段 '{seg}' 是跨平台保留设备名: '{path}'。");
            }
        }

        return string.Join('/', rawSegments);
    }

    public static string NormalizeRelativePath(string path) =>
        path.Replace('\\', '/').TrimStart('/');

    /// <summary>
    /// 跨平台冲突比较键：统一斜杠、Unicode NFC 规范化并忽略大小写
    /// </summary>
    public static string NormalizeCrossPlatformKey(string relativePath) =>
        NormalizeRelativePath(relativePath)
            .Normalize(NormalizationForm.FormC)
            .ToLowerInvariant();

    public static bool IsSymlinkOrReparsePoint(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return false;
        }

        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            return true;
        }

        var fileInfo = new FileInfo(path);
        return fileInfo.LinkTarget is not null;
    }

    public static bool EvaluateWhen(string? when, IReadOnlyDictionary<string, object> parameterValues)
    {
        if (string.IsNullOrEmpty(when))
        {
            return true;
        }

        var negated = when.StartsWith('!');
        var paramName = negated ? when[1..] : when;
        if (!parameterValues.TryGetValue(paramName, out var val) || val is not bool boolVal)
        {
            throw new TemplateException($"条件 '{when}' 引用的布尔参数 '{paramName}' 不存在。");
        }

        return negated ? !boolVal : boolVal;
    }

    public static void ValidateScriptCommand(string scriptName, string command, string context)
    {
        var parts = command.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            throw new TemplateException($"{context}: 脚本 '{scriptName}' 的命令为空。");
        }

        var cmd = parts[0];
        if (!AllowedRunScriptCommands.Contains(cmd))
        {
            throw new TemplateException(
                $"{context}: 脚本 '{scriptName}' 使用了不支持的命令 '{cmd}'（仅允许 {string.Join(", ", AllowedRunScriptCommands)}）。");
        }
    }

    private static void ValidateParameterName(string name, string context)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 48)
        {
            throw new TemplateException($"{context}: 参数名 '{name}' 无效。");
        }

        if (ReservedCliOptionNames.Contains(name))
        {
            throw new TemplateException($"{context}: 参数名 '{name}' 与 CLI 保留选项冲突。");
        }

        if (name[0] is < 'a' or > 'z')
        {
            throw new TemplateException($"{context}: 参数名 '{name}' 必须以小写 ASCII 字母开头。");
        }

        foreach (var ch in name)
        {
            var valid = ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-';
            if (!valid)
            {
                throw new TemplateException($"{context}: 参数名 '{name}' 仅允许小写 ASCII 字母、数字和连字符。");
            }
        }
    }

    private static TemplateParameterDefinition ParseParameterDefinition(
        string paramName,
        JsonElement elem,
        string context)
    {
        if (elem.ValueKind != JsonValueKind.Object)
        {
            throw new TemplateException($"{context}: 参数 '{paramName}' 的定义必须是对象。");
        }

        EnsureOnlyAllowedFields(elem, AllowedParameterFields, $"{context}.parameters.{paramName}");
        var typeStr = RequireNonEmptyString(elem, "type", $"{context}.parameters.{paramName}");
        var description = elem.TryGetProperty("description", out var descElem) && descElem.ValueKind == JsonValueKind.String
            ? descElem.GetString() ?? string.Empty
            : string.Empty;

        if (!elem.TryGetProperty("default", out var defaultElem))
        {
            throw new TemplateException($"{context}: 参数 '{paramName}' 缺少 default 默认值。");
        }

        switch (typeStr)
        {
            case "bool":
                if (defaultElem.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    throw new TemplateException($"{context}: 布尔参数 '{paramName}' 的默认值必须是 true 或 false。");
                }
                if (elem.TryGetProperty("min", out _) || elem.TryGetProperty("max", out _) || elem.TryGetProperty("choices", out _))
                {
                    throw new TemplateException($"{context}: 布尔参数 '{paramName}' 不支持 min/max/choices。");
                }

                return new TemplateParameterDefinition
                {
                    Name = paramName,
                    Type = TemplateParameterType.Bool,
                    DefaultValue = defaultElem.GetBoolean(),
                    Description = description
                };

            case "int":
                if (defaultElem.ValueKind != JsonValueKind.Number || !defaultElem.TryGetInt32(out var intDefault))
                {
                    throw new TemplateException($"{context}: 整数参数 '{paramName}' 的默认值必须是 32 位整数。");
                }
                if (elem.TryGetProperty("choices", out _))
                {
                    throw new TemplateException($"{context}: 整数参数 '{paramName}' 不支持 choices。");
                }

                int? min = null;
                int? max = null;
                if (elem.TryGetProperty("min", out var minElem))
                {
                    if (minElem.ValueKind != JsonValueKind.Number || !minElem.TryGetInt32(out var minVal))
                    {
                        throw new TemplateException($"{context}: 参数 '{paramName}' 的 min 必须是整数。");
                    }
                    min = minVal;
                }
                if (elem.TryGetProperty("max", out var maxElem))
                {
                    if (maxElem.ValueKind != JsonValueKind.Number || !maxElem.TryGetInt32(out var maxVal))
                    {
                        throw new TemplateException($"{context}: 参数 '{paramName}' 的 max 必须是整数。");
                    }
                    max = maxVal;
                }

                if (min.HasValue && max.HasValue && min.Value > max.Value)
                {
                    throw new TemplateException($"{context}: 参数 '{paramName}' 的 min({min}) 大于 max({max})。");
                }
                if ((min.HasValue && intDefault < min.Value) || (max.HasValue && intDefault > max.Value))
                {
                    throw new TemplateException($"{context}: 参数 '{paramName}' 的默认值 {intDefault} 超出范围 [{min}, {max}]。");
                }

                return new TemplateParameterDefinition
                {
                    Name = paramName,
                    Type = TemplateParameterType.Int,
                    DefaultValue = intDefault,
                    Description = description,
                    Min = min,
                    Max = max
                };

            case "string":
                if (defaultElem.ValueKind != JsonValueKind.String)
                {
                    throw new TemplateException($"{context}: 字符串参数 '{paramName}' 的默认值必须是字符串。");
                }
                if (elem.TryGetProperty("min", out _) || elem.TryGetProperty("max", out _))
                {
                    throw new TemplateException($"{context}: 字符串参数 '{paramName}' 不支持 min/max。");
                }

                var strDefault = defaultElem.GetString() ?? string.Empty;
                var choices = new List<string>();
                if (elem.TryGetProperty("choices", out var choicesElem))
                {
                    if (choicesElem.ValueKind != JsonValueKind.Array)
                    {
                        throw new TemplateException($"{context}: 参数 '{paramName}' 的 choices 必须是字符串数组。");
                    }

                    foreach (var choice in choicesElem.EnumerateArray())
                    {
                        if (choice.ValueKind != JsonValueKind.String)
                        {
                            throw new TemplateException($"{context}: 参数 '{paramName}' 的 choices 项必须是字符串。");
                        }
                        choices.Add(choice.GetString() ?? string.Empty);
                    }

                    if (choices.Count == 0)
                    {
                        throw new TemplateException($"{context}: 参数 '{paramName}' 的 choices 不能为空。");
                    }

                    if (!choices.Contains(strDefault, StringComparer.Ordinal))
                    {
                        throw new TemplateException(
                            $"{context}: 参数 '{paramName}' 的默认值 '{strDefault}' 不在 choices [{string.Join(", ", choices)}] 中。");
                    }
                }

                return new TemplateParameterDefinition
                {
                    Name = paramName,
                    Type = TemplateParameterType.String,
                    DefaultValue = strDefault,
                    Description = description,
                    Choices = choices
                };

            default:
                throw new TemplateException(
                    $"{context}: 参数 '{paramName}' 的类型 '{typeStr}' 不受支持（仅支持 bool、int、string）。");
        }
    }

    private static string ValidateWhenCondition(
        string when,
        IReadOnlyDictionary<string, TemplateParameterDefinition> parameters,
        string context)
    {
        if (string.IsNullOrWhiteSpace(when) || when != when.Trim())
        {
            throw new TemplateException($"{context}: when 条件不能为空或包含首尾空白。");
        }

        var paramName = when.StartsWith('!') ? when[1..] : when;
        if (string.IsNullOrEmpty(paramName) || paramName.Contains('!') || paramName.Contains(' '))
        {
            throw new TemplateException($"{context}: 非法的 when 条件 '{when}'（仅支持布尔参数名或前缀 '!'）。");
        }

        if (!parameters.TryGetValue(paramName, out var def))
        {
            throw new TemplateException($"{context}: when 条件 '{when}' 引用了未声明的参数 '{paramName}'。");
        }

        if (def.Type != TemplateParameterType.Bool)
        {
            throw new TemplateException($"{context}: when 条件 '{when}' 引用的参数 '{paramName}' 不是布尔类型。");
        }

        return when;
    }

    private static void EnsureOnlyAllowedFields(JsonElement obj, HashSet<string> allowed, string context)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (!allowed.Contains(prop.Name))
            {
                throw new TemplateException($"{context}: 包含未知字段 '{prop.Name}'。");
            }
        }
    }

    private static string RequireNonEmptyString(JsonElement obj, string fieldName, string context)
    {
        if (!obj.TryGetProperty(fieldName, out var elem) ||
            elem.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(elem.GetString()))
        {
            throw new TemplateException($"{context}: 缺少非空字符串字段 '{fieldName}'。");
        }

        return elem.GetString()!;
    }
}
