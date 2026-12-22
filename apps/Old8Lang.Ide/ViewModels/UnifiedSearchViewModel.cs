using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;

/// <summary>
/// 统一搜索 / 命令面板 / 上下文动作浮层的视图模型。
/// </summary>
public partial class UnifiedSearchViewModel : ViewModelBase, IDisposable
{
    private readonly UnifiedSearchEngine _engine;
    private readonly IdeCommandRegistry _registry;
    private readonly Func<IdeCommandContext> _contextProvider;
    private readonly Func<IReadOnlyList<string>> _recentFilesProvider;
    private readonly Func<IReadOnlyList<string>> _recentCommandsProvider;
    private readonly Func<CancellationToken, Task<IReadOnlyList<SearchFileCandidate>>> _filesProvider;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<SearchSymbolCandidate>>> _symbolsProvider;
    private readonly Func<UnifiedSearchItem, Task<bool>> _itemExecutor;

    public UnifiedSearchViewModel(
        IdeCommandRegistry registry,
        Func<IdeCommandContext> contextProvider,
        Func<IReadOnlyList<string>> recentFilesProvider,
        Func<IReadOnlyList<string>> recentCommandsProvider,
        Func<CancellationToken, Task<IReadOnlyList<SearchFileCandidate>>> filesProvider,
        Func<string, CancellationToken, Task<IReadOnlyList<SearchSymbolCandidate>>> symbolsProvider,
        Func<UnifiedSearchItem, Task<bool>> itemExecutor,
        TimeSpan? debounceDelay = null)
    {
        _registry = registry;
        _engine = new UnifiedSearchEngine(registry, debounceDelay);
        _contextProvider = contextProvider;
        _recentFilesProvider = recentFilesProvider;
        _recentCommandsProvider = recentCommandsProvider;
        _filesProvider = filesProvider;
        _symbolsProvider = symbolsProvider;
        _itemExecutor = itemExecutor;
    }

    public ObservableCollection<UnifiedSearchItem> Results { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial bool IsContextActionMode { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial UnifiedSearchScope Scope { get; set; } = UnifiedSearchScope.All;

    [ObservableProperty]
    public partial UnifiedSearchItem? SelectedItem { get; set; }

    [ObservableProperty]
    public partial bool IsSearching { get; set; }

    [ObservableProperty]
    public partial string WarningMessage { get; set; } = "";

    [ObservableProperty]
    public partial string EmptyMessage { get; set; } = "";

    public event Action? Opened;
    public event Action<bool>? Closed;

    public string HeaderTitle => IsContextActionMode ? "上下文动作" : "统一搜索";

    public string PlaceholderText => IsContextActionMode
        ? "筛选当前位置可用的上下文动作..."
        : Scope switch
        {
            UnifiedSearchScope.Commands => "输入命令名称或关键词...",
            UnifiedSearchScope.Files => "输入文件名或路径...",
            UnifiedSearchScope.Symbols => "输入符号名称...",
            UnifiedSearchScope.Recent => "筛选最近文件与命令...",
            _ => "搜索文件、符号、命令或最近项..."
        };

    public bool IsScopeAll => !IsContextActionMode && Scope == UnifiedSearchScope.All;
    public bool IsScopeRecent => !IsContextActionMode && Scope == UnifiedSearchScope.Recent;
    public bool IsScopeFiles => !IsContextActionMode && Scope == UnifiedSearchScope.Files;
    public bool IsScopeSymbols => !IsContextActionMode && Scope == UnifiedSearchScope.Symbols;
    public bool IsScopeCommands => !IsContextActionMode && Scope == UnifiedSearchScope.Commands;
    public bool HasWarning => !string.IsNullOrWhiteSpace(WarningMessage);
    public bool ShowEmptyState => !IsSearching && Results.Count == 0;

    partial void OnQueryChanged(string value)
    {
        _ = value;
        if (!IsOpen) return;
        _ = RefreshResultsAsync(skipDebounce: false);
    }

    partial void OnScopeChanged(UnifiedSearchScope value)
    {
        _ = value;
        NotifyScopeProperties();
        if (!IsOpen) return;
        _ = RefreshResultsAsync(skipDebounce: true);
    }

    partial void OnIsContextActionModeChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(HeaderTitle));
        OnPropertyChanged(nameof(PlaceholderText));
        NotifyScopeProperties();
    }

