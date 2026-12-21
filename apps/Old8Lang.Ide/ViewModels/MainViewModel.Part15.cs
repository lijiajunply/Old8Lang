using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Profiler;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Worker;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Ide.Core.Sessions;
using Old8Lang.Ide.Core.Testing;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

partial class MainViewModel
{
    partial void OnPreprocessorSymbolsTextChanged(string value) => UpdateStaleState();
    partial void OnLspTraceEnabledChanged(bool value) => _lspClient.TraceEnabled = value;

    partial void OnActiveTabChanging(DocumentTabViewModel? oldValue, DocumentTabViewModel? newValue)
    {
        if (!ReferenceEquals(oldValue, newValue))
        {
            oldValue?.EnvForm?.MaskAllRevealed();
            oldValue?.ProjectForm?.MaskAllRevealed();
        }
    }

    partial void OnActiveTabChanged(DocumentTabViewModel? value)
    {
        _astDebounceCts?.Cancel();
        OnPropertyChanged(nameof(ActiveDocumentBreadcrumb));
        OnPropertyChanged(nameof(WorkspaceDisplayName));
        UpdateActiveProjectContext(value?.FilePath);
        RefreshRunTargets();
        if (value is null)
        {
            Ast.Clear();
            Artifact.SetActiveDocument(false);
            DocumentOutline.Clear();
            CurrentSymbolName = "";
            CaretPositionText = "Ln 1, Col 1";
            return;
        }

        Artifact.SetActiveDocument(value.IsOld8File, value.Title);

        if (!value.IsOld8File)
        {
            Ast.SetUnsupportedFile(value.Title);
        }
        else if (value.IsReadOnly)
        {
            Ast.Clear("只读源码暂不支持实时 AST");
        }
        else
        {
            Ast.PrepareForDocument();
            UpdateStaleState();
        }

        EnsureFormModels(value);
        RefreshLocalDocumentState(value);
        UpdateCaretContext(value.CaretLine, value.CaretColumn);
        _ = RefreshActiveDocumentIntelligenceAsync(value);
        Profiler.CheckSourceHash(ComputeTextHash(value.Document.Text));
        if (value.IsOld8File && !value.IsReadOnly)
        {
            _ = RefreshDocumentDecorationsAsync(value);
        }
        else
        {
            EditorDecorationsChanged?.Invoke();
        }
    }

    public async Task InitializeAsync()
    {
        var session = _workspaceService.ResolveStartupSession(_workspaceService.LoadSessionState());
        var settingsResult = _settingsStore.Load(session);
        ApplyGlobalSettings(settingsResult.Settings, persist: false);
        Settings.LoadFrom(CurrentSettings);

        var uiPreferences = IdeUiPreferences.FromSession(session);
        LeftPaneWidth = uiPreferences.LeftPaneWidth;
        RightPaneWidth = uiPreferences.RightPaneWidth;
        BottomPaneHeight = uiPreferences.BottomPaneHeight;
        IsLeftSidebarVisible = uiPreferences.IsLeftSidebarVisible;
        IsRightInspectorVisible = uiPreferences.IsRightInspectorVisible;
        IsBottomDebugAreaVisible = uiPreferences.IsBottomDebugAreaVisible;
        LeftTabIndex = uiPreferences.LeftTabIndex;
        RightTabIndex = uiPreferences.RightTabIndex;
        BottomTabIndex = uiPreferences.BottomTabIndex;
        IdeAppearance.Apply(
            Application.Current,
            ThemePreference,
            DensityPreference,
            HighContrastEnabled,
            MotionPreference,
            window: null,
            useIslandsLayout: UseIslandsLayout,
            enableWindowTransparency: EnableWindowTransparency);

        SelectedMode = session.SelectedMode ?? CurrentSettings.Run.DefaultExecutionMode;

        if (session.PreprocessorSymbols.Count > 0)
        {
            PreprocessorSymbolsText = string.Join(";", session.PreprocessorSymbols);
        }
        else if (CurrentSettings.Run.DefaultPreprocessorSymbols.Count > 0)
        {
            PreprocessorSymbolsText = string.Join(";", CurrentSettings.Run.DefaultPreprocessorSymbols);
        }

        if (!string.IsNullOrWhiteSpace(settingsResult.WarningMessage))
        {
            StatusBarMessage = settingsResult.WarningMessage;
        }

        foreach (var bp in session.Breakpoints)
        {
            Debug.Breakpoints.Add(new BreakpointItemViewModel
            {
                FilePath = bp.FilePath,
                Line = bp.Line,
                Enabled = bp.Enabled,
                Condition = bp.Condition,
                HitCondition = bp.HitCondition,
                LogMessage = bp.LogMessage
            });
        }

        _recentFiles.Clear();
        foreach (var rf in session.RecentFiles.Where(File.Exists).Take(20))
        {
            _recentFiles.Add(rf);
        }

        _lastScriptName = session.LastScriptName;
        HasLastScript = !string.IsNullOrWhiteSpace(_lastScriptName);

        if (!string.IsNullOrWhiteSpace(session.WorkspaceRoot) && Directory.Exists(session.WorkspaceRoot))
        {
            await OpenFolderAsync(session.WorkspaceRoot);
        }

        foreach (var path in session.OpenFiles.Where(File.Exists))
        {
            await OpenFileAsync(path);
        }

        if (!string.IsNullOrWhiteSpace(session.ActiveFile) && File.Exists(session.ActiveFile))
        {
            var tab = OpenTabs.FirstOrDefault(t =>
                string.Equals(t.FilePath, session.ActiveFile, StringComparison.OrdinalIgnoreCase));
            if (tab is not null) ActiveTab = tab;
        }

        LspStatusText = _lspClient.IsRunning ? "LSP: 已连接" : "LSP: 未启动（首次打开 .old8 时启动）";
    }

}
