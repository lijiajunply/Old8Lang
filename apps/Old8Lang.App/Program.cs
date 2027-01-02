using Old8Lang.App.Commands;
using Old8Lang.App.Testing;
using Old8Lang.App.Commands.Debug;
using Old8Lang.App.Commands.Profiler;
using Old8Lang.ExternProviders;
using Old8Lang.GuiLib.Avalonia;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.Modules.Official;
using Old8Lang.ProjectManagement;

using Old8Lang.AST.Visitor;

namespace Old8Lang.App;

/// <summary>
/// 应用程序入口点，使用基于 ICommand 的命令架构
/// </summary>
public abstract class Program
{
    private static readonly CommandRegistry CommandRegistry = new();

    /// <summary>
    /// 主入口点
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>应用程序退出码</returns>
    [STAThread]
    private static int Main(string[] args)
    {
        // 重定向到管道/文件时强制 UTF-8，避免 Windows OEM 代码页把中文输出成乱码。
        if (Console.IsOutputRedirected)
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false))
            {
                AutoFlush = true
            });
        }

        if (Console.IsErrorRedirected)
        {
            Console.SetError(new StreamWriter(Console.OpenStandardError(), new System.Text.UTF8Encoding(false))
            {
                AutoFlush = true
            });
        }

        try
        {
            return Run(args);
        }
        catch (CliOptionException e)
        {
            Console.WriteLine($"错误: {e.Message}");
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        // 提前解析全局调试选项并识别模板命令（new 无需加载所在项目的 DSL 插件或初始化执行后端）
        var debugEnabled = false;
        var logLevel = Compiler.Compiler.LogLevel.Info;
        var parsedArgs = ParseGlobalDebugAndLogOptions(args, ref debugEnabled, ref logLevel);

        if (parsedArgs.Length > 0 && parsedArgs[0].Equals("new", StringComparison.OrdinalIgnoreCase))
        {
            var newCmd = new NewCommand();
            return newCmd.Execute([.. parsedArgs.Skip(1)]);
        }

        // 应用组合根显式装配官方模块；语言核心本身不再引用扩展库程序集。
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        hostBuilder.UseGuiDesktop(new AvaloniaGuiDesktop());
        try
        {
            RegisterConfiguredDslPlugins(hostBuilder, parsedArgs);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            Console.WriteLine($"错误: DSL 插件配置无效: {e.Message}");
            return 1;
        }

        hostBuilder.Build().InstallAsDefault();

        // 注册所有命令
        RegisterCommands();

        // 调试模式下的默认参数设置
#if DEBUG
        if (args.Length == 0)
        {
            args =
            [
                "-vm",
                "/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/apps/Old8Lang.App/Ex/init.old8"
            ];
        }
#endif

        // 如果没有提供命令行参数，从控制台读取输入
        if (args.Length == 0)
        {
            Console.Write("请输入命令 (输入 -h 获取帮助): ");
            var input = Console.ReadLine();
            if (!string.IsNullOrEmpty(input))
            {
                args = input.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            }
        }

        // 重新解析普通命令行的调试和日志设置（保持普通命令原有任意位置 -d/-l 兼容）
        args = ParseDebugAndLogOptions(args, ref debugEnabled, ref logLevel);

        // 显式测试运行选项（--test-filter / --test-events / --test-junit / --test-run-id）从命令行移除并配置运行时会话
        args = ParseTestOptions(args, out var testOptions);
        TestModeSession.Configure(testOptions);
        args = ParseCoverageOption(args, out var coveragePath);
        CoverageSession.Configure(coveragePath);

        // 设置编译器的调试输出开关和日志级别
        Compiler.Compiler.DebugOutputEnabled = debugEnabled;
        Compiler.Compiler.CurrentLogLevel = logLevel;

        // 设置 PackageManager 的调试日志
        ProjectManagement.PackageManager.DebugEnabled = debugEnabled;

        // 交互式命令行模式
        if (args.Length == 0)
        {
            try
            {
                return RunInteractiveMode();
            }
            finally
            {
                PythonProvider.Shutdown();
            }
        }

        // 验证命令行参数
        if (args.Length < 1)
        {
            Console.WriteLine("错误: 缺少命令参数");
            Console.WriteLine("使用 -h 获取帮助");
            return 1;
        }

        // 获取命令名称
        var commandName = args[0];
        var commandArgs = args.Skip(1).ToArray();

        // 查找并执行命令
        var command = CommandRegistry.GetCommand(commandName);
        if (command != null)
        {
            try
            {
                var exitCode = command.Execute(commandArgs);
                return exitCode == 0 && CoverageSession.IsPending ? CoverageSession.ReportUnsupported() : exitCode;
            }
            catch (Exception e) when (e is not (CliOptionException or OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"命令执行错误: {e.Message}");
                Console.WriteLine($"错误类型: {e.GetType().Name}");
#if DEBUG
                Console.WriteLine($"堆栈跟踪: {e.StackTrace}");
#endif
                Console.ResetColor();
                return 1;
            }
            finally
            {
                PythonProvider.Shutdown();
            }
        }

        // 如果命令未找到，显示错误和帮助
        Console.WriteLine($"错误: 未知命令 '{commandName}'");
        Console.WriteLine("使用 -h 获取可用命令列表");
        return 1;
    }

    /// <summary>
    /// 按项目配置启用已还原的 DSL 插件；语法检查（-s）不实例化插件。
    /// </summary>
    private static void RegisterConfiguredDslPlugins(Old8HostBuilder hostBuilder, string[] args)
    {
        if (args.Length > 0 && (args[0] == "-s" || args[0].Equals("check", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var searchStart = ResolveProjectSearchStart(args);
        var projectRoot = ProjectConfig.FindProjectRoot(searchStart);
        if (projectRoot is null)
        {
            return;
        }

        var config = ProjectConfig.LoadFromDirectory(projectRoot);
        if (config is null || config.Old8Lang.Plugins.Count == 0)
        {
            return;
        }

        var dependencies = new List<Runtime.Dsl.DslPluginDependency>();
        foreach (var plugin in config.Old8Lang.Plugins)
        {
            var reference = config.References.FirstOrDefault(item =>
                string.Equals(item.PackageId, plugin.PackageId, StringComparison.Ordinal));
            if (reference is null)
            {
                throw new InvalidOperationException(
                    $"DSL 插件包 '{plugin.PackageId}' 未在项目 References 中声明版本。");
            }

            dependencies.Add(new Runtime.Dsl.DslPluginDependency(
                plugin.PackageId,
                reference.Version,
                plugin.EntryAssembly,
                plugin.EntryType));
        }

        DslPluginInstaller.Register(
            hostBuilder,
            dependencies,
            DslPluginInstaller.DefaultPackageRoots(projectRoot));
    }

    private static string ResolveProjectSearchStart(string[] args)
    {
        foreach (var arg in args)
        {
            if (arg.StartsWith('-'))
            {
                continue;
            }

            if (File.Exists(arg))
            {
                return Path.GetDirectoryName(Path.GetFullPath(arg)) ?? Environment.CurrentDirectory;
            }

            if (Directory.Exists(arg))
            {
                return Path.GetFullPath(arg);
            }
        }

        return Environment.CurrentDirectory;
    }

    /// <summary>
    /// 注册所有可用命令
    /// </summary>
    private static void RegisterCommands()
    {
        // 执行命令
        CommandRegistry.Register(new FromFileCommand());

        // IL 模式命令（-il），并保留 -c 作为别名以向后兼容
        var ilCommand = new CompilerCommand();
        CommandRegistry.Register(ilCommand);
        CommandRegistry.Register(new CommandAlias("-c", ilCommand, "IL 模式命令的别名（等价于 -il）"));

        // CLI DLL 编译输出命令（build-dll），别名 -dll / compile-dll
        var buildDllCommand = new BuildDllCommand();
        CommandRegistry.Register(buildDllCommand);
        CommandRegistry.Register(new CommandAlias("-dll", buildDllCommand, "build-dll 命令的别名"));
        CommandRegistry.Register(new CommandAlias("compile-dll", buildDllCommand, "build-dll 命令的别名"));

        CommandRegistry.Register(new SyntaxTestCommand());
        CommandRegistry.Register(new TestCommand());
        CommandRegistry.Register(new CheckCommand());
        CommandRegistry.Register(new RunCommand());
        CommandRegistry.Register(new SessionCommand());

        // 虚拟机命令
        CommandRegistry.Register(new VMCommand());
        CommandRegistry.Register(new CompileBytecodeCommand());
        CommandRegistry.Register(new ExecuteBytecodeCommand());

        // 信息命令
        var helpCommand = new HelpCommand();
        CommandRegistry.Register(helpCommand);
        CommandRegistry.Register(new CommandAlias("--help", helpCommand, "-h 命令的别名"));

        var versionCommand = new VersionCommand();
        CommandRegistry.Register(versionCommand);
        CommandRegistry.Register(new CommandAlias("-v", versionCommand, "-var 命令的别名"));
        CommandRegistry.Register(new CommandAlias("--version", versionCommand, "-var 命令的别名"));

        // 项目管理命令
        CommandRegistry.Register(new NewCommand());
        CommandRegistry.Register(new InitCommand());
        CommandRegistry.Register(new InstallCommand());
        CommandRegistry.Register(new RemoveCommand());
        CommandRegistry.Register(new RestoreCommand());
        CommandRegistry.Register(new ListCommand());
        CommandRegistry.Register(new SearchCommand());
        CommandRegistry.Register(new RegistryCommand());

        // 包打包和签名命令
        CommandRegistry.Register(new PackCommand());
        CommandRegistry.Register(new UnpackCommand());
        CommandRegistry.Register(new SignCommand());
        CommandRegistry.Register(new VerifyCommand());
        CommandRegistry.Register(new CertCommand());
        CommandRegistry.Register(new PublishCommand());

        // 环境管理命令
        CommandRegistry.Register(new EnvCommand());

        // 调试命令
        CommandRegistry.Register(new DebugStartCommand());
        CommandRegistry.Register(new DebugBreakpointCommand());
        CommandRegistry.Register(new DebugControlCommand());
        CommandRegistry.Register(new DapCommand());

        // 性能分析命令
        CommandRegistry.Register(new ProfileCommand());

        // 别名支持 - 直接注册别名指向相同命令实例
        var listCommand = new ListCommand();
        CommandRegistry.Register(listCommand);
        CommandRegistry.Register(new CommandAlias("ls", listCommand, "list 命令的别名"));
    }

    /// <summary>
    /// 仅解析位于子命令之前的前导全局调试选项，避免吞掉 new 等子命令的同名选项。
    /// </summary>
    private static string[] ParseGlobalDebugAndLogOptions(
        string[] args,
        ref bool debugEnabled,
        ref Old8Lang.Compiler.Compiler.LogLevel logLevel)
    {
        var index = 0;
        while (index < args.Length)
        {
            if (args[index] is "-d" or "--debug")
            {
                debugEnabled = true;
                logLevel = Compiler.Compiler.LogLevel.Debug;
                index++;
                continue;
            }

            if (args[index] is "-l" or "--log-level")
            {
                logLevel = ReadLogLevel(args, ref index, ref debugEnabled);
                index++;
                continue;
            }

            break;
        }

        return index == 0 ? args : args[index..];
    }

    /// <summary>
    /// 解析调试和日志选项
    /// </summary>
    /// <param name="testOptions">参数。</param>
    /// <param name="args">原始参数数组</param>
    /// <returns>处理后的参数数组</returns>
    private static string[] ParseTestOptions(string[] args, out TestRunOptions testOptions)
    {
        var filters = new List<string>();
        string? runId = null;
        string? eventsPath = null;
        string? junitPath = null;
        var enabled = false;
        var processed = new List<string>(args.Length);

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                // -- 之后保留给脚本运行期实参，不做 CLI 测试选项解析。
                for (var j = i; j < args.Length; j++) processed.Add(args[j]);
                break;
            }

            if (arg == "--test-filter" && i + 1 < args.Length)
            {
                filters.Add(args[++i]);
                enabled = true;
                continue;
            }

            if (arg == "--test-events" && i + 1 < args.Length)
            {
                eventsPath = args[++i];
                enabled = true;
                continue;
            }

            if (arg == "--test-junit" && i + 1 < args.Length)
            {
                junitPath = Path.GetFullPath(args[++i]);
                enabled = true;
                continue;
            }

            if (arg == "--test-run-id" && i + 1 < args.Length)
            {
                runId = args[++i];
                enabled = true;
                continue;
            }

            processed.Add(arg);
        }

        testOptions = new TestRunOptions(enabled, runId, filters, eventsPath, junitPath);
        return [.. processed];
    }

    /// <summary>
    /// 解析 --coverage &lt;文件&gt;，与测试选项一样可以出现在任意位置
    /// </summary>
    private static string[] ParseCoverageOption(string[] args, out string? reportPath)
    {
        var separatorIndex = Array.IndexOf(args, "--");
        var searchLength = separatorIndex >= 0 ? separatorIndex : args.Length;
        var index = Array.IndexOf(args, "--coverage", 0, searchLength);
        if (index < 0 || index + 1 >= args.Length)
        {
            reportPath = null;
            return args;
        }

        reportPath = Path.GetFullPath(args[index + 1]);
        return [.. args[..index], .. args[(index + 2)..]];
    }

    private static string[] ParseDebugAndLogOptions(string[] args, ref bool debugEnabled,
        ref Old8Lang.Compiler.Compiler.LogLevel logLevel)
    {
        var processedArgs = new List<string>(args);

        for (int i = 0; i < processedArgs.Count; i++)
        {
            if (processedArgs[i] == "--")
            {
                // -- 之后是脚本运行期实参，不再按 CLI 调试/日志选项处理。
                break;
            }

            if (processedArgs[i] is "-d" or "--debug")
            {
                debugEnabled = true;
                logLevel = Compiler.Compiler.LogLevel.Debug;
                processedArgs.RemoveAt(i);
                i--;
            }
            else if (processedArgs[i] is "-l" or "--log-level")
            {
                var valueIndex = i;
                logLevel = ReadLogLevel(processedArgs, ref valueIndex, ref debugEnabled);
                processedArgs.RemoveRange(i, 2);
                i--;
            }
        }

        return [.. processedArgs];
    }

    /// <summary>
    /// 读取 -l / --log-level 的取值；取 debug 时同时启用调试输出
    /// </summary>
    private static Compiler.Compiler.LogLevel ReadLogLevel(IReadOnlyList<string> args, ref int index, ref bool debugEnabled)
    {
        const string allowed = "error / warning / info / debug";
        var option = args[index];
        var value = CliOptionValue.Require(args, ref index, $"一个日志级别（{allowed}）");
        switch (value.ToLowerInvariant())
        {
            case "error":
                return Compiler.Compiler.LogLevel.Error;
            case "warning":
                return Compiler.Compiler.LogLevel.Warning;
            case "info":
                return Compiler.Compiler.LogLevel.Info;
            case "debug":
                debugEnabled = true;
                return Compiler.Compiler.LogLevel.Debug;
            default:
                throw CliOptionValue.Invalid(option, value, allowed);
        }
    }

    /// <summary>
    /// 运行交互式命令行模式
    /// </summary>
    /// <returns>退出码</returns>
    private static int RunInteractiveMode()
    {
        Console.WriteLine("\n========================================");
        Console.WriteLine("    Old8Lang 交互式命令行模式");
        Console.WriteLine("========================================");
        Console.WriteLine("输入 'exit' 退出");
        Console.WriteLine("输入 '-h' 获取帮助");
        Console.WriteLine("========================================\n");

        var interpreter = new LangInterpreter();

        while (true)
        {
            Console.Write("> ");
            var code = Console.ReadLine();
            if (string.IsNullOrEmpty(code)) continue;

            if (code == "exit")
            {
                Console.WriteLine("\n感谢使用 Old8Lang！");
                return 0;
            }

            if (code == "-h")
            {
                var helpCommand = CommandRegistry.GetCommand("-h");
                if (helpCommand != null)
                {
                    helpCommand.Execute([]);
                }

                continue;
            }

            // 检查是否为命令
            var parts = code.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0)
            {
                var command = CommandRegistry.GetCommand(parts[0]);
                if (command != null)
                {
                    var commandArgs = parts.Skip(1).ToArray();
                    try
                    {
                        command.Execute(commandArgs);
                        continue;
                    }
                    catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                    {
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine($"命令执行错误: {e.Message}");
                        Console.ResetColor();
                        continue;
                    }
                }
            }

            // 否则作为代码执行
            try
            {
                Console.ForegroundColor = ConsoleColor.Gray;
                var ast = interpreter.Build(code: code);
                ast.Accept(new InterpreterVisitor(interpreter.Manager));
            }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"执行错误: {e.Message}");
                Console.WriteLine($"错误类型: {e.GetType().Name}");
#if DEBUG
                Console.WriteLine($"堆栈跟踪: {e.StackTrace}");
#endif
            }
            finally
            {
                Console.ResetColor();
            }
        }
    }
}

/// <summary>
/// 命令别名实现，用于支持命令的短名称
/// </summary>
internal class CommandAlias(string name, ICommand targetCommand, string description) : ICommand
{
    public string Name { get; } = name;
    public string Description { get; } = description;
    public string Help { get; } = $"别名命令，等价于 '{targetCommand.Name}'";

    public int Execute(string[] args)
    {
        return targetCommand.Execute(args);
    }
}
