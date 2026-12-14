using Old8Lang.Hosting;
using Old8Lang.Tests.Shared.IO;

namespace Old8Lang.Tests.Integration.Dsl;

/// <summary>
/// 已还原包目录的版本解析与入口校验错误契约。
/// </summary>
/// <remarks>
/// 成功加载路径由 <see cref="DslCliIntegrationTests"/> 在全新 CLI 进程中覆盖，
/// 那里不存在测试宿主已加载同名程序集的问题。
/// </remarks>
[Collection("Sequential")]
public class DslPluginLoaderTests
{
    private static void CreatePackage(string root, string packageId, string version)
    {
        Directory.CreateDirectory(Path.Combine(root, $"{packageId}@{version}"));
    }

    [Fact]
    public void ResolvePackageDirectory_ExactVersion_ReturnsMatchingDirectory()
    {
        using var temp = new TemporaryDirectory("o8-dsl-loader");
        CreatePackage(temp.Path, "Test.Plugin", "1.0.0");
        CreatePackage(temp.Path, "Test.Plugin", "1.1.0");

        var resolved = DslPluginLoader.ResolvePackageDirectory([temp.Path], "Test.Plugin", "1.0.0");

        Assert.Equal(Path.Combine(temp.Path, "Test.Plugin@1.0.0"), resolved);
    }

    [Fact]
    public void ResolvePackageDirectory_CaretRange_PicksHighestCompatibleVersion()
    {
        using var temp = new TemporaryDirectory("o8-dsl-loader");
        CreatePackage(temp.Path, "Test.Plugin", "1.0.0");
        CreatePackage(temp.Path, "Test.Plugin", "1.2.3");
        CreatePackage(temp.Path, "Test.Plugin", "2.0.0");

        var resolved = DslPluginLoader.ResolvePackageDirectory([temp.Path], "Test.Plugin", "^1.0.0");

        Assert.Equal(Path.Combine(temp.Path, "Test.Plugin@1.2.3"), resolved);
    }

    [Fact]
    public void ResolvePackageDirectory_CaretZeroMinor_StaysWithinMinor()
    {
        using var temp = new TemporaryDirectory("o8-dsl-loader");
        CreatePackage(temp.Path, "Test.Plugin", "0.2.1");
        CreatePackage(temp.Path, "Test.Plugin", "0.2.5");
        CreatePackage(temp.Path, "Test.Plugin", "0.3.0");

        var resolved = DslPluginLoader.ResolvePackageDirectory([temp.Path], "Test.Plugin", "^0.2.0");

        Assert.Equal(Path.Combine(temp.Path, "Test.Plugin@0.2.5"), resolved);
    }

    [Fact]
    public void ResolvePackageDirectory_TildeRange_StaysWithinMajorMinor()
    {
        using var temp = new TemporaryDirectory("o8-dsl-loader");
        CreatePackage(temp.Path, "Test.Plugin", "1.2.1");
        CreatePackage(temp.Path, "Test.Plugin", "1.2.9");
        CreatePackage(temp.Path, "Test.Plugin", "1.3.0");

        var resolved = DslPluginLoader.ResolvePackageDirectory([temp.Path], "Test.Plugin", "~1.2.0");

        Assert.Equal(Path.Combine(temp.Path, "Test.Plugin@1.2.9"), resolved);
    }

    [Fact]
    public void ResolvePackageDirectory_MissingPackage_ListsAllRootsWithInstallHint()
    {
        using var temp = new TemporaryDirectory("o8-dsl-loader");
        var missingRoot = temp.Combine("not-created");

        var exception = Assert.Throws<InvalidOperationException>(
            () => DslPluginLoader.ResolvePackageDirectory(
                [temp.Path, missingRoot],
                "Test.Plugin",
                "1.0.0"));

        Assert.Contains("Test.Plugin", exception.Message);
        Assert.Contains("请先运行包还原/安装", exception.Message);
        Assert.Contains(temp.Path, exception.Message);
        Assert.Contains(missingRoot, exception.Message);
    }

    [Theory]
    [InlineData("1.0.0 - 2.0.0")]
    [InlineData(">=1.0.0")]
    [InlineData("1.*")]
    public void ResolvePackageDirectory_UnsupportedRange_Throws(string range)
    {
        using var temp = new TemporaryDirectory("o8-dsl-loader");

        var exception = Assert.Throws<InvalidOperationException>(
            () => DslPluginLoader.ResolvePackageDirectory([temp.Path], "Test.Plugin", range));

        Assert.Contains("暂不受支持", exception.Message);
    }

    [Fact]
    public void ResolvePackageDirectory_UnparsableVersion_Throws()
    {
        using var temp = new TemporaryDirectory("o8-dsl-loader");

        var exception = Assert.Throws<InvalidOperationException>(
            () => DslPluginLoader.ResolvePackageDirectory([temp.Path], "Test.Plugin", "abc"));

        Assert.Contains("无法解析", exception.Message);
    }

    [Fact]
    public void Load_MissingReferenceVersion_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => DslPluginLoader.Load([], "Test.Plugin", "", "Plugin.dll", "Plugin.Factory"));

        Assert.Contains("References", exception.Message);
    }

    [Fact]
    public void Load_MissingEntryAssembly_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => DslPluginLoader.Load([], "Test.Plugin", "1.0.0", "", "Plugin.Factory"));

        Assert.Contains("entryAssembly", exception.Message);
    }

    [Fact]
    public void Load_MissingEntryType_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => DslPluginLoader.Load([], "Test.Plugin", "1.0.0", "Plugin.dll", ""));

        Assert.Contains("entryType", exception.Message);
    }

    [Fact]
    public void Load_EntryAssemblyFileNotFound_ThrowsWithPackageDirectory()
    {
        using var temp = new TemporaryDirectory("o8-dsl-loader");
        CreatePackage(temp.Path, "Test.Plugin", "1.0.0");

        var exception = Assert.Throws<InvalidOperationException>(
            () => DslPluginLoader.Load(
                [temp.Path],
                "Test.Plugin",
                "1.0.0",
                "Missing.dll",
                "Plugin.Factory"));

        Assert.Contains("Missing.dll", exception.Message);
        Assert.Contains(Path.Combine(temp.Path, "Test.Plugin@1.0.0"), exception.Message);
    }
}
