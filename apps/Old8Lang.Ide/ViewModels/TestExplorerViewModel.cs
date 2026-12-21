using System.Collections.ObjectModel;
using Old8Lang.Ide.Models;

namespace Old8Lang.Ide.ViewModels;

/// <summary>测试面板状态：发现的测试用例、运行记录、当前选中用例与状态摘要。</summary>
public sealed class TestExplorerViewModel : ViewModelBase
{
    public ObservableCollection<TestCaseRowViewModel> TestCases { get; } = [];
    public ObservableCollection<TestRunRecordViewModel> TestRuns { get; } = [];

    private TestCaseRowViewModel? _selectedTestCase;
    public TestCaseRowViewModel? SelectedTestCase
    {
        get => _selectedTestCase;
        set
        {
            if (ReferenceEquals(_selectedTestCase, value)) return;
            _selectedTestCase = value;
            OnPropertyChanged();
        }
    }

    private string _statusText = "测试: 未发现入口";
    public string StatusText
    {
        get => _statusText;
        set
        {
            if (string.Equals(_statusText, value, StringComparison.Ordinal)) return;
            _statusText = value;
            OnPropertyChanged();
        }
    }
}
