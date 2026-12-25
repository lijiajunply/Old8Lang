using Old8Lang.Benchmarks.Entry;

namespace Old8Lang.Tests.Integration.Benchmarks;

public class BenchmarkArgumentParserTests
{
    [Theory]
    [InlineData(new string[] { }, BenchmarkCommand.DefaultParserBenchmark)]
    [InlineData(new[] { "--validate" }, BenchmarkCommand.Validate)]
    [InlineData(new[] { "--vm-diagnose" }, BenchmarkCommand.VmDiagnose)]
    [InlineData(new[] { "--quick" }, BenchmarkCommand.QuickCompare)]
    [InlineData(new[] { "--vm" }, BenchmarkCommand.Vm)]
    [InlineData(new[] { "--vm-report" }, BenchmarkCommand.VmReport)]
    [InlineData(new[] { "--vm-extended" }, BenchmarkCommand.VmExtended)]
    [InlineData(new[] { "--vm-report-extended" }, BenchmarkCommand.VmReportExtended)]
    [InlineData(new[] { "--vm-quick" }, BenchmarkCommand.VmQuick)]
    [InlineData(new[] { "--vm-report-quick" }, BenchmarkCommand.VmReportQuick)]
    [InlineData(new[] { "--vm-nightly" }, BenchmarkCommand.VmNightly)]
    [InlineData(new[] { "--vm-report-nightly" }, BenchmarkCommand.VmReportNightly)]
    [InlineData(new[] { "--cross-mode" }, BenchmarkCommand.CrossMode)]
    [InlineData(new[] { "--cross-mode-report" }, BenchmarkCommand.CrossModeReport)]
    [InlineData(new[] { "--vm-object-diagnose" }, BenchmarkCommand.VmObjectDiagnose)]
    [InlineData(new[] { "--phase5-suite" }, BenchmarkCommand.Phase5Suite)]
    [InlineData(new[] { "--compile-churn" }, BenchmarkCommand.CompileChurn)]
    [InlineData(new[] { "--closure-app" }, BenchmarkCommand.ClosureApp)]
    [InlineData(new[] { "--interpreter-report" }, BenchmarkCommand.InterpreterReport)]
    [InlineData(new[] { "--unknown" }, BenchmarkCommand.DefaultParserBenchmark)]
    public void Parse_ReturnsExpectedCommand(string[] args, BenchmarkCommand expected)
    {
        var actual = BenchmarkArgumentParser.Parse(args);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void GetRemainingArgs_SkipsCommandToken()
    {
        var remaining = BenchmarkArgumentParser.GetRemainingArgs(["--cross-mode-report", "--filter", "Object", "--rounds", "5"]);

        Assert.Equal(["--filter", "Object", "--rounds", "5"], remaining);
    }

    [Fact]
    public void GetRemainingArgs_KeepsBenchmarkDotNetArgsForDefaultParser()
    {
        var remaining = BenchmarkArgumentParser.GetRemainingArgs(["--filter", "*ParserCorpusBatchBenchmark*"]);

        Assert.Equal(["--filter", "*ParserCorpusBatchBenchmark*"], remaining);
    }

    [Theory]
    [InlineData(new[] { "--help" }, true)]
    [InlineData(new[] { "-h" }, true)]
    [InlineData(new[] { "--list", "flat" }, true)]
    [InlineData(new[] { "--list", "tree" }, true)]
    [InlineData(new[] { "--filter", "NoSuchBenchmark" }, false)]
    [InlineData(new string[] { }, false)]
    public void IsInformationRequest_DetectsBenchmarkDotNetMetaArgs(string[] args, bool expected)
    {
        Assert.Equal(expected, BenchmarkArgumentParser.IsInformationRequest(args));
    }
}
