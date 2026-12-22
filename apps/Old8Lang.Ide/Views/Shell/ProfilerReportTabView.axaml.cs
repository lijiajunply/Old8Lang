using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Old8Lang.Ide.Controls;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Views.Shell;

public partial class ProfilerReportTabView : UserControl
{
    public event Action<string, int>? NavigateToSourceRequested;

    public ProfilerReportTabView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => SyncCharts();
        FlameGraph.FrameDoubleClicked += node =>
        {
            if (!string.IsNullOrWhiteSpace(node.SourceFile) && node.Line > 0)
            {
                NavigateToSourceRequested?.Invoke(node.SourceFile, node.Line);
            }
        };
    }

    public void SyncCharts()
    {
        if (DataContext is not ProfilerViewModel vm || vm.CurrentReport is not { } report) return;
        FlameGraph.SetCallTree(report.CallTree ?? []);
        TimelineChart.SetTimeline(report.MemoryHistory, report.GcEvents ?? []);
    }

    private void OnFlameSearchChanged(object? sender, TextChangedEventArgs e)
    {
        _ = e;
        if (sender is TextBox tb)
        {
            FlameGraph.SearchFilter = tb.Text ?? "";
        }
    }

    private void OnIcicleToggleClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        FlameGraph.IsIcicleMode = IcicleToggle.IsChecked == true;
        IcicleToggle.Content = FlameGraph.IsIcicleMode ? "冰柱图" : "火焰图";
    }

    private void OnMetricToggleClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        FlameGraph.MetricKind = AllocMetricToggle.IsChecked == true
            ? ProfilerMetricKind.Allocations
            : ProfilerMetricKind.CpuTime;
    }

    private void OnResetZoomClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        FlameGraph.ResetZoom();
    }

    private void OnSetBaselineClicked(object? sender, RoutedEventArgs e)
    {
        _ = sender;
        _ = e;
        if (DataContext is ProfilerViewModel vm)
        {
            vm.PinCurrentAsBaseline();
        }
    }

    private void OnHotSpotDoubleTapped(object? sender, TappedEventArgs e)
    {
        _ = e;
        if (sender is DataGrid { SelectedItem: FunctionMetricDto metric } &&
            !string.IsNullOrWhiteSpace(metric.SourceFile) && metric.Line > 0)
        {
            NavigateToSourceRequested?.Invoke(metric.SourceFile, metric.Line);
        }
    }
}
