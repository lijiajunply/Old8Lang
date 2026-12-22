using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>导航历史编排所需的宿主状态与回调。</summary>
public interface INavigationHistoryHost
{
    NavigationHistory Navigation { get; }
    string StatusBarMessage { get; set; }
    string NavigationStatusText { get; set; }
    Func<IReadOnlyList<NavigationLocation>, Task<NavigationLocation?>>? ChooseNavigationLocation { get; }
    Task OpenFileAsync(string filePath);
    DocumentTabViewModel? FindOpenTabByPath(string filePath);
    void NavigateToLocation(string filePath, int line, int column);
    void RestoreNavigationSelection(NavigationLocation location);
    void NotifyNavigationHistoryChanged();
}

/// <summary>
/// 导航历史编排：记录访问/编辑位置、前进后退与最近位置恢复、上次编辑跳转，
/// 并同步导航状态文本与历史可用属性通知。
/// </summary>
public sealed class NavigationHistoryService(INavigationHistoryHost host)
{
    private bool _suppressNavigationRecording;

    public bool IsRecordingSuppressed => _suppressNavigationRecording;

    public void RecordNavigationVisit(string filePath, int line, int column, NavigationSelection? selection = null)
    {
        if (_suppressNavigationRecording || string.IsNullOrWhiteSpace(filePath) || line <= 0) return;
        host.Navigation.RecordVisit(new NavigationLocation(filePath, line, Math.Max(1, column), selection));
        NotifyNavigationChanged();
    }

    public void RecordNavigationEdit(string filePath, int line, int column, NavigationSelection? selection = null)
    {
        if (_suppressNavigationRecording || string.IsNullOrWhiteSpace(filePath) || line <= 0) return;
        host.Navigation.RecordEdit(new NavigationLocation(filePath, line, Math.Max(1, column), selection));
        NotifyNavigationChanged();
    }

    public async Task NavigateToHistoryLocationAsync(
        NavigationLocation location,
        bool recordVisit = true)
    {
        if (!string.IsNullOrWhiteSpace(location.FilePath) && File.Exists(location.FilePath))
        {
            await host.OpenFileAsync(location.FilePath);
            var tab = host.FindOpenTabByPath(location.FilePath);
            if (tab is null) return;
            if (tab.IsFormMode) tab.IsFormMode = false;
        }

        if (recordVisit)
        {
            _suppressNavigationRecording = true;
            try
            {
                RecordNavigationVisit(location.FilePath, location.Line, location.Column, location.Selection);
            }
            finally
            {
                _suppressNavigationRecording = false;
            }
        }

        host.NavigateToLocation(location.FilePath, location.Line, location.Column);
        if (location.Selection is not null)
        {
            host.RestoreNavigationSelection(location);
        }
    }

    public async Task NavigateBackAsync()
    {
        if (!host.Navigation.GoBack(out var target) || target is null)
        {
            host.StatusBarMessage = "没有可后退的导航位置";
            return;
        }

        NotifyNavigationChanged();
        await RestoreHistoryTargetAsync(target);
    }

    public async Task NavigateForwardAsync()
    {
        if (!host.Navigation.GoForward(out var target) || target is null)
        {
            host.StatusBarMessage = "没有可前进的导航位置";
            return;
        }

        NotifyNavigationChanged();
        await RestoreHistoryTargetAsync(target);
    }

    public async Task GoToLastEditAsync()
    {
        if (host.Navigation.LastEdit is not { } target)
        {
            host.StatusBarMessage = "当前会话还没有编辑位置";
            return;
        }

        _suppressNavigationRecording = true;
        try
        {
            if (host.FindOpenTabByPath(target.FilePath) is null && File.Exists(target.FilePath))
            {
                await host.OpenFileAsync(target.FilePath);
            }

            host.Navigation.RecordVisit(target);
            NotifyNavigationChanged();
            host.NavigateToLocation(target.FilePath, target.Line, target.Column);
            if (target.Selection is not null)
            {
                host.RestoreNavigationSelection(target);
            }
        }
        finally
        {
            _suppressNavigationRecording = false;
        }
    }

    public async Task OpenRecentLocationsAsync()
    {
        if (host.Navigation.RecentLocations.Count == 0)
        {
            host.StatusBarMessage = "没有最近导航位置";
            return;
        }

        if (host.ChooseNavigationLocation is null)
        {
            await RestoreHistoryTargetAsync(host.Navigation.RecentLocations[0]);
            return;
        }

        var chosen = await host.ChooseNavigationLocation([.. host.Navigation.RecentLocations]);
        if (chosen is null) return;
        host.Navigation.RecordVisit(chosen);
        NotifyNavigationChanged();
        await RestoreHistoryTargetAsync(chosen);
    }

    public void ClearNavigationHistory()
    {
        host.Navigation.Clear();
        NotifyNavigationChanged();
    }

    private async Task RestoreHistoryTargetAsync(NavigationLocation target)
    {
        _suppressNavigationRecording = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(target.FilePath) && File.Exists(target.FilePath) &&
                host.FindOpenTabByPath(target.FilePath) is null)
            {
                await host.OpenFileAsync(target.FilePath);
            }

            host.NavigateToLocation(target.FilePath, target.Line, target.Column);
            if (target.Selection is not null)
            {
                host.RestoreNavigationSelection(target);
            }
        }
        finally
        {
            _suppressNavigationRecording = false;
        }
    }

    private void NotifyNavigationChanged()
    {
        host.NavigationStatusText = host.Navigation.Current is { } current
            ? $"位置：{Path.GetFileName(current.FilePath)}:{current.Line}:{current.Column}"
            : "";
        host.NotifyNavigationHistoryChanged();
    }
}
