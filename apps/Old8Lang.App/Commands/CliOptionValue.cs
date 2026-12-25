namespace Old8Lang.App.Commands;

/// <summary>命令行选项的取值缺失或无效；由 <see cref="Program"/> 统一打印诊断并以退出码 1 结束。</summary>
internal sealed class CliOptionException(string message) : Exception(message);

/// <summary>执行类命令共用的选项取值读取。</summary>
internal static class CliOptionValue
{
    /// <summary>
    /// 读取 <paramref name="index"/> 处选项的值并把索引移到该值；没有值或紧跟另一个选项时视为缺失。
    /// </summary>
    public static string Require(IReadOnlyList<string> args, ref int index, string expected)
    {
        var option = args[index];
        if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[index + 1]) || IsOption(args[index + 1]))
        {
            throw new CliOptionException($"{option} 需要{expected}");
        }

        return args[++index];
    }

    public static CliOptionException Invalid(string option, string value, string allowed) =>
        new($"{option} 取值无效: {value}（可选: {allowed}）");

    private static bool IsOption(string value) => value.StartsWith("--", StringComparison.Ordinal) || value == "-D";
}
