using System.Globalization;
using Avalonia.Data.Converters;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>
/// 将文件树节点、打开的标签页或文件路径映射为 <c>avares://Old8Lang.Ide/Assets/Icons/*.svg</c> 彩色图标路径。
/// </summary>
public sealed class FileIconPathConverter : IValueConverter
{
    public static readonly FileIconPathConverter Instance = new();

    private const string BaseUri = "avares://Old8Lang.Ide/Assets/Icons/";
    public const string FolderIconPath = BaseUri + "folder.svg";
    public const string Old8IconPath = BaseUri + "file-old8.svg";
    public const string ProjectIconPath = BaseUri + "file-project.svg";
    public const string JsonIconPath = BaseUri + "file-json.svg";
    public const string EnvIconPath = BaseUri + "file-env.svg";
    public const string MarkdownIconPath = BaseUri + "file-markdown.svg";
    public const string CodeIconPath = BaseUri + "file-code.svg";
    public const string DefaultFileIconPath = BaseUri + "file-default.svg";

    public static string Resolve(string? fileNameOrPath, bool isDirectory = false)
    {
        if (isDirectory)
        {
            return FolderIconPath;
        }

        if (string.IsNullOrWhiteSpace(fileNameOrPath))
        {
            return DefaultFileIconPath;
        }

        var name = Path.GetFileName(fileNameOrPath);
        if (string.IsNullOrEmpty(name))
        {
            return DefaultFileIconPath;
        }

        if (DocumentClassifier.IsOld8Source(name))
        {
            return Old8IconPath;
        }

        if (DocumentClassifier.IsProjectConfigName(name))
        {
            return ProjectIconPath;
        }

        if (DocumentClassifier.IsEnvFileName(name))
        {
            return EnvIconPath;
        }

        var ext = Path.GetExtension(name);
        if (ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jsonc", StringComparison.OrdinalIgnoreCase))
        {
            return JsonIconPath;
        }

        if (ext.Equals(".md", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".markdown", StringComparison.OrdinalIgnoreCase))
        {
            return MarkdownIconPath;
        }

        if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".py", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".js", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ts", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".sh", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".xml", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".axaml", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".xaml", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".yml", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".yaml", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".toml", StringComparison.OrdinalIgnoreCase))
        {
            return CodeIconPath;
        }

        return DefaultFileIconPath;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            FileTreeNode node => Resolve(node.Name, node.IsDirectory),
            DocumentTabViewModel tab => Resolve(tab.FilePath, isDirectory: false),
            string path => Resolve(path, isDirectory: false),
            _ => DefaultFileIconPath
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
