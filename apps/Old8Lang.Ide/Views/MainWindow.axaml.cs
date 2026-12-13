using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.TextMate;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Editor;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;
using TextMateSharp.Grammars;

namespace Old8Lang.Ide.Views;

public partial class MainWindow : Window
{
    private readonly EditorOverlayRenderer _overlayRenderer = new();
    private readonly InlineHintElementGenerator _inlineHintGenerator = new();
    private readonly IReadOnlyList<Old8Snippet> _snippets = Old8SnippetLoader.LoadSnippets();
    private TextMate.Installation? _textMateInstallation;
    private CompletionWindow? _completionWindow;
    private bool _suppressTextChanged;
    private MainViewModel? _vm;
    private double _savedLeftWidth = 250;
    private double _savedRightWidth = 360;
    private double _savedBottomHeight = 220;

    public MainWindow()
    {
        InitializeComponent();

        TrafficLightSpacer.Width = OperatingSystem.IsMacOS() ? 76 : 8;

        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;

        CodeEditor.TextArea.TextView.BackgroundRenderers.Add(_overlayRenderer);
        CodeEditor.TextArea.TextView.ElementGenerators.Add(_inlineHintGenerator);
        CodeEditor.TextChanged += OnEditorTextChanged;
        CodeEditor.TextArea.TextEntered += OnEditorTextEntered;
        CodeEditor.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        CodeEditor.KeyDown += OnEditorKeyDown;

        InstallTextMate();
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        ApplyTextMateTheme();
    }

    private void InstallTextMate()
    {
        var theme = GetCurrentTextMateTheme();
        var options = new Old8LangTextMateOptions(theme);
        _textMateInstallation = CodeEditor.InstallTextMate(options);
        _textMateInstallation.SetGrammar(Old8LangTextMateOptions.Old8LangScopeName);
    }

    private void ApplyTextMateTheme()
    {
        if (_textMateInstallation is null) return;
        var theme = GetCurrentTextMateTheme();
        var options = new Old8LangTextMateOptions(theme);
        _textMateInstallation.SetTheme(options.GetDefaultTheme());
    }

