using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 入口文件相对导入的解析基准跨模式契约（Todo 2461）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：
/// <list type="bullet">
/// <item>入口文件顶层语句里的相对导入优先按入口文件所在目录解析，与进程当前工作目录无关。</item>
/// <item>入口目录下找不到时回退进程当前工作目录，保留「以工作目录启动脚本」的既有用法。</item>
/// <item>模块文件内部的相对导入按模块文件自身目录解析（入口目录、工作目录的同名文件都不得抢占）。</item>
/// <item>入口目录与工作目录都找不到时报导入错误，回退不得掩盖缺失模块。</item>
/// </list>
/// 用例用真实 CLI 从与入口无关的工作目录启动入口绝对路径，三模式逐个跑并比对输出。
/// 模块只导出函数：模块级变量跨模块读取属于 IL 的另一条待修契约（批次 49），
/// 不在这里混用，避免本组用例同时受无关缺陷影响。
/// </remarks>
public class EntryRelativeImportCrossModeTests
{
    private const string ModeInterpreter = "-f";
    private const string ModeIl = "-il";
    private const string ModeVm = "-vm";

    private static readonly string[] Modes = [ModeInterpreter, ModeIl, ModeVm];

    private const string TwiceModule = """
        func twice(n: int) -> int {
            return n * 2
        }
        """;

    [Theory]
    [InlineData(ModeInterpreter)]
    [InlineData(ModeIl)]
    [InlineData(ModeVm)]
    public async Task RelativeImport_ResolvesAgainstEntryDirectory_FromUnrelatedCwd(string mode)
    {
        using var workspace = new Workspace();
        workspace.Write("entry/mod.old8", TwiceModule);

        var entries = new[]
        {
            workspace.Write("entry/main_alias.old8", """
                import "./mod.old8" as m
                PrintLine(m.twice(21))
                """),
            workspace.Write("entry/main_plain.old8", """
                import "./mod.old8"
                PrintLine(twice(21))
                """),
            workspace.Write("entry/main_sel.old8", """
                import { twice } from "./mod.old8"
                PrintLine(twice(21))
                """)
        };

        Assert.False(File.Exists(Path.Combine(workspace.RunnerDir, "mod.old8")));

        foreach (var entry in entries)
        {
            var result = await RunAsync(mode, entry, workspace.RunnerDir);
            Assert.True(result.ExitCode == 0,
                $"{mode} 运行 {Path.GetFileName(entry)} 失败 (rc={result.ExitCode}):\nSTDOUT:\n{result.StandardOutput}\nSTDERR:\n{result.StandardError}");
            Assert.Equal(["42"], ResultLines(result));
        }
    }

    [Theory]
    [InlineData(ModeInterpreter)]
    [InlineData(ModeIl)]
    [InlineData(ModeVm)]
    public async Task RelativeImport_FallsBackToCwd_WhenMissingNextToEntry(string mode)
    {
        using var workspace = new Workspace();
        var entry = workspace.Write("entry/main.old8", """
            import "./mod.old8" as m
            PrintLine(m.twice(21))
            """);

        // 依赖只放在工作目录：入口目录下不存在同名模块。
        workspace.Write("cwd/mod.old8", TwiceModule);
        Assert.False(File.Exists(Path.Combine(workspace.EntryDir, "mod.old8")));

        var result = await RunAsync(mode, entry, Path.Combine(workspace.Root, "cwd"));
        Assert.True(result.ExitCode == 0,
            $"{mode} 回退工作目录失败 (rc={result.ExitCode}):\nSTDOUT:\n{result.StandardOutput}\nSTDERR:\n{result.StandardError}");
        Assert.Equal(["42"], ResultLines(result));
    }

