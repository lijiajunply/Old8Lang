using System.Text.Json;
using System.Text.Json.Serialization;

namespace Old8Lang.Ide.Core.Sessions;

public sealed record SessionEventDto(
    [property: JsonPropertyName("protocolVersion")] int ProtocolVersion,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("id")] string? Id = null,
    [property: JsonPropertyName("stream")] string? Stream = null,
    [property: JsonPropertyName("text")] string? Text = null,
    [property: JsonPropertyName("status")] string? Status = null,
    [property: JsonPropertyName("error")] string? Error = null,
    [property: JsonPropertyName("line")] int? Line = null,
    [property: JsonPropertyName("column")] int? Column = null,
    [property: JsonPropertyName("source")] string? Source = null,
    [property: JsonPropertyName("prompt")] string? Prompt = null,
    [property: JsonPropertyName("resetCount")] int? ResetCount = null);

public sealed record SessionSnippet(
    string Code,
    int StartLine,
    int EndLine,
    bool Complete,
    string? Reason);

/// <summary>
/// 持久解释会话的纯协议逻辑：顶层语句提取、选区校验与事件解析。
/// </summary>
public static class SessionProtocol
{
    private sealed class ScanState
    {
        public int Brace;
        public int Paren;
        public int Bracket;
        public char? InString;
        public bool Escape;
        public bool InLineComment;
        public bool InBlockComment;
    }

    private static bool IsTopLevel(ScanState state)
        => state.Brace == 0 && state.Paren == 0 && state.Bracket == 0 &&
           state.InString is null && !state.InBlockComment;

    public static SessionSnippet? ExtractStatementAtOffset(string text, int offset)
    {
        var chunks = ScanStatements(text);
        foreach (var chunk in chunks)
        {
            if (offset < chunk.Start || offset > chunk.End)
            {
                continue;
            }

            var code = text[chunk.Start..chunk.End];
            var startLine = LineOfOffset(text, chunk.Start);
            var endLine = startLine + code.Count(c => c == '\n');
            return new SessionSnippet(
                code,
                startLine,
                endLine,
                chunk.Complete,
                chunk.Complete ? null : "语句花括号/括号未闭合或字符串/注释未结束");
        }

        return null;
    }

    public static SessionSnippet ExtractSelectionStatement(string selectedText, int startLine)
    {
        var state = new ScanState();
        Scan(selectedText, state, null);
        var complete = IsTopLevel(state);
        return new SessionSnippet(
            selectedText,
            startLine,
            startLine + selectedText.Count(c => c == '\n'),
            complete,
            complete ? null : "选区中的括号或字符串未闭合");
    }

    public static SessionEventDto? ParseEventLine(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<SessionEventDto>(
                trimmed,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return parsed is { ProtocolVersion: > 0 } && !string.IsNullOrEmpty(parsed.Kind) ? parsed : null;
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            return null;
        }
    }

    private static int LineOfOffset(string text, int offset)
    {
        var line = 0;
        for (var i = 0; i < offset && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    private sealed record StatementChunk(int Start, int End, bool Complete);

    private static List<StatementChunk> ScanStatements(string text)
    {
        var chunks = new List<StatementChunk>();
        var state = new ScanState();
        var start = -1;

        void Finish(int end)
        {
            if (start < 0)
            {
                return;
            }

            chunks.Add(new StatementChunk(start, end, IsTopLevel(state)));
            start = -1;
        }

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';

            if (state.InLineComment)
            {
                if (ch == '\n')
                {
                    state.InLineComment = false;
                    if (IsTopLevel(state))
                    {
                        Finish(i);
                    }
                }

                continue;
            }

            if (state.InBlockComment)
            {
                if (ch == '*' && next == '/')
                {
                    state.InBlockComment = false;
                    i++;
                }

                continue;
            }

            if (state.InString is { } quote)
            {
                if (state.Escape)
                {
                    state.Escape = false;
                }
                else if (ch == '\\')
                {
                    state.Escape = true;
                }
                else if (ch == quote)
                {
                    state.InString = null;
                }

                continue;
            }

            if (ch == '/' && next == '/')
            {
                state.InLineComment = true;
                i++;
                continue;
            }

            if (ch == '/' && next == '*')
            {
                state.InBlockComment = true;
                i++;
                continue;
            }

            if (ch is '"' or '\'')
            {
                if (start < 0)
                {
                    start = i;
                }

                state.InString = ch;
                continue;
            }

            if (ch == '{') state.Brace++;
            else if (ch == '}') state.Brace = Math.Max(0, state.Brace - 1);
            else if (ch == '(') state.Paren++;
            else if (ch == ')') state.Paren = Math.Max(0, state.Paren - 1);
            else if (ch == '[') state.Bracket++;
            else if (ch == ']') state.Bracket = Math.Max(0, state.Bracket - 1);

            if (start < 0 && !char.IsWhiteSpace(ch))
            {
                start = i;
            }

            if (ch == '\n' && IsTopLevel(state))
            {
                Finish(i);
            }
        }

        if (start >= 0)
        {
            Finish(text.Length);
        }

        return chunks;
    }

    private static void Scan(string text, ScanState state, List<StatementChunk>? chunks)
    {
        _ = chunks;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (state.InLineComment)
            {
                if (ch == '\n')
                {
                    state.InLineComment = false;
                }

                continue;
            }

            if (state.InBlockComment)
            {
                if (ch == '*' && next == '/')
                {
                    state.InBlockComment = false;
                    i++;
                }

                continue;
            }

            if (state.InString is { } quote)
            {
                if (state.Escape)
                {
                    state.Escape = false;
                }
                else if (ch == '\\')
                {
                    state.Escape = true;
                }
                else if (ch == quote)
                {
                    state.InString = null;
                }

                continue;
            }

            if (ch == '/' && next == '/')
            {
                state.InLineComment = true;
                i++;
                continue;
            }

            if (ch == '/' && next == '*')
            {
                state.InBlockComment = true;
                i++;
                continue;
            }

            if (ch is '"' or '\'')
            {
                state.InString = ch;
                continue;
            }

            if (ch == '{') state.Brace++;
            else if (ch == '}') state.Brace = Math.Max(0, state.Brace - 1);
            else if (ch == '(') state.Paren++;
            else if (ch == ')') state.Paren = Math.Max(0, state.Paren - 1);
            else if (ch == '[') state.Bracket++;
            else if (ch == ']') state.Bracket = Math.Max(0, state.Bracket - 1);
        }
    }
}
