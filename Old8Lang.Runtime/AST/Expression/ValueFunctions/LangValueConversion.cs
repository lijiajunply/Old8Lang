using Old8Lang.AST.Expression.Value;
using System.Globalization;

namespace Old8Lang.AST.Expression.ValueFunctions;

/// <summary>
/// LangValueType 到各内置数值/字符类型的共用转换核心，
/// 供 ValueTypeFuncStatic 扩展方法与 To* 实例方法共用
/// </summary>
internal static class LangValueConversion
{
    internal static IntLangValue ToInt(LangValueType type)
    {
        if (type is IntLangValue intValue)
        {
            return intValue;
        }

        if (type is DoubleLangValue doubleValue)
        {
            return new IntLangValue(Convert.ToInt32(doubleValue.Value));
        }

        if (type is CharLangValue charValue)
        {
            return new IntLangValue(Convert.ToInt32(charValue.Value));
        }

        if (type is BoolLangValue boolValue)
        {
            return new IntLangValue(boolValue.Value ? 1 : 0);
        }

        if (type is StringLangValue stringValue)
        {
            var str = stringValue.Value;
            // Handle quoted strings
            if (str.StartsWith("\"") && str.EndsWith("\""))
            {
                str = str.Substring(1, str.Length - 2);
            }

            // Handle common boolean strings
            if (str.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                return new IntLangValue(1);
            }
            if (str.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                return new IntLangValue();
            }

            // Try to parse as integer
            if (int.TryParse(str, out var intResult))
            {
                return new IntLangValue(intResult);
            }

            // Try to parse as double and convert to int
            if (double.TryParse(str,CultureInfo.InvariantCulture,  out var doubleResult))
            {
                return new IntLangValue(Convert.ToInt32(doubleResult));
            }

            throw new FormatException($"Cannot convert '{stringValue.Value}' to integer");
        }

        if (type is NullLangValue)
        {
            return new IntLangValue();
        }

        throw new FormatException($"Cannot convert {type.GetType().Name} to integer");
    }

    internal static DoubleLangValue ToDouble(LangValueType type)
    {
        if (type is DoubleLangValue doubleValue)
        {
            return doubleValue;
        }

        if (type is IntLangValue intValue)
        {
            return new DoubleLangValue(Convert.ToDouble(intValue.Value, CultureInfo.InvariantCulture));
        }

        if (type is StringLangValue stringValue)
        {
            var str = stringValue.Value;
            // Handle quoted strings
            if (str.StartsWith("\"") && str.EndsWith("\""))
            {
                str = str.Substring(1, str.Length - 2);
            }

            // Handle boolean strings
            if (str.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                return new DoubleLangValue(1.0);
            }
            if (str.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                return new DoubleLangValue();
            }

            // Try to parse as double
            if (double.TryParse(str,CultureInfo.InvariantCulture,  out var doubleResult))
            {
                return new DoubleLangValue(doubleResult);
            }

            throw new FormatException($"Cannot convert '{stringValue.Value}' to double");
        }

        if (type is BoolLangValue boolValue)
        {
            return new DoubleLangValue(boolValue.Value ? 1.0 : 0.0);
        }

        if (type is NullLangValue)
        {
            return new DoubleLangValue();
        }

        throw new FormatException($"Cannot convert {type.GetType().Name} to double");
    }

    internal static BoolLangValue ToBool(LangValueType type)
    {
        if (type is BoolLangValue boolValue)
        {
            return boolValue;
        }

        if (type is IntLangValue intValue)
        {
            return new BoolLangValue(intValue.Value != 0);
        }

        if (type is DoubleLangValue doubleValue)
        {
            return new BoolLangValue(doubleValue.Value != 0.0);
        }

        if (type is StringLangValue stringValue)
        {
            var str = stringValue.Value;
            // Handle quoted strings
            if (str.StartsWith("\"") && str.EndsWith("\""))
            {
                str = str.Substring(1, str.Length - 2);
            }

            // Handle boolean strings
            if (str.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                return new BoolLangValue(true);
            }
            if (str.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                return new BoolLangValue();
            }

            // Handle numeric strings
            if (int.TryParse(str, out var intResult))
            {
                return new BoolLangValue(intResult != 0);
            }

            if (double.TryParse(str,CultureInfo.InvariantCulture,  out var doubleResult))
            {
                return new BoolLangValue(doubleResult != 0.0);
            }

            // Non-empty string is true
            return new BoolLangValue(!string.IsNullOrEmpty(str));
        }

        if (type is NullLangValue)
        {
            return new BoolLangValue();
        }

        throw new FormatException($"Cannot convert {type.GetType().Name} to bool");
    }

    internal static CharLangValue ToChar(LangValueType type)
    {
        if (type is CharLangValue charValue)
        {
            return charValue;
        }

        if (type is IntLangValue intValue)
        {
            if (intValue.Value is >= 0 and <= 65535)
            {
                return new CharLangValue(Convert.ToChar(intValue.Value));
            }
            throw new FormatException($"Integer value {intValue.Value} is out of valid character range");
        }

        if (type is StringLangValue stringValue)
        {
            var str = stringValue.Value;
            // Handle quoted strings
            if (str.StartsWith("\"") && str.EndsWith("\""))
            {
                str = str.Substring(1, str.Length - 2);
            }

            if (str.Length == 1)
            {
                return new CharLangValue(str[0]);
            }
            throw new FormatException($"String '{stringValue.Value}' is not a single character");
        }

        if (type is NullLangValue)
        {
            return new CharLangValue();
        }

        throw new FormatException($"Cannot convert {type.GetType().Name} to char");
    }
}