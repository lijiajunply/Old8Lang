using Old8Lang.Ide.Core.Dap;

namespace Old8Lang.Ide.Core.Ui;

public sealed record BreakpointAdvancedEdit(string? Condition, string? HitCondition, string? LogMessage);

public enum BreakpointAdvancedField
{
    Condition,
    HitCondition,
    LogMessage
}

public static class BreakpointEditRules
{
    public static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool CanEdit(DapCapabilities? capabilities, BreakpointAdvancedField field)
    {
        if (capabilities is null)
        {
            return false;
        }

        return field switch
        {
            BreakpointAdvancedField.Condition => capabilities.SupportsConditionalBreakpoints,
            BreakpointAdvancedField.HitCondition => capabilities.SupportsHitConditionalBreakpoints,
            BreakpointAdvancedField.LogMessage => capabilities.SupportsLogPoints,
            _ => false
        };
    }

    public static string DisabledReason(
        DapCapabilities? capabilities,
        BreakpointAdvancedField field)
    {
        var fieldName = field switch
        {
            BreakpointAdvancedField.Condition => "条件断点",
            BreakpointAdvancedField.HitCondition => "命中次数条件",
            _ => "日志断点"
        };
        return capabilities is null
            ? $"连接调试会话并确认支持后，才可编辑{fieldName}"
            : $"当前调试适配器未声明支持{fieldName}";
    }

    public static bool TryValidate(
        string? condition,
        string? hitCondition,
        string? logMessage,
        out string? error)
    {
        error = null;
        var normalizedCondition = NormalizeOptional(condition);
        if (normalizedCondition is not null &&
            (normalizedCondition.IndexOfAny(['\r', '\n']) >= 0 || normalizedCondition.Length > 4096))
        {
            error = "条件表达式必须为单行且不能过长。";
            return false;
        }

        if (NormalizeOptional(logMessage) is { } normalizedLog &&
            normalizedLog.IndexOfAny(['\r', '\n']) >= 0)
        {
            error = "日志消息必须为单行文本。";
            return false;
        }

        var hit = NormalizeOptional(hitCondition);
        if (hit is not null && !IsValidHitCondition(hit))
        {
            error = "命中条件格式无效：请输入正整数、%N 或比较表达式（如 >=3）。";
            return false;
        }

        return true;
    }

    public static bool IsValidHitCondition(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var text = value.Trim();
        if (int.TryParse(text, out var exact))
        {
            return exact > 0;
        }

        if (text.StartsWith('%'))
        {
            return int.TryParse(text[1..].Trim(), out var modulus) && modulus > 0;
        }

        foreach (var prefix in new[] { ">=", "<=", "==", "!=", ">", "<" })
        {
            if (!text.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            return int.TryParse(text[prefix.Length..].Trim(), out var target) && target >= 0;
        }

        return false;
    }
}
