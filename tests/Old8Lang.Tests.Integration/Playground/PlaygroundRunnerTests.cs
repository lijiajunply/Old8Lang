using System.Text;
using Old8Lang.App.Commands;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

[Collection("Sequential")]
public class PlaygroundRunnerTests
{
    [Fact]
    public void Input_IsReadLineByLine()
    {
        var (result, output) = PlaygroundHarness.Run("""
            a <- ReadLine()
            b <- Input()
            PrintLine(b + a)
            """, "world\nhello ");

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("hello world\n", output);
    }

    [Fact]
    public void SynchronousResult_IsNotRejectedAsAsync()
    {
        var (result, output) = PlaygroundHarness.Run("""
            PrintLine(Result<int, string>.Ok(1).GetOrNull())
            PrintLine(Result<int, string>.Err("bad").IsFailure())
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("1\ntrue\n", output);
    }

    [Fact]
    public void RuntimeError_KeepsEarlierOutput_AndHasNoTerminalColors()
    {
        var (result, output) = PlaygroundHarness.Run("PrintLine(\"before\")\nx <- [1][5]");

        Assert.Equal(PlaygroundStatus.Failed, result.Status);
        Assert.Equal("before\n", output);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("INDEX_ERROR", error.Code);
        Assert.Equal(2, error.Line);
        Assert.DoesNotContain('\u001b', error.Message);
    }

    [Fact]
    public void BlockedWait_IsExplained_EvenWhenRuntimeOnlyForwardsTheText()
    {
        var (result, _) = PlaygroundHarness.Run("throw \"调用失败: Cannot wait on monitors on this runtime.\"");

        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(PlaygroundErrorCodes.Unsupported, error.Code);
        Assert.Equal("浏览器中不支持阻塞等待", error.Message);
    }

    [Fact]
    public void NestedErrorText_HasNoTerminalColors()
    {
        var (result, _) = PlaygroundHarness.Run("throw \"\u001b[31mred\u001b[0m\"");

        Assert.Equal("red", Assert.Single(result.Diagnostics).Message);
    }

    [Theory]
    [InlineData("x <- (1 + ")]
    [InlineData("PrintLine(1)\nfunc {")]
    [InlineData("PrintLine(1)\nPrintLine(missing)")]
    [InlineData("func f(a) {\n    return a / 0\n}\nPrintLine(f(3))")]
    [InlineData("func f(a:int):int {\n    return a\n}\nf(\"s\")")]
    [InlineData("d <- {\"a\": 1}\nPrintLine(d[\"b\"])")]
    [InlineData("class A {\n    func m() {\n        return this.nope()\n    }\n}\nA().m()")]
    public void ErrorPosition_MatchesCommandLine(string source)
    {
        var (result, _) = PlaygroundHarness.Run(source);
        var error = Assert.Single(result.Diagnostics);

        var commandLine = RunCommandLine(source);
        Assert.Contains($"[{error.Code}]", commandLine);
        var position = commandLine.Split('\n').First(line => line.StartsWith("位置:", StringComparison.Ordinal));
        Assert.EndsWith($"{error.Line}:{error.Column + 1}", position.TrimEnd(')', ' '));
    }

    [Fact]
    public void StrictTypeCheckHeader_BlocksExecutionLikeCommandLine()
    {
        const string source = "#!typecheck strict\nPrintLine(\"RAN\")\nx:int <- \"text\"\n";

        var (result, output) = PlaygroundHarness.Run(source);

        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(string.Empty, output);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic is
            { Severity: PlaygroundSeverity.Error, Code: "O8-TYPE-001", Line: 3 });
        Assert.DoesNotContain("RAN\n", RunCommandLine(source));
    }

    [Fact]
    public void OversizedSource_IsRejected()
    {
        var (result, _) = PlaygroundHarness.Run("// " + new string('中', PlaygroundRunner.MaximumSourceBytes / 3));

        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(PlaygroundErrorCodes.SourceTooLong, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void RepeatedRuns_DoNotShareState()
    {
        var runner = new PlaygroundRunner();
        var output = new StringBuilder();
        PlaygroundResult Run(string source) => runner.Run(source, "", text => output.Append(text));

        Assert.Equal(PlaygroundStatus.Succeeded, Run("""
            type Id <- int
            extension string {
                func Tag() {
                    return "first"
                }
            }
            leaked <- 1
            v:Id <- 3
            PrintLine("a".Tag())
            """).Status);
        Assert.Equal(PlaygroundStatus.Succeeded, Run("""
            type Id <- string
            extension string {
                func Tag() {
                    return "second"
                }
            }
            v:Id <- "text"
            PrintLine("a".Tag())
            """).Status);
        Assert.Equal("first\nsecond\n", output.ToString());

        Assert.Equal("NAME_ERROR", Assert.Single(Run("PrintLine(leaked)").Diagnostics).Code);
        Assert.Equal("ATTRIBUTE_ERROR", Assert.Single(Run("PrintLine(\"a\".Tag())").Diagnostics).Code);
    }

    private static string RunCommandLine(string source)
    {
        using var directory = new TemporaryDirectory();
        directory.WriteFile("main.old8", source);
        var file = directory.Combine("main.old8");
        using var writer = new StringWriter();
        using (ExecutionOutput.PushOut(writer))
            new VMCommand().Execute([file]);
        return System.Text.RegularExpressions.Regex.Replace(writer.ToString(), "\u001b\\[[0-9;]*m", "").Replace("\r\n", "\n");
    }
}
