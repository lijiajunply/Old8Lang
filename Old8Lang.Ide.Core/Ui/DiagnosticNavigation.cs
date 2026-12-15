namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 问题面板中的一条诊断信息，供“定位下一条 / 上一条问题”等导航逻辑使用。
/// </summary>
/// <param name="FilePath">诊断所在文件路径；为空或仅空白时视为不可定位。</param>
/// <param name="Line">行号（从 1 开始）；小于等于 0 时视为不可定位。</param>
/// <param name="Column">列号（从 1 开始）；0 或负数表示未知列，不影响可定位性。</param>
/// <param name="Title">用于导航提示的简短标题（例如错误码或规则名）。</param>
/// <param name="Message">诊断正文。</param>
/// <param name="Severity">严重程度文本（例如“错误”“警告”）。</param>
public sealed record DiagnosticLocation(
    string FilePath,
    int Line,
    int Column,
    string Title,
    string Message,
    string Severity = "");

/// <summary>
/// 诊断导航结果。
/// </summary>
/// <param name="Index">目标在传入诊断列表中的索引；无法定位时为 -1。</param>
/// <param name="Target">目标诊断；无法定位时为 <c>null</c>。</param>
/// <param name="Wrapped">是否因到达边界而回绕（例如在末尾继续下一条、在开头继续上一条）。</param>
/// <param name="Message">中文状态提示：空列表为固定文案，回绕给出边界提示，否则给出位置提示。</param>
public sealed record DiagnosticNavigationResult(int Index, DiagnosticLocation? Target, bool Wrapped, string Message);

/// <summary>
/// 问题面板诊断导航的纯逻辑：按面板顺序定位下一条 / 上一条可定位诊断，并在首末两端回绕。
/// <para>
/// 只有 <see cref="DiagnosticLocation.FilePath"/> 非空白且 <see cref="DiagnosticLocation.Line"/> 大于 0 的诊断才可定位；
/// 其余项在过滤与导航时都会被跳过。
/// </para>
/// <para>
/// 为避免调用方遗漏预过滤，<see cref="Next"/> 与 <see cref="Previous"/> 内部同样会跳过不可定位项；
/// 因此传入问题面板原始列表或先经 <see cref="FilterLocatable"/> 过滤后的列表均可。
/// 返回的 <see cref="DiagnosticNavigationResult.Index"/> 始终对应“传入列表”中的索引（即问题面板顺序），
/// 可直接回传给下一次 <see cref="Next"/> / <see cref="Previous"/> 调用。
/// 消息中的序号与总数同样按传入列表计数；若传入的已是过滤后列表，则与过滤后顺序一致。
/// </para>
/// <para>
/// 索引约定：<c>currentIndex</c> 为当前项在传入列表中的索引。传入 <c>-1</c>（默认）表示尚无当前项：
/// <see cref="Next"/> 定位首条可定位诊断，<see cref="Previous"/> 定位末条可定位诊断，均不视为回绕。
/// 若 <c>currentIndex</c> 指向不可定位项或越界，则按该位置继续向后（Next）或向前（Previous）寻找可定位项；
/// 找不到时回绕到另一端并标记 <see cref="DiagnosticNavigationResult.Wrapped"/>。
/// </para>
/// </summary>
public static class DiagnosticNavigation
{
    /// <summary>没有任何可定位诊断时的固定提示文案。</summary>
    public const string EmptyMessage = "没有问题可定位";

