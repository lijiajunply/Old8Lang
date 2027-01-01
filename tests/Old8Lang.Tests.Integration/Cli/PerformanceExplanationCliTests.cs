using Old8Lang.App.Commands;
using Old8Lang.Semantic;

namespace Old8Lang.Tests.Integration.Cli;

public class PerformanceExplanationCliTests : IDisposable
{
    private readonly string _directory;

    public PerformanceExplanationCliTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "old8-perf-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException)
        {
            // 清理失败不影响断言结果
        }
    }

    private static (int ExitCode, string Output) Run(params string[] args)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var exitCode = new CheckCommand().Execute(args);
            return (exitCode, writer.ToString().Replace("\r\n", "\n"));
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private string Write(string relativePath, string content)
    {
        var path = Path.Combine(_directory, relativePath);
        var parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllText(path, content.ReplaceLineEndings("\n"));
        return path;
    }

    private static string DisplayPath(string file) => new Uri(TypeCheckConfig.ToFileUri(file)).LocalPath;

    private static bool IsPerformanceOutputLine(string line, ref bool previousWasHint)
    {
        if (line.StartsWith("[performance] ", StringComparison.Ordinal))
        {
            previousWasHint = false;
            return true;
        }

        if (previousWasHint && line.StartsWith("  ", StringComparison.Ordinal))
        {
            previousWasHint = false;
            return true;
        }

        var isHint = line.Contains(") [il ", StringComparison.Ordinal) ||
                     line.Contains(") [vm ", StringComparison.Ordinal);
        previousWasHint = isHint;
        return isHint;
    }

    private static string StripPerformanceLines(string output)
    {
        var kept = new List<string>();
        var previousWasHint = false;
        foreach (var line in output.Split('\n'))
        {
            if (!IsPerformanceOutputLine(line, ref previousWasHint))
                kept.Add(line);
        }

        return string.Join("\n", kept);
    }

    [Fact]
    public void ExplainPerformance_RejectsMissingUnsupportedDuplicateAndValuedOptions_WithoutExport()
    {
        var file = Write("sample.old8", "func add(a:int, b:int):int { return a + b }\n");
        var exportPath = Path.Combine(_directory, "contracts.json");
        (string[] Args, string Expected)[] cases =
        [
            ([file, "--explain-performance"], "缺少显式目标"),
            ([file, "--target", "f", "--explain-performance"], "--target f 不提供性能提示"),
            ([file, "--target", "unknown", "--explain-performance"], "--target 取值无效"),
            ([file, "--target", "il", "--explain-performance", "--explain-performance"], "重复指定"),
            ([file, "--target", "il", "--explain-performance=on"], "不接受取值"),
            ([file, "--target", "il", "--target", "vm", "--explain-performance"], "--target 重复指定"),
            ([file, "--target", "--explain-performance"], "--target 缺少取值"),
            ([file, "--target", "f", "--explain-performance", "--emit-contracts", exportPath], "--target f 不提供性能提示")
        ];

        foreach (var (args, expected) in cases)
        {
            var (exitCode, output) = Run(args);
            Assert.True(exitCode == 1, $"{string.Join(' ', args)} => {exitCode}\n{output}");
            Assert.Contains(expected, output, StringComparison.Ordinal);
            Assert.Contains("使用: Old8Lang.App check", output, StringComparison.Ordinal);
            Assert.DoesNotContain("[type-check]", output, StringComparison.Ordinal);
            Assert.DoesNotContain("[performance] ", output, StringComparison.Ordinal);
            Assert.False(File.Exists(exportPath));
        }

        Assert.Equal("func add(a:int, b:int):int { return a + b }\n", File.ReadAllText(file));
    }

    [Theory]
    [InlineData("dynamic")]
    [InlineData("checked")]
    [InlineData("strict")]
    public void ExplainPerformance_PreservesBaselineOutputExitAndContractExport_ForValidSource(string level)
    {
        var file = Write("valid.old8", """
            PrintLine("SHOULD_NOT_PRINT")
            func floorAt(x:int, lower:int):int
                requires { lower >= 0 }
                ensures { result >= lower }
            {
                if x < lower { return lower }
                return x
            }
            class Item {
                public func describe():string { return "item" }
            }
            func use(item) { return item.describe() }
            """);
        var baselineExport = Path.Combine(_directory, $"baseline-{level}.json");
        var explainExport = Path.Combine(_directory, $"explain-{level}.json");

        var baseline = Run(file, "--target", "il", "--type-check", level, "--emit-contracts", baselineExport);
        var explained = Run(file, "--target", "il", "--type-check", level, "--emit-contracts", explainExport,
            "--explain-performance");

        Assert.Equal(0, baseline.ExitCode);
        Assert.Equal(baseline.ExitCode, explained.ExitCode);
        Assert.Equal(baseline.Output, StripPerformanceLines(explained.Output));
        Assert.NotEqual(baseline.Output, explained.Output);
        Assert.Contains("[performance] target=il coverage=complete rules=applied", explained.Output, StringComparison.Ordinal);
        Assert.Contains(") [il IL01] ", explained.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("SHOULD_NOT_PRINT", explained.Output, StringComparison.Ordinal);
        Assert.Equal(File.ReadAllBytes(baselineExport), File.ReadAllBytes(explainExport));
    }

    [Theory]
    [InlineData("dynamic", true)]
    [InlineData("checked", true)]
    [InlineData("strict", false)]
    public void ExplainPerformance_SemanticErrorPreservesDiagnosticsExitAndExportRules(string level, bool exportSucceeds)
    {
        var file = Write("bad.old8", "func bad():int { return \"text\" }\n");
        var baselineExport = Path.Combine(_directory, $"baseline-bad-{level}.json");
        var explainExport = Path.Combine(_directory, $"explain-bad-{level}.json");
        File.WriteAllText(baselineExport, "old\n");
        File.WriteAllText(explainExport, "old\n");

        var baseline = Run(file, "--target", "il", "--type-check", level, "--emit-contracts", baselineExport);
        var explained = Run(file, "--target", "il", "--type-check", level, "--emit-contracts", explainExport,
            "--explain-performance");

        Assert.Equal(level == "strict" ? 1 : 0, baseline.ExitCode);
        Assert.Equal(baseline.ExitCode, explained.ExitCode);
        Assert.Equal(baseline.Output, StripPerformanceLines(explained.Output));
        Assert.NotEqual(baseline.Output, explained.Output);
        if (exportSucceeds)
        {
            Assert.Equal(File.ReadAllBytes(baselineExport), File.ReadAllBytes(explainExport));
            Assert.NotEqual("old\n", File.ReadAllText(explainExport));
            Assert.Contains("[performance] target=il coverage=complete", explained.Output, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal("old\n", File.ReadAllText(baselineExport));
            Assert.Equal("old\n", File.ReadAllText(explainExport));
            Assert.Contains("[performance] target=il coverage=not-analyzed rules=none", explained.Output, StringComparison.Ordinal);
            Assert.Contains("源码存在错误", explained.Output, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("dynamic")]
    [InlineData("checked")]
    [InlineData("strict")]
    public void ExplainPerformance_ParseErrorPreservesDiagnosticsExitAndExistingContractFile(string level)
    {
        var file = Write("broken.old8", "func broken(a:int {\n    return a\n}\n");
        var baselineExport = Path.Combine(_directory, $"baseline-broken-{level}.json");
        var explainExport = Path.Combine(_directory, $"explain-broken-{level}.json");
        File.WriteAllText(baselineExport, "keep\n");
        File.WriteAllText(explainExport, "keep\n");

        var baseline = Run(file, "--target", "il", "--type-check", level, "--emit-contracts", baselineExport);
        var explained = Run(file, "--target", "il", "--type-check", level, "--emit-contracts", explainExport,
            "--explain-performance");

        Assert.NotEqual(0, baseline.ExitCode);
        Assert.Equal(baseline.ExitCode, explained.ExitCode);
        Assert.Equal(baseline.Output, StripPerformanceLines(explained.Output));
        Assert.Contains("[performance] target=il coverage=not-analyzed rules=none", explained.Output, StringComparison.Ordinal);
        Assert.Contains("源码解析失败", explained.Output, StringComparison.Ordinal);
        Assert.Equal("keep\n", File.ReadAllText(baselineExport));
        Assert.Equal("keep\n", File.ReadAllText(explainExport));
    }

    [Fact]
    public void ExplainPerformance_IlOutputSnapshot_PlacesHintsAfterDiagnosticsAndSeparatesCompleteZero()
    {
        var file = Write("orders.old8", """
            PrintLine("SHOULD_NOT_PRINT")
            class Item {
                public name:string
                public func describe():string { return this.name }
            }
            func run(known:Item, unknown):string {
                a <- known.describe()
                b <- unknown.describe()
                return a
            }
            """);
        var display = DisplayPath(file);

        var (exitCode, output) = Run(file, "--target", "il", "--type-check", "checked", "--explain-performance");

        Assert.Equal(0, exitCode);
        Assert.Equal(
            $"""
            [type-check] level=checked; source=CliOverride: 命令行 --type-check checked
            {display}(8:16) [il IL01] 无法静态确定接收者 'unknown'的类型，无法判断成员 'describe' 的 IL 性能提示
              查看该值的声明或入口；仅在类型确实固定为单一类型时补充显式类型注解后复查
            [performance] target=il coverage=complete rules=applied path={display} detail=已分析

            """.ReplaceLineEndings("\n"),
            output);
        Assert.DoesNotContain("SHOULD_NOT_PRINT", output, StringComparison.Ordinal);
        Assert.DoesNotContain("[il IL01]", output.Split('\n')[0], StringComparison.Ordinal);

        var cleanFile = Write("clean.old8", "func add(a:int, b:int):int { return a + b }\n");
        var cleanDisplay = DisplayPath(cleanFile);
        var clean = Run(cleanFile, "--target", "il", "--type-check", "checked", "--explain-performance");
        Assert.Equal(0, clean.ExitCode);
        Assert.Equal(
            $"""
            [type-check] level=checked; source=CliOverride: 命令行 --type-check checked
            [performance] target=il coverage=complete rules=applied path={cleanDisplay} detail=已分析

            """.ReplaceLineEndings("\n"),
            clean.Output);
        Assert.DoesNotContain("] [il ", clean.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void ExplainPerformance_VmOutputSnapshot_ReportsAsyncAndGeneratorWithoutClaimingPromotion()
    {
        var file = Write("jobs.old8", """
            async func fetch():int { return 1 }
            func numbers():int {
                yield 1
            }
            async func stream():int {
                yield 1
            }
            func normal(x:int):int { return x + 1 }
            """);
        var display = DisplayPath(file);

        var (exitCode, output) = Run(file, "--target", "vm", "--type-check", "checked", "--explain-performance");

        Assert.Equal(0, exitCode);
        Assert.Equal(
            $"""
            [type-check] level=checked; source=CliOverride: 命令行 --type-check checked
            {display}(1:0) [vm VM01] 当前 VM 不编译此异步函数
              异步行为仍然有效，无需改写代码。
            {display}(2:0) [vm VM02] 当前 VM 不编译此生成器
              生成器行为仍然有效，无需改写代码。
            {display}(5:0) [vm VM02] 当前 VM 不编译此异步生成器：异步函数（VM01）与生成器（VM02）结构均被排除
              异步与生成器行为仍然有效，无需改写代码。
            [performance] target=vm coverage=complete rules=applied path={display} detail=已分析

            """.ReplaceLineEndings("\n"),
            output);
        Assert.DoesNotContain("[vm ", output.Split('\n')[0], StringComparison.Ordinal);
        Assert.DoesNotContain("已晋级", output, StringComparison.Ordinal);
        Assert.DoesNotContain("已编译", output, StringComparison.Ordinal);
        Assert.DoesNotContain("必然", output, StringComparison.Ordinal);

        var strict = Run(file, "--target", "vm", "--type-check", "strict", "--explain-performance");
        Assert.Equal(0, strict.ExitCode);
        Assert.Contains("[vm VM01] 当前 VM 不编译此异步函数", strict.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("error ", strict.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void ExplainPerformance_DirectoryReverseOrderAndDuplicateInputs_AreStable()
    {
        var source = """
            class Item {
                public func describe():string { return "item" }
            }
            func use(item) { return item.describe() }
            """.ReplaceLineEndings("\r\n");
        var first = Write(Path.Combine("中文目录", "客户.old8"), source);
        var second = Write(Path.Combine("中文目录", "订单.old8"), source);
        var directory = Path.Combine(_directory, "中文目录");

        var byDirectory = Run(directory, "--target", "il", "--type-check", "checked", "--explain-performance");
        var reversed = Run(second, first, "--target", "il", "--type-check", "checked", "--explain-performance");
        var duplicated = Run(first, second, first, "--target", "il", "--type-check", "checked", "--explain-performance");

        Assert.Equal(0, byDirectory.ExitCode);
        Assert.Equal(byDirectory.ExitCode, reversed.ExitCode);
        Assert.Equal(byDirectory.Output, reversed.Output);
        Assert.Equal(byDirectory.Output, duplicated.Output);
        Assert.Equal(2, byDirectory.Output.Split("[il IL01]").Length - 1);
        Assert.Contains($"{DisplayPath(Path.Combine(directory, "客户.old8"))}(4:28) [il IL01]", byDirectory.Output, StringComparison.Ordinal);
        Assert.Contains($"{DisplayPath(Path.Combine(directory, "订单.old8"))}(4:28) [il IL01]", byDirectory.Output, StringComparison.Ordinal);
        var order = byDirectory.Output.Split('\n')
            .Where(line => line.StartsWith(DisplayPath(directory), StringComparison.Ordinal))
            .Select(line => line[..line.IndexOf('(')])
            .Distinct(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(
            new[] { DisplayPath(Path.Combine(directory, "客户.old8")), DisplayPath(Path.Combine(directory, "订单.old8")) }
                .OrderBy(path => path.Replace('\\', '/'), StringComparer.Ordinal),
            order);
    }

    [Fact]
    public void ExplainPerformance_DirectoryWithBrokenFile_SkipsBrokenAndContinuesOthers()
    {
        var broken = Write("mixed/01-broken.old8", "func broken(a:int {\n    return a\n}\n");
        var valid = Write("mixed/02-valid.old8", """
            func use(item) { return item.describe() }
            """);
        var directory = Path.Combine(_directory, "mixed");

        var (exitCode, output) = Run(directory, "--target", "il", "--type-check", "checked", "--explain-performance");

        Assert.Equal(1, exitCode);
        Assert.Contains("detail=源码解析失败，仅保留原有诊断", output, StringComparison.Ordinal);
        Assert.Contains($"[performance] target=il coverage=not-analyzed rules=none path={DisplayPath(broken)}", output, StringComparison.Ordinal);
        Assert.Contains($"{DisplayPath(valid)}(1:28) [il IL01] ", output, StringComparison.Ordinal);
        Assert.Contains($"[performance] target=il coverage=complete rules=applied path={DisplayPath(valid)}", output, StringComparison.Ordinal);
        var brokenIndex = output.IndexOf(broken, StringComparison.Ordinal);
        var validIndex = output.IndexOf(valid, StringComparison.Ordinal);
        Assert.True(brokenIndex >= 0 && validIndex > brokenIndex, "目录应按稳定路径顺序检查，破损文件后继续检查后续文件");
    }

    [Fact]
    public void ExplainPerformance_ExternalModule_DegradesCoverageButKeepsLocalHint()
    {
        var file = Write("external.old8", """
            import { thing } from "DoesNotExistModule"
            func use(item) { return item.describe() }
            """);

        var (exitCode, output) = Run(file, "--target", "il", "--type-check", "checked", "--explain-performance");

        Assert.Equal(0, exitCode);
        Assert.Contains(") [il U01] 存在未分析的外部模块：DoesNotExistModule", output, StringComparison.Ordinal);
        Assert.Contains(") [il IL01] ", output, StringComparison.Ordinal);
        Assert.Contains("[performance] target=il coverage=limited rules=applied", output, StringComparison.Ordinal);
        Assert.Contains("存在未分析的外部模块", output, StringComparison.Ordinal);
        Assert.DoesNotContain("coverage=complete", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ExplainPerformance_Vm_PreludeHelpers_DoNotLeakFalseVm01()
    {
        (string Name, string Source)[] cases =
        [
            ("capture.old8", "func run(action) { return CaptureAsync(action) }\n"),
            ("result.old8", "func make(x:int):Result<int, string> { return Result<int, string>.Ok(x) }\n")
        ];

        foreach (var (name, source) in cases)
        {
            var file = Write(name, source);
            var (exitCode, output) = Run(file, "--target", "vm", "--type-check", "checked", "--explain-performance");
            Assert.True(exitCode == 0, $"exit={exitCode}\n{output}");
            Assert.DoesNotContain("[vm VM01]", output, StringComparison.Ordinal);
            Assert.DoesNotContain("[vm VM02]", output, StringComparison.Ordinal);
            Assert.DoesNotContain("CaptureAsync", output, StringComparison.Ordinal);
            Assert.DoesNotContain("(130:", output, StringComparison.Ordinal);
            Assert.Contains($"[performance] target=vm coverage=complete rules=applied path={DisplayPath(file)} detail=已分析",
                output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ExplainPerformance_NormalizedDuplicateInputs_PrintOnce()
    {
        var file = Write("dup/a.old8", "async func load():int { return 1 }\n");
        var directory = Path.Combine(_directory, "dup");
        var dotPath = Path.Combine(directory, ".", "a.old8");
        var relativePath = Path.GetRelativePath(Environment.CurrentDirectory, file);
        var parentDirectory = Directory.CreateDirectory(Path.Combine(directory, "sub")).FullName;
        var parentPath = Path.Combine(parentDirectory, "..", "a.old8");

        var single = Run(directory, "--target", "vm", "--type-check", "checked", "--explain-performance");
        var repeated = Run(directory, dotPath, relativePath, parentPath, directory,
            "--target", "vm", "--type-check", "checked", "--explain-performance");

        Assert.Equal(0, single.ExitCode);
        Assert.Equal(single.ExitCode, repeated.ExitCode);
        Assert.Equal(single.Output, repeated.Output);
        Assert.Equal(1, repeated.Output.Split("[vm VM01]").Length - 1);
        Assert.Equal(1, repeated.Output.Split("[type-check]").Length - 1);
        Assert.Equal(1, repeated.Output.Split("[performance]").Length - 1);
    }

    [Fact]
    public void ExplainPerformance_NoSideEffects_ForTopLevelStaticFieldAndPluginConfiguration()
    {
        var project = Path.Combine(_directory, "project");
        Directory.CreateDirectory(project);
        var topSentinel = Path.Combine(project, "__SENTINEL_TOP__");
        var fieldSentinel = Path.Combine(project, "__SENTINEL_FIELD__");
        var source = $$"""
            PrintLine("SENTINEL_STDOUT")
            File.FileWrite("{{topSentinel}}", "executed")
            class Guard {
                public static marker <- File.FileWrite("{{fieldSentinel}}", "executed")
            }
            markerValue <- Guard.marker
            throw "SENTINEL_THROW"
            """;
        var file = Path.Combine(project, "main.old8");
        File.WriteAllText(file, source);
        var manifest = Path.Combine(project, "o8package.json");
        File.WriteAllText(manifest, """
            {
              "name": "perf-sentinel",
              "old8lang": {
                "plugins": [
                  {
                    "packageId": "test.echo",
                    "entryAssembly": "Missing.Plugin.dll",
                    "entryType": "Missing.Plugin.Factory"
                  }
                ]
              },
              "References": [
                { "PackageId": "test.echo", "Version": "1.0.0" }
              ]
            }
            """);
        var before = SnapshotFiles(project);

        var (exitCode, output) = Run(file, "--target", "il", "--explain-performance");

        Assert.True(exitCode == 0, $"exit={exitCode}\n{output}");
        Assert.DoesNotContain("SENTINEL_STDOUT", output, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL_THROW", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Missing.Plugin", output, StringComparison.Ordinal);
        Assert.False(File.Exists(topSentinel));
        Assert.False(File.Exists(fieldSentinel));
        Assert.Equal(before, SnapshotFiles(project));
        Assert.DoesNotContain(Directory.GetFiles(project), path => path.EndsWith(".o8c", StringComparison.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(Path.Combine(project, "bin")));
        Assert.False(Directory.Exists(Path.Combine(project, "obj")));
    }

    private static string SnapshotFiles(string root) =>
        string.Join("\n", Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => File.Exists(path)
                ? $"{path}|{new FileInfo(path).Length}|{File.ReadAllBytes(path).Length}"
                : $"{path}|dir"));
}
