namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 环境文件可用键提示与诊断的模型。
/// </summary>
public sealed class EnvEntry
{
    public required int FirstLineNumber { get; init; }
    public required int LastLineNumber { get; init; }
    public required int FullStartOffset { get; init; }
    public required int FullEndOffset { get; init; }
    public required string Key { get; init; }
    public required int KeyStartOffset { get; init; }
    public required int KeyEndOffset { get; init; }
    public required string RawValue { get; init; }
    public required string Value { get; init; }
    public required char? Quote { get; init; }
    public required int ValueStartOffset { get; init; }
    public required int ValueEndOffset { get; init; }
    public required string? Comment { get; init; }
    public required bool IsSupported { get; init; }
    public required bool IsMultiline { get; init; }

    public int LineNumber => FirstLineNumber;
}

public sealed record EnvDiagnostic(
    int LineNumber,
    int StartColumn,
    int Length,
    int Severity,
    string Message,
    string? Key);

/// <summary>
/// 环境文件逐行解析结果：按行记录源区间、键、引号、原始值、注释与换行，供表单局部编辑。
/// <c>.old8env</c> 与通用 <c>.env</c> 语义不同：前者不做行尾注释剥离（值内 <c>#</c> 保留），
/// 后者支持引号与引号外空白后的行尾注释。无法无损解析/写回的多行内容整体保留并标记为不支持表单编辑。
/// </summary>
public sealed class EnvDocument
{
    private readonly Dictionary<string, List<int>> _duplicateLines = new(StringComparer.Ordinal);

    public required IReadOnlyList<EnvEntry> Entries { get; init; }
    public required IReadOnlyList<EnvDiagnostic> Diagnostics { get; init; }
    public required bool IsOld8EnvFormat { get; init; }
    public required string NewLine { get; init; }

    public IReadOnlyList<int> GetDuplicateLines(string key)
        => _duplicateLines.TryGetValue(key, out var lines) ? lines : [];

    public bool HasDuplicates => _duplicateLines.Count > 0;

    public static EnvDocument Parse(string text, bool isOld8EnvFormat)
    {
        var entries = new List<EnvEntry>();
        var diagnostics = new List<EnvDiagnostic>();
        var lines = EnumerateLines(text);
        var newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var trimmed = line.Content.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var eq = FindTopLevelEquals(line.Content);
            if (eq < 0)
            {
                diagnostics.Add(new EnvDiagnostic(
                    line.LineNumber, 0, line.Content.Length, 1,
                    "缺少等号：环境变量行应为 KEY=value 形式（需要多行内容请使用源码模式）", null));
                continue;
            }

            var keyRaw = line.Content[..eq];
            var key = keyRaw.Trim();
            var keyStart = line.StartOffset + keyRaw.IndexOf(key, StringComparison.Ordinal);
            var keyEnd = keyStart + key.Length;

            if (key.Length == 0)
            {
                diagnostics.Add(new EnvDiagnostic(
                    line.LineNumber, 0, Math.Max(1, eq), 1, "键名为空：等号左侧需要变量名", null));
                continue;
            }

            if (key.Any(char.IsWhiteSpace))
            {
                diagnostics.Add(new EnvDiagnostic(
                    line.LineNumber, keyStart - line.StartOffset, key.Length, 1,
                    $"键名 “{key}” 包含空白字符", key));
            }

            var valueParse = ParseValue(text, lines, i, line, eq, isOld8EnvFormat, out var consumedLines);
            i += consumedLines;

            var entry = new EnvEntry
            {
                FirstLineNumber = line.LineNumber,
                LastLineNumber = line.LineNumber + consumedLines,
                FullStartOffset = line.StartOffset,
                FullEndOffset = lines[line.LineNumber - 1 + consumedLines].FullEndOffset,
                Key = key,
                KeyStartOffset = keyStart,
                KeyEndOffset = keyEnd,
                RawValue = valueParse.RawValue,
                Value = valueParse.Value,
                Quote = valueParse.Quote,
                ValueStartOffset = valueParse.ValueStartOffset,
                ValueEndOffset = valueParse.ValueEndOffset,
                Comment = valueParse.Comment,
                IsSupported = valueParse.IsSupported,
                IsMultiline = valueParse.IsMultiline
            };
            entries.Add(entry);

            if (valueParse.Diagnostic is { } d)
            {
                diagnostics.Add(new EnvDiagnostic(
                    line.LineNumber, d.Column, d.Length, d.Severity, d.Message, key));
            }
        }

