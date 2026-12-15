/**
 * 语言服务器工作区索引状态的共享模型与显示摘要。
 */
export interface WorkspaceIndexStatus {
    roots: string[];
    fileBudget: number;
    diskFileCount: number;
    openDocumentCount: number;
    indexedFileCount: number;
    brokenFileCount: number;
    installedPackageCount?: number;
    isTruncated: boolean;
    hasScanErrors: boolean;
    isComplete: boolean;
    lastScanUtc: string;
}

export interface IndexStatusSummary {
    /** 状态栏使用的简短描述 */
    text: string;
    /** 详细提示文本 */
    tooltip: string;
    /** 是否需要用户处理（预算不足、扫描错误或无法解析的文件） */
    needsAttention: boolean;
}

export function isWorkspaceIndexStatus(value: unknown): value is WorkspaceIndexStatus {
    if (!value || typeof value !== 'object') {
        return false;
    }

    const status = value as Record<string, unknown>;
    return Array.isArray(status.roots)
        && typeof status.fileBudget === 'number'
        && typeof status.indexedFileCount === 'number'
        && typeof status.brokenFileCount === 'number'
        && typeof status.isTruncated === 'boolean'
        && typeof status.hasScanErrors === 'boolean'
        && typeof status.isComplete === 'boolean';
}

export function summarizeIndexStatus(status: WorkspaceIndexStatus): IndexStatusSummary {
    let text = `${status.indexedFileCount} 文件`;
    if (status.isTruncated) {
        text = `${status.indexedFileCount} 文件（预算 ${status.fileBudget}，未完成）`;
    } else if (status.hasScanErrors) {
        text = `${status.indexedFileCount} 文件（扫描有错误）`;
    } else if (status.brokenFileCount > 0) {
        text = `${status.indexedFileCount} 文件（${status.brokenFileCount} 个无法解析）`;
    }

    const lines = [
        `已索引 ${status.indexedFileCount} 个文件（磁盘 ${status.diskFileCount}，打开 ${status.openDocumentCount}）`,
        `索引预算：${status.fileBudget} 个文件`,
        `状态：${status.isComplete ? '完整' : '未完成'}`,
        `根目录：${status.roots.length > 0 ? status.roots.join('、') : '未配置'}`,
        `最近扫描：${status.lastScanUtc || '未知'}`
    ];
    if (status.isTruncated) {
        lines.push('预算已用尽：可继续索引（追加预算）或重建索引');
    }

    if (status.brokenFileCount > 0) {
        lines.push(`无法完整解析：${status.brokenFileCount} 个文件`);
    }

    if (typeof status.installedPackageCount === 'number' && status.installedPackageCount > 0) {
        lines.push(`已索引依赖包：${status.installedPackageCount} 个`);
    }

    return {
        text,
        tooltip: lines.join('\n'),
        needsAttention: !status.isComplete || status.brokenFileCount > 0
    };
}
