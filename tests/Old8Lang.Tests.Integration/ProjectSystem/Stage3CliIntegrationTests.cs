using System.Diagnostics;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.ProjectManagement;

/// <summary>
/// 第三阶段 C4 进程级回归：真实 CLI 的 3 级 × 3 模式矩阵、配置优先级、旧开关、
/// 项目隔离、导入上下文、无执行 check 与 -s 纯解析。
/// </summary>
[Collection("Sequential")]
public class Stage3CliIntegrationTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(), "old8_stage3_cli_" + Guid.NewGuid().ToString("N"));

    public Stage3CliIntegrationTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // 忽略临时目录清理失败
        }
    }

    [Fact]
    public void ThreeLevels_ThreeModes_FourInputs_BehaviorMatrix()
    {
        var appDll = BuildArtifactLocator.AppAssemblyPath;
        var valid = Write("valid.old8", "func add(a: int, b: int) -> int {\n    return a + b\n}\nPrintLine(add(1, 2))\n");
        var conflict = Write("conflict.old8",
            "func f(a: int) -> int {\n    return \"x\"\n}\nPrintLine(\"RAN_CONFLICT\")\nPrintLine(f(1))\n");
        var missing = Write("missing.old8",
            "func flag(b: bool) -> string {\n    return match b {\n        case true -> \"yes\"\n    }\n}\nPrintLine(\"RAN_MISSING\")\nPrintLine(flag(true))\nPrintLine(flag(false))\n");
        var dynamicBoundary = Write("dynamic.old8",
            "func g(x: any) -> any {\n    return x.foo\n}\nPrintLine(\"DYN_OK\")\n");

        foreach (var level in new[] { "dynamic", "checked", "strict" })
        {
            foreach (var mode in new[] { "-f", "-il", "-vm" })
            {
                var context = $"{level}/{mode}";

                var validRun = RunApp(appDll, mode, valid, "--type-check", level);
                Assert.True(validRun.ExitCode == 0, $"{context} valid exit={validRun.ExitCode}\n{validRun.Stdout}\n{validRun.Stderr}");
                Assert.Contains("3", validRun.Stdout);
                Assert.Contains($"[type-check] level={level}; source=CliOverride", validRun.Stdout);

                var conflictRun = RunApp(appDll, mode, conflict, "--type-check", level);
                Assert.True(conflictRun.ExitCode != 0, $"{context} conflict should fail\n{conflictRun.Stdout}");
                if (level == "dynamic")
                {
                    Assert.DoesNotContain("O8-TYPE-001", conflictRun.Stdout);
                    Assert.Contains("RAN_CONFLICT", conflictRun.Stdout);
                }
                else if (level == "checked")
                {
                    Assert.Contains("warning O8-TYPE-001", conflictRun.Stdout);
                    Assert.Contains("RAN_CONFLICT", conflictRun.Stdout);
                }
                else
                {
                    Assert.Contains("error O8-TYPE-001", conflictRun.Stdout);
                    Assert.DoesNotContain("RAN_CONFLICT", conflictRun.Stdout);
                }

                var missingRun = RunApp(appDll, mode, missing, "--type-check", level);
                Assert.True(missingRun.ExitCode != 0, $"{context} missing branch should fail\n{missingRun.Stdout}");
                if (level == "dynamic")
                {
                    Assert.DoesNotContain("O8-EXH-001", missingRun.Stdout);
                    Assert.Contains("RAN_MISSING", missingRun.Stdout);
                }
                else if (level == "checked")
                {
                    Assert.Contains("warning O8-EXH-001", missingRun.Stdout);
                    Assert.Contains("RAN_MISSING", missingRun.Stdout);
                }
                else
                {
                    Assert.Contains("error O8-EXH-001", missingRun.Stdout);
                    Assert.DoesNotContain("RAN_MISSING", missingRun.Stdout);
                }

                var dynamicRun = RunApp(appDll, mode, dynamicBoundary, "--type-check", level);
                Assert.True(dynamicRun.ExitCode == 0, $"{context} dynamic exit={dynamicRun.ExitCode}\n{dynamicRun.Stdout}\n{dynamicRun.Stderr}");
                Assert.Contains("DYN_OK", dynamicRun.Stdout);
                Assert.DoesNotContain("O8-TYPE-001", dynamicRun.Stdout);
                Assert.DoesNotContain("O8-NULL-001", dynamicRun.Stdout);
            }
        }
    }

    [Fact]
    public void ConfigPrecedence_LegacySwitch_ProjectIsolation_AndImportContext()
    {
        var appDll = BuildArtifactLocator.AppAssemblyPath;
        var projectA = Path.Combine(_tempDir, "a");
        var projectB = Path.Combine(_tempDir, "b");
        Directory.CreateDirectory(projectA);
        Directory.CreateDirectory(projectB);
        File.WriteAllText(Path.Combine(projectA, "o8package.json"),
            """{ "name": "a", "old8lang": { "typeCheck": "strict" } }""");
        File.WriteAllText(Path.Combine(projectB, "o8package.json"),
            """{ "name": "b", "old8lang": { "type-check": "dynamic" } }""");
        const string conflictSource =
            "func f(a: int) -> int {\n    return \"x\"\n}\nPrintLine(\"RAN_CONFIG\")\nPrintLine(f(1))\n";
        var fileA = Path.Combine(projectA, "main.old8");
        var fileB = Path.Combine(projectB, "main.old8");
        File.WriteAllText(fileA, conflictSource);
        File.WriteAllText(fileB, conflictSource);

        var projectStrict = RunApp(appDll, "-f", fileA);
        Assert.True(projectStrict.ExitCode == 1, projectStrict.Stdout);
        Assert.Contains("level=strict; source=ProjectConfig", projectStrict.Stdout);
        Assert.Contains("error O8-TYPE-001", projectStrict.Stdout);
        Assert.DoesNotContain("RAN_CONFIG", projectStrict.Stdout);

        var projectDynamic = RunApp(appDll, "-f", fileB);
        Assert.True(projectDynamic.ExitCode != 0, projectDynamic.Stdout);
        Assert.DoesNotContain("O8-TYPE-001", projectDynamic.Stdout);
        Assert.Contains("RAN_CONFIG", projectDynamic.Stdout);

        var headerFile = Path.Combine(projectA, "header.old8");
        File.WriteAllText(headerFile, "#!typecheck checked\n" + conflictSource);
        var headerChecked = RunApp(appDll, "-f", headerFile);
        Assert.Contains("level=checked; source=FileHeader", headerChecked.Stdout);
        Assert.Contains("warning O8-TYPE-001", headerChecked.Stdout);
        Assert.Contains("RAN_CONFIG", headerChecked.Stdout);

        var cliDynamic = RunApp(appDll, "-f", fileA, "--type-check", "dynamic");
        Assert.DoesNotContain("O8-TYPE-001", cliDynamic.Stdout);
        Assert.Contains("RAN_CONFIG", cliDynamic.Stdout);
        Assert.Contains("level=dynamic; source=CliOverride", cliDynamic.Stdout);

        var legacy = RunApp(appDll, "-vm", fileA, "--no-type-check");
        Assert.DoesNotContain("O8-TYPE-001", legacy.Stdout);
        Assert.Contains("level=dynamic; source=CliOverride", legacy.Stdout);
        Assert.Contains("--no-type-check", legacy.Stdout);
        Assert.Contains("RAN_CONFIG", legacy.Stdout);

        var legacyPlusExplicit = RunApp(appDll, "-f", fileA, "--no-type-check", "--type-check", "strict");
        Assert.Contains("O8-CONFIG-001", legacyPlusExplicit.Stdout);
        Assert.Contains("level=strict; source=CliOverride", legacyPlusExplicit.Stdout);
        Assert.Contains("error O8-TYPE-001", legacyPlusExplicit.Stdout);

        var lib = Path.Combine(_tempDir, "lib.old8");
        File.WriteAllText(lib, "#!typecheck strict\nfunc bad(a: int) -> int {\n    return \"x\"\n}\n");
        var entry = Path.Combine(_tempDir, "entry.old8");
        File.WriteAllText(entry, "#!typecheck strict\nimport \"./lib.old8\"\nPrintLine(\"IMPORT_OK\")\n");
        var imported = RunApp(appDll, "-f", entry);
        Assert.Equal(0, imported.ExitCode);
        Assert.Contains("level=strict; source=FileHeader", imported.Stdout);
        Assert.DoesNotContain("O8-TYPE-001", imported.Stdout);
        Assert.Contains("analyzed-modules:", imported.Stdout);
        Assert.Contains("lib.old8", imported.Stdout);
        Assert.Contains("IMPORT_OK", imported.Stdout);
    }

    [Fact]
    public void CheckAndSyntaxParse_AreSideEffectFree_AndInvalidConfigIsReported()
    {
        var appDll = BuildArtifactLocator.AppAssemblyPath;
        var marker = Path.Combine(_tempDir, "marker.txt");
        var script = Write("write.old8",
            $"File.FileWrite(\"{marker.Replace("\\", "\\\\")}\", \"written\")\nPrintLine(\"WROTE\")\n");
        var conflict = Write("conflict.old8",
            "func f(a: int) -> int {\n    return \"x\"\n}\nPrintLine(\"RAN\")\n");

        var checkWrite = RunApp(appDll, "check", script, "--type-check", "strict");
        Assert.Equal(0, checkWrite.ExitCode);
        Assert.Contains("level=strict; source=CliOverride", checkWrite.Stdout);
        Assert.False(File.Exists(marker), "check 不应执行脚本或产生写文件副作用。");

        var syntaxWrite = RunApp(appDll, "-s", script);
        Assert.Equal(0, syntaxWrite.ExitCode);
        Assert.Contains("Syntax Test Result", syntaxWrite.Stdout);
        Assert.False(File.Exists(marker), "-s 应保持纯解析且不产生副作用。");

        var checkConflict = RunApp(appDll, "check", conflict, "--type-check", "strict");
        Assert.Equal(1, checkConflict.ExitCode);
        Assert.Contains("error O8-TYPE-001", checkConflict.Stdout);
        Assert.DoesNotContain("RAN", checkConflict.Stdout);

        var syntaxConflict = RunApp(appDll, "-s", conflict);
        Assert.Equal(0, syntaxConflict.ExitCode);
        Assert.Contains("Syntax Test Result", syntaxConflict.Stdout);

        var invalidCli = RunApp(appDll, "-f", script, "--type-check", "bogus");
        Assert.Equal(1, invalidCli.ExitCode);
        Assert.Contains("O8-CONFIG-001", invalidCli.Stdout);
        Assert.False(File.Exists(marker), "无效配置不应执行脚本。");

        var external = Write("external.old8", "import \"SomeExt\"\nPrintLine(\"EXT_OK\")\n");
        var externalRun = RunApp(appDll, "check", external, "--type-check", "strict");
        Assert.Equal(0, externalRun.ExitCode);
        Assert.Contains("external-modules (not executed/analyzed): SomeExt", externalRun.Stdout);

        // 配置冲突：manifest 同时给出不同 typeCheck / type-check，仍报告来源并采用主键。
        var conflictDir = Path.Combine(_tempDir, "conflict-config");
        Directory.CreateDirectory(conflictDir);
        File.WriteAllText(Path.Combine(conflictDir, "o8package.json"),
            """{ "name": "c", "old8lang": { "typeCheck": "strict", "type-check": "dynamic" } }""");
        var conflictFile = Path.Combine(conflictDir, "main.old8");
        File.WriteAllText(conflictFile, conflict);
        var conflictConfigRun = RunApp(appDll, "-f", conflictFile);
        Assert.Contains("O8-CONFIG-001", conflictConfigRun.Stdout);
        Assert.Contains("level=strict; source=ProjectConfig", conflictConfigRun.Stdout);
        Assert.Equal(1, conflictConfigRun.ExitCode);
    }

    [Fact]
    public void MissingFileArguments_CheckTargetAndCompilerAlias_AreHandledExplicitly()
    {
        var appDll = BuildArtifactLocator.AppAssemblyPath;
        foreach (var mode in new[] { "-f", "-il", "-vm", "-c" })
        {
            var missing = RunApp(appDll, mode, "--type-check", "strict");
            Assert.Equal(1, missing.ExitCode);
            Assert.Contains("缺少文件参数", missing.Stdout);
            Assert.DoesNotContain("IndexOutOfRangeException", missing.Stdout);
            Assert.DoesNotContain("命令执行错误", missing.Stdout);
        }

        var untyped = Write("untyped.old8",
            "func choose(x) { return x }\nPrintLine(choose(1))\n");
        var checkInterpreter = RunApp(appDll, "check", untyped, "--target", "f");
        Assert.Equal(0, checkInterpreter.ExitCode);
        Assert.DoesNotContain("O8-MODE-001", checkInterpreter.Stdout);

        var checkIlDynamic = RunApp(appDll, "check", untyped, "--target", "il");
        Assert.Equal(0, checkIlDynamic.ExitCode);
        Assert.Contains("warning O8-MODE-001", checkIlDynamic.Stdout);

        var checkVmStrict = RunApp(appDll, "check", untyped, "--target", "vm", "--type-check", "strict");
        Assert.Equal(1, checkVmStrict.ExitCode);
        Assert.Contains("error O8-MODE-001", checkVmStrict.Stdout);

        var missingTarget = RunApp(appDll, "check", untyped, "--target");
        Assert.Equal(1, missingTarget.ExitCode);
        Assert.Contains("--target 缺少取值", missingTarget.Stdout);

        var invalidTarget = RunApp(appDll, "check", untyped, "--target", "bogus");
        Assert.Equal(1, invalidTarget.ExitCode);
        Assert.Contains("--target 取值无效", invalidTarget.Stdout);

        var valid = Write("valid-alias.old8", "PrintLine(\"ALIAS_OK\")\n");
        var compilerAlias = RunApp(appDll, "-c", valid, "--type-check", "strict");
        Assert.Equal(0, compilerAlias.ExitCode);
        Assert.Contains("ALIAS_OK", compilerAlias.Stdout);
    }

    [Fact]
    public void CheckImportModeRestriction_SharedAcrossTargetsAndLevels_IsSideEffectFree()
    {
        var appDll = BuildArtifactLocator.AppAssemblyPath;
        var marker = Path.Combine(_tempDir, "gui-marker.txt");
        var script = Write("gui_import.old8",
            $"import \"Gui\"\nFile.FileWrite(\"{marker.Replace("\\", "\\\\")}\", \"written\")\nPrintLine(\"RAN_GUI\")\n");
        var expectedMessages = new Dictionary<string, string>
        {
            ["il"] = "IL 模式不支持 Gui 模块（仅解释模式可用）；请显式切换到解释模式（-f）。",
            ["vm"] = "VM 模式不支持 Gui 模块（仅解释模式可用）；请显式切换到解释模式（-f）。"
        };

        foreach (var target in new[] { "f", "il", "vm" })
        {
            foreach (var level in new[] { "dynamic", "checked", "strict" })
            {
                var context = $"{target}/{level}";
                var run = RunApp(appDll, "check", script, "--target", target, "--type-check", level);
                Assert.DoesNotContain("RAN_GUI", run.Stdout);
                Assert.False(File.Exists(marker), $"{context} check 不应执行脚本或产生副作用。");
                if (target == "f")
                {
                    Assert.True(run.ExitCode == 0, $"{context} exit={run.ExitCode}\n{run.Stdout}\n{run.Stderr}");
                    Assert.DoesNotContain("O8-MODE-001", run.Stdout);
                    continue;
                }

                var expected = expectedMessages[target];
                Assert.Contains(expected, run.Stdout);
                Assert.Contains("(1:7)", run.Stdout);
                if (level == "strict")
                {
                    Assert.True(run.ExitCode == 1, $"{context} exit={run.ExitCode}\n{run.Stdout}\n{run.Stderr}");
                    Assert.Contains("error O8-MODE-001", run.Stdout);
                }
                else
                {
                    Assert.True(run.ExitCode == 0, $"{context} exit={run.ExitCode}\n{run.Stdout}\n{run.Stderr}");
                    Assert.Contains("warning O8-MODE-001", run.Stdout);
                }
            }
        }

        var syntax = RunApp(appDll, "-s", script);
        Assert.Equal(0, syntax.ExitCode);
        Assert.Contains("Syntax Test Result", syntax.Stdout);
        Assert.DoesNotContain("O8-MODE-001", syntax.Stdout);
        Assert.False(File.Exists(marker), "-s 不应执行导入或产生副作用。");
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static (int ExitCode, string Stdout, string Stderr) RunApp(string appDll, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetTempPath(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(appDll);
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"CLI 超时: {string.Join(' ', args)}");
        }

        return (process.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }
}