        var duplicateGroups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var group in entries.GroupBy(e => e.Key, StringComparer.Ordinal))
        {
            var occurrences = group.ToList();
            if (occurrences.Count <= 1)
            {
                continue;
            }

            duplicateGroups[group.Key] = [.. occurrences.Select(e => e.FirstLineNumber)];
            for (var idx = 1; idx < occurrences.Count; idx++)
            {
                diagnostics.Add(new EnvDiagnostic(
                    occurrences[idx].FirstLineNumber,
                    0,
                    occurrences[idx].Key.Length,
                    2,
                    $"重复的键 “{group.Key}”，与第 {occurrences[0].FirstLineNumber} 行冲突；后出现的赋值生效",
                    group.Key));
            }
        }

        var doc = new EnvDocument
        {
            Entries = entries,
            Diagnostics = [.. diagnostics.OrderBy(d => d.LineNumber).ThenBy(d => d.StartColumn)],
            IsOld8EnvFormat = isOld8EnvFormat,
            NewLine = newLine
        };

        foreach (var (key, lineNumbers) in duplicateGroups)
        {
            doc._duplicateLines[key] = lineNumbers;
        }

        return doc;
    }

    /// <summary>
    /// 用新的值替换某条目的值区间，保留键、引号风格、行尾注释与其余行内容。
    /// </summary>
    public static string ReplaceValue(string text, EnvEntry entry, string newValue)
    {
        var encoded = EncodeValue(newValue, entry.Quote);
        return string.Concat(
            text.AsSpan(0, entry.ValueStartOffset),
            encoded,
            text.AsSpan(entry.ValueEndOffset));
    }

    /// <summary>
    /// 用新的键替换某条目的键区间。
    /// </summary>
    public static string ReplaceKey(string text, EnvEntry entry, string newKey)
    {
        return string.Concat(
            text.AsSpan(0, entry.KeyStartOffset),
            newKey,
            text.AsSpan(entry.KeyEndOffset));
    }

    /// <summary>
    /// 删除整条条目（含其多行内容与行尾换行），其它行原样保留。
    /// </summary>
    public static string RemoveEntry(string text, EnvEntry entry)
    {
        return string.Concat(text.AsSpan(0, entry.FullStartOffset), text.AsSpan(entry.FullEndOffset));
    }

    /// <summary>
    /// 在文件末尾追加新键值行，沿用文件的换行方式。
    /// </summary>
    public string AppendEntry(string text, string key, string value, string? comment = null)
    {
        var encoded = EncodeValue(value, null);
        var line = string.IsNullOrEmpty(comment)
            ? $"{key}={encoded}"
            : $"{key}={encoded} #{comment}";

        if (text.Length == 0)
        {
            return line + NewLine;
        }

        var sb = new System.Text.StringBuilder(text);
        if (!text.EndsWith('\n'))
        {
            sb.Append(NewLine);
        }

        sb.Append(line).Append(NewLine);
        return sb.ToString();
    }

    /// <summary>
    /// 生成用于表单展示的键名清单（当前文件 + 同目录 / 工作区 <c>.env.example</c> 等模板文件的键）。
    /// 只读取键名，不读取模板中的值。
    /// </summary>
    public static IReadOnlyList<string> CollectAvailableKeys(string filePath, string? workspaceRoot)
    {
        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddFromFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                foreach (var rawLine in File.ReadAllLines(path))
                {
                    var trimmed = rawLine.Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith('#') ) continue;
                    var eq = trimmed.IndexOf('=');
                    if (eq <= 0) continue;
                    var key = trimmed[..eq].Trim();
                    if (key.Length == 0) continue;
                    if (seen.Add(key)) keys.Add(key);
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 模板文件不可读时忽略
            }
        }

        var dirs = new List<string>();
        var fileDir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(fileDir)) dirs.Add(fileDir);
        if (!string.IsNullOrWhiteSpace(workspaceRoot) &&
            !string.Equals(Path.GetFullPath(workspaceRoot), fileDir, StringComparison.OrdinalIgnoreCase))
        {
            dirs.Add(workspaceRoot);
        }

        foreach (var dir in dirs)
        {
            foreach (var name in new[] { ".env.example", ".env.sample", ".env.template", ".old8env.example" })
            {
                AddFromFile(Path.Combine(dir, name));
            }
        }

        return keys;
    }

    private static string EncodeValue(string value, char? preferredQuote)
    {
        if (value.Length == 0)
        {
            return "";
        }

        var needsQuote = preferredQuote is not null
                         || value.Any(char.IsWhiteSpace)
                         || value.Contains('#')
                         || value.Contains('=')
                         || value.StartsWith('\'') || value.EndsWith('\'')
                         || value.StartsWith('"') || value.EndsWith('"');

        if (!needsQuote)
        {
            return value;
        }

        var quote = preferredQuote ?? '"';
        var escaped = quote == '"'
            ? value.Replace("\\", "\\\\").Replace("\"", "\\\"")
            : value.Replace("'", "'\\''");
        return $"{quote}{escaped}{quote}";
    }

    private static ValueParseResult ParseValue(
        string text,
        IReadOnlyList<LineInfo> lines,
        int lineIndex,
        LineInfo line,
        int eq,
        bool isOld8EnvFormat,
        out int consumedLines)
    {
        consumedLines = 0;
        var rawStart = line.StartOffset + eq + 1;
        var rest = line.Content[(eq + 1)..];
        var leading = rest.Length - rest.TrimStart().Length;
        var valueTokenStart = rawStart + leading;
        var body = rest.TrimStart();

        if (body.Length == 0)
        {
            return new ValueParseResult("", "", null, valueTokenStart, valueTokenStart, null, true, false, null);
        }

        if (body[0] is '"' or '\'')
        {
            var quote = body[0];
            var closing = FindClosingQuote(body, 1, quote);
            if (closing < 0)
            {
                // 多行值：扫描后续行寻找闭合引号，整体保留为不可编辑内容
                var searchLine = lineIndex + 1;
                while (searchLine < lines.Count)
                {
                    consumedLines = searchLine - lineIndex;
                    if (FindClosingQuote(lines[searchLine].Content, 0, quote) >= 0)
                    {
                        break;
                    }

                    searchLine++;
                }

                var lastLine = Math.Min(lineIndex + consumedLines, lines.Count - 1);
                var rawText = text[line.StartOffset..lines[lastLine].FullEndOffset];
                var diag = new DiagnosticInfo(0, line.Content.Length, 2,
                    $"包含 {quote} 的多行值无法在表单中安全编辑，请使用源码模式");
                return new ValueParseResult(
                    rawText, rawText, quote, line.StartOffset, lines[lastLine].FullEndOffset,
                    null, false, true, diag);
            }

            var inner = quote == '"' ? UnescapeDoubleQuoted(body[1..closing]) : body[1..closing];
            var afterClose = body[(closing + 1)..].TrimStart();
            string? comment = null;
            var supported = true;
            DiagnosticInfo? inlineDiag = null;

            if (afterClose.Length > 0)
            {
                if (afterClose.StartsWith('#'))
                {
                    comment = afterClose;
                }
                else
                {
                    supported = false;
                    inlineDiag = new DiagnosticInfo(eq + 1 + leading + closing + 1, afterClose.Length, 2,
                        "引号后存在无法解析的内容，请使用源码模式");
                }
            }

            var tokenStart = valueTokenStart;
            var tokenEnd = valueTokenStart + closing + 1;
            return new ValueParseResult(
                text[tokenStart..tokenEnd], inner, quote, tokenStart, tokenEnd,
                comment, supported, false, inlineDiag);
        }

        // 未加引号：仅通用 .env 支持引号外空白后的行尾注释；.old8env 值内 # 保留
        var commentIndex = -1;
        if (!isOld8EnvFormat)
        {
            for (var i = 0; i < body.Length; i++)
            {
                if (body[i] == '#' && (i == 0 || char.IsWhiteSpace(body[i - 1])))
                {
                    commentIndex = i;
                    break;
                }
            }
        }

        var valueEnding = commentIndex >= 0 ? body[..commentIndex] : body;
        var valueText = valueEnding.TrimEnd();
        var valueTokenEnd = valueTokenStart + valueText.Length;
        var commentText = commentIndex >= 0 ? body[commentIndex..] : null;

        return new ValueParseResult(
            text[valueTokenStart..valueTokenEnd], valueText, null, valueTokenStart, valueTokenEnd,
            commentText, true, false, null);
    }

    /// <summary>
    /// 与 <see cref="EncodeValue"/> 的双引号转义保持可逆：只还原 <c>\\</c> 与 <c>\"</c>，
    /// 其它反斜杠序列按字面保留，避免把用户原值中的反斜杠吞掉。
    /// </summary>
    private static string UnescapeDoubleQuoted(string inner)
    {
        if (!inner.Contains('\\', StringComparison.Ordinal))
        {
            return inner;
        }

        var sb = new System.Text.StringBuilder(inner.Length);
        for (var i = 0; i < inner.Length; i++)
        {
            if (inner[i] == '\\' && i + 1 < inner.Length && (inner[i + 1] == '\\' || inner[i + 1] == '"'))
            {
                sb.Append(inner[i + 1]);
                i++;
            }
            else
            {
                sb.Append(inner[i]);
            }
        }

        return sb.ToString();
    }

    private static int FindClosingQuote(string text, int start, char quote)
    {
        var escaped = false;
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (escaped)
            {
                escaped = false;
            }
            else if (c == '\\')
            {
                escaped = true;
            }
            else if (c == quote)
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindTopLevelEquals(string content)
    {
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] == '=')
            {
                return i;
            }
        }

        return -1;
    }

    private static List<LineInfo> EnumerateLines(string text)
    {
        var lines = new List<LineInfo>();
        var start = 0;
        var number = 1;
        while (start <= text.Length)
        {
            var newlineIndex = text.IndexOf('\n', start);
            var contentEnd = newlineIndex < 0 ? text.Length : newlineIndex;
            var content = text[start..contentEnd].TrimEnd('\r');
            var fullEnd = newlineIndex < 0 ? text.Length : newlineIndex + 1;
            lines.Add(new LineInfo(number, start, content, fullEnd));
            if (newlineIndex < 0)
            {
                break;
            }

            start = fullEnd;
            number++;
        }

        return lines;
    }

    private sealed record LineInfo(int LineNumber, int StartOffset, string Content, int FullEndOffset);

    private sealed record DiagnosticInfo(int Column, int Length, int Severity, string Message);

    private sealed record ValueParseResult(
        string RawValue,
        string Value,
        char? Quote,
        int ValueStartOffset,
        int ValueEndOffset,
        string? Comment,
        bool IsSupported,
        bool IsMultiline,
        DiagnosticInfo? Diagnostic);
}