    [Theory]
    [InlineData(ModeInterpreter)]
    [InlineData(ModeIl)]
    [InlineData(ModeVm)]
    public async Task RelativeImport_PrefersEntryDirectory_OverCwd(string mode)
    {
        using var workspace = new Workspace();
        workspace.Write("entry/mod.old8", """
            func marker() -> int {
                return 1
            }
            """);
        var entry = workspace.Write("entry/main.old8", """
            import "./mod.old8" as m
            PrintLine(m.marker())
            """);

        // 工作目录下的同名模块内容不同；入口目录优先，结果必须是 1。
        workspace.Write("cwd/mod.old8", """
            func marker() -> int {
                return 7
            }
            """);

        var result = await RunAsync(mode, entry, Path.Combine(workspace.Root, "cwd"));
        Assert.True(result.ExitCode == 0,
            $"{mode} 运行失败 (rc={result.ExitCode}):\nSTDOUT:\n{result.StandardOutput}\nSTDERR:\n{result.StandardError}");
        Assert.Equal(["1"], ResultLines(result));
    }

    [Theory]
    [InlineData(ModeInterpreter)]
    [InlineData(ModeIl)]
    [InlineData(ModeVm)]
    public async Task NestedRelativeImport_ResolvesAgainstModuleDirectory(string mode)
    {
        using var workspace = new Workspace();
        workspace.Write("entry/sub/b.old8", """
            func getInner() -> int {
                return 5
            }
            """);
        workspace.Write("entry/sub/a.old8", """
            import "./b.old8"
            func getA() -> int {
                return getInner() + 10
            }
            """);
        var entry = workspace.Write("entry/main.old8", """
            import "./sub/a.old8"
            PrintLine(getA())
            """);

        // 入口目录与工作目录各放一个同名诱饵模块：模块内导入必须按 sub/ 自身目录解析，结果 15。
        workspace.Write("entry/b.old8", """
            func getInner() -> int {
                return 100
            }
            """);
        workspace.Write("runner/b.old8", """
            func getInner() -> int {
                return 200
            }
            """);

        var result = await RunAsync(mode, entry, workspace.RunnerDir);
        Assert.True(result.ExitCode == 0,
            $"{mode} 模块内相对导入失败 (rc={result.ExitCode}):\nSTDOUT:\n{result.StandardOutput}\nSTDERR:\n{result.StandardError}");
        Assert.Equal(["15"], ResultLines(result));
    }

    [Theory]
    [InlineData(ModeInterpreter)]
    [InlineData(ModeIl)]
    [InlineData(ModeVm)]
    public async Task RelativeImport_StillFails_WhenNeitherEntryDirectoryNorCwdHasModule(string mode)
    {
        using var workspace = new Workspace();
        var entry = workspace.Write("entry/main.old8", """
            import "./missing.old8" as m
            PrintLine(m.whatever())
            """);

        var result = await RunAsync(mode, entry, workspace.RunnerDir);
        Assert.True(result.ExitCode != 0, $"{mode} 应在缺少模块时报错，实际退出码 0");
        Assert.Contains("IMPORT_ERROR", result.StandardOutput + result.StandardError);
    }

    private static async Task<ProcessResult> RunAsync(string mode, string entryPath, string workingDirectory)
        => await ProcessRunner.RunAsync(
            "dotnet",
            [BuildArtifactLocator.AppAssemblyPath, mode, entryPath],
            workingDirectory,
            timeout: TimeSpan.FromMinutes(3));

    /// <summary>取输出里的纯整数结果行，忽略编译信息、耗时报告与配色转义。</summary>
    private static string[] ResultLines(ProcessResult result)
        => result.StandardOutput
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => int.TryParse(line, out _))
            .ToArray();

    /// <summary>临时工作区：entry/ 放入口与依赖，runner/ 用作无关工作目录，cwd/ 放回退依赖。</summary>
    private sealed class Workspace : IDisposable
    {
        public Workspace()
        {
            Root = Path.Combine(Path.GetTempPath(), "old8lang-entry-import", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(EntryDir);
            Directory.CreateDirectory(RunnerDir);
        }

        public string Root { get; }

        public string EntryDir => Path.Combine(Root, "entry");

        public string RunnerDir => Path.Combine(Root, "runner");

        public string Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响用例结论。
            }
        }
    }
}