    partial void OnWarningMessageChanged(string value)
    {
        _ = value;
        OnPropertyChanged(nameof(HasWarning));
    }
    partial void OnIsSearchingChanged(bool value)
    {
        _ = value;
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    private void NotifyScopeProperties()
    {
        OnPropertyChanged(nameof(PlaceholderText));
        OnPropertyChanged(nameof(IsScopeAll));
        OnPropertyChanged(nameof(IsScopeRecent));
        OnPropertyChanged(nameof(IsScopeFiles));
        OnPropertyChanged(nameof(IsScopeSymbols));
        OnPropertyChanged(nameof(IsScopeCommands));
    }

    public void Open(UnifiedSearchScope initialScope = UnifiedSearchScope.All)
    {
        IsContextActionMode = false;
        Scope = initialScope;
        Query = "";
        WarningMessage = "";
        EmptyMessage = "";
        IsOpen = true;
        Opened?.Invoke();
        _ = RefreshResultsAsync(skipDebounce: true);
    }

    public void OpenContextActions()
    {
        IsContextActionMode = true;
        Query = "";
        WarningMessage = "";
        EmptyMessage = "";
        IsOpen = true;
        Opened?.Invoke();
        _ = RefreshResultsAsync(skipDebounce: true);
    }

    /// <summary>快捷键预设或平台变化后刷新打开中的搜索结果（提示与分发保持一致）。</summary>
    public void RefreshShortcutContext()
    {
        if (IsOpen)
        {
            _ = RefreshResultsAsync(skipDebounce: true);
        }
    }

    public void CancelAndClose()
    {
        if (!IsOpen) return;
        _engine.CancelPending();
        IsSearching = false;
        IsOpen = false;
        Closed?.Invoke(false);
    }

    [RelayCommand]
    public void SelectScopeAll() => Scope = UnifiedSearchScope.All;

    [RelayCommand]
    public void SelectScopeRecent() => Scope = UnifiedSearchScope.Recent;

    [RelayCommand]
    public void SelectScopeFiles() => Scope = UnifiedSearchScope.Files;

    [RelayCommand]
    public void SelectScopeSymbols() => Scope = UnifiedSearchScope.Symbols;

    [RelayCommand]
    public void SelectScopeCommands() => Scope = UnifiedSearchScope.Commands;

    public void CycleScope(bool reverse = false)
    {
        if (IsContextActionMode) return;
        var scopes = new[]
        {
            UnifiedSearchScope.All,
            UnifiedSearchScope.Recent,
            UnifiedSearchScope.Files,
            UnifiedSearchScope.Symbols,
            UnifiedSearchScope.Commands
        };
        var idx = Array.IndexOf(scopes, Scope);
        var next = reverse ? (idx - 1 + scopes.Length) % scopes.Length : (idx + 1) % scopes.Length;
        Scope = scopes[next];
    }

    public void MoveSelection(int delta)
    {
        if (Results.Count == 0) return;
        var currentIndex = SelectedItem is null ? -1 : Results.IndexOf(SelectedItem);
        var nextIndex = currentIndex < 0
            ? (delta >= 0 ? 0 : Results.Count - 1)
            : (currentIndex + delta + Results.Count) % Results.Count;
        SelectedItem = Results[nextIndex];
    }

    public async Task<bool> AcceptItemAsync(UnifiedSearchItem? item = null)
    {
        var target = item ?? SelectedItem ?? Results.FirstOrDefault();
        if (target is null) return false;
        if (!target.IsEnabled)
        {
            WarningMessage = target.DisabledReason ?? "该命令当前不可用";
            return false;
        }

        _engine.CancelPending();
        IsSearching = false;
        IsOpen = false;
        Closed?.Invoke(true);
        return await _itemExecutor(target);
    }

    public async Task RefreshResultsAsync(bool skipDebounce)
    {
        if (!IsOpen) return;

        if (IsContextActionMode)
        {
            var ctx = _contextProvider();
            var actions = _registry.GetContextActions(ctx);
            var q = Query.Trim();
            var matched = actions
                .Select(a => new
                {
                    Eval = a,
                    Score = q.Length == 0
                        ? 100
                        : UnifiedSearchEngine.ScoreMatch(q, a.Descriptor.Title, string.Join(' ', a.Descriptor.Keywords))
                })
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .Select(x => new UnifiedSearchItem(
                    UnifiedSearchItemKind.Command,
                    x.Eval.Descriptor.Title,
                    x.Eval.Descriptor.Category,
                    ShortcutHint: x.Eval.ShortcutHint,
                    CommandId: x.Eval.Descriptor.Id,
                    IsEnabled: x.Eval.Availability.CanExecute,
                    DisabledReason: x.Eval.Availability.DisabledReason,
                    Score: x.Score))
                .ToArray();

            ApplyItems(matched, warning: null, emptyHint: "当前位置没有可用的上下文动作");
            return;
        }

        IsSearching = true;
        var context = _contextProvider();
        var result = await _engine.SearchAsync(
            Query,
            Scope,
            context,
            _recentFilesProvider,
            _recentCommandsProvider,
            _filesProvider,
            _symbolsProvider,
            skipDebounce: skipDebounce);

        if (result is null || !IsOpen)
        {
            return;
        }

        void UpdateUi()
        {
            if (!IsOpen || result.SequenceId != _engine.LatestSequence) return;
            IsSearching = false;
            var emptyHint = string.IsNullOrWhiteSpace(result.Query)
                ? "暂无最近项，输入关键词开始搜索"
                : $"未找到与 “{result.Query}” 匹配的结果";
            ApplyItems(result.Items, result.WarningMessage, emptyHint);
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            UpdateUi();
        }
        else
        {
            Dispatcher.UIThread.Post(UpdateUi);
        }
    }

    private void ApplyItems(IReadOnlyList<UnifiedSearchItem> items, string? warning, string emptyHint)
    {
        Results.Clear();
        foreach (var item in items)
        {
            Results.Add(item);
        }

        WarningMessage = warning ?? "";
        EmptyMessage = items.Count == 0 ? emptyHint : "";
        SelectedItem = Results.FirstOrDefault(i => i.IsEnabled) ?? Results.FirstOrDefault();
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    public void Dispose() => _engine.Dispose();
}
