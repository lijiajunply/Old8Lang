using System.Xml.Linq;
using IconPacks.Avalonia.Codicons;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;

namespace Old8Lang.Tests.Integration.Ide;

public sealed class IdeIconAssetsTests
{
    [Theory]
    [InlineData("src", true, FileIconPathConverter.FolderIconPath)]
    [InlineData("main.old8", false, FileIconPathConverter.Old8IconPath)]
    [InlineData("o8package.json", false, FileIconPathConverter.ProjectIconPath)]
    [InlineData(".old8env", false, FileIconPathConverter.EnvIconPath)]
    [InlineData(".old8env.prod", false, FileIconPathConverter.EnvIconPath)]
    [InlineData(".env.local", false, FileIconPathConverter.EnvIconPath)]
    [InlineData("settings.json", false, FileIconPathConverter.JsonIconPath)]
    [InlineData("README.md", false, FileIconPathConverter.MarkdownIconPath)]
    [InlineData("Program.cs", false, FileIconPathConverter.CodeIconPath)]
    [InlineData("notes.txt", false, FileIconPathConverter.DefaultFileIconPath)]
    public void FileIconPathConverter_MapsExpectedSvgUri(string name, bool isDirectory, string expectedUri)
    {
        var actual = FileIconPathConverter.Resolve(name, isDirectory);
        Assert.Equal(expectedUri, actual);

        var node = new FileTreeNode
        {
            Name = name,
            FullPath = Path.Combine("/tmp/workspace", name),
            IsDirectory = isDirectory
        };
        var converted = FileIconPathConverter.Instance.Convert(
            node,
            typeof(string),
            null,
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expectedUri, converted);
    }

    [Theory]
    [InlineData("folder.svg")]
    [InlineData("file-old8.svg")]
    [InlineData("file-project.svg")]
    [InlineData("file-json.svg")]
    [InlineData("file-env.svg")]
    [InlineData("file-markdown.svg")]
    [InlineData("file-code.svg")]
    [InlineData("file-default.svg")]
    public void IdeSvgAssets_ExistAndAreValidSvgXml(string fileName)
    {
        var repoRoot = FindRepoRoot();
        var svgPath = Path.Combine(repoRoot, "apps", "Old8Lang.Ide", "Assets", "Icons", fileName);
        Assert.True(File.Exists(svgPath), $"缺少 SVG 图标资源: {svgPath}");

        var doc = XDocument.Load(svgPath);
        Assert.Equal("svg", doc.Root?.Name.LocalName);
    }

    [Fact]
    public void PackIconCodiconsKind_AllIdeIconsAreDefined()
    {
        PackIconCodiconsKind[] usedKinds =
        [
            PackIconCodiconsKind.LayoutSidebarLeft,
            PackIconCodiconsKind.LayoutSidebarRight,
            PackIconCodiconsKind.LayoutPanel,
            PackIconCodiconsKind.Add,
            PackIconCodiconsKind.Play,
            PackIconCodiconsKind.DebugAlt,
            PackIconCodiconsKind.DebugStop,
            PackIconCodiconsKind.Search,
            PackIconCodiconsKind.SettingsGear,
            PackIconCodiconsKind.Files,
            PackIconCodiconsKind.ListTree,
            PackIconCodiconsKind.Close,
            PackIconCodiconsKind.ChevronDown,
            PackIconCodiconsKind.ChevronRight,
            PackIconCodiconsKind.Error,
            PackIconCodiconsKind.Warning,
            PackIconCodiconsKind.TypeHierarchy,
            PackIconCodiconsKind.Chip,
            PackIconCodiconsKind.Code
        ];

        foreach (var kind in usedKinds)
        {
            Assert.True(Enum.IsDefined(kind));
            Assert.NotEqual(PackIconCodiconsKind.None, kind);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Old8Lang.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("未找到仓库根目录 Old8Lang.slnx。");
    }
}
