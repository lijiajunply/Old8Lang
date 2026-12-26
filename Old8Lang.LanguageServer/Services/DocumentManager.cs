using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Old8Lang.Error;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 文档管理器 - 负责管理打开的文档及其解析状态。
/// 支持先暂存最新文本（O(1)）再由后台防抖任务解析，同时在补全/悬停等请求到达时按需解析最新文本，
/// 避免读到陈旧状态或重复解析同一版本。
/// </summary>
public class DocumentManager
{
    private sealed class StagedDocument
    {
        public required string Text { get; init; }
        public required long Version { get; init; }
        public int? DocumentVersion { get; init; }
    }

    private readonly ConcurrentDictionary<string, DocumentParseResult> Documents = new(DocumentUriPaths.UriComparer);
    private readonly ConcurrentDictionary<string, DocumentParseResult> _lastValidDocuments = new(DocumentUriPaths.UriComparer);
    private readonly ConcurrentDictionary<string, StagedDocument> _stagedTexts = new(DocumentUriPaths.UriComparer);
    private readonly ConcurrentDictionary<string, long> _latestInternalVersions = new(DocumentUriPaths.UriComparer);
    private readonly ConcurrentDictionary<string, int> _latestDocumentVersions = new(DocumentUriPaths.UriComparer);
    private readonly ConcurrentDictionary<string, object> _parseLocks = new(DocumentUriPaths.UriComparer);
    private readonly Lock _versionGate = new();
    [ThreadStatic]
    private static HashSet<string>? _parsingUrisOnThread;
    private long _versionSequence;
    private WorkspaceIndex? _workspaceIndex;

    /// <summary>绑定工作区索引以启用跨文件语义分析</summary>
    public void AttachWorkspaceIndex(WorkspaceIndex? workspaceIndex)
    {
        _workspaceIndex = workspaceIndex;
    }

    /// <summary>当前绑定的工作区索引（未绑定时为 null）</summary>
    public WorkspaceIndex? WorkspaceIndex => _workspaceIndex;

    /// <summary>按项目根保存的编辑器配置；未绑定时不做模式相关检查。</summary>
    public WorkspaceConfigurationStore? ConfigurationStore { get; private set; }

    public void AttachConfigurationStore(WorkspaceConfigurationStore? store)
    {
        ConfigurationStore = store;
    }

    /// <summary>
    /// 是否启用调试模式
    /// </summary>
    public bool DebugModeEnabled { get; set; } = false;

    /// <summary>
    /// 是否启用性能分析
    /// </summary>
    public bool ProfilingEnabled { get; set; } = false;

    /// <summary>
    /// 暂存最新文档文本（O(1)，不执行解析），返回单调递增版本号。
    /// 若传入的 LSP 客户端版本号落后于该文档已知的最新版本号，则拒绝暂存并返回 -1。
    /// 供防抖诊断调度器在 didChange 入口调用。
    /// </summary>
    public long StageDocumentText(string uri, string text, int? documentVersion = null, bool resetDocumentVersion = false)
    {
        uri = DocumentUriPaths.Canonicalize(uri);
        lock (_versionGate)
        {
            if (documentVersion.HasValue)
            {
                if (!resetDocumentVersion &&
                    _latestDocumentVersions.TryGetValue(uri, out var existingDocVersion) &&
                    documentVersion.Value < existingDocVersion)
                {
                    return -1;
                }

                _latestDocumentVersions[uri] = documentVersion.Value;
            }
            else if (resetDocumentVersion)
            {
                _latestDocumentVersions.TryRemove(uri, out _);
            }

            var effectiveDocumentVersion = documentVersion ??
                (_latestDocumentVersions.TryGetValue(uri, out var currentDocVersion) ? currentDocVersion : null);

            var version = Interlocked.Increment(ref _versionSequence);
            _latestInternalVersions[uri] = version;
            _stagedTexts[uri] = new StagedDocument
            {
                Text = text,
                Version = version,
                DocumentVersion = effectiveDocumentVersion
            };
            return version;
        }
    }

