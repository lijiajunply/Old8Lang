using Old8Lang.Tests.Shared.IO;
using Xunit;

namespace Old8Lang.Tests.Integration.Infrastructure;

/// <summary>
/// 共享资源路径行为：分隔符归一化、越界拒绝与平台无关解析，三平台默认档共同验证。
/// </summary>
[Trait("Category", "Integration")]
public class ResourcePathBehaviorTests
{
    [Fact]
    public void TestFilesRoot_EndsWithExpectedSegment()
    {
        var segments = ResourceLocator.TestFilesRoot.Replace('\\', '/').TrimEnd('/').Split('/');
        Assert.Equal("TestFiles", segments[^1]);
        Assert.True(Directory.Exists(ResourceLocator.TestFilesRoot), ResourceLocator.TestFilesRoot);
    }

    [Fact]
    public void ResolveTestFile_AcceptsForwardAndBackwardSeparators()
    {
        const string relative = "Backends/Fixtures/Interpreter/test_python_simple.old8";
        var forward = ResourceLocator.ResolveTestFile(relative);
        var backward = ResourceLocator.ResolveTestFile(relative.Replace('/', '\\'));
        Assert.Equal(forward, backward);
        Assert.True(File.Exists(forward), forward);
    }

    [Fact]
    public void ResolveTestFile_RejectsParentTraversal()
    {
        Assert.Throws<ArgumentException>(() => ResourceLocator.ResolveTestFile("../Old8Lang.slnx"));
        Assert.Throws<ArgumentException>(() => ResourceLocator.ResolveTestFile("Parser/../../Old8Lang.slnx"));
    }

    [Fact]
    public void ResolveTestFile_TreatsLeadingSlashAsRepositoryRelative()
    {
        var resolved = ResourceLocator.ResolveTestFile("/Parser/Syntax/README.md");
        Assert.StartsWith(Path.GetFullPath(ResourceLocator.TestFilesRoot), resolved, StringComparison.Ordinal);
        Assert.True(File.Exists(resolved), resolved);
    }
}
