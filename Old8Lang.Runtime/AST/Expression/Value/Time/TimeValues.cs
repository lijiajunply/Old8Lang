using System.Globalization;
using System.Text.RegularExpressions;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.AST.Expression.Value;

public partial class TimeSpanLangValue(TimeSpan value, SourcePosition position = default) : LangValueType(position)
{
    public TimeSpan Value { get; } = value;

    public override string TypeToString() => "TimeSpan";
    public override string ToString() => Value.ToString("c", CultureInfo.InvariantCulture);
    public override object GetValue() => Value;

    public double TotalMilliseconds => Value.TotalMilliseconds;
    public double TotalSeconds => Value.TotalSeconds;
    public double TotalMinutes => Value.TotalMinutes;
    public double TotalHours => Value.TotalHours;
    public double TotalDays => Value.TotalDays;
    public long Ticks => Value.Ticks;
    public int Days => Value.Days;
    public int Hours => Value.Hours;
    public int Minutes => Value.Minutes;
    public int Seconds => Value.Seconds;
    public int Milliseconds => Value.Milliseconds;

    public TimeSpanLangValue Add(TimeSpanLangValue other) => new(Value + other.Value, Position);
    public TimeSpanLangValue Subtract(TimeSpanLangValue other) => new(Value - other.Value, Position);
    public TimeSpanLangValue Negate() => new(-Value, Position);
    public TimeSpanLangValue Duration() => new(Value.Duration(), Position);

    public override LangValueType Plus(LangValueType other)
    {
        if (other is TimeSpanLangValue span) return new TimeSpanLangValue(Value + span.Value, Position);
        if (other is DateTimeLangValue date) return new DateTimeLangValue(date.DateTimeValue + Value, Position);
        throw new InvalidOperationError(this, $"不支持类型 'TimeSpan' 和 '{other.TypeToString()}' 的加法操作");
    }

    public override LangValueType Minus(LangValueType other)
    {
        if (other is TimeSpanLangValue span) return new TimeSpanLangValue(Value - span.Value, Position);
        throw new InvalidOperationError(this, $"不支持类型 'TimeSpan' 和 '{other.TypeToString()}' 的减法操作");
    }

    public override LangValueType Times(LangValueType other)
    {
        var factor = other switch
        {
            IntLangValue i => i.Value,
            DoubleLangValue d => d.Value,
            _ => double.NaN
        };
        if (double.IsNaN(factor))
            throw new InvalidOperationError(this, $"不支持类型 'TimeSpan' 和 '{other.TypeToString()}' 的乘法操作");
        return new TimeSpanLangValue(TimeSpan.FromTicks((long)Math.Round(Value.Ticks * factor)), Position);
    }

    public override LangValueType Divide(LangValueType other)
    {
        var divisor = other switch
        {
            IntLangValue i => (double)i.Value,
            DoubleLangValue d => d.Value,
            _ => double.NaN
        };
        if (double.IsNaN(divisor))
            throw new InvalidOperationError(this, $"不支持类型 'TimeSpan' 和 '{other.TypeToString()}' 的除法操作");
        if (divisor == 0)
            throw new ZeroDivisionError(Position);
        return new TimeSpanLangValue(TimeSpan.FromTicks((long)Math.Round(Value.Ticks / divisor)), Position);
    }

    public override bool Equal(LangValueType? other) => other is TimeSpanLangValue span && Value == span.Value;
    public override bool Less(LangValueType? other) => other is TimeSpanLangValue span && Value < span.Value;
    public override bool Greater(LangValueType? other) => other is TimeSpanLangValue span && Value > span.Value;
    public override bool LessEqual(LangValueType? other) => other is TimeSpanLangValue span && Value <= span.Value;
    public override bool GreaterEqual(LangValueType? other) => other is TimeSpanLangValue span && Value >= span.Value;
    public override int GetHashCode() => Value.GetHashCode();

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
        {
            return id.IdName switch
            {
                "TotalMilliseconds" => new DoubleLangValue(TotalMilliseconds, Position),
                "TotalSeconds" => new DoubleLangValue(TotalSeconds, Position),
                "TotalMinutes" => new DoubleLangValue(TotalMinutes, Position),
                "TotalHours" => new DoubleLangValue(TotalHours, Position),
                "TotalDays" => new DoubleLangValue(TotalDays, Position),
                "Ticks" => new DoubleLangValue(Ticks, Position),
                "Days" => new IntLangValue(Days, Position),
                "Hours" => new IntLangValue(Hours, Position),
                "Minutes" => new IntLangValue(Minutes, Position),
                "Seconds" => new IntLangValue(Seconds, Position),
                "Milliseconds" => new IntLangValue(Milliseconds, Position),
                _ => throw new AttributeError(dotExpression.Position, id.IdName, "TimeSpan")
            };
        }

