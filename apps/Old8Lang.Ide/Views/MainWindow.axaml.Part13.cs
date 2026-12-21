using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.TextMate;
using IconPacks.Avalonia.Codicons;
using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Sessions;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Editor;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;
using TextMateSharp.Grammars;

namespace Old8Lang.Ide.Views;

partial class MainWindow
{
    private async void OnCompletionTimerTick(object? sender, EventArgs e)
    {
        _completionTimer.Stop();
        if (_snippetPlaceholderSession is { IsActive: true }) return;
        if (_vm?.ActiveTab is not { IsReadOnly: false } tab) return;
        if (CodeEditor.Document is not { } document) return;

        if (tab.IsJson)
        {
            if (_completionWindow is not null) return;
            var (_, jsonPrefix) = GetJsonPropertyPrefix(document.Text, CodeEditor.CaretOffset);
            if (jsonPrefix.Length > 0)
            {
                ShowJsonCompletion();
            }

            return;
        }

        if (!tab.IsOld8File) return;
        if (Old8EditContext.IsInCommentOrString(document.Text, CodeEditor.CaretOffset))
        {
            return;
        }

        var prefix = Old8EditContext.GetIdentifierPrefix(document.Text, CodeEditor.CaretOffset);
        if (prefix.Text.Length == 0)
        {
            if (_completionWindow is not null)
            {
                if (Old8EditContext.IsAfterMemberAccessDot(document.Text, CodeEditor.CaretOffset))
                {
                    await ShowCompletionAsync(includeSnippets: false, triggerKind: 1);
                }
                else
                {
                    // 退格删空普通标识符前缀后不再保留上一轮候选，避免旧列表继续吸附或闪回。
                    _completionWindow.Close();
                    _completionWindow = null;
                }
            }

            return;
        }

        await ShowCompletionAsync(includeSnippets: false, triggerKind: 1);
    }

    /// <summary>
    /// 项目 JSON 的本地补全：按当前所在对象层级给出字段，值位置给出布尔/空值与常见枚举；
    /// 普通 JSON 只提示结构符号，不猜业务字段。字符串值内部只给引号包裹的枚举，接受后吞掉自动闭合的引号。
    /// </summary>
    private void ShowJsonCompletion()
    {
        if (_vm?.ActiveTab is not { IsJson: true } tab) return;
        if (CodeEditor.Document is not { } document) return;

        var text = document.Text;
        var caret = CodeEditor.CaretOffset;
        var (start, _) = GetJsonPropertyPrefix(text, caret);
        IReadOnlyList<JsonCompletionCandidate> candidates;
        var startOffset = start;
        var quotedKey = false;
        var trailingRemoval = 0;

        if (IsInsideJsonString(text, caret))
        {
            var openingQuote = FindJsonStringOpeningQuote(text, start);
            if (openingQuote < 0) return;

            if (IsJsonStringValue(text, openingQuote))
            {
                candidates = JsonCompletionProvider.GetStringValueCandidates(text, openingQuote, tab.IsProjectConfig);
                startOffset = openingQuote;
                // 候选自带引号，接受后要吞掉当前字符串剩余部分（含自动闭合的引号）。
                trailingRemoval = JsonCompletionProvider.GetTrailingStringRemovalLength(text, caret);
            }
            else
            {
                // 字段名内部：从开引号处按属性位置取候选，只保留属性。
                quotedKey = true;
                candidates = JsonCompletionProvider.GetCandidates(text, openingQuote, tab.IsProjectConfig)
                    .Where(c => c.IsProperty)
                    .ToArray();
                // 属性候选自带闭引号（main":），同样要吞掉自动闭合或光标后残留的闭引号。
                trailingRemoval = JsonCompletionProvider.GetTrailingStringRemovalLength(text, caret);
            }
        }
        else
        {
            candidates = JsonCompletionProvider.GetCandidates(text, caret, tab.IsProjectConfig);
        }

        if (candidates.Count == 0)
        {
            _completionWindow?.Close();
            _completionWindow = null;
            return;
        }

        HideHover();
        _completionWindow?.Close();
        var window = new CompletionWindow(CodeEditor.TextArea)
        {
            StartOffset = startOffset
        };
        ConfigureCompletionWindowGlass(window);

        foreach (var candidate in candidates)
        {
            var insertText = quotedKey ? candidate.InsertText.TrimStart('"') : candidate.InsertText;
            window.CompletionList.CompletionData.Add(
                new Old8CompletionData(candidate.Label, insertText, candidate.Detail, trailingRemoval: trailingRemoval));
        }

        _completionWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_completionWindow, window))
            {
                _completionWindow = null;
            }
        };
        window.Show();
    }

}