    /// <summary>
    /// 校验给定的解析结果是否仍为该文档当前最新版本（未被后续编辑超越且文档未关闭）。
    /// </summary>
    public bool IsLatestVersion(string uri, DocumentParseResult result)
    {
        lock (_versionGate)
        {
            if (!_latestInternalVersions.TryGetValue(uri, out var latestInternal))
            {
                return false;
            }

            if (result.Version < latestInternal)
            {
                return false;
            }

            if (_stagedTexts.TryGetValue(uri, out var staged) && staged.Version > result.Version)
            {
                return false;
            }

            if (result.DocumentVersion.HasValue &&
                _latestDocumentVersions.TryGetValue(uri, out var latestDocVersion) &&
                result.DocumentVersion.Value < latestDocVersion)
            {
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// 获取文档最近一次已知的 LSP 客户端版本号
    /// </summary>
    public int? GetLatestDocumentVersion(string uri)
    {
        lock (_versionGate)
        {
            return _latestDocumentVersions.TryGetValue(uri, out var version) ? version : null;
        }
    }

    /// <summary>
    /// 判断指定文档是否存在尚未解析的暂存更新
    /// </summary>
    public bool HasPendingUpdate(string uri)
    {
        if (!_stagedTexts.TryGetValue(uri, out var staged))
        {
            return false;
        }

        return !Documents.TryGetValue(uri, out var current) || current.Version < staged.Version;
    }

    /// <summary>
    /// 打开或更新文档（立即解析并缓存）
    /// </summary>
    public DocumentParseResult UpdateDocument(
        string uri,
        string text,
        CancellationToken cancellationToken = default,
        int? documentVersion = null,
        bool resetDocumentVersion = false)
    {
        uri = DocumentUriPaths.Canonicalize(uri);
        var version = StageDocumentText(uri, text, documentVersion, resetDocumentVersion);
        if (version < 0)
        {
            return EnsureUpToDate(uri, cancellationToken) ?? ParseDocument(uri, text, 0, documentVersion, cancellationToken);
        }

        var effectiveDocVersion = documentVersion ?? GetLatestDocumentVersion(uri);
        var parseLock = _parseLocks.GetOrAdd(uri, _ => new object());

        lock (parseLock)
        {
            return ParseAndCommitLocked(uri, text, version, effectiveDocVersion, cancellationToken);
        }
    }

    /// <summary>
    /// 若文档存在尚未解析的暂存文本，则立即解析并返回最新结果；否则返回当前缓存结果。
    /// </summary>
    public DocumentParseResult? EnsureUpToDate(string uri, CancellationToken cancellationToken = default)
    {
        uri = DocumentUriPaths.Canonicalize(uri);
        // 避免语义分析阶段通过 WorkspaceIndex.GetFiles() 回查当前正在解析的同一文档引发重入递归
        if (_parsingUrisOnThread != null && _parsingUrisOnThread.Contains(uri))
        {
            return Documents.TryGetValue(uri, out var inFlightExisting) ? inFlightExisting : null;
        }

        if (!_stagedTexts.TryGetValue(uri, out var staged))
        {
            return Documents.TryGetValue(uri, out var existing) ? existing : null;
        }

        var parseLock = _parseLocks.GetOrAdd(uri, _ => new object());
        lock (parseLock)
        {
            // 双重检查：可能已被其他线程解析到最新或更新版本
            if (!_stagedTexts.TryGetValue(uri, out staged))
            {
                return Documents.TryGetValue(uri, out var existing) ? existing : null;
            }

            if (Documents.TryGetValue(uri, out var current) && current.Version >= staged.Version)
            {
                return current;
            }

            return ParseAndCommitLocked(uri, staged.Text, staged.Version, staged.DocumentVersion, cancellationToken);
        }
    }

    private DocumentParseResult ParseAndCommitLocked(
        string uri,
        string text,
        long version,
        int? documentVersion,
        CancellationToken cancellationToken)
    {
        _parsingUrisOnThread ??= new HashSet<string>(StringComparer.Ordinal);
        _parsingUrisOnThread.Add(uri);
        try
        {
            _lastValidDocuments.TryGetValue(uri, out var previousValid);
            var result = ParseDocument(uri, text, version, documentVersion, cancellationToken);
            result.LastValidSnapshot = previousValid;

            // 若文档在解析期间已关闭，不再写回缓存，避免复活已关闭文档
            bool stillOpen;
            lock (_versionGate)
            {
                stillOpen = _latestInternalVersions.ContainsKey(uri);
            }

            if (!stillOpen)
            {
                return result;
            }

            var syntaxFailed = result.Diagnostics.Any(diagnostic =>
                diagnostic.Code is DiagnosticCodes.SyntaxError or DiagnosticCodes.ParseError);
            if (result.Ast is not null && !syntaxFailed)
            {
                _lastValidDocuments[uri] = result;
            }

            Documents.AddOrUpdate(
                uri,
                result,
                (_, existing) => existing.Version <= result.Version ? result : existing);

            if (_stagedTexts.TryGetValue(uri, out var latestStaged) && latestStaged.Version == version)
            {
                _stagedTexts.TryRemove(uri, out _);
            }

            return Documents.TryGetValue(uri, out var stored) && stored.Version >= result.Version
                ? stored
                : result;
        }
        finally
        {
            _parsingUrisOnThread.Remove(uri);
        }
    }

    /// <summary>
    /// 获取文档解析结果（若存在防抖中的暂存更新则按需立即解析，保证补全/导航始终看到最新文本）
    /// </summary>
    public DocumentParseResult? GetDocument(string uri)
    {
        if (_stagedTexts.ContainsKey(uri))
        {
            return EnsureUpToDate(uri);
        }

        Documents.TryGetValue(uri, out var result);
        return result;
    }

    /// <summary>
    /// 获取所有文档
    /// </summary>
    public IEnumerable<KeyValuePair<string, DocumentParseResult>> GetAllDocuments()
    {
        // 确保暂存的已打开文档也能被工作区索引看到最新内容
        foreach (var uri in _stagedTexts.Keys.ToArray())
        {
            EnsureUpToDate(uri);
        }

        return Documents;
    }

    /// <summary>
    /// 关闭文档
    /// </summary>
    public void CloseDocument(string uri)
    {
        lock (_versionGate)
        {
            _latestInternalVersions.TryRemove(uri, out _);
            _latestDocumentVersions.TryRemove(uri, out _);
            _stagedTexts.TryRemove(uri, out _);
        }
        Documents.TryRemove(uri, out _);
        _lastValidDocuments.TryRemove(uri, out _);
        _parseLocks.TryRemove(uri, out _);
    }

    /// <summary>
    /// 解析文档
    /// </summary>
    private DocumentParseResult ParseDocument(
        string uri,
        string text,
        long version,
        int? documentVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var result = new DocumentParseResult
        {
            Uri = uri,
            Text = text,
            Version = version,
            DocumentVersion = documentVersion,
            Diagnostics = []
        };

        try
        {
            // 与 Runtime/Semantic 共享同一条词法/语法/结果前导注入流水线；先落 Tokens 以保留
            // SyntaxError 时的原始词法结果，再由下方 catch 走 LanguageServer 的增量恢复路径。
            var (tokens, headerTokens) = StaticSemanticFrontend.Tokenize(text);
            result.Tokens = tokens;

            // 预热按行索引（O(N) 构建一次，供后续全部位置查询复用）
            _ = result.TokenIndex;

            cancellationToken.ThrowIfCancellationRequested();

            var parsed = StaticSemanticFrontend.ParseOrThrow(tokens, headerTokens, text, uri, null);
            result.Ast = parsed.Ast;

            cancellationToken.ThrowIfCancellationRequested();

            // 构建词法作用域树与顶层符号表
            var builder = new SymbolTableBuilder(uri, tokens);
            var rootScope = builder.BuildWithScope(parsed.Ast!);
            result.RootScope = rootScope;
            result.SymbolTable = rootScope.Symbols;
            result.TopLevelCalls = builder.TopLevelCalls;

            cancellationToken.ThrowIfCancellationRequested();

            // 语义分析
            PerformSemanticAnalysis(result);

            // 第三阶段只读语义检查：默认 Dynamic 不改变旧行为，级别来自文件头/项目配置。
            Stage3SemanticService.AnalyzeAndAttach(result, _workspaceIndex, ConfigurationStore, null, cancellationToken);

            // 如果启用调试模式或性能分析，添加提示
            if (DebugModeEnabled || ProfilingEnabled)
            {
                result.Diagnostics.Add(new DiagnosticInfo
                {
                    Severity = DiagnosticSeverity.Information,
                    Message = BuildDebugProfilingMessage(),
                    Line = 0,
                    Column = 0,
                    Source = "Old8Lang"
                });
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SyntaxError ex)
        {
            result.Diagnostics.Add(new DiagnosticInfo
            {
                Severity = DiagnosticSeverity.Error,
                Message = ex.Message,
                Line = ex.Position.Line,
                Column = ex.Position.Column,
                Source = "Old8Lang",
                Code = DiagnosticCodes.SyntaxError
            });

            // 容错恢复：输入 `obj.` / `this.` / `a.b().` 等未完成成员访问时，用占位标识符恢复符号表与作用域树，
            // 同时保留原始 Tokens 与真实 SyntaxError 诊断，确保成员补全与导航在编辑中断时仍可用。
            TryRecoverSymbolsOnSyntaxError(uri, text, result);
        }
        catch (Exception ex) when (ex is Old8Exception or InvalidOperationException or ArgumentException)
        {
            result.Diagnostics.Add(new DiagnosticInfo
            {
                Severity = DiagnosticSeverity.Error,
                Message = $"解析错误: {ex.Message}",
                Line = 0,
                Column = 0,
                Source = "Old8Lang",
                Code = DiagnosticCodes.ParseError
            });
        }

        ApplyConfigurationDiagnostics(uri, result);
        return result;
    }

    /// <summary>
    /// 应用当前项目配置的规则严重度覆盖。
    /// 模式兼容性诊断由共享静态分析器按宿主模块元数据产出。
    /// </summary>
    private void ApplyConfigurationDiagnostics(string uri, DocumentParseResult result)
    {
        var config = ConfigurationStore?.GetForUri(uri, _workspaceIndex?.Roots);
        if (config == null)
        {
            return;
        }

        if (config.RuleSeverities.Count == 0)
        {
            return;
        }

        for (var i = result.Diagnostics.Count - 1; i >= 0; i--)
        {
            var diagnostic = result.Diagnostics[i];
            if (string.IsNullOrEmpty(diagnostic.Code) ||
                !config.RuleSeverities.TryGetValue(diagnostic.Code, out var severityText))
            {
                continue;
            }

            switch (severityText.Trim().ToLowerInvariant())
            {
                case "off":
                case "none":
                    result.Diagnostics.RemoveAt(i);
                    break;
                case "error":
                    diagnostic.Severity = DiagnosticSeverity.Error;
                    break;
                case "warning":
                case "warn":
                    diagnostic.Severity = DiagnosticSeverity.Warning;
                    break;
                case "information":
                case "info":
                    diagnostic.Severity = DiagnosticSeverity.Information;
                    break;
                case "hint":
                    diagnostic.Severity = DiagnosticSeverity.Hint;
                    break;
            }
        }
    }

    /// <summary>
    /// 解析一段文本但不提交到文档缓存，供项目检查读取未打开的文件或临时快照。
    /// 会应用与打开文档相同的词法、语法、语义和项目配置诊断。
    /// </summary>
    public DocumentParseResult ParseForInspection(string uri, string text, CancellationToken cancellationToken = default)
    {
        return ParseDocument(DocumentUriPaths.Canonicalize(uri), text, 0, null, cancellationToken);
    }

    /// <summary>重新解析当前所有打开文档（用于配置/模式变化后的诊断刷新）。</summary>
    public List<DocumentParseResult> ReanalyzeOpenDocuments(CancellationToken cancellationToken = default)
    {
        var results = new List<DocumentParseResult>();
        foreach (var uri in Documents.Keys.ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Documents.TryGetValue(uri, out var current))
            {
                continue;
            }

            var dropped = StageDocumentText(uri, current.Text, current.DocumentVersion);
            if (dropped < 0)
            {
                continue;
            }

            var parseLock = _parseLocks.GetOrAdd(uri, _ => new object());
            lock (parseLock)
            {
                var parsed = ParseAndCommitLocked(uri, current.Text, dropped, current.DocumentVersion, cancellationToken);
                results.Add(parsed);
            }
        }

        return results;
    }

    private static readonly Regex DanglingDotPattern = new(
        @"(?<![0-9.])(?<question>\??)\.(?=\s*(?:\r?\n|$|[)\]}]))",
        RegexOptions.Compiled);

    private static readonly Regex BareMemberStatementPattern = new(
        @"^[ \t]*[\p{L}_][\p{L}\p{Nd}_]*(?:(?:\?\.|\.)[\p{L}_][\p{L}\p{Nd}_]*)+[ \t]*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    /// <summary>
    /// 语法错误时的轻量级符号表恢复：
    /// 1. 优先为行尾/括号前悬空的 `.` 或 `?.` 补上临时占位成员调用；
    /// 2. 为独立的半截成员表达式语句（如 `app.Ge`）补上临时调用括号；
    /// 3. 若仍无法解析，则沿用该文档最近一次有效解析的符号表与作用域树（不伪造 AST）。
    /// </summary>
    private void TryRecoverSymbolsOnSyntaxError(string uri, string text, DocumentParseResult result)
    {
        if (DanglingDotPattern.IsMatch(text) || BareMemberStatementPattern.IsMatch(text))
        {
            var recoveredText = DanglingDotPattern.Replace(
                text,
                match => $"{match.Groups["question"].Value}.__old8_complete__()");
            recoveredText = BareMemberStatementPattern.Replace(
                recoveredText,
                match => $"{match.Value.TrimEnd()}()");
            try
            {
                var (recoveredTokens, recoveredHeaderTokens) = StaticSemanticFrontend.Tokenize(recoveredText);
                var recoveredAst = StaticSemanticFrontend.ParseOrThrow(
                    recoveredTokens, recoveredHeaderTokens, recoveredText, uri, null).Ast!;
                var builder = new SymbolTableBuilder(uri, recoveredTokens);
                var recoveredScope = builder.BuildWithScope(recoveredAst);

                result.Ast = recoveredAst;
                result.RootScope = recoveredScope;
                result.SymbolTable = recoveredScope.Symbols;
                result.TopLevelCalls = builder.TopLevelCalls;
                return;
            }
            catch (Exception caughtException) when (caughtException is Old8Exception or InvalidOperationException or ArgumentException)
            {
                // 占位恢复失败时继续走最近有效快照回退
            }
        }

        var previous = result.LastValidSnapshot;
        if (previous is null && Documents.TryGetValue(uri, out var cachedPrevious))
        {
            previous = cachedPrevious;
        }

        if (previous?.SymbolTable != null)
        {
            result.RootScope = previous.RootScope;
            result.SymbolTable = previous.SymbolTable;
        }
    }

    /// <summary>
    /// 执行语义分析
    /// </summary>
    private void PerformSemanticAnalysis(DocumentParseResult result)
    {
        try
        {
            var analyzer = new SemanticAnalyzer(result, _workspaceIndex);
            var semanticDiagnostics = analyzer.Analyze();
            result.Diagnostics.AddRange(semanticDiagnostics);
        }
        catch (Exception caughtException) when (caughtException is Old8Exception or InvalidOperationException or ArgumentException)
        {
            // 语义分析失败不影响基本功能
        }
    }

    /// <summary>
    /// 构建调试/性能分析提示消息
    /// </summary>
    private string BuildDebugProfilingMessage()
    {
        var messages = new List<string>();
        if (DebugModeEnabled)
        {
            messages.Add("调试模式已启用");
        }
        if (ProfilingEnabled)
        {
            messages.Add("性能分析已启用");
        }
        return string.Join(", ", messages);
    }
}
