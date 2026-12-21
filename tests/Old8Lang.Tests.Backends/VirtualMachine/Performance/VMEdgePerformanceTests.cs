using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Performance;

[Collection("Sequential")]
[Trait("Category", "Performance")]
public class VMEdgePerformanceTests
{
    [Fact]
    public void Edge_DeepRecursion_CompletesAndReturnsExpected()
    {
        // T18：deep(120) 在 xUnit 工作线程（约 1MB 栈）上会直接栈溢出并终止宿主，
        // 因此把执行体放到独立子进程里的 16MB 专用线程（VmDeepRecursionChildTests），
        // 父测试只断言子进程退出码与结果摘要；崩溃只会让本用例失败，不会拖垮测试宿主。
        var (exitCode, output) = RunDeepRecursionChildProcess();
        Assert.True(exitCode == 0,
            $"深递归子进程失败 (exit={exitCode}, {RuntimeInformation.RuntimeIdentifier}, " +
            $"{RuntimeInformation.FrameworkDescription})：\n{output}");
        Assert.True(Regex.IsMatch(output, @"Failed:\s+0,") && Regex.IsMatch(output, @"Passed:\s+1,"),
            $"深递归子进程未报告一条通过的用例：\n{output}");
    }

    [Fact]
    public void Edge_HeavyTryCatch_CompletesUnderThreshold()
    {
        var code = @"
            sum <- 0
            for i <- 0, i < 50000, i <- i + 1 {
                try {
                    if i % 10000 == 0 {
                        throw ""edge""
                    }
                    sum <- sum + i
                } catch {
                    sum <- sum + 1
                }
            }
            result <- sum
        ";

        var (result, elapsed) = ExecuteWithTiming(code);
        Assert.NotNull(result);
        Assert.True(elapsed.TotalSeconds < 5, $"Heavy try/catch took {elapsed.TotalSeconds:F2}s, expected < 5s");
    }

    [Fact]
    public void Edge_HighArgCountAndNamedArgs_CompletesUnderThreshold()
    {
        var code = @"
            func fold8(a:int, b:int, c:int, d:int, e:int, f:int, g:int, h:int) -> int {
                return a + b + c + d + e + f + g + h
            }

            func format(name:string, age:int, prefix: ""U"", suffix: ""X"") -> string {
                return prefix + "":"" + name + "":"" + age.ToStr() + "":"" + suffix
            }

            sum <- 0
            txt <- """"
            for i <- 0, i < 20000, i <- i + 1 {
                sum <- sum + fold8(i, 1, 2, 3, 4, 5, 6, 7)
                txt <- format(age: i, name: ""A"", suffix: ""Z"", prefix: ""P"")
            }
            result <- sum
        ";

        var (result, elapsed) = ExecuteWithTiming(code);
        Assert.NotNull(result);
        Assert.True(elapsed.TotalSeconds < 6, $"High arg count + named args took {elapsed.TotalSeconds:F2}s, expected < 6s");
    }

    /// <summary>
    /// 以子进程运行 VmDeepRecursionChildTests：独立进程 + 性能档 + 名称过滤。
    /// 子进程内由专用 16MB 栈线程执行 deep(120)；超时或栈溢出都收敛为本测试的断言失败。
    /// </summary>
    private static (int exitCode, string output) RunDeepRecursionChildProcess()
    {
        var repoRoot = RequireRepositoryRoot();
        var baseDir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var targetFramework = baseDir.Name;                  // 例如 net10.0
        var configuration = baseDir.Parent?.Name ?? "Debug"; // Debug / Release

        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        psi.ArgumentList.Add("test");
        psi.ArgumentList.Add(Path.Combine(repoRoot, "tests", "Old8Lang.Tests.Backends",
            "Old8Lang.Tests.Backends.csproj"));
        psi.ArgumentList.Add("--no-build");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(configuration);
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add(targetFramework);
        psi.ArgumentList.Add("--settings");
        psi.ArgumentList.Add(Path.Combine(repoRoot, "tests", "RunSettings", "performance.runsettings"));
        psi.ArgumentList.Add("--filter");
        psi.ArgumentList.Add("FullyQualifiedName~VmDeepRecursionChildTests");

        using var process = Process.Start(psi)
                            ?? throw new InvalidOperationException("无法启动深递归子进程");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(180_000))
        {
            process.Kill(entireProcessTree: true);
            return (-1, "深递归子进程超时（180s）");
        }

        var output = stdoutTask.GetAwaiter().GetResult() + "\n" + stderrTask.GetAwaiter().GetResult();
        return (process.ExitCode, output);
    }

    private static string RequireRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Old8Lang.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("找不到 Old8Lang.slnx。");
    }

    private static (object? result, TimeSpan elapsed) ExecuteWithTiming(string code)
    {
        var sw = Stopwatch.StartNew();
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();
        sw.Stop();
        return (vm.GetGlobalVariable("result"), sw.Elapsed);
    }
}
