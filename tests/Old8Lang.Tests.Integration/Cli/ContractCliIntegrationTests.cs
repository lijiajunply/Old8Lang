using System.Text.Json;
using Old8Lang.App.Commands;

namespace Old8Lang.Tests.Integration.Cli;

public class ContractCliIntegrationTests : IDisposable
{
    private readonly string _directory;

    public ContractCliIntegrationTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "old8-contract-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 清理失败不影响断言结果
        }
    }

    private static (int ExitCode, string Output) RunCommand(ICommand command, params string[] args)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var exitCode = command.Execute(args);
            return (exitCode, writer.ToString().Replace("\r\n", "\n"));
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    [Fact]
    public void CheckCommand_EmitContracts_WritesVersionedJsonWithoutExecutingScript()
    {
        var file = Path.Combine(_directory, "sample.old8");
        var output = Path.Combine(_directory, "contracts.json");
        File.WriteAllText(file, """
            PrintLine("SHOULD_NOT_PRINT")
            func floorAt(x:int, lower:int):int
                requires { lower >= 0 }
                ensures { result >= lower }
                ensures { result >= x }
            {
                if x < lower { return lower }
                return x
            }
            """);

        var (exitCode, outputText) = RunCommand(new CheckCommand(), file, "--emit-contracts", output);

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("SHOULD_NOT_PRINT", outputText);
        Assert.True(File.Exists(output));
        using var document = JsonDocument.Parse(File.ReadAllText(output));
        Assert.Equal(1, document.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("sample.old8::floorAt(int,int)",
            document.RootElement.GetProperty("functions")[0].GetProperty("id").GetString());
        Assert.Equal(2, Directory.GetFiles(_directory).Length);
    }

    [Fact]
    public void CheckCommand_EmitContracts_InvalidSourcePreservesExistingFile()
    {
        var file = Path.Combine(_directory, "bad.old8");
        var output = Path.Combine(_directory, "contracts.json");
        const string original = "{\"keep\":true}\n";
        File.WriteAllText(file, """
            func f(x:int):int
                requires { x + 1 }
            {
                return x
            }
            """);
        File.WriteAllText(output, original);

        var (exitCode, outputText) = RunCommand(new CheckCommand(), file, "--emit-contracts", output);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("O8-CONTRACT-003", outputText);
        Assert.Equal(original, File.ReadAllText(output));
        Assert.Equal(2, Directory.GetFiles(_directory).Length);
    }

    [Fact]
    public void CheckCommand_EmitContracts_StrictStaticViolationPreservesExistingFile()
    {
        var file = Path.Combine(_directory, "violation.old8");
        var output = Path.Combine(_directory, "contracts.json");
        const string original = "old\n";
        File.WriteAllText(file, """
            func floorAt(x:int, lower:int):int
                requires { lower >= 0 }
            {
                return x
            }
            PrintLine(floorAt(4, -1).ToStr())
            """);
        File.WriteAllText(output, original);

        var (exitCode, outputText) = RunCommand(new CheckCommand(), file, "--type-check", "strict", "--emit-contracts", output);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("O8-CONTRACT-001", outputText);
        Assert.Equal(original, File.ReadAllText(output));
    }

    [Fact]
    public void CheckCommand_ReportsContractViolationWithTargetModesConsistently()
    {
        var file = Path.Combine(_directory, "violation.old8");
        File.WriteAllText(file, """
            func floorAt(x:int, lower:int):int
                requires { lower >= 0 }
            {
                return x
            }
            PrintLine(floorAt(4, -1).ToStr())
            """);

        foreach (var target in new[] { "f", "il", "vm" })
        {
            var (exitCode, outputText) = RunCommand(new CheckCommand(), file, "--target", target, "--type-check", "checked");
            Assert.Equal(0, exitCode);
            Assert.Contains("warning O8-CONTRACT-001", outputText);
            Assert.Contains("(6:10)", outputText);
        }
    }

    [Fact]
    public void SyntaxTestCommand_OnlyParsesContracts()
    {
        var file = Path.Combine(_directory, "binding.old8");
        File.WriteAllText(file, """
            func f(x:int):int
                requires { x + 1 }
            {
                return x
            }
            """);

        var (exitCode, _) = RunCommand(new SyntaxTestCommand(), file);
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void SyntaxTestCommand_PreprocessesLocalAndCommandLineSymbols()
    {
        var file = Path.Combine(_directory, "preprocessor.old8");
        File.WriteAllText(file, """
            #define LOCAL
            #if LOCAL && EXTERNAL
            value <- 42
            #else
            value <-
            #endif
            """);

        var (withoutSymbol, _) = RunCommand(new SyntaxTestCommand(), file);
        var (withSymbol, output) = RunCommand(new SyntaxTestCommand(), file, "-D", "EXTERNAL");

        Assert.NotEqual(0, withoutSymbol);
        Assert.Equal(0, withSymbol);
        Assert.Contains("42", output);
    }
}
