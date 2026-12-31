using Old8Lang.Semantic;
using Old8Lang.LangParser;

namespace Old8Lang.App.Commands;

/// <summary>
/// 语法测试命令（-s 保持纯解析：不加载插件、不执行脚本、不产生文件/外部进程副作用）。
/// </summary>
public class SyntaxTestCommand : ICommand
{
    public string Name => "-s";
    public string Description => "对指定的 .old8 或 .ol 文件进行语法测试（纯解析）";
    public string Help => "使用: Old8Lang.App -s <文件名> [-D SYMBOL] ...";

    public int Execute(string[] args)
    {
        if (args.Length < 1)
        {
            ExecutionOutput.WriteLine("错误: 缺少文件参数");
            ExecutionOutput.WriteLine(Help);
            return 1;
        }

        var ext = Path.GetExtension(args[0]).ToLowerInvariant();
        if (ext is not ".old8" and not ".ol")
        {
            ExecutionOutput.WriteLine($"不支持的文件扩展名: {ext}，仅支持 .old8 和 .ol 文件");
            return 1;
        }

        if (SourceFileArgument.ReportIfMissing(args[0]))
        {
            return 1;
        }

        try
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var code = Apis.FromFile(args[0]);
            var uri = TypeCheckConfig.ToFileUri(args[0]);
            var symbols = new List<string>();
            for (var i = 1; i < args.Length; i++)
            {
                if (args[i] == "-D" && i + 1 < args.Length)
                {
                    symbols.Add(args[++i]);
                }
            }
            var parsed = StaticSemanticFrontend.Parse(code, uri, args[0], new PreprocessorSymbols(symbols));
            stopwatch.Stop();
            var parseTime = stopwatch.Elapsed.TotalMilliseconds;

            if (parsed.Error is not null || parsed.Ast is null)
            {
                if (parsed.Error is not null)
                {
                    var line = Math.Max(1, parsed.Error.Line);
                    var column = Math.Max(1, parsed.Error.Column + 1);
                    var fullPath = Path.GetFullPath(args[0]);
                    var message = parsed.Error.Message.Split('\n', '\r')[0];
                    var diagnosticLine = $"[Old8Lang] {fullPath}({line}:{column}): [{parsed.Error.Code}] {message}";
                    if (Environment.GetEnvironmentVariable("OLD8_EDITOR_DIAGNOSTICS") == "1")
                    {
                        ExecutionOutput.ErrorWriteLine(diagnosticLine);
                    }
                    else
                    {
                        ExecutionOutput.WriteLine(diagnosticLine);
                    }
                }
                else
                {
                    ExecutionOutput.WriteLine("解析失败：未生成 AST");
                }

                return 1;
            }

            ExecutionOutput.WriteLine(
                $"------------------\nSyntax Test Result\nParser Build Time : {parseTime}ms\n------------------");
            ExecutionOutput.WriteLine(parsed.Ast.ToCode());

            return 0;
        }
#if DEBUG
        catch (Exception e)
        {
            EditorDiagnostic.Report(e, args[0]);
            throw;
        }
#else
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            EditorDiagnostic.Report(e, args[0]);
            ExecutionOutput.WriteLine(e.Message);
            return 1;
        }
#endif
    }
}
