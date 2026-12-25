using System.Globalization;
using System.Xml.Linq;

namespace Old8Lang.Testing.Coverage;

/// <summary>
/// 写出 Cobertura XML；只有行覆盖率，分支数据固定为 0
/// </summary>
public static class CoberturaReportWriter
{
    /// <param name="mode">执行模式，写在注释中，不影响读取报告的工具</param>
    public static void Write(string path, CoverageCollector collector, string mode) =>
        XmlReportFile.Write(path, Build(collector, mode));

    internal static XDocument Build(CoverageCollector collector, string mode)
    {
        var files = collector.GetFiles();
        var allLines = files.SelectMany(file => file.Lines).ToArray();
        return new XDocument(new XComment($" Old8Lang 执行模式: {mode} "), new XElement("coverage",
            new XAttribute("line-rate", Rate(allLines)),
            new XAttribute("branch-rate", "0"),
            new XAttribute("lines-covered", Count(allLines.Count(line => line.Hits > 0))),
            new XAttribute("lines-valid", Count(allLines.Length)),
            new XAttribute("branches-covered", "0"),
            new XAttribute("branches-valid", "0"),
            new XAttribute("complexity", "0"),
            new XAttribute("version", "1.9"),
            new XAttribute("timestamp", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
            new XElement("sources", new XElement("source", collector.RootDirectory)),
            new XElement("packages", files.GroupBy(file => DirectoryOf(file.Path), StringComparer.Ordinal).Select(group =>
                new XElement("package",
                    new XAttribute("name", group.Key),
                    Rates([.. group.SelectMany(file => file.Lines)]),
                    new XElement("classes", group.Select(file => new XElement("class",
                        new XAttribute("name", Path.GetFileNameWithoutExtension(file.Path)),
                        new XAttribute("filename", file.Path),
                        Rates(file.Lines),
                        new XElement("methods"),
                        new XElement("lines", file.Lines.Select(line => new XElement("line",
                            new XAttribute("number", Count(line.Number)),
                            new XAttribute("hits", Count(line.Hits)),
                            new XAttribute("branch", "False"))))))))))));
    }

    private static string DirectoryOf(string path) => Path.GetDirectoryName(path) is { Length: > 0 } directory
        ? directory.Replace('\\', '/')
        : ".";

    private static XAttribute[] Rates(IReadOnlyCollection<CoverageLine> lines) =>
    [
        new("line-rate", Rate(lines)), new("branch-rate", "0"), new("complexity", "0")
    ];

    private static string Rate(IReadOnlyCollection<CoverageLine> lines) =>
        (lines.Count == 0 ? 1 : (double)lines.Count(line => line.Hits > 0) / lines.Count)
        .ToString("0.####", CultureInfo.InvariantCulture);

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}
