using Avalonia.Interactivity;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Ide.Views.Shell;

namespace Old8Lang.Ide.Views;

/// <summary>
/// 主窗口的自定义标签页（性能分析报告、重构预览）与侧边/右侧栏导航按钮事件。
/// </summary>
public partial class MainWindow
{
    private void OnOpenProfilerReportTabRequested(string entryPath, string modeLabel)
    {
        if (_vm is null) return;
        var tabPath = $"[profiler]::{entryPath}::{modeLabel}";
        var existing = _vm.OpenTabs.FirstOrDefault(t => string.Equals(t.FilePath, tabPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (existing.CustomTabContent is ProfilerReportTabView existingView)
            {
                existingView.SyncCharts();
            }

            _vm.ActiveTab = existing;
            return;
        }

        var view = new ProfilerReportTabView { DataContext = _vm.Profiler };
        view.NavigateToSourceRequested += async (file, line) =>
        {
            if (_vm is not null && File.Exists(file))
            {
                await _vm.JumpToSourceAsync(file, line);
            }
        };
        view.SyncCharts();

        var tab = new DocumentTabViewModel(
            tabPath,
            "",
            isReadOnly: true,
            tabKind: DocumentTabKind.ProfilerReport,
            customTitle: $"分析: {Path.GetFileName(entryPath)} ({modeLabel})")
        {
            CustomTabContent = view
        };
        _vm.OpenTabs.Add(tab);
        _vm.ActiveTab = tab;
    }

    private void OnOpenRefactorPreviewTabRequested(Core.Lsp.RefactorPlan plan)
    {
        if (_vm is null) return;
        var tabPath = $"[refactor]::{plan.PlanId}";
        var view = new RefactorPreviewTabView();
        view.LoadPlan(plan);

        var tab = new DocumentTabViewModel(
            tabPath,
            "",
            isReadOnly: true,
            tabKind: DocumentTabKind.RefactorPreview,
            customTitle: $"重构预览: {plan.Title}")
        {
            CustomTabContent = view
        };

        view.CancelRequested += () => _vm?.CloseTabCommand.Execute(tab);
        view.ApplyRequested += (_, selectedEditIds) =>
        {
            _modalService.Notify("重构预览", $"已确认应用 {selectedEditIds.Count} 处重构编辑。");
            _vm?.CloseTabCommand.Execute(tab);
        };

        _vm.OpenTabs.Add(tab);
        _vm.ActiveTab = tab;
    }

    private void OnStripeNavFilesClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        _vm?.ToggleLeftNavTab(0);
    }

    private void OnStripeNavOutlineClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        _vm?.ToggleLeftNavTab(1);
    }

    private void OnStripeNavSearchClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        _vm?.ToggleLeftNavTab(2);
    }

    private void OnStripeNavDebugConfigClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        _vm?.ToggleLeftNavTab(3);
    }

    private void OnStripeNavDebugClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        _vm.ShowDebugWorkbenchPanel();
    }

    private void OnDismissExceptionCardClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is not null)
        {
            _vm.Debug.ExceptionSummary = "";
        }
    }

    private void OnStripeRightAstClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        if (_vm.IsRightInspectorVisible && _vm.RightTabIndex == 0)
        {
            _vm.IsRightInspectorVisible = false;
            return;
        }

        _vm.RightTabIndex = 0;
        _vm.IsRightInspectorVisible = true;
    }

    private void OnStripeRightVmClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        if (_vm.IsRightInspectorVisible && _vm.RightTabIndex == 1)
        {
            _vm.IsRightInspectorVisible = false;
            return;
        }

        _vm.RightTabIndex = 1;
        _vm.IsRightInspectorVisible = true;
    }

    private void OnStripeRightIlClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (_vm is null) return;
        if (_vm.IsRightInspectorVisible && _vm.RightTabIndex == 2)
        {
            _vm.IsRightInspectorVisible = false;
            return;
        }

        _vm.RightTabIndex = 2;
        _vm.IsRightInspectorVisible = true;
    }
}
