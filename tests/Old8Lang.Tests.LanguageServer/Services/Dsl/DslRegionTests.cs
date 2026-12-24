using Old8Lang.LanguageServer.Dsl;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.LanguageServer.Services.Dsl;

/// <summary>正文位置与源文件位置的换算，以及不启动插件时的提示</summary>
public class DslRegionTests
{
    private const string Uri = "file:///dsl/region.old8";

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Positions_MatchSource_ForEveryLineAndNewlineStyle(string newline)
    {
        var text = string.Join(newline,
            "a <- 1", "    piece <- dsl edit \"\"\"", "first", "  中文😀bad", "", "last", "\"\"\"", "b <- 2", "");
        var region = Assert.Single(DslRegion.Find(DslTestProject.Parse(Uri, text)));

        Assert.Equal(("edit", 3, 2, 17), (region.DslId, region.BodyLine, region.IdLine, region.IdColumn));
        Assert.Equal((3, 0), region.ToSource(new DslHostPointDto(1, 0)));
        Assert.Equal((4, 6), region.ToSource(new DslHostPointDto(2, 6)));
        Assert.Equal("bad", text.Split('\n')[4 - 1].Substring(6, 3));
        Assert.Equal((6, 4), region.ToSource(new DslHostPointDto(4, 4)));

        Assert.Equal(new DslHostPointDto(1, 0), region.ToBody(2, 0));
        Assert.Equal(new DslHostPointDto(2, 9), region.ToBody(3, 99));
        Assert.Equal(new DslHostPointDto(4, 2), region.ToBody(5, 2));
        Assert.Null(region.ToBody(1, 5));
        Assert.Null(region.ToBody(6, 0));
    }

    [Fact]
    public void InvalidPositions_AreMovedToNearestValidPosition()
    {
        var region = Assert.Single(DslRegion.Find(DslTestProject.Parse(Uri, DslTestProject.Source("ab\n😀x"))));

        Assert.Equal((2, 0), region.ToSource(new DslHostPointDto(-3, 7)));
        Assert.Equal((2, 2), region.ToSource(new DslHostPointDto(1, 50)));
        Assert.Equal((3, 0), region.ToSource(new DslHostPointDto(2, 1)));
        Assert.Equal((3, 3), region.ToSource(new DslHostPointDto(40, 0)));
        Assert.Equal((3, 2, 1), region.ToSourceSpan(2, 2, 10));
        Assert.Null(region.ToSourceSpan(2, 3, 1));
        Assert.Null(region.ToSourceSpan(9, 0, 1));
    }

    [Fact]
    public void EmptyBody_ReportsAtIdentifier_AndUnfinishedBlockIsIgnored()
    {
        var region = Assert.Single(DslRegion.Find(DslTestProject.Parse(Uri, "p <- dsl edit \"\"\"\n\"\"\"\n")));
        Assert.Equal((1, 9), region.ToSource(new DslHostPointDto(1, 0)));
        Assert.Null(region.ToBody(1, 0));

        Assert.Empty(DslRegion.Find(DslTestProject.Parse(Uri, "p <- dsl edit \"\"\"\nabc\n")));
    }

    [Fact]
    public void MultiLineDiagnostic_KeepsEndPosition()
    {
        var text = DslTestProject.Source("    start\nend");
        var region = Assert.Single(DslRegion.Find(DslTestProject.Parse(Uri, text)));
        var diagnostic = region.ToDiagnostic(new DslHostDiagnosticDto("C", "m", 2, new(1, 4), new(2, 3)));

        var range = DiagnosticRangeMapper.GetRange(text.Split('\n'), diagnostic);
        Assert.Equal((1, 4, 2, 3), (range.Start.Line, range.Start.Character, range.End.Line, range.End.Character));
        Assert.Equal((DiagnosticSeverity.Warning, "C", "dsl edit"), (diagnostic.Severity, diagnostic.Code, diagnostic.Source));
    }
}
