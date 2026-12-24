using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer.Dsl;

/// <summary>
/// 文档中的一个 <c>dsl id """…"""</c> 块，负责正文位置与源文件位置的换算
/// </summary>
/// <param name="DslId">DSL 标识</param>
/// <param name="Body">正文，与源文件逐字符相同</param>
/// <param name="BodyLine">正文第一行在源文件中的行号，从 1 开始</param>
/// <param name="IdLine">标识所在行，从 1 开始</param>
/// <param name="IdColumn">标识所在列，从 0 开始</param>
/// <param name="TokenIndex">正文 Token 在文档中的序号</param>
internal sealed record DslRegion(string DslId, string Body, int BodyLine, int IdLine, int IdColumn, int TokenIndex)
{
    /// <summary>正文的各行，不含行尾；正文总以换行结束，因此去掉最后的空行</summary>
    private readonly string[] _lines = Body.Length == 0
        ? []
        : [.. Body.Split('\n').SkipLast(1).Select(line => line.TrimEnd('\r'))];

    /// <summary>词法分析已经用 <see cref="RawDslRegionScanner"/> 找出全部完整的块；没有写完的块不会出现</summary>
    public static List<DslRegion> Find(DocumentParseResult document)
    {
        var regions = new List<DslRegion>();
        if (document.Tokens is not { } tokens)
        {
            return regions;
        }

        for (var i = 1; i < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.RawDslBlock)
            {
                var id = tokens[i - 1];
                regions.Add(new DslRegion(id.Value, tokens[i].Value, tokens[i].Line, id.Line, id.Column, i));
            }
        }

        return regions;
    }

    /// <summary>LSP 位置（均从 0 开始）在正文内时返回正文位置</summary>
    public DslHostPointDto? ToBody(int line, int character)
    {
        var bodyLine = line + 1 - BodyLine;
        return bodyLine >= 0 && bodyLine < _lines.Length
            ? new DslHostPointDto(bodyLine + 1, Math.Clamp(character, 0, _lines[bodyLine].Length))
            : null;
    }

    /// <summary>
    /// 正文位置换算为源文件位置（行从 1 开始，列从 0 开始）。超出正文时收回到最近的有效位置
    /// </summary>
    public (int Line, int Column) ToSource(DslHostPointDto point)
    {
        if (_lines.Length == 0)
        {
            return (IdLine, IdColumn);
        }

        if (point.Line > _lines.Length)
        {
            return (BodyLine + _lines.Length - 1, _lines[^1].Length);
        }

        var index = Math.Max(point.Line, 1) - 1;
        var text = _lines[index];
        var column = point.Line < 1 ? 0 : Math.Clamp(point.Column, 0, text.Length);

        // 不能落在表情符号等代理对的中间
        if (column > 0 && column < text.Length && char.IsLowSurrogate(text[column]) && char.IsHighSurrogate(text[column - 1]))
        {
            column--;
        }

        return (BodyLine + index, column);
    }

    public DiagnosticInfo ToDiagnostic(DslHostDiagnosticDto item)
    {
        var (line, column) = ToSource(item.Start);
        var end = item.End is null ? ((int Line, int Column)?)null : ToSource(item.End);
        var hasEnd = end is { } value && (value.Line, value.Column).CompareTo((line, column)) > 0;
        return new DiagnosticInfo
        {
            Severity = Enum.IsDefined((DiagnosticSeverity)item.Severity) ? (DiagnosticSeverity)item.Severity : DiagnosticSeverity.Error,
            Message = item.Message ?? "",
            Line = line,
            Column = column,
            EndLine = hasEnd ? end!.Value.Line : null,
            EndColumn = hasEnd ? end!.Value.Column : null,
            Source = $"dsl {DslId}",
            Code = item.Code
        };
    }

    /// <summary>显示在 DSL 标识处的提示</summary>
    public DiagnosticInfo Notice(DiagnosticSeverity severity, string message) => new()
    {
        Severity = severity,
        Message = message,
        Line = IdLine,
        Column = IdColumn,
        Source = $"dsl {DslId}"
    };

    /// <summary>正文内的单行片段；超出行尾的部分去掉，无效时返回空</summary>
    public (int Line, int Column, int Length)? ToSourceSpan(int line, int column, int length)
    {
        if (line < 1 || line > _lines.Length || column < 0 || column >= _lines[line - 1].Length || length <= 0)
        {
            return null;
        }

        return (BodyLine + line - 1, column, Math.Min(length, _lines[line - 1].Length - column));
    }
}
