using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.Tests.LanguageServer.Services;

public class TestDiscoveryHandlerTests : IDisposable
{
    private readonly string _root;

    public TestDiscoveryHandlerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "old8lang-test-discovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略清理失败
        }
    }

    [Fact]
    public async Task Handle_ReturnsLiteralCasesWithStableIdsAndProjectRelativePath()
    {
        Directory.CreateDirectory(Path.Combine(_root, "tests"));
        File.WriteAllText(Path.Combine(_root, "o8package.json"), "{\"projectName\":\"discover\"}");
        var testPath = Path.Combine(_root, "tests", "test_main.old8");
        File.WriteAllText(testPath, """
            TestRunner.Clear()
            TestRunner.Describe("calculator", () -> {
                TestRunner.It("adds", () -> {
                    Assert.Equal(5, 2 + 3)
                })
                TestRunner.Test("same", () -> { })
                TestRunner.It("same", () -> { })
            })
            name <- "dynamic"
            TestRunner.Describe(name, () -> {
                TestRunner.It("ignored", () -> { })
            })
            """);

        var handler = new TestDiscoveryHandler(new DocumentManager());
        var response = await handler.Handle(new LspTestDiscoveryRequest
        {
            Uri = DocumentUri.FromFileSystemPath(testPath).ToString()
        }, CancellationToken.None);

        Assert.Equal(testPath, response.File);
        Assert.Equal(_root, response.ProjectRoot);
        Assert.Equal(3, response.Cases.Count);

        var first = response.Cases[0];
        Assert.Equal("calculator", first.Suite);
        Assert.Equal("adds", first.Name);
        Assert.Equal("tests/test_main.old8:3:18:calculator/adds", first.Id);
        Assert.Equal(2, first.Line);
        Assert.Equal(18, first.Column);

        var duplicateIds = response.Cases.Skip(1).Select(c => c.Id).ToList();
        Assert.Equal(2, duplicateIds.Distinct().Count());
        Assert.All(response.Cases, c => Assert.Equal(1, c.SuiteLine));

        // 不执行源码：即使源码包含非法断言/副作用，发现阶段也只返回字面量候选
        File.WriteAllText(testPath, "PrintLine(\"should not run\")\nTestRunner.Describe(\"s\", () -> {\n    TestRunner.It(\"x\", () -> { })\n})\n");
        var second = await handler.Handle(new LspTestDiscoveryRequest
        {
            Uri = DocumentUri.FromFileSystemPath(testPath).ToString()
        }, CancellationToken.None);
        Assert.Single(second.Cases);
    }
}