        if (dotExpression is Instance instance)
        {
            var args = TimeValueRuntime.EvaluateArguments(instance, manager);
            return TimeValueRuntime.InvokeTimeSpanInstance(this, instance.Id.IdName, args, instance.Position);
        }

        return base.Dot(dotExpression, manager);
    }
}

public partial class DateTimeLangValue(DateTimeOffset dateTimeValue, SourcePosition position = default) : LangValueType(position)
{
    public DateTimeOffset DateTimeValue { get; } = dateTimeValue;

    public override string TypeToString() => "DateTime";
    public override string ToString() =>
        DateTimeValue.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture);
    public override object GetValue() => DateTimeValue;

    public int Year => DateTimeValue.Year;
    public int Month => DateTimeValue.Month;
    public int Day => DateTimeValue.Day;
    public int Hour => DateTimeValue.Hour;
    public int Minute => DateTimeValue.Minute;
    public int Second => DateTimeValue.Second;
    public int Millisecond => DateTimeValue.Millisecond;
    public string Offset => DateTimeValue.ToString("zzz", CultureInfo.InvariantCulture);
    public int OffsetMinutes => (int)DateTimeValue.Offset.TotalMinutes;
    public string DayOfWeek => DateTimeValue.DayOfWeek.ToString();
    public long UnixTimeSeconds => DateTimeValue.ToUnixTimeSeconds();
    public long UnixTimeMilliseconds => DateTimeValue.ToUnixTimeMilliseconds();

    public DateTimeLangValue AddDays(double days) => new(DateTimeValue.AddDays(days), Position);
    public DateTimeLangValue AddMonths(int months) => new(DateTimeValue.AddMonths(months), Position);
    public DateTimeLangValue AddYears(int years) => new(DateTimeValue.AddYears(years), Position);
    public DateTimeLangValue AddHours(double hours) => new(DateTimeValue.AddHours(hours), Position);
    public DateTimeLangValue AddMinutes(double minutes) => new(DateTimeValue.AddMinutes(minutes), Position);
    public DateTimeLangValue AddSeconds(double seconds) => new(DateTimeValue.AddSeconds(seconds), Position);
    public DateTimeLangValue AddMilliseconds(double milliseconds) => new(DateTimeValue.AddMilliseconds(milliseconds), Position);
    public string Format(string format) => DateTimeValue.ToString(format, CultureInfo.InvariantCulture);
    public long ToUnixTimeSeconds() => DateTimeValue.ToUnixTimeSeconds();
    public long ToUnixTimeMilliseconds() => DateTimeValue.ToUnixTimeMilliseconds();
    public DateTimeLangValue ToTimeZone(string timeZoneId) =>
        new(TimeZoneInfo.ConvertTime(DateTimeValue, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)), Position);
    public DateTimeLangValue ToUtc() => new(DateTimeValue.ToUniversalTime(), Position);

    public override LangValueType Plus(LangValueType other)
    {
        if (other is TimeSpanLangValue span) return new DateTimeLangValue(DateTimeValue + span.Value, Position);
        throw new InvalidOperationError(this, $"不支持类型 'DateTime' 和 '{other.TypeToString()}' 的加法操作");
    }

    public override LangValueType Minus(LangValueType other)
    {
        if (other is TimeSpanLangValue span) return new DateTimeLangValue(DateTimeValue - span.Value, Position);
        if (other is DateTimeLangValue date) return new TimeSpanLangValue(DateTimeValue - date.DateTimeValue, Position);
        throw new InvalidOperationError(this, $"不支持类型 'DateTime' 和 '{other.TypeToString()}' 的减法操作");
    }

    public override bool Equal(LangValueType? other) =>
        other is DateTimeLangValue date && DateTimeValue.UtcDateTime == date.DateTimeValue.UtcDateTime;
    public override bool Less(LangValueType? other) =>
        other is DateTimeLangValue date && DateTimeValue.UtcDateTime < date.DateTimeValue.UtcDateTime;
    public override bool Greater(LangValueType? other) =>
        other is DateTimeLangValue date && DateTimeValue.UtcDateTime > date.DateTimeValue.UtcDateTime;
    public override bool LessEqual(LangValueType? other) =>
        other is DateTimeLangValue date && DateTimeValue.UtcDateTime <= date.DateTimeValue.UtcDateTime;
    public override bool GreaterEqual(LangValueType? other) =>
        other is DateTimeLangValue date && DateTimeValue.UtcDateTime >= date.DateTimeValue.UtcDateTime;
    public override int GetHashCode() => DateTimeValue.UtcDateTime.GetHashCode();

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
        {
            return id.IdName switch
            {
                "Year" => new IntLangValue(Year, Position),
                "Month" => new IntLangValue(Month, Position),
                "Day" => new IntLangValue(Day, Position),
                "Hour" => new IntLangValue(Hour, Position),
                "Minute" => new IntLangValue(Minute, Position),
                "Second" => new IntLangValue(Second, Position),
                "Millisecond" => new IntLangValue(Millisecond, Position),
                "Offset" => new StringLangValue(Offset, Position),
                "OffsetMinutes" => new IntLangValue(OffsetMinutes, Position),
                "DayOfWeek" => new StringLangValue(DayOfWeek, Position),
                "UnixTimeSeconds" => new DoubleLangValue(UnixTimeSeconds, Position),
                "UnixTimeMilliseconds" => new DoubleLangValue(UnixTimeMilliseconds, Position),
                _ => throw new AttributeError(dotExpression.Position, id.IdName, "DateTime")
            };
        }

        if (dotExpression is Instance instance)
        {
            var args = TimeValueRuntime.EvaluateArguments(instance, manager);
            return TimeValueRuntime.InvokeDateTimeInstance(this, instance.Id.IdName, args, instance.Position);
        }

        return base.Dot(dotExpression, manager);
    }
}

