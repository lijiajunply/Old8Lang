using System.Reflection;
using System.Text;

namespace Old8Lang.ProjectManagement.Templates;

/// <summary>
/// 基于程序集嵌入资源的模板内容读取器
/// </summary>
public sealed class EmbeddedTemplateContentProvider : ITemplateContentProvider
{
    private readonly Assembly _assembly;
    private readonly Dictionary<string, string> _resourceMap;

    public EmbeddedTemplateContentProvider(Assembly assembly, IReadOnlyDictionary<string, string> relativeToResourceName)
    {
        _assembly = assembly;
        _resourceMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (relativePath, resourceName) in relativeToResourceName)
        {
            var normalized = TemplateValidator.NormalizeRelativePath(relativePath);
            _resourceMap[normalized] = resourceName;
        }
    }

    public bool FileExists(string relativePath)
    {
        var normalized = TemplateValidator.NormalizeRelativePath(relativePath);
        return _resourceMap.ContainsKey(normalized);
    }

    public byte[] ReadAllBytes(string relativePath)
    {
        var normalized = TemplateValidator.NormalizeRelativePath(relativePath);
        if (!_resourceMap.TryGetValue(normalized, out var resourceName))
        {
            throw new TemplateException($"模板资源文件不存在: '{relativePath}'。");
        }

        using var stream = _assembly.GetManifestResourceStream(resourceName)
            ?? throw new TemplateException($"无法读取内置模板资源: '{resourceName}'。");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    public string ReadAllText(string relativePath)
    {
        var bytes = ReadAllBytes(relativePath);
        return Encoding.UTF8.GetString(StripUtf8Bom(bytes));
    }

    private static ReadOnlySpan<byte> StripUtf8Bom(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return bytes.AsSpan(3);
        }

        return bytes;
    }
}

/// <summary>
/// 基于只读本地目录快照的模板内容读取器（禁止符号链接越界）
/// </summary>
public sealed class DirectoryTemplateContentProvider : ITemplateContentProvider
{
    private readonly string _contentRootFullPath;

    public DirectoryTemplateContentProvider(string contentRoot)
    {
        _contentRootFullPath = Path.GetFullPath(contentRoot);
    }

    public bool FileExists(string relativePath)
    {
        var fullPath = ResolveSafePath(relativePath);
        return File.Exists(fullPath) && !TemplateValidator.IsSymlinkOrReparsePoint(fullPath);
    }

    public byte[] ReadAllBytes(string relativePath)
    {
        var fullPath = ResolveSafePath(relativePath);
        if (!File.Exists(fullPath))
        {
            throw new TemplateException($"模板源文件不存在: '{relativePath}'。");
        }

        EnsureNoSymlinkInChain(fullPath);
        return File.ReadAllBytes(fullPath);
    }

    public string ReadAllText(string relativePath)
    {
        var bytes = ReadAllBytes(relativePath);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private string ResolveSafePath(string relativePath)
    {
        var normalized = TemplateValidator.ValidateRelativePath(relativePath, "source");
        var combined = Path.GetFullPath(Path.Combine(_contentRootFullPath, normalized.Replace('/', Path.DirectorySeparatorChar)));
        var rootWithSep = _contentRootFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? _contentRootFullPath
            : _contentRootFullPath + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(rootWithSep, StringComparison.Ordinal))
        {
            throw new TemplateException($"模板源路径越界: '{relativePath}'。");
        }

        return combined;
    }

    private void EnsureNoSymlinkInChain(string fullPath)
    {
        var current = fullPath;
        while (!string.IsNullOrEmpty(current) &&
               !string.Equals(current, _contentRootFullPath, StringComparison.Ordinal))
        {
            if (TemplateValidator.IsSymlinkOrReparsePoint(current))
            {
                throw new TemplateException($"模板快照禁止包含符号链接或重解析点: '{current}'。");
            }

            current = Path.GetDirectoryName(current);
        }
    }
}

/// <summary>
/// 内存字典驱动的模板内容读取器（主要用于测试与内置构造）
/// </summary>
public sealed class InMemoryTemplateContentProvider : ITemplateContentProvider
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public InMemoryTemplateContentProvider(IReadOnlyDictionary<string, byte[]> files)
    {
        foreach (var (key, value) in files)
        {
            _files[TemplateValidator.NormalizeRelativePath(key)] = value;
        }
    }

    public InMemoryTemplateContentProvider(IReadOnlyDictionary<string, string> textFiles)
    {
        foreach (var (key, value) in textFiles)
        {
            _files[TemplateValidator.NormalizeRelativePath(key)] = Encoding.UTF8.GetBytes(value);
        }
    }

    public bool FileExists(string relativePath) =>
        _files.ContainsKey(TemplateValidator.NormalizeRelativePath(relativePath));

    public byte[] ReadAllBytes(string relativePath)
    {
        var normalized = TemplateValidator.NormalizeRelativePath(relativePath);
        if (!_files.TryGetValue(normalized, out var bytes))
        {
            throw new TemplateException($"模板源文件不存在: '{relativePath}'。");
        }

        return bytes;
    }

    public string ReadAllText(string relativePath) =>
        Encoding.UTF8.GetString(ReadAllBytes(relativePath));
}
