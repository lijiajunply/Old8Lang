using Old8Lang.AST.Expression;
using Old8Lang.Error;

namespace Old8Lang.TypeSystem;

/// <summary>泛型声明的默认类型填充：按显式实参优先、连续尾部默认值补齐，并替换对前面类型参数的引用。</summary>
public static class GenericDefaultResolver
{
    public static List<string> Fill(IReadOnlyList<GenericParameter>? parameters,
        IReadOnlyList<string> provided,
        SourcePosition position)
    {
        if (parameters is null || parameters.Count == 0)
            return [.. provided];

        var requiredCount = parameters.Count(parameter => parameter.DefaultType is null);
        if (provided.Count > parameters.Count || provided.Count < requiredCount)
        {
            throw new InvalidOperationError(position,
                $"类型参数数量不匹配：期望 {requiredCount} 到 {parameters.Count} 个，实际 {provided.Count} 个");
        }

        var result = new List<string>(provided);
        for (var index = provided.Count; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            if (parameter.DefaultType is null)
            {
                throw new InvalidOperationError(position,
                    $"泛型参数 '{parameter.Name}' 缺少类型实参且没有默认类型");
            }

            var defaultText = parameter.DefaultType;
            for (var previous = 0; previous < index; previous++)
                defaultText = ReplaceIdentifier(defaultText, parameters[previous].Name, result[previous]);
            result.Add(defaultText);
        }

        return result;
    }

    private static string ReplaceIdentifier(string text, string name, string replacement)
    {
        var builder = new System.Text.StringBuilder(text.Length + replacement.Length);
        var index = 0;
        while (index < text.Length)
        {
            if (!char.IsLetterOrDigit(text[index]) && text[index] != '_')
            {
                builder.Append(text[index++]);
                continue;
            }

            var start = index++;
            while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_'))
                index++;
            var token = text[start..index];
            builder.Append(string.Equals(token, name, StringComparison.Ordinal) ? replacement : token);
        }
        return builder.ToString();
    }
}
