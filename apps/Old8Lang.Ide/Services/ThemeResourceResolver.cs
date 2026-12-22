using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Old8Lang.Ide.Services;

/// <summary>
/// 统一动态解析 JetBrains New UI 语义画刷与颜色，消除 C# 代码中的硬编码色值。
/// </summary>
public static class ThemeResourceResolver
{
    public static IBrush ResolveBrush(string resourceKey, string fallbackHex, Visual? scope = null)
    {
        var theme = scope?.ActualThemeVariant ?? Application.Current?.ActualThemeVariant;
        if (scope is not null
            && scope.TryFindResource(resourceKey, theme, out var scoped)
            && scoped is IBrush scopedBrush)
        {
            return scopedBrush;
        }

        if (Application.Current is not null
            && Application.Current.TryFindResource(resourceKey, theme, out var appRes)
            && appRes is IBrush appBrush)
        {
            return appBrush;
        }

        return new SolidColorBrush(Color.Parse(fallbackHex));
    }

    public static Color ResolveColor(string resourceKey, string fallbackHex, Visual? scope = null)
    {
        var brush = ResolveBrush(resourceKey, fallbackHex, scope);
        return brush is ISolidColorBrush solid ? solid.Color : Color.Parse(fallbackHex);
    }
}