public partial class DateTimeClassLangValue : LangValueType
{
    private static readonly DateTimeClassLangValue Instance = new();
    public static DateTimeClassLangValue GetInstance() => Instance;
    public override string TypeToString() => "DateTimeClass";
    public override string ToDisplayString() => "DateTime";

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
        {
            if (TimeValueRuntime.DateTimeProperties.Contains(id.IdName))
                return TimeValueRuntime.InvokeDateTimeStatic(id.IdName, [], id.Position);
            throw new AttributeError(dotExpression.Position, id.IdName, "DateTime");
        }

        if (dotExpression is Instance instance)
        {
            var args = TimeValueRuntime.EvaluateArguments(instance, manager);
            return TimeValueRuntime.InvokeDateTimeStatic(instance.Id.IdName, args, instance.Position);
        }

        return base.Dot(dotExpression, manager);
    }
}

public partial class TimeSpanClassLangValue : LangValueType
{
    private static readonly TimeSpanClassLangValue Instance = new();
    public static TimeSpanClassLangValue GetInstance() => Instance;
    public override string TypeToString() => "TimeSpanClass";
    public override string ToDisplayString() => "TimeSpan";

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
        {
            if (TimeValueRuntime.TimeSpanProperties.Contains(id.IdName))
                return TimeValueRuntime.InvokeTimeSpanStatic(id.IdName, [], id.Position);
            throw new AttributeError(dotExpression.Position, id.IdName, "TimeSpan");
        }

        if (dotExpression is Instance instance)
        {
            var args = TimeValueRuntime.EvaluateArguments(instance, manager);
            return TimeValueRuntime.InvokeTimeSpanStatic(instance.Id.IdName, args, instance.Position);
        }

        return base.Dot(dotExpression, manager);
    }
}

public static class TimeValueRuntime
{
    private static readonly AsyncLocal<DateTimeOffset?> ClockOverride = new();

    public static readonly HashSet<string> DateTimeProperties = new(StringComparer.Ordinal)
        { "Now", "UtcNow", "Today" };
    public static readonly HashSet<string> TimeSpanProperties = new(StringComparer.Ordinal)
        { "Zero" };

