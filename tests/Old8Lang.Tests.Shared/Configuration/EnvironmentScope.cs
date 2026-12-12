using System.Globalization;

namespace Old8Lang.Tests.Shared.Configuration;

/// <summary>环境变量与 culture 的恢复边界；Dispose 时还原进入前状态。</summary>
public sealed class EnvironmentScope : IDisposable
{
    private readonly Dictionary<string, string?> _previous = new(StringComparer.Ordinal);
    private readonly CultureInfo _previousCulture;
    private readonly CultureInfo _previousUiCulture;

    public EnvironmentScope()
    {
        _previousCulture = CultureInfo.CurrentCulture;
        _previousUiCulture = CultureInfo.CurrentUICulture;
    }

    public EnvironmentScope Set(string name, string? value)
    {
        if (!_previous.ContainsKey(name))
            _previous[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        return this;
    }

    public EnvironmentScope SetCulture(string culture)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentCulture = info;
        CultureInfo.CurrentUICulture = info;
        return this;
    }

    public void Dispose()
    {
        foreach (var (name, value) in _previous)
            Environment.SetEnvironmentVariable(name, value);
        CultureInfo.CurrentCulture = _previousCulture;
        CultureInfo.CurrentUICulture = _previousUiCulture;
    }
}
