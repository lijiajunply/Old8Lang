using System.Globalization;
using System.Text;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Runtime;

/// <summary>D6 模板格式化与 D8/D9 文本/转换的共享实现，三后端使用同一口径。</summary>
public static class CommonTextRuntime
{
    public static LangValueType Wrap(object? value) => value switch
    {
        null => NullLangValue.Instance,
        LangValueType langValue => langValue,
        bool b => new BoolLangValue(b),
        int i => new IntLangValue(i),
        long l => new IntLangValue((int)l),
        double d => new DoubleLangValue(d),
        string s => new StringLangValue(s),
        char c => new CharLangValue(c),
        _ => new StringLangValue(value.ToString() ?? string.Empty)
    };

    public static int? ParseIntOrNull(string? text)
    {
        if (text is null) return null;
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return null;
        if (!IsSignedDigits(trimmed)) return null;
        return int.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    public static double? ParseDoubleOrNull(string? text)
    {
        if (text is null) return null;
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.IndexOf(',', StringComparison.Ordinal) >= 0 ||
            trimmed.IndexOf('_', StringComparison.Ordinal) >= 0) return null;
        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return null;
        return double.IsFinite(value) ? value : null;
    }

    public static bool? ParseBoolOrNull(string? text)
    {
        if (text is null) return null;
        var trimmed = text.Trim();
        if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
        if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
        return null;
    }

    private static bool IsSignedDigits(string text)
    {
        var index = text.Length > 0 && (text[0] == '+' || text[0] == '-') ? 1 : 0;
        if (index == text.Length) return false;
        for (; index < text.Length; index++)
        {
            if (text[index] < '0' || text[index] > '9') return false;
        }
        return true;
    }

    public static bool IsBlank(string value)
    {
        if (value.Length == 0) return true;
        foreach (var ch in value)
        {
            if (!char.IsWhiteSpace(ch)) return false;
        }
        return true;
    }

    public static string RemovePrefix(string value, string prefix) =>
        prefix.Length > 0 && value.StartsWith(prefix, StringComparison.Ordinal) ? value[prefix.Length..] : value;

    public static string RemoveSuffix(string value, string suffix) =>
        suffix.Length > 0 && value.EndsWith(suffix, StringComparison.Ordinal) ? value[..^suffix.Length] : value;

    public static string SubstringBefore(string value, string separator, SourcePosition position)
    {
        if (separator.Length == 0)
            throw new ArgumentError(position, "SubstringBefore 的分隔符不能为空");
        var index = value.IndexOf(separator, StringComparison.Ordinal);
        return index < 0 ? value : value[..index];
    }

    public static string SubstringAfter(string value, string separator, SourcePosition position)
    {
        if (separator.Length == 0)
            throw new ArgumentError(position, "SubstringAfter 的分隔符不能为空");
        var index = value.IndexOf(separator, StringComparison.Ordinal);
        return index < 0 ? value : value[(index + separator.Length)..];
    }

    public static List<string> Lines(string value)
    {
        var result = new List<string>();
        if (value.Length == 0)
        {
            result.Add(string.Empty);
            return result;
        }

        var start = 0;
        var index = 0;
        while (index < value.Length)
        {
            var ch = value[index];
            if (ch == '\r' || ch == '\n')
            {
                result.Add(value[start..index]);
                if (ch == '\r' && index + 1 < value.Length && value[index + 1] == '\n') index++;
                index++;
                start = index;
            }
            else
            {
                index++;
            }
        }

        result.Add(value[start..]);
        return result;
    }

    public static string Indent(string value, int count, SourcePosition position)
    {
        if (count < 0)
            throw new ArgumentError(position, "Indent 的空格数不能为负数");
        if (value.Length == 0) return value;
        var prefix = new string(' ', count);
        var builder = new StringBuilder(value.Length + count * 4);
        var atLineStart = true;
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (atLineStart && ch != '\r' && ch != '\n')
            {
                builder.Append(prefix);
                atLineStart = false;
            }

            builder.Append(ch);
            if (ch == '\r')
            {
                if (i + 1 < value.Length && value[i + 1] == '\n')
                {
                    builder.Append('\n');
                    i++;
                }
                atLineStart = true;
            }
            else if (ch == '\n')
            {
                atLineStart = true;
            }
        }

