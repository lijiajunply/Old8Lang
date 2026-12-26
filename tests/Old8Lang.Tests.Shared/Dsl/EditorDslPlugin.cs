using System.Diagnostics;
using System.Text;
using Old8Lang.Runtime.Dsl;

namespace Old8Lang.Tests.Shared.Dsl;

/// <summary>
/// 提供编辑器功能的测试插件。加载和执行都会在插件包目录留下记录，用来证明何时加载、是否执行过；
/// 正文以指令开头时模拟各种故障
/// </summary>
public sealed class EditorDslPluginFactory : IDslPluginFactory, IDslLanguageService
{
    public const string LoadedFile = "loaded.txt";
    public const string ExecutedFile = "executed.txt";
    public const string VersionFile = "version.txt";

    private static readonly string PackageDirectory =
        Path.GetDirectoryName(typeof(EditorDslPluginFactory).Assembly.Location) ?? "";

    private readonly string _version;

    public EditorDslPluginFactory()
    {
        File.AppendAllText(Path.Combine(PackageDirectory, LoadedFile), $"{Environment.ProcessId}\n");
        var version = Path.Combine(PackageDirectory, VersionFile);
        _version = File.Exists(version) ? File.ReadAllText(version) : "v1";
        Console.WriteLine("插件加载时打印的内容不能影响协议");
    }

    public DslPluginDescriptor Descriptor { get; } =
        new("test.editor", "1.0.0", DslPluginDescriptor.CurrentContractMajorVersion, ["edit"]);

    public IDslPluginExecution CreateExecution()
    {
        File.AppendAllText(Path.Combine(PackageDirectory, ExecutedFile), "created\n");
        return new Execution();
    }

    public IReadOnlyList<DslTextDiagnostic> Analyze(DslTextDocument document, CancellationToken token)
    {
        switch (document.Text.Split('\n')[0].Trim())
        {
            case "loop":
                while (true)
                {
                    Thread.Sleep(10);
                }
            case "wait":
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                break;
            case "crash":
                Process.GetCurrentProcess().Kill();
                break;
            case "throw":
                throw new InvalidOperationException("插件内部错误");
            case "huge":
                return [new DslTextDiagnostic("HUGE", new string('x', 5 * 1024 * 1024), new DslTextPosition(1, 0))];
            case "raw":
                using (var output = Console.OpenStandardOutput())
                {
                    output.Write(Encoding.UTF8.GetBytes("这不是协议内容\n"));
                }

                break;
            case "outside":
                return
                [
                    new DslTextDiagnostic("AFTER", "超出末尾", new DslTextPosition(999, 999)),
                    new DslTextDiagnostic("BEFORE", "超出开头", new DslTextPosition(-5, -5), new DslTextPosition(1, 3))
                ];
        }

        return
        [
            .. Find(document.Text, "bad").Select(start => new DslTextDiagnostic(
                "BAD", $"{_version}: 不允许 bad", start, start with { Column = start.Column + 3 }, DslDiagnosticSeverity.Warning))
        ];
    }

    public IReadOnlyList<DslCompletion> Complete(DslTextDocument document, DslTextPosition position, CancellationToken token) =>
        [new DslCompletion($"at-{position.Line}-{position.Column}", "inserted", Path.GetFileName(document.SourceFile), "**说明**")];

    public DslHover Hover(DslTextDocument document, DslTextPosition position, CancellationToken token) =>
        new($"hover {position.Line}:{position.Column}");

    public IReadOnlyList<DslToken> Tokenize(DslTextDocument document, CancellationToken token) =>
    [
        .. Find(document.Text, "bad").SelectMany(start => new[]
        {
            new DslToken(start, 3, "keyword"), new DslToken(start, 3, "function"), new DslToken(start, 3, "不存在的种类")
        })
    ];

    private static IEnumerable<DslTextPosition> Find(string text, string word)
    {
        foreach (var (index, line) in text.Split('\n').Index())
        {
            for (var column = line.IndexOf(word, StringComparison.Ordinal);
                 column >= 0;
                 column = line.IndexOf(word, column + 1, StringComparison.Ordinal))
            {
                yield return new DslTextPosition(index + 1, column);
            }
        }
    }

    private sealed class Execution : IDslPluginExecution
    {
        public DslPluginResult Execute(DslPluginRequest request) => new(request.Body);
    }
}
