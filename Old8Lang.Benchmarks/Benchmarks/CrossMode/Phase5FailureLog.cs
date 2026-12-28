using System.Text.RegularExpressions;

namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

/// <summary>
/// 阶段 5 并发失败的共享安全诊断：一次失败一行，供 CI 日志直接定位。
/// 只写异常类型与消息，不写堆栈；凭据被遮盖，绝对路径只保留文件名。
/// </summary>
internal static class Phase5FailureLog
{
    internal const int MaxReasonLength = 512;
    private const int MaxInputLength = 8192;
    private const int MaxInnerExceptions = 3;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    private static readonly Regex StackTail = Create(@"\r?\n\s*at\s.*\z", RegexOptions.Singleline);

    private static readonly Regex UrlUserInfo = Create(@"(?<=://)[^/\s@]+@");

    private static readonly Regex BearerValue = Create(@"\b(Bearer|Basic)\s+[^\s""',;]+", RegexOptions.IgnoreCase);

    private static readonly Regex CredentialPair = Create(
        @"(?<![\w-])(?<key>[\w-]*(?:password|passwd|pwd|token|secret|api[-_]?key|access[-_]?key|authorization|credential)[\w-]*)[""']?\s*[:=]\s*(?:""[^""]*(?:""|$)|'[^']*(?:'|$)|(?:Bearer|Basic|Token)\s+[^\s;,&|]+|[^\s;,&|]+)",
        RegexOptions.IgnoreCase);

    private static readonly Regex QuotedPath = Create(
        @"(?<quote>[""'])(?:[A-Za-z]:[\\/]|\\\\|/)(?:[^""'\r\n]*[\\/])?(?<name>[^""'\\/\r\n]*)\k<quote>");

    private static readonly Regex WindowsPath = Create(
        @"(?:\b[A-Za-z]:[\\/]|\\\\)(?:[^\\/:*?""'<>|\r\n]*[\\/])*(?<name>[^\\/:*?""'<>|\s]*)");

    private static readonly Regex UnixPath = Create(
        @"(?<![\w.:/\\>])/(?:[^/""'|\r\n]*/)*(?<name>[^/\s""'|]*)");

    private static readonly Regex ControlOrSpaces = Create(@"[\s\p{Cc}]+");

    public static void Write(
        TextWriter writer,
        string stage,
        string label,
        int workers,
        long expected,
        long? actual,
        Exception exception,
        string? safeReason = null)
    {
        var mismatch = exception as MessageCountMismatchException;
        WriteLine(writer, stage, label, workers, expected, mismatch?.Actual ?? actual,
            exception.GetType().Name, safeReason ?? Reason(exception));
    }

    public static void WriteMismatch(
        TextWriter writer, string stage, string label, int workers, long expected, long actual) =>
        WriteLine(writer, stage, label, workers, expected, actual, "CountMismatch", $"FAIL ({actual}/{expected})");

    /// <summary>压成单行、遮盖凭据与绝对路径并限长。</summary>
    internal static string Sanitize(string message) => Sanitize(message, Transform);

    internal static string Sanitize(string message, Func<string, string> transform)
    {
        try
        {
            // Bound work before matching; never fall back to the original input.
            var bounded = message.Length <= MaxInputLength ? message : message[..MaxInputLength];
            var text = transform(bounded);
            return text.Length <= MaxReasonLength ? text : string.Concat(text.AsSpan(0, MaxReasonLength - 3), "...");
        }
        catch (Exception error) when (IsNonFatal(error))
        {
            return "Failure reason unavailable";
        }
    }

    private static string Transform(string text)
    {
        text = StackTail.Replace(text, string.Empty);
        text = UrlUserInfo.Replace(text, "***@");
        text = CredentialPair.Replace(text, "${key}=***");
        text = BearerValue.Replace(text, "$1 ***");
        text = QuotedPath.Replace(text, "${quote}<path>/${name}${quote}");
        text = WindowsPath.Replace(text, "<path>/${name}");
        text = UnixPath.Replace(text, "<path>/${name}");
        return ControlOrSpaces.Replace(text, " ").Trim();
    }

    internal static bool IsNonFatal(Exception error) =>
        error is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    internal static string Reason(Exception exception)
    {
        try
        {
            return Sanitize(Describe(exception));
        }
        catch (Exception error) when (IsNonFatal(error))
        {
            return "Failure reason unavailable";
        }
    }

    // Sanitization precedes Markdown escaping; HTML entities cannot create table columns or rows.
    internal static string Markdown(string safeReason) => safeReason.Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("|", "/", StringComparison.Ordinal);

    internal static void TryWriteLine(TextWriter writer, string line)
    {
        try
        {
            writer.WriteLine(line);
            writer.Flush();
        }
        catch (Exception error) when (IsNonFatal(error))
        {
            // Diagnostics must not replace the measurement result or prevent later cases/reporting.
        }
    }

    private static void WriteLine(
        TextWriter writer, string stage, string label, int workers, long expected, long? actual, string type, string reason)
    {
        var actualText = actual is { } value ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "n/a";
        TryWriteLine(writer, FormattableString.Invariant(
            $"[Phase5][FAIL] stage={stage} label={Sanitize(label)} workers={workers} expected={expected} actual={actualText} type={type} reason={Sanitize(reason)}"));
    }

    private static string Describe(Exception exception)
    {
        if (exception is not AggregateException aggregate)
        {
            return Bound(exception.Message);
        }

        var shown = new List<string>(MaxInnerExceptions);
        var leaves = 0;
        var visited = 0;
        var truncated = false;
        Visit(aggregate, 0);
        var suffix = truncated ? " (+more)" : leaves > MaxInnerExceptions ? $" (+{leaves - MaxInnerExceptions})" : string.Empty;
        return string.Join("; ", shown) + suffix;

        void Visit(Exception current, int depth)
        {
            if (++visited > 64 || depth > 16) { truncated = true; return; }
            if (current is AggregateException nested)
            {
                foreach (var inner in nested.InnerExceptions)
                {
                    Visit(inner, depth + 1);
                    if (truncated) break;
                }
                return;
            }

            leaves++;
            if (shown.Count < MaxInnerExceptions) shown.Add($"{current.GetType().Name}: {Bound(current.Message)}");
        }
    }

    private static string Bound(string text) => text.Length <= MaxInputLength ? text : text[..MaxInputLength];

    private static Regex Create(string pattern, RegexOptions options = RegexOptions.None) =>
        new(pattern, options | RegexOptions.CultureInvariant, MatchTimeout);
}

/// <summary>并发消息数与期望不符；报告消息沿用既有格式。</summary>
internal sealed class MessageCountMismatchException(long expected, long actual)
    : InvalidOperationException($"并发消息丢失: 期望 {expected}, 实际 {actual}")
{
    public long Expected { get; } = expected;

    public long Actual { get; } = actual;
}