        return builder.ToString();
    }

    public static string Truncate(string value, int maxLength, SourcePosition position)
    {
        if (maxLength < 0)
            throw new ArgumentError(position, "Truncate 的长度不能为负数");
        if (maxLength == 0) return string.Empty;
        var enumerator = StringInfo.GetTextElementEnumerator(value);
        var builder = new StringBuilder();
        var count = 0;
        while (enumerator.MoveNext())
        {
            if (count >= maxLength) break;
            builder.Append(enumerator.GetTextElement());
            count++;
        }
        return builder.ToString();
    }

    public static string FormatTemplatePart(object? value, string? format, int alignment, int line, int column)
    {
        var position = new SourcePosition(line, column);
        var actualFormat = string.IsNullOrEmpty(format) ? null : format;
        int? actualAlignment = alignment == int.MinValue ? null : alignment;
        return FormatObject(value, actualFormat, actualAlignment, position);
    }

    public static string FormatObject(object? value, string? format, int? alignment, SourcePosition position)
    {
        var formatted = FormatCore(value, format, position);
        if (alignment is not { } width) return formatted;
        if (width == 0) return formatted;
        if (Math.Abs(width) > 4096)
            throw new ArgumentError(position, "对齐宽度绝对值不能超过 4096");
        var padding = Math.Abs(width) - formatted.Length;
        if (padding <= 0) return formatted;
        return width < 0 ? formatted + new string(' ', padding) : new string(' ', padding) + formatted;
    }

    private static string FormatCore(object? value, string? format, SourcePosition position)
    {
        if (value is StringLangValue stringValue) value = stringValue.Value;
        else if (value is IntLangValue intValue) value = intValue.Value;
        else if (value is DoubleLangValue doubleValue) value = doubleValue.Value;
        else if (value is BoolLangValue boolValue) value = boolValue.Value;
        else if (value is CharLangValue charValue) value = charValue.Value;
        else if (value is NullLangValue) value = null;
        else if (value is LangValueType langValue) value = langValue.ToDisplayString();

        if (string.IsNullOrEmpty(format))
        {
            return value is string s ? s : VMValueFormatter.ToDisplayString(value);
        }

        if (format.Length < 1) throw TypeError(position, format);
        var kind = char.ToUpperInvariant(format[0]);
        var digits = format[1..];
        if (digits.Length > 2 || (digits.Length > 0 && !digits.All(char.IsDigit)))
            throw TypeError(position, format);
        var precision = digits.Length > 0 ? int.Parse(digits, CultureInfo.InvariantCulture) : (int?)null;
        if (precision is > 99) throw TypeError(position, format);

        if (kind is 'D' or 'X')
        {
            var integer = value switch
            {
                int i => i,
                long l when l is >= int.MinValue and <= int.MaxValue => (int)l,
                _ => (int?)null
            };
            if (integer is null) throw TypeError(position, format);
            if (kind == 'D')
            {
                var p = precision ?? 0;
                return integer.Value.ToString("D" + p.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }
            return integer.Value.ToString("X", CultureInfo.InvariantCulture)
                .PadLeft(precision ?? 0, '0');
        }

        if (kind is 'F' or 'P')
        {
            double number;
            if (value is int i) number = i;
            else if (value is long l) number = l;
            else if (value is double d) number = d;
            else if (value is float f) number = f;
            else throw TypeError(position, format);
            var p = precision ?? 2;
            if (kind == 'F')
            {
                return number.ToString("F" + p.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }

            var percent = (number * 100d).ToString("F" + p.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture);
            return percent + "%";
        }

        throw TypeError(position, format);
    }

    private static TypeError TypeError(SourcePosition position, string format) =>
        new(position, $"格式说明符 '{format}' 不适用于给定的值类型");
}
