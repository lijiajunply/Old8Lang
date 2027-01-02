using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Dsl;
using Old8Lang.Runtime.Testing;

namespace Old8Lang.App.Commands;

/// <summary>
/// 测试子命令：递归发现并执行 * _test.old8 / *.test.old8 测试文件，
/// 支持 @test / @beforeEach / @afterEach 装饰器与 --mode f|il|vm、--filter。
/// </summary>
public class TestCommand : ICommand
{
    public string Name => "test";
    public string Description => "自动发现并运行测试文件（@test / @beforeEach / @afterEach）";
    public string Help =>
        "使用: Old8Lang.App test [--mode f|il|vm] [--filter 关键字] [文件或目录...]\n" +
        "  --mode    选择执行模式：f（解释器，默认）/ il / vm\n" +
        "  --filter  只运行名称包含关键字的用例\n" +
        "  默认递归发现当前目录下的 *_test.old8 与 *.test.old8 文件";

    public int Execute(string[] args)
    {
        var mode = "f";
        string? filter = null;
        var paths = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg is "--help" or "-h")
            {
                ExecutionOutput.WriteLine(Help);
                return 0;
            }

            if (arg == "--mode")
            {
                if (i + 1 >= args.Length)
                {
                    ExecutionOutput.WriteLine("错误: --mode 需要一个模式（f / il / vm）");
                    return 1;
                }

                var value = args[++i].Trim().ToLowerInvariant();
                mode = value switch
                {
                    "f" or "interpreter" => "f",
                    "il" or "c" or "compiler" => "il",
                    "vm" or "bytecode" => "vm",
                    _ => string.Empty
                };
                if (mode.Length == 0)
                {
                    ExecutionOutput.WriteLine($"错误: --mode 取值无效: {args[i]}（可选: f / il / vm）");
                    return 1;
                }

                continue;
            }

            if (arg == "--filter")
            {
                if (i + 1 >= args.Length)
                {
                    ExecutionOutput.WriteLine("错误: --filter 需要一个关键字");
                    return 1;
                }

                filter = args[++i];
                continue;
            }

            if (arg is "--" )
            {
                for (var j = i + 1; j < args.Length; j++) paths.Add(args[j]);
                break;
            }

            if (arg.StartsWith('-'))
            {
                ExecutionOutput.WriteLine($"错误: 未知的 test 选项: {arg}");
                return 1;
            }

            paths.Add(arg);
        }

        if (paths.Count == 0) paths.Add(".");
        var files = DiscoverTestFiles(paths, out var discoveryError);
        if (discoveryError is not null)
        {
            ExecutionOutput.WriteLine($"错误: {discoveryError}");
            return 1;
        }

        if (files.Count == 0)
        {
            ExecutionOutput.WriteLine("错误: 未发现测试文件（匹配 *_test.old8 / *.test.old8）");
            return 1;
        }

        var totalTests = 0;
        var totalPassed = 0;
        var totalFailed = 0;
        var failedFiles = 0;
        foreach (var filePath in files)
        {
            var displayName = GetDisplayPath(filePath);
            ExecutionOutput.WriteLine($"测试文件: {displayName}");
            var session = new TestDecoratorSession();
            string code;
            try
            {
                code = File.ReadAllText(filePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ExecutionOutput.WriteLine($"读取测试文件失败: {ex.Message}");
                failedFiles++;
                continue;
            }

            TestRunner.Clear();
            TestRunner.Filter = filter is null
                ? null
                : (suite, test) => test.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                                   suite.Name.Contains(filter, StringComparison.OrdinalIgnoreCase);
            List<TestRunner.TestResult> results;
            try
            {
                using (TestDecoratorRegistry.PushSession(session))
                {
                    ExecuteTestFile(code, filePath, mode);
                }

                if (session.Tests.Count > 0)
                {
                    var beforeEach = session.BeforeEach.ToList();
                    var afterEach = session.AfterEach.ToList();
                    TestRunner.Describe(displayName, () =>
                    {
                        foreach (var test in session.Tests)
                        {
                            var testAction = test.Action;
                            TestRunner.It(test.Name, () =>
                            {
                                try
                                {
                                    foreach (var hook in beforeEach) hook.Action();
                                    testAction();
                                }
                                finally
                                {
                                    foreach (var hook in afterEach) hook.Action();
                                }
                            });
                        }
                    });
                }

                results = TestRunner.RunAll();
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                ExecutionOutput.WriteLine($"测试文件执行失败: {displayName}: {ex.Message}");
                failedFiles++;
                TestRunner.Filter = null;
                continue;
            }
            finally
            {
                TestRunner.Filter = null;
            }

            if (results.Count > 0)
            {
                TestRunner.PrintDetailed(results);
                TestRunner.PrintSummary(results);
            }
            else
            {
                ExecutionOutput.WriteLine("  该文件未注册测试用例");
            }

            totalTests += results.Count;
            totalPassed += results.Count(result => result.Passed);
            totalFailed += results.Count(result => !result.Passed);
        }

        ExecutionOutput.WriteLine($"测试汇总: 文件 {files.Count}，用例 {totalTests}，通过 {totalPassed}，失败 {totalFailed}");
        return totalFailed == 0 && failedFiles == 0 ? 0 : 1;
    }

    private static void ExecuteTestFile(string code, string filePath, string mode)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, filePath);
        switch (mode)
        {
            case "il":
                Old8Lang.Compiler.Compiler.Compile(ast, filePath, interpreter)();
                break;
            case "vm":
            {
                var compiler = new BytecodeCompiler { Interpreter = interpreter };
                var bytecode = compiler.Compile(ast);
                var scriptDirectory = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? Directory.GetCurrentDirectory();
                var vm = new VirtualMachine(bytecode, scriptDirectory, interpreter.Manager.StandardLibraries,
                    DslPluginRegistry.DefaultDirectory);
                vm.Execute();
                break;
            }
            default:
                ExecutionModeDispatcher.Execute(ast, interpreter.Manager);
                break;
        }
    }

    private static List<string> DiscoverTestFiles(IReadOnlyList<string> paths, out string? error)
    {
        error = null;
        var files = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var rawPath in paths)
        {
            var path = Path.GetFullPath(rawPath);
            if (File.Exists(path))
            {
                files.Add(path);
                continue;
            }

            if (!Directory.Exists(path))
            {
                error = $"路径不存在: {rawPath}";
                return [];
            }

            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                if (IsTestFileName(Path.GetFileName(file)))
                    files.Add(Path.GetFullPath(file));
            }
        }

        return [.. files];
    }

    private static bool IsTestFileName(string fileName)
    {
        if (!fileName.EndsWith(".old8", StringComparison.OrdinalIgnoreCase) &&
            !fileName.EndsWith(".ol", StringComparison.OrdinalIgnoreCase))
            return false;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        return stem.EndsWith("_test", StringComparison.OrdinalIgnoreCase) || stem.EndsWith(".test", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetDisplayPath(string fullPath)
    {
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), fullPath);
        return relative.StartsWith("..", StringComparison.Ordinal) ? fullPath : relative;
    }
}
