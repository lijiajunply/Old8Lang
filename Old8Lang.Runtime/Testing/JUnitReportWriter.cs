using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Old8Lang.Testing;

/// <summary>写入 JUnit 报告的单个用例结果</summary>
/// <param name="SuiteOrder">套件注册顺序，用于区分同名套件。</param>
/// <param name="Suite">套件名。</param>
/// <param name="Name">用例名。</param>
/// <param name="DurationMs">耗时（毫秒）。</param>
/// <param name="Line">声明行；动态注册的用例为空。</param>
/// <param name="Failure">失败信息；通过时为空。</param>
public sealed record JUnitCase(
    int SuiteOrder,
    string Suite,
    string Name,
    long DurationMs,
    int? Line,
    string? Failure);

/// <summary>
/// 把一次测试运行写成 CI 平台通用的 JUnit XML
/// </summary>
public static partial class JUnitReportWriter
{
    /// <summary>
    /// 写入报告
    /// </summary>
    /// <param name="path">报告路径。</param>
    /// <param name="file">测试脚本的相对路径。</param>
    /// <param name="cases">已完成的用例。</param>
    /// <param name="error">脚本异常退出或筛选无匹配的说明；写成一个单独的 <c>error</c> 用例。</param>
    public static void Write(string path, string file, IReadOnlyList<JUnitCase> cases, string? error) =>
        XmlReportFile.Write(path, Build(file, cases, error));

    internal static XDocument Build(string file, IReadOnlyList<JUnitCase> cases, string? error)
    {
        var suites = cases
            .GroupBy(item => item.SuiteOrder)
            .Select(group => BuildSuite(group.First().Suite, file,
                [.. group.Select(item => BuildCase(file, item))], group.Sum(item => item.DurationMs)))
            .ToList();
        if (error is not null)
        {
            suites.Add(BuildSuite(file, file,
                [new XElement("testcase", Attribute("classname", file), Attribute("name", "脚本执行"),
                    Attribute("time", Seconds(0)), Attribute("file", file), BuildProblem("error", error))], 0));
        }

        return new XDocument(new XElement("testsuites",
            Counters([.. suites.Elements("testcase")], cases.Sum(item => item.DurationMs)), suites));
    }

    private static XElement BuildSuite(string name, string file, IReadOnlyList<XElement> cases, long durationMs) =>
        new("testsuite", Attribute("name", name), Attribute("file", file), Counters(cases, durationMs), cases);

    private static XElement BuildCase(string file, JUnitCase item) =>
        new("testcase",
            Attribute("classname", $"{file}:{item.Suite}"),
            Attribute("name", item.Name),
            Attribute("time", Seconds(item.DurationMs)),
            Attribute("file", file),
            item.Line is { } line ? Attribute("line", line.ToString(CultureInfo.InvariantCulture)) : null,
            item.Failure is null ? null : BuildProblem("failure", item.Failure));

    private static XElement BuildProblem(string element, string message)
    {
        var text = Clean(message);
        var firstLine = text.Split('\n', 2)[0].Trim();
        var code = ErrorCodePattern().Match(firstLine);
        return new XElement(element,
            Attribute("message", firstLine),
            Attribute("type", code.Success ? code.Groups[1].Value : element),
            text);
    }

    private static XAttribute[] Counters(IReadOnlyList<XElement> cases, long durationMs) =>
    [
        Attribute("tests", Count(cases.Count)),
        Attribute("failures", Count(cases.Count(item => item.Element("failure") is not null))),
        Attribute("errors", Count(cases.Count(item => item.Element("error") is not null))),
        Attribute("skipped", Count(0)),
        Attribute("time", Seconds(durationMs))
    ];

    private static XAttribute Attribute(string name, string value) => new(name, Clean(value));

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Seconds(long milliseconds) =>
        (milliseconds / 1000d).ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>
    /// 去掉终端颜色代码，并把 XML 1.0 不允许的字符换成 U+FFFD
    /// </summary>
    private static string Clean(string text)
    {
        var plain = AnsiPattern().Replace(text, string.Empty);
        var result = new StringBuilder(plain.Length);
        for (var i = 0; i < plain.Length; i++)
        {
            if (i + 1 < plain.Length && char.IsSurrogatePair(plain[i], plain[i + 1]))
            {
                result.Append(plain, i++, 2);
            }
            else
            {
                result.Append(XmlConvert.IsXmlChar(plain[i]) ? plain[i] : '\uFFFD');
            }
        }

        return result.ToString();
    }

    [GeneratedRegex(@"\u001b\[[0-9;]*[A-Za-z]")]
    private static partial Regex AnsiPattern();

    [GeneratedRegex(@"^\[([A-Z][A-Z_]*)\]")]
    private static partial Regex ErrorCodePattern();
}
