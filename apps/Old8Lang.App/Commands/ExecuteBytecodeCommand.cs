using System.Diagnostics;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Dsl;

namespace Old8Lang.App.Commands;

/// <summary>
/// 执行字节码文件命令
/// </summary>
public class ExecuteBytecodeCommand : ICommand
{
    public string Name => "-execute";
    public string Description => "执行已编译的 .o8c 字节码文件";
    public string Help => "使用: Old8Lang.App -execute <文件.o8c> [--debug]";

    private static readonly bool IsDebugBuild =
#if DEBUG
        true;
#else
        false;
#endif

    public int Execute(string[] args)
    {
        if (args.Length < 1)
        {
            ExecutionOutput.WriteLine("错误: 缺少文件参数");
            ExecutionOutput.WriteLine(Help);
            return 1;
        }

        var fileName = args[0];
        var debugMode = false;
        var scriptArgs = new List<string>();

        // 解析参数；其余（或 -- 之后的）实参作为脚本运行期 Args 传给程序。
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--")
            {
                for (var j = i + 1; j < args.Length; j++) scriptArgs.Add(args[j]);
                break;
            }

            if (args[i] == "--debug")
            {
                debugMode = true;
            }
            else
            {
                scriptArgs.Add(args[i]);
            }
        }

        // 验证文件扩展名
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext != ".o8c")
        {
            ExecutionOutput.WriteLine($"警告: 文件扩展名应为 .o8c，当前为: {ext}");
        }

        // 检查文件是否存在
        if (!File.Exists(fileName))
        {
            ExecutionOutput.WriteLine($"错误: 文件不存在: {fileName}");
            return 1;
        }

        var stopwatch = new Stopwatch();

        try
        {
            // 加载字节码文件
            stopwatch.Start();
            var bytecodeFile = BytecodeFile.LoadFromFile(fileName);
            stopwatch.Stop();
            var loadTime = stopwatch.Elapsed.TotalMilliseconds;

            ExecutionOutput.WriteLine($"已加载字节码文件: {fileName}");
            ExecutionOutput.WriteLine($"  函数数量: {bytecodeFile.Functions.Count}");
            ExecutionOutput.WriteLine($"  常量池大小: {bytecodeFile.ConstantPool.Count}");
            ExecutionOutput.WriteLine($"  全局变量数量: {bytecodeFile.GlobalVariables.Count}");
            ExecutionOutput.WriteLine();

            // 执行字节码
            stopwatch.Restart();
            var vm = new VirtualMachine(
                bytecodeFile,
                Path.GetDirectoryName(Path.GetFullPath(fileName)),
                StandardLibraryRegistry.DefaultCatalog,
                DslPluginRegistry.DefaultDirectory);
            using (ScriptArguments.Push(scriptArgs))
            {
                vm.Execute();
            }
            stopwatch.Stop();
            var executionTime = stopwatch.Elapsed.TotalMilliseconds;

            // 输出时间统计
            ExecutionOutput.WriteLine("\n------------------");
            ExecutionOutput.WriteLine($"Load Time : {loadTime}ms");
            ExecutionOutput.WriteLine($"Execution Time : {executionTime}ms");
            ExecutionOutput.WriteLine($"Total : {loadTime + executionTime}ms");

            return 0;
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            Console.ForegroundColor = ConsoleColor.Red;
            ExecutionOutput.WriteLine($"执行错误: {e.Message}");
            if (debugMode || IsDebugBuild)
            {
                ExecutionOutput.WriteLine($"错误类型: {e.GetType().Name}");
                ExecutionOutput.WriteLine($"堆栈跟踪: {e.StackTrace}");
            }
            Console.ResetColor();
            return 1;
        }
    }
}
