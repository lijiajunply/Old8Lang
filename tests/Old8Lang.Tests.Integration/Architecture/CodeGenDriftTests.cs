using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Old8Lang.Tests.Integration.Architecture;

/// <summary>
/// CodeGen 端到端漂移门禁测试：在隔离临时目录运行已构建的 Old8Lang.CodeGen.dll。
/// </summary>
public class CodeGenDriftTests
{
    [Fact]
    public void Generate_IsDeterministic_LfOnly_AndHasNoTimestamp()
    {
        using var fixture = CodeGenFixture.Create();

        var first = fixture.RunGenerate();
        Assert.Equal(0, first.ExitCode);
        var firstHashes = fixture.SnapshotHashes();
        Assert.NotEmpty(firstHashes);

        var second = fixture.RunGenerate();
        Assert.Equal(0, second.ExitCode);
        Assert.Equal(firstHashes, fixture.SnapshotHashes());

        foreach (var path in fixture.GeneratedFiles())
        {
            var bytes = File.ReadAllBytes(path);
            var text = Encoding.UTF8.GetString(bytes);
            Assert.DoesNotContain("生成时间", text, StringComparison.Ordinal);
            Assert.DoesNotContain("\r\n", text, StringComparison.Ordinal);
            Assert.Contains("\n", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Check_PassesOnCleanOutput_AndFailsOnTamperedDeletedOrOrphanFiles()
    {
        using var fixture = CodeGenFixture.Create();
        Assert.Equal(0, fixture.RunGenerate().ExitCode);
        Assert.Equal(0, fixture.RunCheck().ExitCode);

        // 篡改内容
        var acceptFile = Path.Combine(fixture.OutputDirectory, "SampleStatement.Accept.generated.cs");
        var original = File.ReadAllText(acceptFile);
        File.WriteAllText(acceptFile, original + "// tampered\n");
        var tampered = fixture.RunCheck();
        Assert.NotEqual(0, tampered.ExitCode);
        Assert.Contains("SampleStatement.Accept.generated.cs", tampered.Output, StringComparison.Ordinal);
        Assert.Equal(0, fixture.RunGenerate().ExitCode);
        Assert.Equal(0, fixture.RunCheck().ExitCode);

        // 缺失文件
        File.Delete(acceptFile);
        var missing = fixture.RunCheck();
        Assert.NotEqual(0, missing.ExitCode);
        Assert.Contains("SampleStatement.Accept.generated.cs", missing.Output, StringComparison.Ordinal);
        Assert.Equal(0, fixture.RunGenerate().ExitCode);
        Assert.Equal(0, fixture.RunCheck().ExitCode);

        // 多余孤儿文件
        var orphan = Path.Combine(fixture.OutputDirectory, "GhostNode.Accept.generated.cs");
        File.WriteAllText(orphan, "// orphan\n");
        var withOrphan = fixture.RunCheck();
        Assert.NotEqual(0, withOrphan.ExitCode);
        Assert.Contains("GhostNode.Accept.generated.cs", withOrphan.Output, StringComparison.Ordinal);

        // 正常重跑自动清理孤儿并恢复通过
        Assert.Equal(0, fixture.RunGenerate().ExitCode);
        Assert.False(File.Exists(orphan));
        Assert.Equal(0, fixture.RunCheck().ExitCode);
    }

    [Fact]
    public void Check_DoesNotWriteToDisk()
    {
        using var fixture = CodeGenFixture.Create();
        Assert.Equal(0, fixture.RunGenerate().ExitCode);
        var acceptFile = Path.Combine(fixture.OutputDirectory, "SampleExpression.Accept.generated.cs");
        File.Delete(acceptFile);

        var check = fixture.RunCheck();
        Assert.NotEqual(0, check.ExitCode);
        Assert.False(File.Exists(acceptFile));
    }

    [Fact]
    public void MissingConfig_ReturnsNonZero_WithoutSilentFallback()
    {
        using var fixture = CodeGenFixture.Create();
        var missingConfig = Path.Combine(fixture.Root, "does-not-exist.json");

        var result = fixture.RunWithArgs("--config", missingConfig);
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("does-not-exist.json", result.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(fixture.OutputDirectory));

        var check = fixture.RunWithArgs("--check", "--config", missingConfig);
        Assert.NotEqual(0, check.ExitCode);
        Assert.False(Directory.Exists(fixture.OutputDirectory));
    }

    [Fact]
    public void CheckAndPreview_AreMutuallyExclusive()
    {
        using var fixture = CodeGenFixture.Create();
        var result = fixture.RunWithArgs("--check", "--preview", "--config", fixture.ConfigPath);
        Assert.NotEqual(0, result.ExitCode);
        Assert.False(Directory.Exists(fixture.OutputDirectory));
    }

    private sealed class CodeGenFixture : IDisposable
    {
        private CodeGenFixture(string root, string dllPath)
        {
            Root = root;
            DllPath = dllPath;
            ConfigPath = Path.Combine(root, "codegen", "visitor-codegen.json");
            OutputDirectory = Path.Combine(root, "codegen", "Generated");
        }

        public string Root { get; }

        public string DllPath { get; }

        public string ConfigPath { get; }

        public string OutputDirectory { get; }

        public static CodeGenFixture Create()
        {
            var repoRoot = FindRepositoryRoot();
            var configuration = ResolveConfiguration();
            var dllPath = Path.Combine(
                repoRoot, "Old8Lang.CodeGen", "bin", configuration, "net10.0", "Old8Lang.CodeGen.dll");
            Assert.True(
                File.Exists(dllPath),
                $"找不到 CodeGen 构建产物：{dllPath}。请先构建 Old8Lang.slnx（dotnet build Old8Lang.slnx -c {configuration}）。");

            var root = Path.Combine(Path.GetTempPath(), "o8-codegen-drift-" + Guid.NewGuid().ToString("N"));
            var fixture = new CodeGenFixture(root, dllPath);
            fixture.CreateSourceFiles();
            return fixture;
        }

        public (int ExitCode, string Output) RunGenerate() => RunWithArgs("--config", ConfigPath);

        public (int ExitCode, string Output) RunCheck() => RunWithArgs("--check", "--config", ConfigPath);

        public (int ExitCode, string Output) RunWithArgs(params string[] arguments)
        {
            var startInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = Root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(DllPath);
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动 dotnet 子进程。");
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120_000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("CodeGen 子进程超时。");
            }

            var output = stdoutTask.GetAwaiter().GetResult() + stderrTask.GetAwaiter().GetResult();
            return (process.ExitCode, output);
        }

        public IReadOnlyList<string> GeneratedFiles() =>
            Directory.Exists(OutputDirectory)
                ? [.. Directory.GetFiles(OutputDirectory, "*.generated.cs").OrderBy(path => path, StringComparer.Ordinal)]
                : [];

        public IReadOnlyDictionary<string, string> SnapshotHashes()
        {
            var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var path in GeneratedFiles())
            {
                var bytes = File.ReadAllBytes(path);
                result[Path.GetFileName(path)] = Convert.ToHexString(SHA256.HashData(bytes));
            }
            return result;
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }

        private void CreateSourceFiles()
        {
            var astRoot = Path.Combine(Root, "codegen", "Ast");
            var statementDir = Path.Combine(astRoot, "Statement");
            var expressionDir = Path.Combine(astRoot, "Expression");
            Directory.CreateDirectory(statementDir);
            Directory.CreateDirectory(expressionDir);
            File.WriteAllText(
                Path.Combine(statementDir, "SampleStatement.cs"),
                "namespace Old8Lang.AST.Statement;\npublic class SampleStatement : OldStatement { }\n");
            File.WriteAllText(
                Path.Combine(expressionDir, "SampleExpression.cs"),
                "namespace Old8Lang.AST.Expression;\npublic class SampleExpression : LangExpression { }\n");
            File.WriteAllText(
                ConfigPath,
                """
                {
                  "scanDirectory": "Ast",
                  "outputDirectory": "Generated",
                  "excludePatterns": [],
                  "excludeClasses": []
                }
                """);
        }

        private static string ResolveConfiguration()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (dir.Name is "Debug" or "Release" && dir.Parent?.Name == "bin")
                {
                    return dir.Name;
                }
            }
#if DEBUG
            return "Debug";
#else
            return "Release";
#endif
        }

        private static string FindRepositoryRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Old8Lang.slnx")))
                {
                    return dir.FullName;
                }
            }

            throw new DirectoryNotFoundException("找不到 Old8Lang.slnx。");
        }
    }
}
