using Avalonia.Controls;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Views.Shell;

/// <summary>
/// 主窗口面板选择交互协调器：将大纲/搜索结果/AST/字节码/IL/问题/调试栈的选中跳转
/// 从 MainWindow code-behind 中抽出，统一按视图模型导航接口执行。
/// </summary>
public sealed class IdePanelInteractionCoordinator
{
    public async Task HandleOutlineSelectionAsync(object? sender, MainViewModel? vm)
    {
        if (vm?.ActiveTab is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is LspDocumentSymbol sym)
        {
            await vm.JumpToSourceAsync(
                vm.ActiveTab.FilePath,
                sym.SelectionRange.Start.Line + 1,
                sym.SelectionRange.Start.Character + 1);
        }
    }

    public async Task HandleSearchMatchSelectionAsync(object? sender, MainViewModel? vm)
    {
        if (vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is TextSearchMatch match)
        {
            await vm.JumpToSourceAsync(match.FilePath, match.Line, match.Column + 1);
        }
    }

    public async Task HandleAstNodeSelectionAsync(object? sender, MainViewModel? vm)
    {
        if (vm?.ActiveTab is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is AstTreeItemViewModel { Location: { } loc })
        {
            await vm.JumpToSourceAsync(loc.FilePath ?? vm.ActiveTab.FilePath, loc.Line, loc.Column + 1);
        }
    }

    public async Task HandleVmInstructionSelectionAsync(object? sender, MainViewModel? vm)
    {
        if (vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is VmInstructionDto { HasSourceMapping: true } inst)
        {
            await vm.JumpToSourceAsync(inst.SourceFile, inst.SourceLine, inst.SourceColumn + 1);
        }
    }

    public async Task HandleIlInstructionSelectionAsync(object? sender, MainViewModel? vm)
    {
        if (vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is IlInstructionDto { HasSourceMapping: true } inst)
        {
            await vm.JumpToSourceAsync(inst.SourceFile, inst.SourceLine, inst.SourceColumn + 1);
        }
    }

    public async Task HandleProblemSelectionAsync(object? sender, MainViewModel? vm)
    {
        if (vm is null) return;
        var selected = sender switch
        {
            DataGrid dg => dg.SelectedItem,
            ListBox lb => lb.SelectedItem,
            _ => null
        };
        if (selected is ProblemItemViewModel problem)
        {
            await vm.JumpToSourceAsync(problem.FilePath, problem.Line, problem.Column);
        }
    }

    public async Task HandleDebugFrameSelectionAsync(object? sender, MainViewModel? vm)
    {
        if (vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is DapStackFrame frame)
        {
            await vm.SelectDebugFrameAsync(frame);
        }
    }
}
