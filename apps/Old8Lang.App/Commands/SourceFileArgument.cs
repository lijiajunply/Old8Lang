using System.Text.RegularExpressions;

namespace Old8Lang.App.Commands;

/// <summary>
/// 执行类命令的文件参数。<c>-f</c> 也接受源码文本，因此只有明确是路径的参数才报告文件不存在。
/// </summary>
internal static partial class SourceFileArgument
{
    /// <summary>参数是路径但文件不存在时打印诊断并返回 true。</summary>
    public static bool ReportIfMissing(string argument)
    {
        if (Apis.FindFile(argument) is not null || !IsPath(argument))
        {
            return false;
        }

        ExecutionOutput.WriteLine($"错误: 文件不存在: {argument}");
        return true;
    }

    private static bool IsPath(string argument) =>
        Path.GetExtension(argument).ToLowerInvariant() is ".old8" or ".ol"
            ? !SourceTextPattern().IsMatch(argument)
            : PlainPathPattern().IsMatch(argument);

    /// <summary>以脚本扩展名结尾、但其实是源码的文本：多行、赋值、字符串或行尾注释。</summary>
    [GeneratedRegex(@"[\r\n""]|<-|(?:^|[\s;)}])//")]
    private static partial Regex SourceTextPattern();

    /// <summary>不含空白与运算符、且带目录分隔符或点号的单个路径。</summary>
    [GeneratedRegex(@"\A(?!//)(?=.*[./\\])[\p{L}\p{N}_.~/\\:-]+(?<!--)\z")]
    private static partial Regex PlainPathPattern();
}
