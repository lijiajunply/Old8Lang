using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// JSON 文档的本地诊断（不依赖 LSP）：语法错误、缺失的结构闭合符与重复键。
/// </summary>
public static class JsonDiagnosticsAnalyzer
{
    public static IReadOnlyList<LspDiagnostic> Analyze(string text, bool isProjectConfig)
    {
        var diagnostics = new List<LspDiagnostic>();
        var index = JsonSourceIndex.Parse(text);

        if (!index.IsValid && index.ErrorOffset >= 0)
        {
            var message = TranslateMessage(index.ErrorMessage ?? "无法解析 JSON");
            diagnostics.Add(CreateDiagnostic(text, index.ErrorOffset, Math.Min(2, Math.Max(1, text.Length - index.ErrorOffset)), 1, message));
        }

        foreach (var (openChar, offset) in FindUnclosedContainers(text))
        {
            var closing = openChar == '{' ? '}' : ']';
            diagnostics.Add(CreateDiagnostic(text, offset, 1, 1, $"缺少闭合的 {closing}"));
        }

        if (index.IsValid)
        {
            foreach (var duplicate in index.DuplicateKeys)
            {
                diagnostics.Add(CreateDiagnostic(
                    text,
                    duplicate.SecondKeyStart,
                    Math.Max(1, duplicate.SecondKeyLength),
                    2,
                    $"重复的键 “{duplicate.Key}”" + (isProjectConfig ? "；请合并后保存，表单已暂停写入" : "")));
            }
        }

        return diagnostics
            .OrderBy(d => d.Range.Start.Line)
            .ThenBy(d => d.Range.Start.Character)
            .ToArray();
    }

    private static LspDiagnostic CreateDiagnostic(string text, int offset, int length, int severity, string message)
    {
        var line = JsonSourceIndex.LineFromOffset(text, offset);
        var column = JsonSourceIndex.ColumnFromOffset(text, offset);
        return new LspDiagnostic(
            new LspRange(
                new LspPosition(line, column),
                new LspPosition(line, column + Math.Max(1, length))),
            severity,
            message,
            "json-local");
    }

    private static string TranslateMessage(string message)
    {
        if (message.Contains("Expected a property name", StringComparison.OrdinalIgnoreCase))
        {
            return "缺少属性名或存在多余逗号";
        }

        if (message.Contains("Expected end of string", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("end of string", StringComparison.OrdinalIgnoreCase))
        {
            return "字符串缺少结束引号";
        }

        if (message.Contains("':' is invalid", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Expected ':'", StringComparison.OrdinalIgnoreCase))
        {
            return "属性名后缺少冒号";
        }

        if (message.Contains("',' is invalid", StringComparison.OrdinalIgnoreCase))
        {
            return "缺少逗号或存在多余内容";
        }

        if (message.Contains("unexpected end", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Expected end", StringComparison.OrdinalIgnoreCase))
        {
            return "内容未完整结束，检查括号与引号是否成对";
        }

        if (message.Contains("depth", StringComparison.OrdinalIgnoreCase))
        {
            return "嵌套层级过深";
        }

        return $"JSON 语法错误：{message}";
    }

    private static IReadOnlyList<(char Open, int Offset)> FindUnclosedContainers(string text)
    {
        var stack = new Stack<(char Open, int Offset)>();
        var open = 0;
        var quote = false;
        var escaped = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') quote = false;
                continue;
            }

            switch (c)
            {
                case '"':
                    quote = true;
                    break;
                case '{' or '[':
                    stack.Push((c, i));
                    open++;
                    break;
                case '}' or ']':
                    if (stack.Count > 0)
                    {
                        var expected = stack.Peek().Open == '{' ? '}' : ']';
                        if (c == expected)
                        {
                            stack.Pop();
                            open--;
                        }
                    }

                    break;
            }
        }

        // 合法的 JSON 不应有未闭合容器；仅在确实存在未配对开括号时给出提示
        return open > 0 ? stack.Reverse().ToArray() : [];
    }
}
