using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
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

    /// <summary>每次开始执行 loop 或 wait 时追加一行，用来证明请求确实正在执行</summary>
    public const string EnteredFile = "entered.txt";

    /// <summary>单次进入事件完成追加后原子发布的不可变就绪标记前缀、后缀与匹配模式</summary>
    public const string EnteredReadyPrefix = "entered.ready.";
    public const string EnteredReadySuffix = ".marker";
    public const string EnteredReadyPattern = "entered.ready.*.marker";

    private static readonly TimeSpan EnteredMutexTimeout = TimeSpan.FromSeconds(15);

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
                MarkEntered();
                while (true)
                {
                    Thread.Sleep(10);
                }
            case "wait":
                MarkEntered();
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

    public static string FormatEnteredReadyMarkerFileName(long generation, int processId, long startTimeUtcTicks, string nonce) =>
        $"{EnteredReadyPrefix}{generation:D10}.{processId}.{startTimeUtcTicks}.{nonce}{EnteredReadySuffix}";

    private static void MarkEntered()
    {
        using var currentProcess = Process.GetCurrentProcess();
        var processId = currentProcess.Id;
        var startTimeUtcTicks = currentProcess.StartTime.ToUniversalTime().Ticks;
        var enteredPath = Path.Combine(PackageDirectory, EnteredFile);

        using var mutex = new Mutex(initiallyOwned: false, name: GetEnteredMutexName(PackageDirectory));
        var acquired = false;
        try
        {
            acquired = mutex.WaitOne(EnteredMutexTimeout);
            if (!acquired)
            {
                throw new TimeoutException($"等待进入标记互斥锁超时: {PackageDirectory}");
            }

            var nextGeneration = ReadExistingEnteredLineCount(enteredPath) + 1;

            var line = Encoding.UTF8.GetBytes($"{processId}\n");
            using (var stream = new FileStream(enteredPath, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                stream.Write(line.AsSpan());
                stream.Flush();
            }

            var nonce = Guid.NewGuid().ToString("N");
            var tempPath = Path.Combine(PackageDirectory, $".entered-ready.tmp.{nextGeneration}.{processId}.{nonce}");
            var readyPath = Path.Combine(
                PackageDirectory,
                FormatEnteredReadyMarkerFileName(nextGeneration, processId, startTimeUtcTicks, nonce));
            var payload = Encoding.UTF8.GetBytes($"{nextGeneration}:{processId}:{startTimeUtcTicks}\n");

            try
            {
                using (var tempStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    tempStream.Write(payload.AsSpan());
                    tempStream.Flush();
                }

                File.Move(tempPath, readyPath, overwrite: false);
            }
            catch
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 保留原始发布异常，不覆盖失败原因。
                }

                throw;
            }
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
            throw;
        }
        finally
        {
            if (acquired)
            {
                mutex.ReleaseMutex();
            }
        }
    }

    private static long ReadExistingEnteredLineCount(string enteredPath)
    {
        if (!File.Exists(enteredPath))
        {
            return 0;
        }

        string text;
        using (var stream = new FileStream(enteredPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            text = reader.ReadToEnd();
        }

        if (text.Length == 0)
        {
            return 0;
        }

        if (text[^1] != '\n')
        {
            throw new InvalidDataException($"进入历史文件不完整（缺少末尾换行）: {enteredPath}");
        }

        long count = 0;
        var remaining = text.AsSpan(0, text.Length - 1);
        while (true)
        {
            var separator = remaining.IndexOf('\n');
            var line = separator >= 0 ? remaining[..separator] : remaining;
            if (line.EndsWith("\r", StringComparison.Ordinal))
            {
                line = line[..^1];
            }

            if (!int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
            {
                throw new InvalidDataException($"进入历史文件包含无效进程编号: {enteredPath}");
            }

            count++;
            if (separator < 0)
            {
                return count;
            }

            remaining = remaining[(separator + 1)..];
        }
    }

    private static string GetEnteredMutexName(string packageDirectory)
    {
        var fullPath = Path.GetFullPath(packageDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var canonical = OperatingSystem.IsLinux() ? fullPath : fullPath.ToUpperInvariant();
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return $"o8-dsl-entered-{hash[..32]}";
    }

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
