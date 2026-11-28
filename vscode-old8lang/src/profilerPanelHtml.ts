/**
 * 性能面板的 HTML 渲染（纯函数，不依赖 `vscode`）。
 */
import { formatBytes, FunctionMetric, ProfileReport } from './profilerReport';

export interface ProfilerPanelOptions {
    /** 正在分析的文件名（用于标题）。 */
    fileName: string;
    /** Webview 内联脚本/样式使用的 nonce。 */
    nonce: string;
    /** 函数名 → 源码行号（1 起）；未知时不提供。 */
    functionLines?: Record<string, number | undefined>;
}

export function renderProfilerHtml(report: ProfileReport, options: ProfilerPanelOptions): string {
    const functions = (report.functionMetrics ?? [])
        .slice()
        .sort((a, b) => b.totalTimeMs - a.totalTimeMs);
    const allocations = (report.functionMetrics ?? [])
        .filter(f => f.allocatedBytes > 0)
        .slice()
        .sort((a, b) => b.allocatedBytes - a.allocatedBytes);
    const pools = (report.objectPoolStats ?? []).slice();
    const cacheRate = report.cacheHitRate > 0 ? `${(report.cacheHitRate * 100).toFixed(1)}%` : '—';

    return `<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="UTF-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'nonce-${options.nonce}'; script-src 'nonce-${options.nonce}';">
<style nonce="${options.nonce}">
:root { color-scheme: light dark; }
body { font-family: var(--vscode-font-family); color: var(--vscode-foreground); background: var(--vscode-editor-background); margin: 0; padding: 20px 24px 32px; }
h1 { font-size: 20px; margin: 0 0 4px; }
h2 { font-size: 14px; margin: 26px 0 10px; color: var(--vscode-descriptionForeground); text-transform: uppercase; letter-spacing: .04em; }
.file { margin: 0 0 14px; color: var(--vscode-descriptionForeground); font-size: 12px; word-break: break-all; }
.cards { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 10px; }
.card { border: 1px solid var(--vscode-panel-border); border-radius: 6px; padding: 10px 12px; background: var(--vscode-textCodeBlock-background); }
.card .label { font-size: 11px; color: var(--vscode-descriptionForeground); }
.card .value { font-size: 18px; margin-top: 4px; font-variant-numeric: tabular-nums; }
.chart { border: 1px solid var(--vscode-panel-border); border-radius: 6px; padding: 8px; overflow: hidden; }
.chart svg { display: block; width: 100%; height: 150px; }
.chart .axis { fill: var(--vscode-descriptionForeground); font-size: 10px; }
.empty { color: var(--vscode-descriptionForeground); font-size: 12px; padding: 8px 0; }
.bars { display: flex; flex-direction: column; gap: 8px; }
.bar-row { display: grid; grid-template-columns: minmax(120px, 220px) 1fr; gap: 10px; align-items: center; }
.bar-row .name { font-size: 12px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.bar { height: 16px; border-radius: 3px; background: var(--vscode-progressBar-background); min-width: 2px; }
.bar-meta { font-size: 11px; color: var(--vscode-descriptionForeground); margin-top: 2px; }
table { width: 100%; border-collapse: collapse; font-size: 12px; }
th, td { text-align: left; padding: 6px 8px; border-bottom: 1px solid var(--vscode-panel-border); }
th { color: var(--vscode-descriptionForeground); font-weight: 600; }
tbody tr.clickable { cursor: pointer; }
tbody tr.clickable:hover { background: var(--vscode-list-hoverBackground); }
td.num { text-align: right; font-variant-numeric: tabular-nums; }
.hint { margin-top: 6px; font-size: 11px; color: var(--vscode-descriptionForeground); }
</style>
</head>
<body>
<h1>性能与内存分析</h1>
<p class="file">${escapeHtml(options.fileName)} · 开始于 ${escapeHtml(report.startTime ?? '未知时间')}</p>

<section class="cards">
  ${card('执行时间', `${report.executionTimeMs} ms`)}
  ${card('内存净增长', formatBytes(report.memoryUsageBytes))}
  ${card('累计分配', formatBytes(report.totalAllocatedBytes))}
  ${card('托管堆峰值', formatBytes(report.peakManagedHeapBytes))}
  ${card('GC 回收次数', String(report.gcCollectionCount))}
  ${card('函数调用/缓存命中', `${report.functionCallCount} / ${cacheRate}`)}
</section>

<h2>内存趋势</h2>
<section class="chart">
  ${renderMemoryTrend(report)}
</section>

<h2>耗时拆解（Top 10）</h2>
<section class="bars">
  ${functions.length === 0 ? '<div class="empty">本次运行没有采集到函数级耗时（检查是否以 --perf 运行、以及函数指标是否达到采样条件）。</div>' : functions.slice(0, 10).map(renderBar).join('')}
</section>

<h2>Top 分配热点</h2>
${renderAllocationTable(allocations, options)}

<h2>对象池复用率</h2>
${renderPoolTable(pools, options)}

<div class="hint">点击函数行可跳转到源码定义；匿名函数无法定位。</div>

<script nonce="${options.nonce}">
const api = acquireVsCodeApi();
for (const row of document.querySelectorAll('tr[data-name]')) {
    row.addEventListener('click', () => {
        const line = Number(row.getAttribute('data-line') || 0);
        const name = row.getAttribute('data-name') || '';
        if (line > 0) {
            api.postMessage({ type: 'reveal', line });
        } else {
            api.postMessage({ type: 'notice', message: '未在源码中定位到函数 ' + name + ' 的定义。' });
        }
    });
}
</script>
</body>
</html>`;
}

