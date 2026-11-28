/**
 * 性能报告（--perf-output 生成的 JSON）的类型与纯函数工具。
 *
 * 本文件刻意不依赖 `vscode`，以便在 `test/run-tests.js` 中直接对渲染逻辑做单元测试。
 */

export interface MemorySample {
    timestamp: string;
    managedBytes: number;
    allocatedBytes: number;
}

export interface FunctionMetric {
    functionName: string;
    callCount: number;
    totalTimeMs: number;
    averageTimeMs: number;
    minTimeMs: number;
    maxTimeMs: number;
    allocatedBytes: number;
}

export interface ObjectPoolMetric {
    poolName: string;
    objectType: string;
    poolSize: number;
    activeCount: number;
    availableCount: number;
    totalAllocations: number;
    totalReturns: number;
}

export interface ProfileReport {
    startTime?: string;
    endTime?: string;
    executionTimeMs: number;
    memoryUsageBytes: number;
    totalAllocatedBytes: number;
    peakManagedHeapBytes: number;
    gcCollectionCount: number;
    functionCallCount: number;
    variableLookupCount: number;
    loopIterationCount: number;
    objectAllocationCount: number;
    cacheHitRate: number;
    memoryHistory?: MemorySample[];
    objectPoolStats?: ObjectPoolMetric[];
    functionMetrics?: FunctionMetric[];
}

export function parseProfileReport(json: string): ProfileReport {
    const raw = JSON.parse(json) as Partial<ProfileReport>;
    if (typeof raw !== 'object' || raw === null) {
        throw new Error('性能报告不是有效的 JSON 对象');
    }

    const report: ProfileReport = {
        startTime: raw.startTime,
        endTime: raw.endTime,
        executionTimeMs: numberOrZero(raw.executionTimeMs),
        memoryUsageBytes: numberOrZero(raw.memoryUsageBytes),
        totalAllocatedBytes: numberOrZero(raw.totalAllocatedBytes),
        peakManagedHeapBytes: numberOrZero(raw.peakManagedHeapBytes),
        gcCollectionCount: numberOrZero(raw.gcCollectionCount),
        functionCallCount: numberOrZero(raw.functionCallCount),
        variableLookupCount: numberOrZero(raw.variableLookupCount),
        loopIterationCount: numberOrZero(raw.loopIterationCount),
        objectAllocationCount: numberOrZero(raw.objectAllocationCount),
        cacheHitRate: numberOrZero(raw.cacheHitRate),
        memoryHistory: Array.isArray(raw.memoryHistory) ? raw.memoryHistory : [],
        objectPoolStats: Array.isArray(raw.objectPoolStats) ? raw.objectPoolStats : [],
        functionMetrics: Array.isArray(raw.functionMetrics) ? raw.functionMetrics : []
    };

    return report;
}

function numberOrZero(value: unknown): number {
    return typeof value === 'number' && Number.isFinite(value) ? value : 0;
}

export function formatBytes(bytes: number): string {
    if (!Number.isFinite(bytes) || bytes <= 0) {
        return '0 B';
    }

    const units = ['B', 'KB', 'MB', 'GB'];
    let value = bytes;
    let index = 0;
    while (value >= 1024 && index < units.length - 1) {
        value /= 1024;
        index++;
    }

    return `${value >= 100 || index === 0 ? value.toFixed(0) : value.toFixed(2)} ${units[index]}`;
}

const FUNCTION_DECLARATION = /^\s*(?:func|class)\s+([A-Za-z_][\w]*)\b/;
const FUNCTION_ASSIGNMENT = /^\s*([A-Za-z_][\w]*)\s*<-\s*(?:async\s+)?func\b/;

/**
 * 在源码中查找函数（或类）定义所在行（1 起）。找不到返回 undefined。
 * 匿名函数/方法记成 `<lambda>`，此处会返回 undefined，由面板退化为“无法定位”。
 */
export function findFunctionLine(sourceText: string, functionName: string): number | undefined {
    const target = functionName.trim();
    if (!target || target === '<lambda>' || target === '<anonymous>') {
        return undefined;
    }

    const lines = sourceText.split(/\r?\n/);
    for (let i = 0; i < lines.length; i++) {
        const declaration = FUNCTION_DECLARATION.exec(lines[i]);
        if (declaration && declaration[1] === target) {
            return i + 1;
        }

        const assignment = FUNCTION_ASSIGNMENT.exec(lines[i]);
        if (assignment && assignment[1] === target) {
            return i + 1;
        }
    }

    return undefined;
}
