using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>代码操作文本位置辅助：位置比较、行尾识别与文末位置计算。</summary>
public static class CodeActionTextHelpers
{
    public static int ComparePositions(Position left, Position right)
    {
        var line = left.Line.CompareTo(right.Line);
        return line != 0 ? line : left.Character.CompareTo(right.Character);
    }

    public static string DetectLineEnding(string text)
    {
        var newline = text.IndexOf('\n');
        if (newline > 0 && text[newline - 1] == '\r')
        {
            return "\r\n";
        }

        return "\n";
    }

    public static Position GetEndPosition(string text)
    {
        if (text.Length == 0)
        {
            return new Position(0, 0);
        }

        var line = 0;
        var lineStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                line++;
                lineStart = i + 1;
            }
            else if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new Position(line, text.Length - lineStart);
    }
}
