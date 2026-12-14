using System.Text.Json;

namespace Old8Lang.ProjectManagement.Templates;

/// <summary>
/// 模板来源类别
/// </summary>
public enum TemplateSourceKind
{
    BuiltIn,
    LocalDirectory,
    Remote
}

/// <summary>
/// 模板参数类型
/// </summary>
public enum TemplateParameterType
{
    Bool,
    Int,
    String
}

/// <summary>
/// 模板文件输出模式
/// </summary>
public enum TemplateFileMode
{
    Copy,
    Text,
    Append,
    Project
}

/// <summary>
/// 模板参数定义
/// </summary>
public sealed record TemplateParameterDefinition
{
    public required string Name { get; init; }
    public required TemplateParameterType Type { get; init; }
    public required object DefaultValue { get; init; }
    public string Description { get; init; } = string.Empty;
    public int? Min { get; init; }
    public int? Max { get; init; }
    public IReadOnlyList<string> Choices { get; init; } = [];
}

/// <summary>
/// 模板文件规则
/// </summary>
public sealed record TemplateFileRule
{
    public required string Source { get; init; }
    public required string Target { get; init; }
    public TemplateFileMode Mode { get; init; } = TemplateFileMode.Copy;
    public string? When { get; init; }
}

/// <summary>
/// 模板脚本规则
/// </summary>
public sealed record TemplateScriptRule
{
    public required string Name { get; init; }
    public required string Command { get; init; }
    public string? When { get; init; }
}

/// <summary>
/// 单模板清单描述（o8template.json）
/// </summary>
public sealed record TemplateDescriptor
{
    public const int SupportedSchemaVersion = 1;

    public required int SchemaVersion { get; init; }
    public required string Name { get; init; }
    public required string ShortName { get; init; }
    public required string Description { get; init; }
    public string? RuntimeRequirement { get; init; }
    public IReadOnlyDictionary<string, TemplateParameterDefinition> Parameters { get; init; }
        = new Dictionary<string, TemplateParameterDefinition>(StringComparer.Ordinal);
    public IReadOnlyList<string> Directories { get; init; } = [];
    public IReadOnlyList<TemplateFileRule> Files { get; init; } = [];
    public IReadOnlyList<TemplateScriptRule> Scripts { get; init; } = [];
}

/// <summary>
/// 模板包清单（o8templates.json）
/// </summary>
public sealed record TemplatePackageManifest
{
    public const int SupportedSchemaVersion = 1;

    public required int SchemaVersion { get; init; }
    public required string PackageId { get; init; }
    public required string Version { get; init; }
    public string Author { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public required IReadOnlyList<string> Templates { get; init; }
}

/// <summary>
/// 可供发现与生成的模板条目
/// </summary>
public sealed record TemplateEntry
{
    public required TemplateDescriptor Descriptor { get; init; }
    public required TemplateSourceKind SourceKind { get; init; }
    public required string PackageId { get; init; }
    public required string Version { get; init; }
    public string SourceLocation { get; init; } = string.Empty;
    public required ITemplateContentProvider ContentProvider { get; init; }

    public string SourceDisplayName => SourceKind switch
    {
        TemplateSourceKind.BuiltIn => "内置",
        TemplateSourceKind.LocalDirectory => "本地",
        TemplateSourceKind.Remote => "远程",
        _ => "未知"
    };
}

/// <summary>
/// 模板内容读取接口
/// </summary>
public interface ITemplateContentProvider
{
    bool FileExists(string relativePath);
    byte[] ReadAllBytes(string relativePath);
    string ReadAllText(string relativePath);
}

/// <summary>
/// 模板操作异常（携带可展示给用户的清晰错误信息）
/// </summary>
public sealed class TemplateException : Exception
{
    public TemplateException(string message) : base(message)
    {
    }

    public TemplateException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// 严格 JSON 工具：检测重复键与未知字段
/// </summary>
internal static class StrictJsonHelper
{
    public static JsonDocument ParseStrictObject(string json, string sourceDescription)
    {
        try
        {
            ValidateNoDuplicateKeys(json, sourceDescription);
            var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                throw new TemplateException($"{sourceDescription}: 根节点必须是 JSON 对象。");
            }

            return doc;
        }
        catch (TemplateException)
        {
            throw;
        }
        catch (JsonException ex)
        {
            throw new TemplateException($"{sourceDescription}: JSON 格式无效: {ex.Message}", ex);
        }
    }

    private static void ValidateNoDuplicateKeys(string json, string sourceDescription)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow
        });

        var objectKeyStacks = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    objectKeyStacks.Push(new HashSet<string>(StringComparer.Ordinal));
                    break;
                case JsonTokenType.EndObject:
                    if (objectKeyStacks.Count > 0)
                    {
                        objectKeyStacks.Pop();
                    }
                    break;
                case JsonTokenType.PropertyName:
                    var key = reader.GetString() ?? string.Empty;
                    if (objectKeyStacks.Count > 0 && !objectKeyStacks.Peek().Add(key))
                    {
                        throw new TemplateException($"{sourceDescription}: 存在重复的 JSON 键 '{key}'。");
                    }
                    break;
            }
        }
    }
}
