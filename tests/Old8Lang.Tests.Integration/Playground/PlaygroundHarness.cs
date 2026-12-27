using System.Text;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

internal static class PlaygroundHarness
{
    public static (PlaygroundResult Result, string Output) Run(string source, string input = "")
    {
        var output = new StringBuilder();
        var result = new PlaygroundRunner().Run(source, input, text => output.Append(text));
        return (result, output.ToString());
    }

    /// <summary>断言程序未执行即被拒绝，并返回全部诊断的“行: 说明”。</summary>
    public static string[] Rejected(string source)
    {
        var (result, output) = Run(source);
        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(string.Empty, output);
        return [.. result.Diagnostics.Select(diagnostic => $"{diagnostic.Line}: {diagnostic.Message}")];
    }
}
