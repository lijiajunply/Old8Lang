using Old8Lang.ProjectManagement;

namespace Old8Lang.App.Commands;

/// <summary>
/// 运行命令 - 智能运行文件或项目
/// </summary>
public class RunCommand : ICommand
{
    public string Name => "run";
    public string Description => "智能运行文件或项目";
    public string Help => @"使用方法:
  Old8Lang.App run [script-name]              - 运行项目中的脚本
  Old8Lang.App run [-s|-f|-il|-vm] <file>    - 使用指定模式运行文件
  Old8Lang.App run <file>                     - 使用项目配置或解释模式运行文件

参数说明:
  script-name    - 项目配置中定义的脚本名称
  -s             - 语法检查模式
  -f             - 解释执行模式（默认）
  -il            - IL 模式（-c 为其等价别名）
  -vm            - 虚拟机模式
  <file>         - 要运行的文件路径

项目模式:
  - 自动检测项目配置 (o8package.json)
  - 根据项目配置中的 runtime 设置选择运行模式
  - 支持项目脚本定义";

    public int Execute(string[] args)
    {
        // 检查帮助参数
        if (args.Length >= 1 && (args[0] == "--help" || args[0] == "-h"))
        {
            ExecutionOutput.WriteLine(Help);
            return 0;
        }

        try
        {
            // 检测是否在项目中
            var currentDir = Directory.GetCurrentDirectory();
            var projectRoot = ProjectConfig.FindProjectRoot(currentDir);
            var isProject = projectRoot != null;

            if (args.Length == 0)
            {
                ExecutionOutput.WriteLine("错误: 缺少参数");
                ExecutionOutput.WriteLine(Help);
                return 1;
            }

            // 检查第一个参数是否是文件路径
            var firstArg = args[0];
            var isFilePath = File.Exists(firstArg) && 
                           (Path.GetExtension(firstArg).ToLowerInvariant() == ".old8" || 
                            Path.GetExtension(firstArg).ToLowerInvariant() == ".ol");

            if (isProject && !isFilePath && args.Length >= 1)
            {
                // 项目模式 - 第一个参数是脚本名称
                return RunProjectMode(projectRoot!, args);
            }
            else
            {
                // 文件模式或项目中的文件运行
                return RunFileMode(args);
            }
        }
#if DEBUG
        // ReSharper disable once RedundantCatchClause
        catch (Exception)
        {
            throw;
        }
#else
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            ExecutionOutput.WriteLine($"运行错误: {e.Message}");
            return 1;
        }
#endif
    }

    /// <summary>
    /// 项目模式运行
    /// </summary>
    private int RunProjectMode(string projectRoot, string[] args)
    {
        var config = ProjectConfig.LoadFromDirectory(projectRoot);
        if (config == null)
        {
            ExecutionOutput.WriteLine("错误: 无法加载项目配置");
            return 1;
        }

        // 检查第一个参数是否为脚本名称
        var scriptName = args[0];
        
        // 检查是否为模式参数（-s, -f, -il, -c）
        if (scriptName.StartsWith("-"))
        {
            // 这是文件模式，不是脚本名称
            return RunFileMode(args);
        }

        // 检查是否有该脚本
        if (!config.Scripts.TryGetValue(scriptName, out var scriptCommand))
        {
            ExecutionOutput.WriteLine($"错误: 脚本 '{scriptName}' 未在项目配置中定义");
            ExecutionOutput.WriteLine($"可用脚本: {string.Join(", ", config.Scripts.Keys)}");
            return 1;
        }

        // 执行脚本命令
        ExecutionOutput.WriteLine($"运行脚本: {scriptName}");
        ExecutionOutput.WriteLine($"命令: {scriptCommand}");
        
        // 解析脚本命令参数
        var scriptArgs = ParseScriptCommand(scriptCommand, [.. args.Skip(1)]);
        (scriptArgs, var scriptGuiBackend, var scriptGuiPort, var scriptNoOpen) = GuiOptions.Parse(scriptArgs);
        SwitchingGuiDesktop.Active?.ApplyScriptDefaults(scriptGuiBackend, scriptGuiPort, scriptNoOpen);

        // 自动剥离历史模板或用户手写的前导 CLI 命令名（old8lang / Old8Lang.App）
        if (scriptArgs.Length > 0 && IsCliExecutablePrefix(scriptArgs[0]))
        {
            scriptArgs = [.. scriptArgs.Skip(1)];
        }

        if (scriptArgs.Length == 0)
        {
            ExecutionOutput.WriteLine($"错误: 脚本 '{scriptName}' 的命令内容为空");
            return 1;
        }

        // 执行脚本命令
        var commandName = scriptArgs[0];
        var commandArgs = scriptArgs.Skip(1).ToArray();

        // 获取命令实例
        ICommand? command = commandName switch
        {
            "-s" => new SyntaxTestCommand(),
            "-f" => new FromFileCommand(),
            "-il" or "-c" or "compile" => new CompilerCommand(),
            "-vm" => new VMCommand(),
            "build-dll" or "-dll" or "compile-dll" => new BuildDllCommand(),
            "run" => new RunCommand(),
            _ => null
        };

        if (command == null)
        {
            ExecutionOutput.WriteLine($"错误: 脚本中的命令 '{commandName}' 未找到或不支持");
            return 1;
        }

        return command.Execute(commandArgs);
    }

    /// <summary>
    /// 文件模式运行
    /// </summary>
    private int RunFileMode(string[] args)
    {
        string mode;
        string filePath;
        int trailingArgsStart;

        // 检测是否在项目中以获取默认运行模式
        var currentDir = Directory.GetCurrentDirectory();
        var projectRoot = ProjectConfig.FindProjectRoot(currentDir);
        var projectConfig = projectRoot != null ? ProjectConfig.LoadFromDirectory(projectRoot) : null;

        if (args.Length >= 1 && args[0] == "--mode")
        {
            var modeIndex = 0;
            var modeName = CliOptionValue.Require(args, ref modeIndex, "一个运行模式（f / il / vm / s）");
            mode = modeName.ToLowerInvariant() switch
            {
                "f" or "interpreter" => "-f",
                "il" or "c" or "compiler" => "-il",
                "vm" or "bytecode" => "-vm",
                "s" or "syntax" => "-s",
                _ => throw CliOptionValue.Invalid("--mode", modeName, "f / il / vm / s")
            };
            if (args.Length < 3)
            {
                ExecutionOutput.WriteLine("错误: 缺少文件参数");
                ExecutionOutput.WriteLine(Help);
                return 1;
            }

            filePath = args[2];
            trailingArgsStart = 3;
        }
        else if (args.Length == 1)
        {
            // 只有一个参数，假设是文件路径
            filePath = args[0];
            trailingArgsStart = 1;

            // 如果在项目中，使用项目配置的运行时模式
            mode = ResolveDefaultMode(projectConfig);
        }
        else if (args.Length >= 2)
        {
            // 第一个参数是模式，第二个是文件路径
            mode = args[0];
            filePath = args[1];
            trailingArgsStart = 2;

            // 验证模式参数
            if (mode is not "-s" and not "-f" and not "-il" and not "-c" and not "-vm")
            {
                // 第一个参数不是模式参数，假设是文件路径，使用项目配置或默认模式
                filePath = args[0];
                trailingArgsStart = 1;

                // 如果在项目中，使用项目配置的运行时模式
                mode = ResolveDefaultMode(projectConfig);
            }
        }
        else
        {
            ExecutionOutput.WriteLine("错误: 缺少文件参数");
            ExecutionOutput.WriteLine(Help);
            return 1;
        }

        // 验证文件是否存在
        if (!File.Exists(filePath))
        {
            ExecutionOutput.WriteLine($"错误: 文件 '{filePath}' 不存在");
            return 1;
        }

        // 验证文件扩展名
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is not ".old8" and not ".ol")
        {
            ExecutionOutput.WriteLine($"错误: 不支持的文件扩展名 '{ext}'，仅支持 .old8 和 .ol 文件");
            return 1;
        }

        // 根据模式执行相应的命令
        ICommand? command = mode switch
        {
            "-s" => new SyntaxTestCommand(),
            "-f" => new FromFileCommand(),
            "-il" or "-c" => new CompilerCommand(),
            "-vm" => new VMCommand(),
            _ => null
        };

        if (command == null)
        {
            ExecutionOutput.WriteLine($"错误: 不支持的模式 '{mode}'");
            return 1;
        }

        string[] commandArgs = trailingArgsStart < args.Length
            ? [filePath, .. args[trailingArgsStart..]]
            : [filePath];
        return command.Execute(commandArgs);
    }

    private static bool IsCliExecutablePrefix(string token)
    {
        return token.Equals("old8lang", StringComparison.OrdinalIgnoreCase)
            || token.Equals("old8lang.app", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 按项目配置解析默认运行模式；未知或缺失时回退解释模式。
    /// </summary>
    /// <remarks>
    /// runtime 取值为 "il"/"vm"；旧值 "compiler"/"bytecode" 继续识别，以兼容既有项目配置。
    /// </remarks>
    private static string ResolveDefaultMode(ProjectConfig? config)
    {
        var runtime = config?.Old8Lang?.Runtime?.Trim().ToLowerInvariant();
        return runtime switch
        {
            "il" or "compiler" => "-il",
            "vm" or "bytecode" => "-vm",
            _ => "-f"
        };
    }

    /// <summary>
    /// 解析脚本命令，支持参数替换
    /// </summary>
    private string[] ParseScriptCommand(string scriptCommand, string[] additionalArgs)
    {
        // 简单的参数替换实现
        var parts = scriptCommand.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>();

        foreach (var part in parts)
        {
            if (part is "$@" or "$*")
            {
                // $@ 和 $* 表示所有额外参数
                result.AddRange(additionalArgs);
            }
            else if (part.StartsWith("$") && part.Length > 1)
            {
                // $1, $2 等位置参数
                if (int.TryParse(part[1..], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var index) && index > 0 &&
                index <= additionalArgs.Length)
                {
                    result.Add(additionalArgs[index - 1]);
                }
            }
            else
            {
                result.Add(part);
            }
        }

        return [.. result];
    }
}