    private ThemeName GetCurrentTextMateTheme()
    {
        var variant = ActualThemeVariant ?? Application.Current?.ActualThemeVariant;
        return variant == ThemeVariant.Light ? ThemeName.LightPlus : ThemeName.DarkPlus;
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        _vm = vm;
        vm.PropertyChanged += OnViewModelPropertyChanged;
        vm.NavigateToLocationRequested += OnNavigateToLocation;
        vm.EditorDecorationsChanged += RefreshEditorDecorations;

        await vm.InitializeAsync();
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_vm is not null)
        {
            await _vm.DisposeAsync();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        if (e.PropertyName == nameof(MainViewModel.ActiveTab))
        {
            BindActiveDocument(_vm.ActiveTab);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsLeftSidebarVisible))
        {
            UpdateLeftSidebarLayout(_vm.IsLeftSidebarVisible);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsRightInspectorVisible))
        {
            UpdateRightInspectorLayout(_vm.IsRightInspectorVisible);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsBottomDebugAreaVisible))
        {
            UpdateBottomDebugAreaLayout(_vm.IsBottomDebugAreaVisible);
        }
    }

    private void UpdateLeftSidebarLayout(bool visible)
    {
        var col = MainWorkspaceGrid.ColumnDefinitions[0];
        if (visible)
        {
            col.Width = new GridLength(_savedLeftWidth > 80 ? _savedLeftWidth : 250, GridUnitType.Pixel);
        }
        else
        {
            if (col.ActualWidth > 80) _savedLeftWidth = col.ActualWidth;
            col.Width = new GridLength(0, GridUnitType.Pixel);
        }
    }

    private void UpdateRightInspectorLayout(bool visible)
    {
        var col = MainWorkspaceGrid.ColumnDefinitions[4];
        if (visible)
        {
            col.Width = new GridLength(_savedRightWidth > 120 ? _savedRightWidth : 360, GridUnitType.Pixel);
        }
        else
        {
            if (col.ActualWidth > 120) _savedRightWidth = col.ActualWidth;
            col.Width = new GridLength(0, GridUnitType.Pixel);
        }
    }

    private void UpdateBottomDebugAreaLayout(bool visible)
    {
        var row = CenterAreaGrid.RowDefinitions[2];
        if (visible)
        {
            row.Height = new GridLength(_savedBottomHeight > 80 ? _savedBottomHeight : 220, GridUnitType.Pixel);
        }
        else
        {
            if (row.ActualHeight > 80) _savedBottomHeight = row.ActualHeight;
            row.Height = new GridLength(0, GridUnitType.Pixel);
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is Border or Grid or StackPanel or TextBlock)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Border or Grid)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
    }

    private void BindActiveDocument(DocumentTabViewModel? tab)
    {
        _suppressTextChanged = true;
        try
        {
            if (tab is null)
            {
                CodeEditor.Document = new TextDocument();
                CodeEditor.IsReadOnly = true;
            }
            else
            {
                CodeEditor.Document = tab.Document;
                CodeEditor.IsReadOnly = tab.IsReadOnly;
            }
        }
        finally
        {
            _suppressTextChanged = false;
        }

        RefreshEditorDecorations();
    }

    private void RefreshEditorDecorations()
    {
        if (_vm is null || _vm.ActiveTab is null)
        {
            _overlayRenderer.Diagnostics = [];
            _overlayRenderer.BreakpointLines = [];
            _overlayRenderer.DebugStoppedLine = null;
        }
        else
        {
            var tab = _vm.ActiveTab;
            _overlayRenderer.Diagnostics = tab.Diagnostics.ToArray();
            _overlayRenderer.BreakpointLines = _vm.Debug.Breakpoints
                .Where(b => b.Enabled && string.Equals(b.FilePath, tab.FilePath, StringComparison.OrdinalIgnoreCase))
                .Select(b => b.Line)
                .ToHashSet();

            _overlayRenderer.DebugStoppedLine =
                _vm.Debug.IsPaused &&
                _vm.Debug.SelectedFrame is { } frame &&
                string.Equals(frame.SourcePath, tab.FilePath, StringComparison.OrdinalIgnoreCase)
                    ? frame.Line
                    : null;
        }

        CodeEditor.TextArea.TextView.InvalidateLayer(AvaloniaEdit.Rendering.KnownLayer.Selection);
        CodeEditor.TextArea.TextView.Redraw();
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (_suppressTextChanged || _vm?.ActiveTab is null) return;
        _vm.OnActiveDocumentTextChanged(_vm.ActiveTab);
    }

    private async void OnEditorTextEntered(object? sender, TextInputEventArgs e)
    {
        if (_vm?.ActiveTab is null || string.IsNullOrEmpty(e.Text)) return;

        // 自动闭合括号与引号 (E01)
        var closing = e.Text switch
        {
            "(" => ")",
            "[" => "]",
            "{" => "}",
            "\"" => "\"",
            _ => null
        };

        if (closing is not null)
        {
            var offset = CodeEditor.CaretOffset;
            CodeEditor.Document.Insert(offset, closing);
            CodeEditor.CaretOffset = offset;
        }

        if (e.Text is "." or "(" or "," || char.IsLetter(e.Text[0]))
        {
            var loc = CodeEditor.Document.GetLocation(CodeEditor.CaretOffset);
            if (e.Text is "(" or ",")
            {
                await _vm.UpdateHoverAndSignatureAsync(loc.Line - 1, loc.Column - 1);
            }
            else if (e.Text == ".")
            {
                await ShowCompletionAsync();
            }
        }
    }

    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        if (_vm?.ActiveTab is null) return;
        var loc = CodeEditor.TextArea.Caret.Location;
        _vm.ActiveTab.CaretLine = loc.Line;
        _vm.ActiveTab.CaretColumn = loc.Column;
        _vm.UpdateCaretContext(loc.Line, loc.Column);
    }

    private async void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        var ctrlOrCmd = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);

        if (ctrlOrCmd && e.Key == Key.S)
        {
            e.Handled = true;
            await _vm.SaveActiveDocumentAsync();
        }
        else if (ctrlOrCmd && e.Key == Key.Space)
        {
            e.Handled = true;
            await ShowCompletionAsync();
        }
        else if (ctrlOrCmd && e.Key == Key.OemQuestion)
        {
            e.Handled = true;
            ToggleLineComment();
        }
        else if (e.Key == Key.F12 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            var loc = CodeEditor.TextArea.Caret.Location;
            await _vm.GoToDefinitionAsync(loc.Line - 1, loc.Column - 1);
        }
        else if (e.Key == Key.F12 && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            var loc = CodeEditor.TextArea.Caret.Location;
            await _vm.FindReferencesAsync(loc.Line - 1, loc.Column - 1);
        }
        else if (e.Key == Key.F9 && _vm.ActiveTab is not null)
        {
            e.Handled = true;
            var line = CodeEditor.TextArea.Caret.Line;
            await _vm.ToggleBreakpointAsync(_vm.ActiveTab.FilePath, line);
        }
        else if (e.Key == Key.F5)
        {
            e.Handled = true;
            if (_vm.Debug.IsPaused) await _vm.DebugContinueAsync();
            else await _vm.StartDebugAsync();
        }
        else if (e.Key == Key.F10 && _vm.Debug.IsPaused)
        {
            e.Handled = true;
            await _vm.DebugStepOverAsync();
        }
        else if (e.Key == Key.F11 && _vm.Debug.IsPaused)
        {
            e.Handled = true;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) await _vm.DebugStepOutAsync();
            else await _vm.DebugStepInAsync();
        }
    }

    private void ToggleLineComment()
    {
        if (CodeEditor.Document is null || CodeEditor.IsReadOnly) return;
        var line = CodeEditor.Document.GetLineByNumber(CodeEditor.TextArea.Caret.Line);
        var text = CodeEditor.Document.GetText(line);
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            var idx = text.IndexOf("//", StringComparison.Ordinal);
            var len = idx + 2 < text.Length && text[idx + 2] == ' ' ? 3 : 2;
            CodeEditor.Document.Remove(line.Offset + idx, len);
        }
        else
        {
            var indent = text.Length - trimmed.Length;
            CodeEditor.Document.Insert(line.Offset + indent, "// ");
        }
    }

    private async Task ShowCompletionAsync()
    {
        if (_vm?.ActiveTab is null) return;
        var loc = CodeEditor.TextArea.Caret.Location;
        var items = await _vm.RequestCompletionAsync(loc.Line - 1, loc.Column - 1);

        _completionWindow?.Close();
        _completionWindow = new CompletionWindow(CodeEditor.TextArea);
        var data = _completionWindow.CompletionList.CompletionData;

        foreach (var item in items)
        {
            data.Add(new Old8CompletionData(item.Label, item.InsertText ?? item.Label, item.Detail ?? ""));
        }

        foreach (var snip in _snippets)
        {
            data.Add(new Old8CompletionData(snip.Prefix, snip.Body, $"[片段] {snip.Description}"));
        }

        if (data.Count > 0)
        {
            _completionWindow.Show();
            _completionWindow.Closed += (_, _) => _completionWindow = null;
        }
    }

    private void OnNavigateToLocation(string filePath, int line, int column)
    {
        if (CodeEditor.Document is null || line <= 0) return;
        var clampedLine = Math.Clamp(line, 1, CodeEditor.Document.LineCount);
        var docLine = CodeEditor.Document.GetLineByNumber(clampedLine);
        var clampedCol = Math.Clamp(column - 1, 0, docLine.Length);
        CodeEditor.CaretOffset = docLine.Offset + clampedCol;
        CodeEditor.ScrollTo(clampedLine, clampedCol + 1);
        CodeEditor.Focus();
    }

    private void OnNativeOpenFileClicked(object? sender, EventArgs e) => OnOpenFileClicked(sender, new RoutedEventArgs());

    private void OnNativeOpenFolderClicked(object? sender, EventArgs e) => OnOpenFolderClicked(sender, new RoutedEventArgs());

    private async void OnOpenFileClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "打开 Old8Lang 文件",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Old8Lang 源码") { Patterns = ["*.old8", "*.ol"] },
                new FilePickerFileType("所有文件") { Patterns = ["*"] }
            ]
        });

        foreach (var f in files)
        {
            var path = f.TryGetLocalPath();
            if (!string.IsNullOrEmpty(path))
            {
                await _vm.OpenFileAsync(path);
            }
        }
    }

    private async void OnOpenFolderClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "打开 Old8Lang 项目或文件夹",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await _vm.OpenFolderAsync(path);
        }
    }

    private async void OnExportO8cClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 VM 字节码 (.o8c)",
            SuggestedFileName = "output.o8c",
            DefaultExtension = "o8c"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await _vm.ExportO8cAsync(path);
        }
    }

    private async void OnExportIlTextClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var text = _vm.Artifact.ExportIlAsText();
        if (string.IsNullOrEmpty(text)) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 IL 反汇编文本",
            SuggestedFileName = "disassembly.il.txt",
            DefaultExtension = "txt"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await File.WriteAllTextAsync(path, text);
            _vm.StatusBarMessage = $"已导出 IL 文本：{path}";
        }
    }

    private async void OnExportIlJsonClicked(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var json = _vm.Artifact.ExportIlAsJson();
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出 IL 结构化 JSON",
            SuggestedFileName = "disassembly.il.json",
            DefaultExtension = "json"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            await File.WriteAllTextAsync(path, json);
            _vm.StatusBarMessage = $"已导出 IL JSON：{path}";
        }
    }

    private async void OnFileTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is FileTreeNode { IsDirectory: false } node)
        {
            await _vm.OpenFileAsync(node.FullPath);
        }
    }

    private async void OnOutlineSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm?.ActiveTab is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is LspDocumentSymbol sym)
        {
            await _vm.JumpToSourceAsync(_vm.ActiveTab.FilePath, sym.SelectionRange.Start.Line + 1, sym.SelectionRange.Start.Character + 1);
        }
    }

    private async void OnSearchMatchSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is TextSearchMatch match)
        {
            await _vm.JumpToSourceAsync(match.FilePath, match.Line, match.Column + 1);
        }
    }

    private async void OnAstNodeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm?.ActiveTab is null || sender is not TreeView tv) return;
        if (tv.SelectedItem is AstTreeItemViewModel { Location: { } loc })
        {
            await _vm.JumpToSourceAsync(loc.FilePath ?? _vm.ActiveTab.FilePath, loc.Line, loc.Column + 1);
        }
    }

    private async void OnVmInstructionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is VmInstructionDto { HasSourceMapping: true } inst)
        {
            await _vm.JumpToSourceAsync(inst.SourceFile, inst.SourceLine, inst.SourceColumn + 1);
        }
    }

    private async void OnIlInstructionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is IlInstructionDto { HasSourceMapping: true } inst)
        {
            await _vm.JumpToSourceAsync(inst.SourceFile, inst.SourceLine, inst.SourceColumn + 1);
        }
    }

    private async void OnProblemSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is ProblemItemViewModel p)
        {
            await _vm.JumpToSourceAsync(p.FilePath, p.Line, p.Column);
        }
    }

    private async void OnDebugFrameSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is DapStackFrame frame)
        {
            await _vm.SelectDebugFrameAsync(frame);
        }
    }

    private async void OnProfiledFunctionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || sender is not ListBox lb) return;
        if (lb.SelectedItem is FunctionBarItem item)
        {
            await _vm.JumpToProfiledFunctionAsync(item);
        }
    }

    private sealed class Old8CompletionData(string text, string insertText, string description) : ICompletionData
    {
        public Avalonia.Media.IImage? Image => null;
        public string Text => text;
        public object Content => text;
        public object Description => description;
        public double Priority => 0;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            textArea.Document.Replace(completionSegment, insertText);
        }
    }
}
