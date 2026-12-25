using System.Text;
using Old8Lang.Hosting;
using Old8Lang.Runtime.Dsl;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.Dsl;

/// <summary>
/// Sonqelra 适配插件的环境专项契约：按包依赖装配、三模式执行、导出与诊断映射。
/// </summary>
/// <remarks>
/// 需要本机存在已构建的相邻 Sonqelra 仓库（默认 <c>../Sonqelra</c>，可用 SONQELRA_HOME 覆盖）。
/// 适配插件不引用 Sonqelra 源码；测试把适配插件与 Sonqelra DLL 组装成包目录，
/// 由宿主包目录探针在运行时解析依赖，覆盖真实分发形态。
/// </remarks>
[Trait("Category", "EnvironmentRequired")]
public class SonqelraDslIntegrationTests
{
    private const string PackageId = "Old8Lang.SonqelraDsl";
    private const string PackageVersion = "0.1.0";
    private const string EntryType = "Old8Lang.SonqelraDsl.SonqelraDslPluginFactory";

    private const string Program =
        "import Sonqelra\n" +
        "piece <- dsl se \"\"\"\n" +
        "score \"Demo\" {\n" +
        "    tempo 120\n" +
        "    track \"Piano\" {\n" +
        "        instrument \"Piano\"\n" +
        "        play note(C4, 1) + note(E4, 1)\n" +
        "    }\n" +
        "    export midi \"demo.mid\"\n" +
        "}\n" +
        "\"\"\"\n" +
        "PrintLine(Sonqelra.Summary(piece))\n" +
        "PrintLine(Sonqelra.ExportCount(piece).ToStr())\n" +
        "PrintLine(Sonqelra.Export(piece).ToStr())\n" +
        "PrintLine(Sonqelra.ExportTo(piece, \"exports\").ToStr())\n";

    private const string CompileProgram =
        "import Sonqelra\n" +
        "piece <- dsl se \"\"\"\n" +
        "score \"Demo\" {\n" +
        "    tempo 120\n" +
        "    track \"Piano\" {\n" +
        "        instrument \"Piano\"\n" +
        "        play note(C4, 1) + note(E4, 1)\n" +
        "    }\n" +
        "    export midi \"demo.mid\"\n" +
        "}\n" +
        "\"\"\"\n" +
        "PrintLine(Sonqelra.Summary(piece))\n" +
        "PrintLine(Sonqelra.Export(piece).ToStr())\n";

    private const string ErrorProgram =
        "piece <- dsl se \"\"\"\n" +
        "score \"Demo\" {\n" +
        "    tempo 120\n" +
        "    boom\n" +
        "}\n" +
        "\"\"\"\n";

    private const string ImportErrorProgram =
        "piece <- dsl se \"\"\"\n" +
        "import sonqelra \"parts/broken.sonqelra\"\n" +
        "score \"Combined\" {\n" +
        "    track \"P\" {\n" +
        "        instrument \"Piano\"\n" +
        "        play note(C4, 1)\n" +
        "    }\n" +
        "}\n" +
        "\"\"\"\n";

    private const string BrokenPart = "score \"Broken\" {\n    boom\n}\n";

    private const string ImportParts =
        "score \"Part\" {\n" +
        "    melody motif {\n" +
        "        C4:1/4\n" +
        "        D4:1/4\n" +
        "    }\n" +
        "    track \"Melody\" {\n" +
        "        instrument \"Piano\"\n" +
        "        play motif\n" +
        "    }\n" +
        "}\n";

    private const string ImportProgram =
        "import Sonqelra\n" +
        "piece <- dsl se \"\"\"\n" +
        "import sonqelra \"parts/part.sonqelra\"\n" +
        "score \"Combined\" {\n" +
        "    track \"Piano\" {\n" +
        "        instrument \"Piano\"\n" +
        "        play module(\"part\").\"Part\".track.\"Melody\"\n" +
        "    }\n" +
        "    export midi \"combined.mid\"\n" +
        "}\n" +
        "\"\"\"\n" +
        "PrintLine(Sonqelra.Summary(piece))\n" +
        "PrintLine(Sonqelra.Export(piece).ToStr())\n";

