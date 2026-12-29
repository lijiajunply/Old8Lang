using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Rendering;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.Views;

partial class MainWindow
{
    /// <summary>为补全浮层的 PopupRoot 启用原生毛玻璃透明层级（若系统或设置允许透明）。</summary>
    private static void ConfigureCompletionWindowGlass(CompletionWindow window)
    {
        window.Opened += (_, _) =>
        {
            if (TopLevel.GetTopLevel(window.CompletionList) is PopupRoot popupRoot)
            {
                popupRoot.Background = Brushes.Transparent;
                popupRoot.TransparencyLevelHint =
                [
                    WindowTransparencyLevel.AcrylicBlur,
                    WindowTransparencyLevel.Blur,
                    WindowTransparencyLevel.Transparent
                ];
            }
        };
    }

    /// <summary>从字符串内容起点向左找到未转义的开引号；找不到返回 -1。</summary>
    private static int FindJsonStringOpeningQuote(string text, int contentStart)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, contentStart - 1)) + 1;
        for (var i = contentStart - 1; i >= lineStart; i--)
        {
            if (text[i] == '"' && (i == 0 || text[i - 1] != '\\'))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>开引号前一个非空白字符是冒号时，该字符串是对象值而不是字段名。</summary>
    private static bool IsJsonStringValue(string text, int openingQuote)
    {
        for (var i = openingQuote - 1; i >= 0; i--)
        {
            if (char.IsWhiteSpace(text[i])) continue;
            return text[i] == ':';
        }

        return false;
    }

    private static (int StartOffset, string Text) GetJsonPropertyPrefix(string text, int offset)
    {
        var end = Math.Clamp(offset, 0, text.Length);
        var start = end;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '-' or '$'))
        {
            start--;
        }

        return (start, text[start..end]);
    }

    private static bool IsInsideJsonString(string text, int offset)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        var quotes = 0;
        for (var i = lineStart; i < offset; i++)
        {
            if (text[i] == '"' && (i == 0 || text[i - 1] != '\\'))
            {
                quotes++;
            }
        }

        return quotes % 2 == 1;
    }

    private async Task ShowCompletionAsync(bool includeSnippets, int triggerKind = 1, string? triggerCharacter = null)
    {
        ResetShortcutSequence();
        if (_vm?.ActiveTab is not { IsReadOnly: false } tab) return;
        if (tab.IsJson)
        {
            ShowJsonCompletion();
            return;
        }

        if (!tab.IsOld8File) return;
        if (CodeEditor.Document is not { } document) return;
        if (Old8EditContext.IsInCommentOrString(document.Text, CodeEditor.CaretOffset)) return;

        HideHover();
        var caretOffset = CodeEditor.CaretOffset;
        var location = document.GetLocation(caretOffset);
        var version = document.Version;
        var prefix = Old8EditContext.GetIdentifierPrefix(document.Text, caretOffset);
        var memberAccess = Old8EditContext.IsAfterMemberAccessDot(document.Text, caretOffset);
        // DSL 正文内只显示插件补全，不混入 Old8Lang 本地片段。
        var allowSnippets = includeSnippets && !Old8EditContext.IsInDslBody(document.Text, caretOffset);

        if (_completionWindow is { } staleWindow &&
            !ReferenceEquals(staleWindow.TextArea.Document, document))
        {
            _completionWindow = null;
            staleWindow.Close();
        }

        _completionCts?.Cancel();
        var cts = new CancellationTokenSource();
        _completionCts = cts;
        var requestId = ++_completionRequestId;
        _completionRequestPending = true;
        var requestTriggerKind = triggerKind == 1 &&
                                 !includeSnippets &&
                                 _completionWasIncomplete &&
                                 _completionWindow is not null
            ? 3
            : triggerKind;

        CompletionRequestOutcome completion;
        try
        {
            completion = await _vm.RequestCompletionOutcomeAsync(
                location.Line - 1,
                location.Column - 1,
                requestTriggerKind,
                triggerCharacter,
                cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_completionCts, cts)) _completionRequestPending = false;
        }

        if (cts.IsCancellationRequested || requestId != _completionRequestId ||
            CodeEditor.Document != document || document.Version != version ||
            CodeEditor.CaretOffset != caretOffset)
        {
            return;
        }

        if (completion.Status != CompletionRequestStatus.Success)
        {
            _completionWasIncomplete = false;
            if (completion.Status == CompletionRequestStatus.Canceled)
            {
                return;
            }

            _completionWindow?.Close();
            var failureMessage = CompletionStatusPresenter.ForOutcome(completion, manual: includeSnippets);
            if (!string.IsNullOrWhiteSpace(failureMessage))
            {
                _vm.StatusBarMessage = failureMessage;
            }

            return;
        }

        var items = CompletionCandidatePolicy.Filter(completion.Items, allowSnippets);
        if (items.Count == 0 && !allowSnippets)
        {
            _completionWasIncomplete = false;
            _completionWindow?.Close();
            return;
        }

        if (items.Count == 0 && allowSnippets && (memberAccess || _snippets.Count == 0))
        {
            _completionWasIncomplete = false;
            _completionWindow?.Close();
            _vm.StatusBarMessage = CompletionStatusPresenter.NoResultMessage;
            return;
        }

        _completionWasIncomplete = completion.IsIncomplete;
        var window = _completionWindow;
        var reusedWindow = window is not null;
        string? selectedText = null;
        string? selectedDescription = null;
        if (window is not null)
        {
            var selected = window.CompletionList.SelectedItem;
            selectedText = selected?.Text;
            selectedDescription = selected?.Description?.ToString();
            window.StartOffset = prefix.StartOffset;
            window.EndOffset = caretOffset;
        }
        else
        {
            window = new CompletionWindow(CodeEditor.TextArea)
            {
                StartOffset = prefix.StartOffset
            };
            ConfigureCompletionWindowGlass(window);
            window.AddHandler(KeyDownEvent, OnCompletionWindowKeyDown, RoutingStrategies.Tunnel);
        }

        var data = window.CompletionList.CompletionData;
        data.Clear();
        var snapshot = new CompletionEditSnapshot(
            document.Text,
            version,
            caretOffset,
            prefix.StartOffset,
            prefix.Text);
        _completionHistory.SetScope(_vm.WorkspaceRootDirectory);

        var orderedItems = CompletionItemOrdering.Order(items);
        if (allowSnippets && !memberAccess)
        {
            orderedItems = CompletionCandidatePolicy.RemoveLocalSnippetDuplicates(
                orderedItems,
                _snippets.Select(snippet => snippet.Prefix));
        }

        foreach (var item in orderedItems)
        {
            var insertText = item.TextEdit?.NewText ?? item.InsertText ?? item.Label;
            var labelDetails = CompletionItemOrdering.ReadLabelDetails(item);
            var detailParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(item.Detail)) detailParts.Add(item.Detail);
            if (!labelDetails.IsEmpty) detailParts.Add(labelDetails.DisplayText);
            if (item.InsertTextFormat == 2) detailParts.Add("片段");
            var description = string.Join(" · ", detailParts);
            var historyKey = CompletionHistoryPreference.BuildKey(item.Label, description);
            data.Add(new Old8CompletionData(
                item.Label,
                insertText,
                description,
                item.TextEdit,
                item.InsertTextFormat == 2,
                additionalTextEdits: item.AdditionalTextEdits,
                reportStatus: message =>
                {
                    if (_vm is not null)
                    {
                        _vm.StatusBarMessage = message;
                    }
                },
                snapshot: snapshot,
                priority: _completionHistory.PriorityFor(historyKey),
                onAccepted: () => _completionHistory.Record(historyKey),
                snippetAccepted: BeginSnippetPlaceholderSession,
                kind: item.Kind ?? 0,
                documentation: CompletionItemOrdering.ReadDocumentationText(item)));
        }

        if (allowSnippets && !memberAccess)
        {
            foreach (var snip in _snippets)
            {
                data.Add(new Old8CompletionData(
                    snip.Prefix,
                    snip.Body,
                    $"[片段] {snip.Description}",
                    isSnippet: true,
                    snapshot: snapshot,
                    snippetAccepted: BeginSnippetPlaceholderSession,
                    kind: CompletionCandidatePolicy.SnippetKind,
                    documentation: snip.Description));
            }
        }

        if (data.Count == 0)
        {
            window.Close();
            return;
        }

        if (reusedWindow)
        {
            RefreshCompletionFilter(window, prefix.Text, selectedText, selectedDescription);
            return;
        }

        _completionWindow = window;
        window.Closed += (_, _) => OnCompletionWindowClosed(window);
        window.Show();
        RefreshCompletionFilter(window, prefix.Text, selectedText, selectedDescription);
    }

    private void OnCompletionWindowClosed(CompletionWindow window)
    {
        if (!ReferenceEquals(_completionWindow, window))
        {
            return;
        }

        _completionWindow = null;
        _completionRequestPending = false;
        _completionWasIncomplete = false;
        _completionCts?.Cancel();
        _completionRequestId++;
    }

    private void RefreshCompletionFilter(
        CompletionWindow window,
        string query,
        string? selectedText,
        string? selectedDescription)
    {
        var list = window.CompletionList;
        // CompletionList 会缓存上一次查询；先写入一个不匹配的哨兵，确保同一前缀也能重新过滤。
        list.SelectItem("\u0001");
        list.SelectItem(query);
        if (selectedText is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_completionWindow, window))
            {
                return;
            }

            var restored = list.CurrentList.FirstOrDefault(item =>
                item.Text == selectedText &&
                (selectedDescription is null || item.Description?.ToString() == selectedDescription));
            if (restored is not null)
            {
                list.SelectedItem = restored;
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnCompletionWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not CompletionWindow window ||
            !ReferenceEquals(_completionWindow, window))
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var list = window.CompletionList;
            if (!CompletionAcceptancePolicy.ShouldAcceptEnter(list.CurrentList.Count))
            {
                window.Close();
                CodeEditor.TextArea.PerformTextInput("\n");
                return;
            }

            AcceptSelectedCompletion(window, e);
            return;
        }

        if (e.Key == Key.Tab)
        {
            e.Handled = true;
            if (window.CompletionList.CurrentList.Count > 0)
            {
                AcceptSelectedCompletion(window, e);
            }

        }
    }

    private static void AcceptSelectedCompletion(CompletionWindow window, KeyEventArgs e)
    {
        var list = window.CompletionList;
        if (CompletionAcceptancePolicy.ShouldSelectFirstItem(list.SelectedItem is not null))
        {
            list.SelectedItem = list.CurrentList[0];
        }

        list.RequestInsertion(e);
    }

    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        if (_vm?.ActiveTab is null) return;
        if (_snippetPlaceholderSession is not null &&
            !_snippetPlaceholderSession.ContainsCaret(CodeEditor.CaretOffset))
        {
            _snippetPlaceholderSession = null;
        }

        var loc = CodeEditor.TextArea.Caret.Location;
        _vm.ActiveTab.CaretLine = loc.Line;
        _vm.ActiveTab.CaretColumn = loc.Column;
        _vm.UpdateCaretContext(loc.Line, loc.Column);
        if (!string.IsNullOrEmpty(_vm.SignatureHelpText))
        {
            ScheduleSignatureHelpRefresh();
            UpdateSignatureBarPlacement();
        }

        ScheduleDecorationRefresh();
    }

    /// <summary>
    /// 签名栏为固定高度覆盖浮层：优先放在光标所在区域的对侧（光标偏下时置顶，否则置底），
    /// 为光标附近的补全列表留出空间，且不触发编辑器布局变化。
    /// </summary>
    private void UpdateSignatureBarPlacement()
    {
        if (_vm is null || string.IsNullOrEmpty(_vm.SignatureHelpText))
        {
            return;
        }

        var textView = CodeEditor.TextArea.TextView;
        var viewportHeight = textView.Bounds.Height;
        if (viewportHeight <= 0)
        {
            return;
        }

        double caretTop;
        try
        {
            var position = new TextViewPosition(
                CodeEditor.TextArea.Caret.Line,
                CodeEditor.TextArea.Caret.Column);
            caretTop = textView.GetVisualPosition(position, VisualYPosition.LineTop).Y - textView.VerticalOffset;
        }
        catch (Exception caughtException) when (caughtException is InvalidOperationException or ArgumentException)
        {
            caretTop = 0;
        }

        var alignment = caretTop > viewportHeight * 0.55
            ? Avalonia.Layout.VerticalAlignment.Top
            : Avalonia.Layout.VerticalAlignment.Bottom;
        if (SignatureHelpBar.VerticalAlignment != alignment)
        {
            SignatureHelpBar.VerticalAlignment = alignment;
        }
    }

    private void OnEditorScrollOffsetChanged(object? sender, EventArgs e)
    {
        HideHover();
        _ideMargin.InvalidateVisual();
        UpdateSignatureBarPlacement();
        ScheduleDecorationRefresh();
    }

    private static string? ExtractHoverExpression(AvaloniaEdit.Document.TextDocument doc, int line, int column)
    {
        var docLine = doc.GetLineByNumber(line);
        var text = doc.GetText(docLine);
        if (string.IsNullOrEmpty(text)) return null;
        var idx = Math.Clamp(column - 1, 0, text.Length - 1);
        if (!IsExprChar(text[idx])) return null;
        var start = idx;
        while (start > 0 && IsExprChar(text[start - 1])) start--;
        var end = idx;
        while (end < text.Length - 1 && IsExprChar(text[end + 1])) end++;
        return text[start..(end + 1)];

        static bool IsExprChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.';
    }

    private void OnEditorPointerExited(object? sender, PointerEventArgs e) => ScheduleHoverClose();

    private void OnEditorPointerMoved(object? sender, PointerEventArgs e)
    {
        CancelScheduledHoverClose();

        if (_vm?.ActiveTab is not { IsOld8File: true, IsReadOnly: false })
        {
            HideHover();
            return;
        }

        if (_completionWindow is not null)
        {
            HideHover();
            return;
        }

        var textView = CodeEditor.TextArea.TextView;
        // GetPosition 使用文档坐标，必须叠加当前滚动偏移才能命中可见行。
        var position = textView.GetPosition(e.GetPosition(textView) + textView.ScrollOffset);
        if (position is null)
        {
            HideHover();
            return;
        }

        if (_hoverPopup is { IsOpen: true } &&
            EditorHoverHelper.ContainsPosition(_activeHoverRange, position.Value.Line - 1, position.Value.Column - 1))
        {
            return;
        }

        if (position.Value.Line == _hoverLine && position.Value.Column == _hoverColumn)
        {
            return;
        }

        HideHover();
        _hoverLine = position.Value.Line;
        _hoverColumn = position.Value.Column;
        var cts = new CancellationTokenSource();
        _hoverCts = cts;
        _ = ShowHoverAfterDelayAsync(position.Value.Line, position.Value.Column, cts.Token);
    }

    private async Task ShowHoverAfterDelayAsync(int line, int column, CancellationToken token)
    {
        try
        {
            await Task.Delay(350, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested || _vm is null) return;

        // 暂停态优先显示 Debug DataTip 悬浮查值
        if (_vm.Debug.IsPaused && CodeEditor.Document is { } doc && line >= 1 && line <= doc.LineCount)
        {
            var expr = ExtractHoverExpression(doc, line, column);
            if (!string.IsNullOrWhiteSpace(expr))
            {
                var eval = await _vm.EvaluateDataTipAsync(expr);
                if (!token.IsCancellationRequested && eval is not null &&
                    _completionWindow is null && CodeEditor.TextArea.TextView.IsPointerOver)
                {
                    var summary = string.IsNullOrWhiteSpace(eval.Type)
                        ? $"{expr} = {eval.Result}"
                        : $"{expr} ({eval.Type}) = {eval.Result}";
                    ShowHoverPopup(summary, line, column);
                    return;
                }
            }
        }

        if (_vm.ActiveTab is { } tab &&
            EditorHoverHelper.DiagnosticAt(tab.Diagnostics, line - 1, column - 1) is { } diagnostic)
        {
            if (_completionWindow is not null || !CodeEditor.TextArea.TextView.IsPointerOver) return;
            _activeHoverRange = diagnostic.Range;
            var level = diagnostic.Severity switch { 2 => "警告", 3 or 4 => "提示", _ => "错误" };
            ShowHoverPopup($"{level} · {diagnostic.Message}", line, column, diagnostic);
            return;
        }

        var hover = await _vm.RequestHoverAsync(line - 1, column - 1, token);
        if (token.IsCancellationRequested || hover is null || string.IsNullOrWhiteSpace(hover.MarkdownContent)) return;
        if (_hoverLine != line || _hoverColumn != column) return;
        if (_completionWindow is not null || !CodeEditor.TextArea.TextView.IsPointerOver) return;

        var lineText = line >= 1 && line <= CodeEditor.Document.LineCount
            ? CodeEditor.Document.GetText(CodeEditor.Document.GetLineByNumber(line))
            : null;
        _activeHoverRange = EditorHoverHelper.ResolveEffectiveRange(hover.Range, lineText, line - 1, column - 1);

        ShowHoverPopup(hover.MarkdownContent, line, column);
    }

} 