    /// <summary>
    /// 过滤出可定位的诊断：保留 <see cref="DiagnosticLocation.FilePath"/> 非空白且
    /// <see cref="DiagnosticLocation.Line"/> 大于 0 的项，并保持原有顺序。
    /// </summary>
    /// <param name="diagnostics">待过滤的诊断序列；为 <c>null</c> 时返回空列表。</param>
    /// <returns>可定位诊断的新列表，顺序与输入一致。</returns>
    public static IReadOnlyList<DiagnosticLocation> FilterLocatable(IEnumerable<DiagnosticLocation>? diagnostics)
    {
        if (diagnostics is null)
        {
            return [];
        }

        var result = new List<DiagnosticLocation>();
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic is not null && IsLocatable(diagnostic))
            {
                result.Add(diagnostic);
            }
        }

        return result;
    }

    /// <summary>
    /// 按问题面板顺序定位下一条可定位诊断；当前项是最后一条时回绕到第一条。
    /// </summary>
    /// <param name="diagnostics">诊断列表（可包含不可定位项）；为 <c>null</c> 或没有可定位项时返回空结果。</param>
    /// <param name="currentIndex">当前项在 <paramref name="diagnostics"/> 中的索引；<c>-1</c> 表示尚无当前项。</param>
    /// <returns>下一条可定位诊断的索引、目标与提示；无目标时索引为 -1。</returns>
    public static DiagnosticNavigationResult Next(
        IEnumerable<DiagnosticLocation>? diagnostics,
        int currentIndex = -1) =>
        Navigate(diagnostics, currentIndex, forward: true);

    /// <summary>
    /// 按问题面板顺序定位上一条可定位诊断；当前项是第一条时回绕到最后一条。
    /// </summary>
    /// <param name="diagnostics">诊断列表（可包含不可定位项）；为 <c>null</c> 或没有可定位项时返回空结果。</param>
    /// <param name="currentIndex">当前项在 <paramref name="diagnostics"/> 中的索引；<c>-1</c> 表示尚无当前项。</param>
    /// <returns>上一条可定位诊断的索引、目标与提示；无目标时索引为 -1。</returns>
    public static DiagnosticNavigationResult Previous(
        IEnumerable<DiagnosticLocation>? diagnostics,
        int currentIndex = -1) =>
        Navigate(diagnostics, currentIndex, forward: false);

    private static bool IsLocatable(DiagnosticLocation diagnostic) =>
        !string.IsNullOrWhiteSpace(diagnostic.FilePath) && diagnostic.Line > 0;

    private static DiagnosticNavigationResult Navigate(
        IEnumerable<DiagnosticLocation>? diagnostics,
        int currentIndex,
        bool forward)
    {
        var items = diagnostics as IReadOnlyList<DiagnosticLocation> ?? diagnostics?.ToList() ?? [];
        var locatableRawIndices = new List<int>();
        for (var index = 0; index < items.Count; index++)
        {
            if (items[index] is not null && IsLocatable(items[index]))
            {
                locatableRawIndices.Add(index);
            }
        }

        if (locatableRawIndices.Count == 0)
        {
            return new DiagnosticNavigationResult(-1, null, false, EmptyMessage);
        }

        var currentLocatableIndex = -1;
        if (currentIndex >= 0 &&
            currentIndex < items.Count &&
            items[currentIndex] is not null &&
            IsLocatable(items[currentIndex]))
        {
            currentLocatableIndex = locatableRawIndices.IndexOf(currentIndex);
        }

        int targetLocatableIndex;
        bool wrapped;
        if (forward)
        {
            if (currentLocatableIndex >= 0)
            {
                if (currentLocatableIndex + 1 < locatableRawIndices.Count)
                {
                    targetLocatableIndex = currentLocatableIndex + 1;
                    wrapped = false;
                }
                else
                {
                    targetLocatableIndex = 0;
                    wrapped = true;
                }
            }
            else if (currentIndex < 0)
            {
                targetLocatableIndex = 0;
                wrapped = false;
            }
            else
            {
                var nextLocatableIndex = locatableRawIndices.FindIndex(rawIndex => rawIndex > currentIndex);
                if (nextLocatableIndex >= 0)
                {
                    targetLocatableIndex = nextLocatableIndex;
                    wrapped = false;
                }
                else
                {
                    targetLocatableIndex = 0;
                    wrapped = true;
                }
            }
        }
        else
        {
            if (currentLocatableIndex >= 0)
            {
                if (currentLocatableIndex - 1 >= 0)
                {
                    targetLocatableIndex = currentLocatableIndex - 1;
                    wrapped = false;
                }
                else
                {
                    targetLocatableIndex = locatableRawIndices.Count - 1;
                    wrapped = true;
                }
            }
            else if (currentIndex < 0)
            {
                targetLocatableIndex = locatableRawIndices.Count - 1;
                wrapped = false;
            }
            else
            {
                var previousLocatableIndex = locatableRawIndices.FindLastIndex(rawIndex => rawIndex < currentIndex);
                if (previousLocatableIndex >= 0)
                {
                    targetLocatableIndex = previousLocatableIndex;
                    wrapped = false;
                }
                else
                {
                    targetLocatableIndex = locatableRawIndices.Count - 1;
                    wrapped = true;
                }
            }
        }

        var targetRawIndex = locatableRawIndices[targetLocatableIndex];
        var target = items[targetRawIndex];
        var rawTitle = target.Title;
        var title = string.IsNullOrWhiteSpace(rawTitle) ? "未命名问题" : rawTitle.Trim();
        var position = $"{targetRawIndex + 1}/{items.Count}";
        var message = wrapped
            ? forward
                ? $"已到末尾，回绕到第 {position} 条：{title}"
                : $"已到开头，回绕到第 {position} 条：{title}"
            : $"已定位第 {position} 条：{title}";

        return new DiagnosticNavigationResult(targetRawIndex, target, wrapped, message);
    }
}
