using System.Xml.Linq;
using Old8Lang.Testing;

namespace Old8Lang.Tests.Runtime.Testing;

/// <summary>
/// JUnit 报告：计数、分组、失败与异常、XML 不允许的字符
/// </summary>
public sealed class JUnitReportWriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"old8-junit-{Guid.NewGuid():N}");
    private static readonly string[] counterNames = [ "tests", "failures", "errors", "time" ];

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Write_GroupsBySuiteOrder_AndCountsFailures()
    {
        var report = Write(
        [
            new JUnitCase(0, "same", "a", 1500, 3, null),
            new JUnitCase(1, "same", "b", 20, null, "\u001b[31m[TYPE_ERROR]\u001b[0m 类型 <x> & \"y\"\n第二行"),
            new JUnitCase(0, "same", "c", 1, 4, null)
        ], null);

        Assert.Equal("3 1 0 1.521", Counters(report));
        var suites = report.Elements("testsuite").ToArray();
        Assert.Equal("2 0 0 1.501", Counters(suites[0]));
        Assert.Equal("1 1 0 0.020", Counters(suites[1]));
        var first = suites[0].Elements("testcase").First();
        Assert.Equal(("tests/a.old8:same", "a", "3"),
            (first.Attribute("classname")?.Value, first.Attribute("name")?.Value, first.Attribute("line")?.Value));
        var failure = Assert.Single(report.Descendants("failure"));
        Assert.Equal(("TYPE_ERROR", "[TYPE_ERROR] 类型 <x> & \"y\""),
            (failure.Attribute("type")?.Value, failure.Attribute("message")?.Value));
        Assert.Equal("[TYPE_ERROR] 类型 <x> & \"y\"\n第二行", failure.Value);
        Assert.Null(failure.Parent!.Attribute("line"));
    }

    [Fact]
    public void Write_ScriptError_BecomesSeparateErrorCase()
    {
        var report = Write([new JUnitCase(0, "s", "a", 1, 3, null)], "脚本退出");

        Assert.Equal("2 0 1 0.001", Counters(report));
        var error = Assert.Single(report.Descendants("error"));
        Assert.Equal(("error", "脚本退出"), (error.Attribute("type")?.Value, error.Value));
        Assert.Equal("tests/a.old8", error.Parent!.Attribute("classname")?.Value);
    }

    [Fact]
    public void Write_ReplacesCharactersThatXmlForbids()
    {
        var report = Write([new JUnitCase(0, "s\0", "名\u0001😀\uD800", 1, null, "bad\u0008\uFFFF")], null);

        var item = Assert.Single(report.Descendants("testcase"));
        Assert.Equal("名\uFFFD😀\uFFFD", item.Attribute("name")?.Value);
        Assert.Equal("bad\uFFFD\uFFFD", item.Element("failure")?.Value);
    }

    [Fact]
    public void Write_ReplacesPreviousReport_WithoutLeavingTemporaryFiles()
    {
        Write([new JUnitCase(0, "s", "old", 1, null, null)], null);
        var report = Write([new JUnitCase(0, "s", "new", 1, null, null)], null);

        Assert.Equal("new", Assert.Single(report.Descendants("testcase")).Attribute("name")?.Value);
        Assert.Equal(["result.xml"], Directory.GetFiles(_directory, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
    }

    private XElement Write(JUnitCase[] cases, string? error)
    {
        var path = Path.Combine(_directory, "nested", "result.xml");
        JUnitReportWriter.Write(path, "tests/a.old8", cases, error);
        return XDocument.Load(path).Root!;
    }

    private static string Counters(XElement element) => string.Join(' ',
        counterNames.Select(name => element.Attribute(name)?.Value));
}
