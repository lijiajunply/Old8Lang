using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Semantic;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>Partial implementation split from CodeActionHandler.</summary>
public partial class CodeActionHandler
{

    private static int ComparePositions(Position left, Position right)
    {
        var line = left.Line.CompareTo(right.Line);
        return line != 0 ? line : left.Character.CompareTo(right.Character);
    }

    private static string DetectLineEnding(string text)
    {
        var newline = text.IndexOf('\n');
        if (newline > 0 && text[newline - 1] == '\r')
        {
            return "\r\n";
        }

        return "\n";
    }

    private static Position GetEndPosition(string text)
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

    private sealed record CallContextInfo(int ArgumentCount, bool ValueUsed);
}