    private static readonly string ExpectedProgramOutput = Normalize(
        "score \"Demo\": tracks=1\n" +
        "export midi \"demo.mid\"\n" +
        "1\n" +
        "1\n" +
        "1\n");

    private static readonly string ExpectedCompileOutput = Normalize(
        "score \"Demo\": tracks=1\n" +
        "export midi \"demo.mid\"\n" +
        "1\n");

    [Fact]
    public async Task Cli_ThreeModes_ProduceSameSummaryAndDefaultExportDirectory()
    {
        using var temp = CreateProject(Program);
        var workingDirectory = temp.Combine("work");
        Directory.CreateDirectory(workingDirectory);
        Directory.CreateDirectory(Path.Combine(workingDirectory, "exports"));

        foreach (var mode in new[] { "-f", "-il", "-vm" })
        {
            File.Delete(temp.Combine("demo.mid"));
            File.Delete(Path.Combine(workingDirectory, "exports", "demo.mid"));

            var result = await ProcessRunner.RunAsync(
                "dotnet",
                [BuildArtifactLocator.AppAssemblyPath, mode, "../main.old8"],
                workingDirectory,
                timeout: TimeSpan.FromMinutes(3));

            Assert.False(result.TimedOut, $"{mode} 超时");
            Assert.Equal(0, result.ExitCode);
            Assert.Contains(ExpectedProgramOutput, Normalize(result.StandardOutput));

            // 默认导出基于包含原文块的源文件目录，而不是进程工作目录。
            Assert.True(File.Exists(temp.Combine("demo.mid")), $"{mode} 默认导出未落到源文件目录");
            Assert.False(File.Exists(Path.Combine(workingDirectory, "demo.mid")), $"{mode} 默认导出误落到工作目录");
            Assert.True(File.Exists(Path.Combine(workingDirectory, "exports", "demo.mid")),
                $"{mode} 显式导出目录未生效");
            Assert.Equal("MThd", ReadMidiHeader(temp.Combine("demo.mid")));
        }
    }

    [Fact]
    public async Task Cli_CompileBytecode_ThenExecuteInNewProcess_ResolvesPackagedDependencies()
    {
        using var temp = CreateProject(CompileProgram);

        var compile = await ProcessRunner.RunAsync(
            "dotnet",
            [BuildArtifactLocator.AppAssemblyPath, "-compile", "main.old8", "main.o8c"],
            temp.Path,
            timeout: TimeSpan.FromMinutes(3));
        Assert.False(compile.TimedOut);
        Assert.Equal(0, compile.ExitCode);
        Assert.Contains("编译成功", Normalize(compile.StandardOutput));

        File.Delete(temp.Combine("demo.mid"));
        var execute = await ProcessRunner.RunAsync(
            "dotnet",
            [BuildArtifactLocator.AppAssemblyPath, "-execute", "main.o8c"],
            temp.Path,
            timeout: TimeSpan.FromMinutes(3));

        Assert.False(execute.TimedOut);
        Assert.Equal(0, execute.ExitCode);
        Assert.Contains(ExpectedCompileOutput, Normalize(execute.StandardOutput));
        Assert.True(File.Exists(temp.Combine("demo.mid")), "字节码重载后未执行导出");
    }

    [Fact]
    public async Task Cli_BuildDllArtifact_RunsWithPackagedSonqelraDependencies()
    {
        using var temp = CreateProject(CompileProgram);

        var build = await ProcessRunner.RunAsync(
            "dotnet",
            [BuildArtifactLocator.AppAssemblyPath, "build-dll", "main.old8", "-o", "dist/main.dll"],
            temp.Path,
            timeout: TimeSpan.FromMinutes(3));
        Assert.False(build.TimedOut);
        Assert.Equal(0, build.ExitCode);
        Assert.Contains("CLI DLL 编译成功", Normalize(build.StandardOutput));

        File.Move(temp.Combine("o8package.json"), temp.Combine("o8package.json.bak"));
        File.Delete(temp.Combine("demo.mid"));
        var run = await ProcessRunner.RunAsync(
            "dotnet",
            ["dist/main.dll"],
            temp.Path,
            timeout: TimeSpan.FromMinutes(3));

        Assert.False(run.TimedOut);
        Assert.Equal(0, run.ExitCode);
        Assert.Contains(ExpectedCompileOutput, Normalize(run.StandardOutput));
        Assert.True(File.Exists(temp.Combine("demo.mid")), "产物未按嵌入依赖执行导出");
    }

