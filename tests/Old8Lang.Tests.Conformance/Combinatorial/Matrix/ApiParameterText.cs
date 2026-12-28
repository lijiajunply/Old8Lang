namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>解析 api-catalog.json 中 <c>overloads[].params</c> 的声明文本。</summary>
internal static class ApiParameterText
{
    /// <summary>按顶层逗号拆分；泛型、数组和引号内的逗号不拆。</summary>
    public static IReadOnlyList<string> Split(string text)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        char? quote = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote is not null)
            {
                quote = c == quote && text[i - 1] != '\\' ? null : quote;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c is '<' or '[' or '(')
            {
                depth++;
            }
            else if (c is '>' or ']' or ')')
            {
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        if (text[start..].Trim() is { Length: > 0 } last)
        {
            parts.Add(last);
        }

        return parts;
    }

    /// <summary>去掉可空标记与默认值内容并把 <c>dynamic</c> 写成 <c>object</c>，得到可与反射结果比较的形式。</summary>
    public static string Normalize(string parameter)
    {
        var pieces = parameter.Split('=', 2);
        var declaration = NormalizeType(pieces[0].Trim());
        return pieces.Length > 1 ? declaration + " = _" : declaration;
    }

    public static string NormalizeType(string type) =>
        type.Replace("?", "", StringComparison.Ordinal).Replace("dynamic", "object", StringComparison.Ordinal);

    /// <summary>参数类型，不含 <c>params</c>、可空标记与默认值。</summary>
    public static string TypeOf(string parameter)
    {
        var declaration = Normalize(parameter).Split(" = ")[0].Replace("params ", "", StringComparison.Ordinal);
        return declaration[..declaration.LastIndexOf(' ')];
    }
}
