namespace Old8Lang.GuiLib;

/// <summary>
/// Gui 模块的宿主级异常，消息直接面向脚本作者。
/// </summary>
public sealed class GuiException : Exception
{
    public GuiException(string message) : base(message)
    {
    }

    public GuiException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public static class GuiErrors
{
    public static GuiException Argument(string functionName, int argumentPosition, string message) =>
        new($"{functionName}: 第 {argumentPosition} 个参数 {message}");

    public static GuiException Modifier(string modifierName, string message) =>
        new($"{modifierName}: {message}");

    public static double RequireFiniteNumber(string functionName, int argumentPosition, object? value,
        string? name = null)
    {
        var label = name is null ? string.Empty : $"'{name}' ";
        if (value is null)
        {
            throw Argument(functionName, argumentPosition, $"{label}必须是有限数值，不能为 null");
        }

        double number;
        try
        {
            number = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            throw Argument(functionName, argumentPosition, $"{label}必须是有限数值，实际为 {value.GetType().Name}");
        }

        if (double.IsNaN(number) || double.IsInfinity(number))
        {
            throw Argument(functionName, argumentPosition, $"{label}必须是有限数值");
        }

        return number;
    }
}