    [Fact]
    public async Task Cli_RelativeImport_ResolvesAgainstSourceFileDirectory()
    {
        using var temp = CreateProject(ImportProgram);
        temp.WriteFile("parts/part.sonqelra", ImportParts);
        var workingDirectory = temp.Combine("work");
        Directory.CreateDirectory(workingDirectory);

        foreach (var mode in new[] { "-f", "-il", "-vm" })
        {
            File.Delete(temp.Combine("combined.mid"));

            var result = await ProcessRunner.RunAsync(
                "dotnet",
                [BuildArtifactLocator.AppAssemblyPath, mode, "../main.old8"],
                workingDirectory,
                timeout: TimeSpan.FromMinutes(3));

            Assert.False(result.TimedOut, $"{mode} 超时");
            Assert.Equal(0, result.ExitCode);
            Assert.Contains(Normalize("score \"Combined\": tracks=1\nexport midi \"combined.mid\"\n1\n"),
                Normalize(result.StandardOutput));
            Assert.True(File.Exists(temp.Combine("combined.mid")), $"{mode} 未按源文件目录导出");
        }
    }

    [Fact]
    public void Interpreter_MapsSonqelraDiagnosticsToHostSourcePosition()
    {
        using var temp = CreateProject(ErrorProgram);

        var factory = DslPluginLoader.Load(
            [temp.Combine("packages")],
            PackageId,
            PackageVersion,
            "Old8Lang.SonqelraDsl.dll",
            EntryType);
        var host = new Old8HostBuilder().RegisterDsl(factory).Build();
        var interpreter = host.CreateInterpreter();
        var fileName = temp.Combine("main.old8");

        var ast = interpreter.Build(File.ReadAllText(fileName), fileName);
        var error = Assert.Throws<DslError>(() => ast.Run(interpreter.Manager));

        Assert.Equal("SONQELRA_DSL_ERROR", error.ErrorCode);
        // 正文第 3 行、第 5 列（Sonqelra 1 起始）映射为源文件第 4 行、0 起始第 4 列。
        Assert.Equal(4, error.Diagnostic.Position.Line);
        Assert.Equal(4, error.Diagnostic.Position.Column);
        Assert.Contains("Unexpected statement 'boom'", error.Diagnostic.Message);
    }

    [Fact]
    public void Analyze_ReportsErrorsWithoutWritingFiles()
    {
        using var temp = CreateProject(ErrorProgram);
        temp.WriteFile("parts/broken.sonqelra", BrokenPart);
        var service = Assert.IsType<IDslLanguageService>(DslPluginLoader.Load(
            [temp.Combine("packages")], PackageId, PackageVersion, "Old8Lang.SonqelraDsl.dll", EntryType), exactMatch: false);
        var before = Directory.GetFileSystemEntries(temp.Path, "*", SearchOption.AllDirectories).Order();

        IReadOnlyList<DslTextDiagnostic> Analyze(string program)
        {
            var body = program.Split("\"\"\"\n")[1];
            return service.Analyze(
                new DslTextDocument("se", body, temp.Combine("main.old8"), temp.Path), CancellationToken.None);
        }

        Assert.Empty(Analyze(Program));
        var problem = Assert.Single(Analyze(ErrorProgram));
        Assert.Equal(("SONQELRA_DSL_ERROR", new DslTextPosition(3, 4)), (problem.Code, problem.Start));
        Assert.Contains("Unexpected statement 'boom'", problem.Message);
        Assert.StartsWith("broken.sonqelra(2,5): ", Assert.Single(Analyze(ImportErrorProgram)).Message);
        Assert.Equal(before, Directory.GetFileSystemEntries(temp.Path, "*", SearchOption.AllDirectories).Order());
    }