function card(label: string, value: string): string {
    return `<div class="card"><div class="label">${escapeHtml(label)}</div><div class="value">${escapeHtml(value)}</div></div>`;
}

function renderBar(metric: FunctionMetric, index: number, all: FunctionMetric[]): string {
    const max = Math.max(1, ...all.map(m => m.totalTimeMs));
    const width = Math.max(1, Math.round((metric.totalTimeMs / max) * 100));
    return `<div class="bar-row">
  <div><div class="name" title="${escapeHtml(metric.functionName)}">${escapeHtml(metric.functionName)}</div></div>
  <div><div class="bar" style="width:${width}%"></div><div class="bar-meta">${metric.totalTimeMs} ms · 调用 ${metric.callCount} 次 · 平均 ${metric.averageTimeMs.toFixed(2)} ms · 分配 ${formatBytes(metric.allocatedBytes)}</div></div>
</div>`;
}

function renderMemoryTrend(report: ProfileReport): string {
    const samples = (report.memoryHistory ?? []).filter(s => Number.isFinite(s.managedBytes));
    if (samples.length === 0) {
        return '<div class="empty">没有内存采样点：请确认运行时启用了内存跟踪（--perf 默认启用）。</div>';
    }

    const width = 720;
    const height = 150;
    const padding = 26;
    const innerWidth = width - padding * 2;
    const innerHeight = height - padding * 2;
    const single = samples.length === 1;
    const values = samples.map(s => Math.max(0, s.managedBytes));
    const max = Math.max(...values);
    const min = Math.min(...values);
    const span = max - min || Math.max(1, max);
    const baseline = (padding + innerHeight).toFixed(1);

    const points = samples.map((sample, index) => {
        const x = single
            ? padding + innerWidth
            : padding + (index / (samples.length - 1)) * innerWidth;
        // 只有一个采样点时没有趋势可画，把它放在纵向中间，避免伪造 0 基线。
        const y = single
            ? padding + innerHeight / 2
            : padding + innerHeight - ((Math.max(0, sample.managedBytes) - min) / span) * innerHeight;
        return `${x.toFixed(1)},${y.toFixed(1)}`;
    });
    const polyline = points.join(' ');
    const area = `${padding.toFixed(1)},${baseline} ${polyline} ${(padding + innerWidth).toFixed(1)},${baseline}`;
    const last = samples[samples.length - 1];
    const chart = single
        ? `<circle cx="${points[0].split(',')[0]}" cy="${points[0].split(',')[1]}" r="4" fill="var(--vscode-charts-blue, #3794ff)"></circle>`
        : `<polygon points="${area}" fill="var(--vscode-charts-blue, #3794ff)" opacity="0.16"></polygon>
  <polyline points="${polyline}" fill="none" stroke="var(--vscode-charts-blue, #3794ff)" stroke-width="2"></polyline>`;

    return `<svg viewBox="0 0 ${width} ${height}" preserveAspectRatio="none" role="img" aria-label="托管堆内存趋势">
  ${chart}
  <line x1="${padding}" y1="${baseline}" x2="${padding + innerWidth}" y2="${baseline}" stroke="var(--vscode-panel-border)" stroke-width="1"></line>
  <text class="axis" x="${padding}" y="${padding - 8}">峰值 ${escapeHtml(formatBytes(max))}</text>
  <text class="axis" x="${padding + innerWidth}" y="${height - 6}" text-anchor="end">${samples.length} 个采样 · 最新 ${escapeHtml(formatBytes(last.managedBytes))}</text>
</svg>`;
}

