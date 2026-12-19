using System.Text.RegularExpressions;
using Old8Lang.LanguageServer.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 在 func/class/interface/enum/record/struct/mixin/extension 后等待新声明名称（光标后无剩余声明文本）时保持补全安静。
/// 已有声明行内与普通标识符表达式保留原有词法上下文候选。
/// </summary>
public static partial class DeclarationNameCompletionFilter
{
    [GeneratedRegex(@"(?:^|\s)(?:func|class|interface|enum|record|struct|mixin|extension)\s*$")]
    private static partial Regex DeclarationNameTailRegex();

    public static bool IsDeclarationNamePosition(DocumentParseResult? document, Position position)
    {
        var text = document?.Text;
        if (string.IsNullOrEmpty(text) ||
            position.Line < 0 ||
            position.Character < 0)
        {
            return false;
        }

        if (CompletionLexicalContext.IsInCommentOrString(document, position))
        {
            return false;
        }

        var lines = text.Split('\n');
        var lineNumber = (int)position.Line;
        if (lineNumber >= lines.Length)
        {
            return false;
        }

        var line = lines[lineNumber].TrimEnd('\r');
        var character = Math.Min((int)position.Character, line.Length);
        var prefix = line[..character].TrimEnd();
        if (line[character..].Trim().Length > 0)
        {
            return false;
        }

        return DeclarationNameTailRegex().IsMatch(prefix);
    }
}
