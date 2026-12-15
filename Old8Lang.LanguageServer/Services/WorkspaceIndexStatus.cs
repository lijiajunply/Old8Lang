namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 工作区索引当前状态。预算耗尽时 <see cref="IsTruncated"/> 为 true，
/// 客户端可据此显示已索引数量并提供“继续索引”或“重建索引”。
/// </summary>
public sealed record WorkspaceIndexStatus
{
    /// <summary>当前索引根目录</summary>
    public required IReadOnlyList<string> Roots { get; init; }

    /// <summary>磁盘文件数量预算</summary>
    public int FileBudget { get; init; }

    /// <summary>已缓存的磁盘索引条目数量</summary>
    public int DiskFileCount { get; init; }

    /// <summary>已打开文档数量</summary>
    public int OpenDocumentCount { get; init; }

    /// <summary>合并后的可查询文件总数</summary>
    public int IndexedFileCount { get; init; }

    /// <summary>无法完整解析的已索引文件数量</summary>
    public int BrokenFileCount { get; init; }

    /// <summary>已解析入口导出的已安装包数量</summary>
    public int InstalledPackageCount { get; init; }

    /// <summary>扫描是否因预算用尽被截断</summary>
    public bool IsTruncated { get; init; }

    /// <summary>扫描或读取是否存在错误</summary>
    public bool HasScanErrors { get; init; }

    /// <summary>最近一次完成扫描的时间（UTC）</summary>
    public DateTime LastScanUtc { get; init; }

    /// <summary>索引是否完整（未截断、无扫描错误且没有无法解析的文件）</summary>
    public bool IsComplete =>
        !IsTruncated && !HasScanErrors && BrokenFileCount == 0;
}