function renderAllocationTable(functions: FunctionMetric[], options: ProfilerPanelOptions): string {
    if (functions.length === 0) {
        return '<div class="empty">没有函数级分配数据。该数据在带函数分配的运行（如虚拟机抽样/解释模式调试）中才会出现。</div>';
    }

    const rows = functions.map(metric => {
        const line = options.functionLines?.[metric.functionName];
        return `<tr class="clickable" data-name="${escapeHtml(metric.functionName)}" data-line="${line ?? ''}">
  <td>${escapeHtml(metric.functionName)}</td>
  <td class="num">${escapeHtml(formatBytes(metric.allocatedBytes))}</td>
  <td class="num">${metric.callCount}</td>
  <td class="num">${escapeHtml(formatBytes(Math.round(metric.allocatedBytes / Math.max(1, metric.callCount))))}</td>
</tr>`;
    }).join('\n');

    return `<table>
<thead><tr><th>函数</th><th>累计分配</th><th>调用次数</th><th>每次分配</th></tr></thead>
<tbody>
${rows}
</tbody>
</table>`;
}

function renderPoolTable(pools: NonNullable<ProfileReport['objectPoolStats']>, options: ProfilerPanelOptions): string {
    if (pools.length === 0) {
        return '<div class="empty">没有对象池统计（当前运行未注册对象池，或该模式未启用）。</div>';
    }

    const rows = pools.map(pool => {
        const reuse = pool.totalAllocations > 0
            ? `${((pool.totalReturns / pool.totalAllocations) * 100).toFixed(1)}%`
            : '—';
        const line = options.functionLines?.[pool.poolName];
        return `<tr class="clickable" data-name="${escapeHtml(pool.poolName)}" data-line="${line ?? ''}">
  <td>${escapeHtml(pool.poolName)}</td>
  <td>${escapeHtml(pool.objectType)}</td>
  <td class="num">${pool.activeCount}</td>
  <td class="num">${pool.availableCount}</td>
  <td class="num">${pool.totalAllocations}</td>
  <td class="num">${pool.totalReturns}</td>
  <td class="num">${reuse}</td>
</tr>`;
    }).join('\n');

    return `<table>
<thead><tr><th>对象池</th><th>类型</th><th>活跃</th><th>可用</th><th>分配</th><th>归还</th><th>复用率</th></tr></thead>
<tbody>
${rows}
</tbody>
</table>`;
}

export function escapeHtml(value: string): string {
    return value
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}