    private static readonly Regex IsoPattern = new(
        @"^\d{4}-\d{2}-\d{2}(?:[T ]\d{2}:\d{2}(?::\d{2}(?:\.\d{1,7})?)?)?(?:Z|[+-]\d{2}:?\d{2})?$",
        RegexOptions.Compiled);

    private static readonly Regex DateOnlyPattern = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled);
    private static readonly Regex OffsetPattern = new(@"(?:Z|[+-]\d{2}:?\d{2})$", RegexOptions.Compiled);
    private static readonly Regex HasTimePattern = new(@"^\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}", RegexOptions.Compiled);

    public static bool IsStaticClass(string className) => className is "DateTime" or "TimeSpan";

    public static LangValueType InvokeStaticMember(string className, string memberName,
        List<LangValueType> args, SourcePosition position) => className switch
    {
        "DateTime" => InvokeDateTimeStatic(memberName, args, position),
        "TimeSpan" => InvokeTimeSpanStatic(memberName, args, position),
        _ => throw new AttributeError(position, memberName, className)
    };

    public static object InvokeStaticForIl(string className, string memberName, object?[] args,
        int line, int column, string? fileName)
    {
        var position = new SourcePosition(line, column, string.IsNullOrEmpty(fileName) ? null : fileName);
        var wrapped = args.Select(IlValueBridge.Wrap).ToList();
        return InvokeStaticMember(className, memberName, wrapped, position);
    }

    public static List<LangValueType> EvaluateArguments(Instance instance, VariateManager manager)
    {
        var interpreter = RuntimeVisitors.CreateInterpreter(manager);
        var positional = instance.Ids
            .Select(arg => arg.Accept(interpreter))
            .ToList();
        if (instance.NamedArgs is { Count: > 0 })
        {
            foreach (var named in instance.NamedArgs)
                positional.Add(named.Value.Accept(interpreter));
        }
        return positional;
    }

    public static LangValueType InvokeDateTimeStatic(string member, List<LangValueType> args, SourcePosition position)
    {
        switch (member)
        {
            case "Now":
            case "Now()":
                RequireArgs(member, args, 0, position);
                return NowValue(position);
            case "UtcNow":
                RequireArgs(member, args, 0, position);
                var utcNow = ClockOverride.Value?.ToUniversalTime() ?? DateTimeOffset.UtcNow;
                return new DateTimeLangValue(utcNow, position);
            case "Today":
                RequireArgs(member, args, 0, position);
                var current = ClockOverride.Value ?? DateTimeOffset.Now;
                return new DateTimeLangValue(
                    new DateTimeOffset(current.Year, current.Month, current.Day, 0, 0, 0, current.Offset), position);
            case "Parse":
                return ParseDateTime(args, position);
            case "TryParse":
                return TryParseDateTime(args, position);
            case "SetClock":
                if (args.Count != 1)
                    throw new ArgumentError(position, $"DateTime.SetClock 期望 1 个参数，提供了 {args.Count} 个");
                ClockOverride.Value = args[0] switch
                {
                    DateTimeLangValue date => date.DateTimeValue,
                    StringLangValue text => ParseRequired(text.Value, null, position),
                    _ => throw new TypeError(position, "DateTime 或 String", args[0].TypeToString())
                };
                return VoidLangValue.Instance;
            case "ClearClock":
                RequireArgs(member, args, 0, position);
                ClockOverride.Value = null;
                return VoidLangValue.Instance;
            default:
                throw new AttributeError(position, member, "DateTime");
        }
    }

    public static LangValueType InvokeTimeSpanStatic(string member, List<LangValueType> args, SourcePosition position)
    {
        switch (member)
        {
            case "Zero":
                return new TimeSpanLangValue(TimeSpan.Zero, position);
            case "FromMilliseconds":
                return FromFactory(member, args, position, TimeSpan.FromMilliseconds);
            case "FromSeconds":
                return FromFactory(member, args, position, TimeSpan.FromSeconds);
            case "FromMinutes":
                return FromFactory(member, args, position, TimeSpan.FromMinutes);
            case "FromHours":
                return FromFactory(member, args, position, TimeSpan.FromHours);
            case "FromDays":
                return FromFactory(member, args, position, TimeSpan.FromDays);
            case "FromTicks":
                if (args.Count != 1 || args[0] is not IntLangValue ticks)
                    throw new ArgumentError(position, "TimeSpan.FromTicks 期望 1 个整数参数");
                try { return new TimeSpanLangValue(TimeSpan.FromTicks(ticks.Value), position); }
                catch (ArgumentOutOfRangeException ex) { throw new InvalidOperationError(position, ex.Message); }
            default:
                throw new AttributeError(position, member, "TimeSpan");
        }
    }

    private static LangValueType FromFactory(string name, List<LangValueType> args, SourcePosition position, Func<double, TimeSpan> factory)
    {
        if (args.Count != 1)
            throw new ArgumentError(position, $"{name} 期望 1 个参数，提供了 {args.Count} 个");
        double value;
        if (args[0] is IntLangValue i) value = i.Value;
        else if (args[0] is DoubleLangValue d) value = d.Value;
        else throw new TypeError(position, "Number", args[0].TypeToString());
        if (double.IsNaN(value) || double.IsInfinity(value))
            throw new ArgumentError(position, $"{name} 不接受 NaN 或无穷大");
        try
        {
            return new TimeSpanLangValue(factory(value), position);
        }
        catch (OverflowException ex)
        {
            throw new InvalidOperationError(position, $"{name} 结果溢出: {ex.Message}");
        }
    }

    public static LangValueType InvokeDateTimeInstance(DateTimeLangValue value, string member, List<LangValueType> args, SourcePosition position)
    {
        switch (member)
        {
            case "AddDays": return value.AddDays(RequireNumber(member, args, position));
            case "AddMonths": return value.AddMonths(RequireInt(member, args, position));
            case "AddYears": return value.AddYears(RequireInt(member, args, position));
            case "AddHours": return value.AddHours(RequireNumber(member, args, position));
            case "AddMinutes": return value.AddMinutes(RequireNumber(member, args, position));
            case "AddSeconds": return value.AddSeconds(RequireNumber(member, args, position));
            case "AddMilliseconds": return value.AddMilliseconds(RequireNumber(member, args, position));
            case "Format":
                if (args.Count != 1 || args[0] is not StringLangValue format)
                    throw new ArgumentError(position, "DateTime.Format 期望 1 个字符串参数");
                return new StringLangValue(value.Format(format.Value), position);
            case "ToUnixTimeSeconds":
                RequireArgs(member, args, 0, position);
                return new DoubleLangValue(value.ToUnixTimeSeconds(), position);
            case "ToUnixTimeMilliseconds":
                RequireArgs(member, args, 0, position);
                return new DoubleLangValue(value.ToUnixTimeMilliseconds(), position);
            case "ToTimeZone":
                if (args.Count != 1 || args[0] is not StringLangValue tz)
                    throw new ArgumentError(position, "DateTime.ToTimeZone 期望 1 个时区 ID 参数");
                try
                {
                    return value.ToTimeZone(tz.Value);
                }
                catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
                {
                    throw new ArgumentError(position, $"无效的时区 ID: {tz.Value}");
                }
            case "ToUtc":
                RequireArgs(member, args, 0, position);
                return value.ToUtc();
            case "ToStr":
            case "ToString":
                RequireArgs(member, args, 0, position);
                return new StringLangValue(value.ToString(), position);
            default:
                throw new AttributeError(position, member, "DateTime");
        }
    }

    public static LangValueType InvokeTimeSpanInstance(TimeSpanLangValue value, string member, List<LangValueType> args, SourcePosition position)
    {
        switch (member)
        {
            case "Add":
                if (args.Count != 1 || args[0] is not TimeSpanLangValue add)
                    throw new TypeError(position, "TimeSpan", args.Count == 0 ? "missing" : args[0].TypeToString());
                return value.Add(add);
            case "Subtract":
                if (args.Count != 1 || args[0] is not TimeSpanLangValue sub)
                    throw new TypeError(position, "TimeSpan", args.Count == 0 ? "missing" : args[0].TypeToString());
                return value.Subtract(sub);
            case "Negate":
                RequireArgs(member, args, 0, position);
                return value.Negate();
            case "Duration":
                RequireArgs(member, args, 0, position);
                return value.Duration();
            case "ToStr":
            case "ToString":
                RequireArgs(member, args, 0, position);
                return new StringLangValue(value.ToString(), position);
            default:
                throw new AttributeError(position, member, "TimeSpan");
        }
    }

    public static LangValueType NowValue(SourcePosition position) =>
        new DateTimeLangValue(ClockOverride.Value ?? DateTimeOffset.Now, position);

    private static LangValueType ParseDateTime(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count is < 1 or > 2 || args[0] is not StringLangValue text)
            throw new ArgumentError(position, "DateTime.Parse 期望 1-2 个参数（text[, mode]）");
        string? mode = null;
        if (args.Count == 2)
        {
            if (args[1] is not StringLangValue modeValue)
                throw new TypeError(position, "String", args[1].TypeToString());
            mode = modeValue.Value;
        }
        return new DateTimeLangValue(ParseRequired(text.Value, mode, position), position);
    }

    private static LangValueType TryParseDateTime(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count is < 1 or > 2 || args[0] is not StringLangValue text)
            throw new ArgumentError(position, "DateTime.TryParse 期望 1-2 个参数（text[, mode]）");
        string? mode = null;
        if (args.Count == 2)
        {
            if (args[1] is not StringLangValue modeValue)
                throw new TypeError(position, "String", args[1].TypeToString());
            mode = modeValue.Value;
        }
        if (!TryParse(text.Value, mode, out var parsed))
            return TupleLangValue.FromValues(
                [new BoolLangValue(false, position), new NullLangValue(position)],
                ["success", "value"], position);
        return TupleLangValue.FromValues(
            [new BoolLangValue(true, position), new DateTimeLangValue(parsed, position)],
            ["success", "value"], position);
    }

    private static DateTimeOffset ParseRequired(string text, string? mode, SourcePosition position)
    {
        if (TryParse(text, mode, out var parsed)) return parsed;
        throw new ArgumentError(position, $"无法解析时间文本 '{text}'（需要明确偏移或提供解析模式）");
    }

    public static bool TryParse(string text, string? mode, out DateTimeOffset result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        if (!IsoPattern.IsMatch(trimmed)) return false;

        if (DateOnlyPattern.IsMatch(trimmed))
        {
            if (!DateTime.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date)) return false;
            if (TimeZoneInfo.Local.IsInvalidTime(date) || TimeZoneInfo.Local.IsAmbiguousTime(date))
                return false;
            var localOffset = TimeZoneInfo.Local.GetUtcOffset(date);
            result = new DateTimeOffset(date.Year, date.Month, date.Day, 0, 0, 0, localOffset);
            return true;
        }

        if (OffsetPattern.IsMatch(trimmed))
        {
            return DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out result);
        }

        if (HasTimePattern.IsMatch(trimmed))
        {
            if (string.IsNullOrEmpty(mode) || (mode != "utc" && mode != "local"))
                return false;
            var normalized = trimmed.Replace(' ', 'T');
            var formats = new[]
            {
                "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"
            };
            if (!DateTime.TryParseExact(normalized, formats, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed)) return false;
            if (mode == "utc")
            {
                result = new DateTimeOffset(DateTime.SpecifyKind(parsed, DateTimeKind.Utc));
                return true;
            }
            if (TimeZoneInfo.Local.IsInvalidTime(parsed) || TimeZoneInfo.Local.IsAmbiguousTime(parsed))
                return false;
            var offset = TimeZoneInfo.Local.GetUtcOffset(parsed);
            result = new DateTimeOffset(parsed, offset);
            return true;
        }

        return false;
    }

    private static void RequireArgs(string member, List<LangValueType> args, int count, SourcePosition position)
    {
        if (args.Count != count)
            throw new ArgumentError(position, $"{member} 期望 {count} 个参数，提供了 {args.Count} 个");
    }

    private static int RequireInt(string member, List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 1 || args[0] is not IntLangValue i)
            throw new ArgumentError(position, $"{member} 期望 1 个整数参数");
        return i.Value;
    }

    private static double RequireNumber(string member, List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 1) throw new ArgumentError(position, $"{member} 期望 1 个数值参数");
        return args[0] switch
        {
            IntLangValue i => i.Value,
            DoubleLangValue d => d.Value,
            _ => throw new TypeError(position, "Number", args[0].TypeToString())
        };
    }
}
