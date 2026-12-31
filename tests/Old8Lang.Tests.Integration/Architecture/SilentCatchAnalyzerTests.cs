using System.Collections.Immutable;
using Old8Lang.Analyzers;

namespace Old8Lang.Tests.Integration.Architecture;

public class SilentCatchAnalyzerTests
{
    private const string Id = SilentCatchAnalyzer.DiagnosticId;

    private static string WrapBody(string body) =>
        $$"""
        using System;
        using System.IO;

        @NS@ TestApp
        {
            public class Catcher
            {
                private void Run()
                {
                    {{body}}
                }
            }
        }
        """.Replace("@NS@", "namespace");

    private static async Task<ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> AnalyzeAsync(string body)
    {
        var diagnostics = await AnalyzerTestHarness.AnalyzeAsync(
            WrapBody(body),
            new SilentCatchAnalyzer(),
            "Old8Lang.App",
            "/repo/TestApp/Catcher.cs");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "AD0001");
        return diagnostics;
    }

    [Theory]
    [InlineData("try { Work(); } catch { }")]
    [InlineData("try { Work(); } catch { /* ignored */ }")]
    [InlineData("try { Work(); } catch (Exception) { }")]
    [InlineData("try { Work(); } catch (System.Exception) { }")]
    [InlineData("try { Work(); } catch (Exception ex) { }")]
    [InlineData("try { Work(); } catch (Exception ex) when (true) { }")]
    [InlineData("try { Work(); } catch (Exception ex) when (true) { /* ignored */ }")]
    [InlineData("try { Work(); } catch (Exception) { /* ignored */ }")]
    [InlineData("try { Work(); } catch (InvalidOperationException) { }")]
    [InlineData("try { Work(); } catch (InvalidOperationException) { } // trailing comment is not inside braces")]
    [InlineData("try { Work(); } catch (Exception ex) when (ex is IOException) { }")]
    [InlineData("try { Work(); } catch (IOException ex) when (ex.HResult != 0) { }")]
    [InlineData("try { } catch (IOException) { }\n            try { } catch (InvalidOperationException) { }")]
    public async Task SilentEmptyCatch_ReportsDiagnostic(string body)
    {
        var diagnostics = await AnalyzeAsync(body);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == Id);
    }

    [Fact]
    public async Task EachSilentCatch_ReportsSeparately()
    {
        var diagnostics = await AnalyzeAsync("""
            try { } catch (IOException) { }
            try { } catch (InvalidOperationException) { }
            try { } catch { }
            """);
        Assert.Equal(3, diagnostics.Count(diagnostic => diagnostic.Id == Id));
    }

    [Theory]
    [InlineData("try { Work(); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { // 客户端断开，忽略\n                }")]
    [InlineData("try { Work(); } catch (Exception ex) when (ex is IOException) { /* 客户端断开，忽略 */ }")]
    [InlineData("try { Work(); } catch (IOException) { /* 关闭时忽略 */ }")]
    [InlineData("try { Work(); } catch (IOException) { // 单行说明\n                }")]
    [InlineData("try { Work(); } catch (ObjectDisposedException) { /* 多行\n                   说明 */ }")]
    [InlineData("try { Work(); } catch (Exception ex) when (ex is IOException) { Console.WriteLine(ex.Message); }")]
    [InlineData("try { Work(); } catch (IOException) { Console.WriteLine(\"x\"); }")]
    [InlineData("try { Work(); } catch (Exception ex) when (ex is not OutOfMemoryException) { Console.WriteLine(ex.Message); }")]
    public async Task DocumentedOrNonEmptyCatch_DoesNotReport(string body)
    {
        var diagnostics = await AnalyzeAsync(body);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == Id);
    }

    [Fact]
    public async Task GeneratedFile_IsIgnored()
    {
        var diagnostics = await AnalyzerTestHarness.AnalyzeAsync(
            WrapBody("try { Work(); } catch { }"),
            new SilentCatchAnalyzer(),
            "Old8Lang.App",
            "/repo/TestApp/Generated/Catcher.generated.cs");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == Id);
    }
}
