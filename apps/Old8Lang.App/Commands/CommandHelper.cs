using Old8Lang.Runtime;
using Old8Lang.ProjectManagement;

namespace Old8Lang.App.Commands;

/// <summary>
/// 命令工具类
/// </summary>
public static class CommandHelper
{
    /// <summary>
    /// 查找项目根目录
    /// </summary>
    public static string? FindProjectRoot()
    {
        var currentDir = Directory.GetCurrentDirectory();
        return ProjectConfig.FindProjectRoot(currentDir);
    }

    /// <summary>
    /// 加载项目配置
    /// </summary>
    public static ProjectConfig? LoadProjectConfig()
    {
        var projectRoot = FindProjectRoot();
        if (projectRoot == null)
            return null;

        return ProjectConfig.LoadFromDirectory(projectRoot);
    }

    /// <summary>
    /// 打印成功消息
    /// </summary>
    public static void PrintSuccess(string message)
    {
        Console.ForegroundColor = ConsoleColor.Green;
        ExecutionOutput.WriteLine($"✓ {message}");
        Console.ResetColor();
    }

    /// <summary>
    /// 打印错误消息
    /// </summary>
    public static void PrintError(string message)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        ExecutionOutput.WriteLine($"✗ {message}");
        Console.ResetColor();
    }

    /// <summary>
    /// 打印警告消息
    /// </summary>
    public static void PrintWarning(string message)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        ExecutionOutput.WriteLine($"⚠ {message}");
        Console.ResetColor();
    }

    /// <summary>
    /// 打印信息消息
    /// </summary>
    public static void PrintInfo(string message)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        ExecutionOutput.WriteLine($"ℹ {message}");
        Console.ResetColor();
    }

    /// <summary>
    /// 从用户读取输入
    /// </summary>
    public static string? ReadLine(string prompt, string? defaultValue = null)
    {
        if (defaultValue != null)
        {
            ExecutionOutput.Write($"{prompt} ({defaultValue}): ");
        }
        else
        {
            ExecutionOutput.Write($"{prompt}: ");
        }

        var input = Console.ReadLine();
        return string.IsNullOrWhiteSpace(input) ? defaultValue : input;
    }

    /// <summary>
    /// 从用户读取是/否
    /// </summary>
    public static bool ReadYesNo(string prompt, bool defaultValue = true)
    {
        var defaultStr = defaultValue ? "Y/n" : "y/N";
        ExecutionOutput.Write($"{prompt} ({defaultStr}): ");

        var input = Console.ReadLine()?.Trim().ToLower();

        if (string.IsNullOrEmpty(input))
            return defaultValue;

        return input == "y" || input == "yes";
    }

    /// <summary>
    /// 读取选项值：返回任一选项名后随的第一个参数，未找到返回 null。
    /// </summary>
    public static string? GetOptionValue(string[] args, params string[] optionNames)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (optionNames.Contains(args[i]) && i + 1 < args.Length)
            {
                return args[i + 1];
            }
        }

        return null;
    }

    /// <summary>
    /// 取第一个非选项参数作为包文件路径，未找到返回 null。
    /// </summary>
    public static string? GetPackagePath(string[] args)
    {
        foreach (var arg in args)
        {
            if (!arg.StartsWith("-"))
            {
                return arg;
            }
        }

        return null;
    }

    /// <summary>
    /// 从控制台读取密码：回显星号，回车结束，空输入返回 null。
    /// </summary>
    public static string? ReadPassword()
    {
        var password = string.Empty;
        ConsoleKeyInfo key;

        do
        {
            key = Console.ReadKey(true);

            if (key.Key == ConsoleKey.Backspace && password.Length > 0)
            {
                password = password[..^1];
                ExecutionOutput.Write("\b \b");
            }
            else if (!char.IsControl(key.KeyChar))
            {
                password += key.KeyChar;
                ExecutionOutput.Write("*");
            }
        } while (key.Key != ConsoleKey.Enter);

        ExecutionOutput.WriteLine();
        return string.IsNullOrEmpty(password) ? null : password;
    }
}