    [Fact]
    public void Interpreter_MapsImportedFileDiagnosticsToRelatedPosition()
    {
        using var temp = CreateProject(ImportErrorProgram);
        temp.WriteFile("parts/broken.sonqelra", BrokenPart);

        var factory = DslPluginLoader.Load(
            [temp.Combine("packages")],
            PackageId,
            PackageVersion,
            "Old8Lang.SonqelraDsl.dll",
            EntryType);
        var host = new Old8HostBuilder().RegisterDsl(factory).Build();
        var interpreter = host.CreateInterpreter();
        var fileName = temp.Combine("main.old8");

        var ast = interpreter.Build(File.ReadAllText(fileName), fileName);
        var error = Assert.Throws<DslError>(() => ast.Run(interpreter.Manager));

        Assert.Equal("SONQELRA_DSL_ERROR", error.ErrorCode);
        Assert.NotNull(error.Diagnostic.RelatedPosition);
        var related = error.Diagnostic.RelatedPosition.Value;
        Assert.EndsWith(Path.Combine("parts", "broken.sonqelra"), related.FileName);
        Assert.Equal(2, related.Line);
        Assert.Equal(4, related.Column);
    }

    private static TemporaryDirectory CreateProject(string program)
    {
        var temp = new TemporaryDirectory("o8-dsl-sonqelra");
        var packageDirectory = temp.Combine("packages", $"{PackageId}@{PackageVersion}");
        Directory.CreateDirectory(packageDirectory);

        File.Copy(
            Path.Combine(AppContext.BaseDirectory, "Old8Lang.SonqelraDsl.dll"),
            Path.Combine(packageDirectory, "Old8Lang.SonqelraDsl.dll"));

        var sonqelraOutput = ResolveSonqelraOutput();
        foreach (var dll in new[]
                 {
                     "Sonqelra.Lang.dll",
                     "Sonqelra.Core.dll",
                     "Sonqelra.Backends.dll",
                     "Sonqelra.Tablature.dll"
                 })
        {
            File.Copy(Path.Combine(sonqelraOutput, dll), Path.Combine(packageDirectory, dll));
        }

        temp.WriteFile("o8package.json",
            "{\n" +
            "  \"name\": \"sonqelradsl\",\n" +
            "  \"old8lang\": {\n" +
            "    \"plugins\": [\n" +
            "      {\n" +
            $"        \"packageId\": \"{PackageId}\",\n" +
            "        \"entryAssembly\": \"Old8Lang.SonqelraDsl.dll\",\n" +
            $"        \"entryType\": \"{EntryType}\"\n" +
            "      }\n" +
            "    ]\n" +
            "  },\n" +
            "  \"References\": [\n" +
            $"    {{ \"PackageId\": \"{PackageId}\", \"Version\": \"{PackageVersion}\" }}\n" +
            "  ]\n" +
            "}\n");
        temp.WriteFile("main.old8", program);
        return temp;
    }

    private static string ResolveSonqelraOutput()
    {
        var root = Environment.GetEnvironmentVariable("SONQELRA_HOME");
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Sonqelra"));
        }

        foreach (var configuration in new[] { "Release", "Debug" })
        {
            var output = Path.Combine(root, "Sonqelra.Lang", "bin", configuration, "net10.0");
            if (File.Exists(Path.Combine(output, "Sonqelra.Lang.dll")))
            {
                return output;
            }
        }

        throw new InvalidOperationException(
            $"未找到 Sonqelra 构建输出（根目录：{root}）。请先构建相邻 Sonqelra 仓库，" +
            "或通过 SONQELRA_HOME 指定其根目录。");
    }

    private static string ReadMidiHeader(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length >= 4, "MIDI 文件过短");
        return Encoding.ASCII.GetString(bytes, 0, 4);
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n");
}
