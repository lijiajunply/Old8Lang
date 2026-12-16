export interface PositionLike {
    line: number;
    character: number;
}

export interface RangeLike {
    start: PositionLike;
    end: PositionLike;
}

export interface LocationLike {
    uri: string;
    range: RangeLike;
}

export interface ReferenceMetadata {
    total?: number;
    truncated?: boolean;
    documentVersion?: number;
    indexIncomplete?: boolean;
}

export interface ReferencePresentation {
    locations: LocationLike[];
    total: number;
    truncated: boolean;
    indexIncomplete: boolean;
}

/** 去重键包含 URI 与完整范围，保留服务端返回顺序。 */
export function dedupeLocations(locations: readonly LocationLike[] | undefined): LocationLike[] {
    const seen = new Set<string>();
    const result: LocationLike[] = [];
    for (const location of locations ?? []) {
        if (!location || typeof location.uri !== 'string' || !location.range) {
            continue;
        }
        const key = [
            location.uri,
            location.range.start.line,
            location.range.start.character,
            location.range.end.line,
            location.range.end.character
        ].join('|');
        if (seen.has(key)) {
            continue;
        }
        seen.add(key);
        result.push(location);
    }
    return result;
}

/** 旧版缺元数据、截断或索引未完成时必须重新向当前服务请求完整引用。 */
export function shouldRefetchReferences(metadata: ReferenceMetadata | undefined): boolean {
    return !metadata || metadata.truncated === true || metadata.indexIncomplete === true;
}

export function buildReferencesRequest(uri: string, position: PositionLike): {
    textDocument: { uri: string };
    position: { line: number; character: number };
    context: { includeDeclaration: boolean };
} {
    return {
        textDocument: { uri },
        position: { line: position.line, character: position.character },
        context: { includeDeclaration: false }
    };
}

export function presentReferences(
    provided: readonly LocationLike[] | undefined,
    fetched: readonly LocationLike[] | undefined,
    metadata: ReferenceMetadata | undefined): ReferencePresentation {
    const source = fetched !== undefined ? fetched : provided;
    const locations = dedupeLocations(source);
    const total = fetched !== undefined || !metadata || typeof metadata.total !== 'number'
        ? locations.length
        : metadata.total;
    return {
        locations,
        total,
        truncated: fetched === undefined && metadata?.truncated === true,
        indexIncomplete: metadata?.indexIncomplete === true
    };
}

/** 索引未完成或仍被截断时给出可恢复提示；索引未完成提供继续索引入口。 */
export function describeReferenceStatus(presentation: ReferencePresentation): string | undefined {
    if (presentation.indexIncomplete) {
        return `已找到 ${presentation.total} 处引用，仍有文件未检查。`;
    }
    if (presentation.truncated) {
        return `仅显示前 ${presentation.locations.length} 处引用，共 ${presentation.total} 处。`;
    }
    return undefined;
}

export interface ProjectSettingsSnapshot {
    mode?: string;
    parameterHints?: boolean;
    inferredTypes?: boolean;
    codeLensReferences?: boolean;
    rules?: Record<string, string>;
    diagnosticsLevel?: string;
}

export interface ProjectConfigurationEntry {
    rootUri: string;
    mode?: string;
    parameterHints: boolean;
    inferredTypes: boolean;
    codeLensReferences: boolean;
    rules: Record<string, string>;
    diagnosticsLevel: string;
}

export interface ProjectConfigurationPayload {
    projects: ProjectConfigurationEntry[];
}

const MODE_ALIASES: Record<string, string | undefined> = {
    '': undefined,
    auto: undefined,
    interpreter: 'interpreter',
    il: 'il',
    vm: 'vm'
};

export function normalizeProjectMode(mode: string | undefined): string | undefined {
    const key = (mode ?? '').trim().toLowerCase();
    return MODE_ALIASES[key];
}

/** 只发送项目级配置，绝不携带环境变量或路径/工具配置。 */
export function buildProjectConfiguration(
    roots: ReadonlyArray<{ rootUri: string; settings: ProjectSettingsSnapshot }>): ProjectConfigurationPayload {
    return {
        projects: roots.map(entry => ({
            rootUri: entry.rootUri,
            mode: normalizeProjectMode(entry.settings.mode),
            parameterHints: entry.settings.parameterHints !== false,
            inferredTypes: entry.settings.inferredTypes === true,
            codeLensReferences: entry.settings.codeLensReferences !== false,
            rules: { ...(entry.settings.rules ?? {}) },
            diagnosticsLevel: entry.settings.diagnosticsLevel ?? 'warning'
        }))
    };
}

export class InspectionRunGate {
    private generation = 0;

    begin(): number {
        this.generation += 1;
        return this.generation;
    }

    isCurrent(generation: number): boolean {
        return generation === this.generation;
    }

    invalidate(): void {
        this.generation += 1;
    }
}

export interface InspectionDiagnosticDto {
    range: RangeLike;
    severity: number;
    code?: string;
    source?: string;
    message: string;
}

export interface InspectionFileIssuesDto {
    uri: string;
    fromOpenBuffer: boolean;
    diagnostics: InspectionDiagnosticDto[];
}

export interface InspectionResultDto {
    rootUri: string;
    runId?: string;
    snapshotId: string;
    configRevision: number;
    mode?: string;
    fileBudget: number;
    scanned: number;
    analyzed: number;
    skipped: number;
    failed: number;
    pending: number;
    total: number;
    isPartial: boolean;
    isCancelled: boolean;
    issues: InspectionFileIssuesDto[];
    skippedFiles: Array<{ uri: string; reason: string }>;
    failedFiles: Array<{ uri: string; reason: string }>;
}

export interface ConvertedDiagnostic {
    uri: string;
    fromOpenBuffer: boolean;
    severity: number;
    code?: string;
    source?: string;
    message: string;
    range: RangeLike;
}

export function convertInspectionDiagnostics(result: InspectionResultDto): ConvertedDiagnostic[] {
    const converted: ConvertedDiagnostic[] = [];
    for (const file of result.issues ?? []) {
        for (const diagnostic of file.diagnostics ?? []) {
            converted.push({
                uri: file.uri,
                fromOpenBuffer: file.fromOpenBuffer,
                severity: Math.min(4, Math.max(1, diagnostic.severity || 1)),
                code: diagnostic.code,
                source: diagnostic.source ?? 'Old8Lang Project Inspection',
                message: diagnostic.message,
                range: diagnostic.range
            });
        }
    }
    return converted;
}

/** 每次扫描整根替换，删除/改名/清单变更后不会残留旧诊断。 */
export class ProjectInspectionStore {
    private readonly byRoot = new Map<string, Map<string, ConvertedDiagnostic[]>>();

    replaceRoot(rootUri: string, result: InspectionResultDto): void {
        const files = new Map<string, ConvertedDiagnostic[]>();
        for (const item of convertInspectionDiagnostics(result)) {
            const list = files.get(item.uri) ?? [];
            list.push(item);
            files.set(item.uri, list);
        }
        this.byRoot.set(rootUri, files);
    }

    removeFile(uri: string): void {
        for (const files of this.byRoot.values()) {
            files.delete(uri);
        }
    }

    clearRoot(rootUri: string): void {
        this.byRoot.delete(rootUri);
    }

    entries(): Array<[string, ConvertedDiagnostic[]]> {
        const result: Array<[string, ConvertedDiagnostic[]]> = [];
        for (const files of this.byRoot.values()) {
            for (const [uri, diagnostics] of files) {
                result.push([uri, diagnostics]);
            }
        }
        return result;
    }
}

export interface ChangeSignatureImpactItemDto {
    uri: string;
    range?: RangeLike;
    kind?: string;
    reason?: string;
    snippet?: string;
    name?: string;
    callTarget?: string;
}

export interface ChangeSignatureTargetDto {
    uri: string;
    name: string;
    kind?: string;
    range?: RangeLike;
    parameters?: string[];
    isPublic?: boolean;
    isMethod?: boolean;
    isTopLevel?: boolean;
    isSpeculative?: boolean;
}

export interface ChangeSignatureImpactCountsDto {
    declarations?: number;
    directCalls?: number;
    uncertainCandidates?: number;
    unwritableTargets?: number;
    total?: number;
}

export interface ChangeSignaturePreviewEditDto {
    range: RangeLike;
    newText: string;
}

export interface ChangeSignatureFileDto {
    uri: string;
    documentVersion?: number | null;
    isOpen?: boolean;
    declarations?: ChangeSignatureImpactItemDto[];
    directCalls?: ChangeSignatureImpactItemDto[];
    uncertainCandidates?: ChangeSignatureImpactItemDto[];
    unwritableTargets?: ChangeSignatureImpactItemDto[];
    edits?: ChangeSignaturePreviewEditDto[];
    diff?: string | null;
}

export interface ChangeSignaturePreviewDto {
    parameter?: string | null;
    newName?: string | null;
    isAllowed?: boolean;
    reason?: string | null;
    files?: ChangeSignatureFileDto[];
}

export interface ChangeSignatureImpactResponse {
    target?: ChangeSignatureTargetDto | null;
    declarations?: ChangeSignatureImpactItemDto[];
    directCalls?: ChangeSignatureImpactItemDto[];
    uncertainCandidates?: ChangeSignatureImpactItemDto[];
    unwritableTargets?: ChangeSignatureImpactItemDto[];
    counts?: ChangeSignatureImpactCountsDto;
    canApply?: boolean;
    blockedReason?: string | null;
    applyDisabledReason?: string | null;
    isIndexComplete?: boolean;
    indexIncompleteReason?: string | null;
    parameter?: string | null;
    preview?: ChangeSignaturePreviewDto | null;
    files?: ChangeSignatureFileDto[];
}

export type SignatureImpactCategory = 'declaration' | 'directCall' | 'uncertain' | 'unwritable';

export interface SignatureImpactEntry {
    category: SignatureImpactCategory;
    categoryLabel: string;
    uri: string;
    rangeLine: number;
    rangeCharacter: number;
    line: number;
    column: number;
    title: string;
    detail: string;
    displayText: string;
}

export interface SignatureImpactCounts {
    declarations: number;
    directCalls: number;
    uncertainCandidates: number;
    unwritableTargets: number;
    total: number;
}

export interface SignatureImpactFileDiff {
    uri: string;
    displayPath: string;
    fileName: string;
    documentVersion?: number;
    isOpen: boolean;
    editCount: number;
    entryCount: number;
    diff?: string;
    edits: ChangeSignaturePreviewEditDto[];
}

export interface SignatureImpactPresentation {
    targetTitle: string;
    parameter: string;
    newName: string;
    counts: SignatureImpactCounts;
    summary: string;
    entries: SignatureImpactEntry[];
    files: SignatureImpactFileDiff[];
    indexIncomplete: boolean;
    indexIncompleteReason?: string;
    applyDisabledReason?: string;
    canApply: boolean;
    editableFiles: SignatureImpactFileDiff[];
}

export interface SignatureImpactApplyPlan {
    ok: boolean;
    reason?: string;
    files: SignatureImpactFileDiff[];
}

export interface SignatureImpactDocumentState {
    uri: string;
    isOpen: boolean;
    version?: number;
}

const CATEGORY_LABELS: Record<SignatureImpactCategory, string> = {
    declaration: '声明',
    directCall: '直接调用',
    uncertain: '无法确认',
    unwritable: '不可写'
};

export function signatureImpactDisplayPath(uri: string): string {
    if (!uri) {
        return '';
    }
    try {
        const parsed = new URL(uri);
        const decoded = decodeURIComponent(parsed.pathname);
        return parsed.protocol === 'file:' && /^\/[A-Za-z]:/.test(decoded) ? decoded.slice(1) : decoded;
    } catch {
        return uri;
    }
}

function signatureImpactFileName(uri: string): string {
    const display = signatureImpactDisplayPath(uri);
    const parts = display.split(/[\\/]/);
    return parts[parts.length - 1] || uri;
}

export function buildChangeSignatureImpactRequest(
    uri: string,
    position: PositionLike,
    parameterName?: string,
    newName?: string
): {
    textDocument: { uri: string };
    position: { line: number; character: number };
    parameterName: string | null;
    newName: string | null;
} {
    return {
        textDocument: { uri },
        position: { line: position.line, character: position.character },
        parameterName: parameterName ?? null,
        newName: newName ?? null
    };
}

function flattenSignatureImpactItems(
    items: readonly ChangeSignatureImpactItemDto[] | undefined,
    category: SignatureImpactCategory,
    entries: SignatureImpactEntry[]
): void {
    for (const item of items ?? []) {
        if (!item || typeof item.uri !== 'string') {
            continue;
        }
        const start = item.range?.start;
        const rangeLine = start?.line ?? 0;
        const rangeCharacter = start?.character ?? 0;
        const line = rangeLine + 1;
        const column = rangeCharacter + 1;
        const title = item.name || item.callTarget || item.snippet || '（未命名）';
        const detail = item.reason || item.snippet || '';
        const location = `${signatureImpactFileName(item.uri)}:${line}:${column}`;
        entries.push({
            category,
            categoryLabel: CATEGORY_LABELS[category],
            uri: item.uri,
            rangeLine,
            rangeCharacter,
            line,
            column,
            title,
            detail,
            displayText: detail ? `${title} · ${detail} · ${location}` : `${title} · ${location}`
        });
    }
}

export function describeSignatureImpactSummary(counts: SignatureImpactCounts): string {
    return `${counts.declarations} 个声明 · ${counts.directCalls} 个确定调用 · ` +
        `${counts.uncertainCandidates} 个无法确认 · ${counts.unwritableTargets} 个不可写`;
}

function signatureImpactApplyDisabledReason(
    response: ChangeSignatureImpactResponse,
    requestedNewName: string | undefined,
    presentationEditableFiles: readonly SignatureImpactFileDiff[]
): string | undefined {
    const explicit = (response.applyDisabledReason ?? '').trim();
    if (explicit) {
        return explicit;
    }
    const blocked = (response.blockedReason ?? '').trim();
    if (blocked) {
        return blocked;
    }
    if (response.canApply !== true) {
        return '当前签名变更无法应用。';
    }
    const newName = (requestedNewName ?? response.preview?.newName ?? '').trim();
    if (!response.preview || !newName) {
        return '输入新参数名并预览后才能应用。';
    }
    const previewName = (response.preview.newName ?? '').trim();
    if (previewName && newName !== previewName) {
        return '参数名已修改，请先点击“重新计算预览”。';
    }
    if (response.preview.isAllowed === false) {
        return (response.preview.reason ?? '').trim() || '受限参数改名预览不可应用。';
    }
    if (presentationEditableFiles.length === 0) {
        return '预览没有产生可应用的修改。';
    }
    return undefined;
}

export function presentSignatureImpact(
    response: ChangeSignatureImpactResponse,
    requestedNewName?: string
): SignatureImpactPresentation {
    const declarations = response.declarations ?? [];
    const directCalls = response.directCalls ?? [];
    const uncertain = response.uncertainCandidates ?? [];
    const unwritable = response.unwritableTargets ?? [];
    const dtoCounts = response.counts;
    const counts: SignatureImpactCounts = {
        declarations: dtoCounts?.declarations ?? declarations.length,
        directCalls: dtoCounts?.directCalls ?? directCalls.length,
        uncertainCandidates: dtoCounts?.uncertainCandidates ?? uncertain.length,
        unwritableTargets: dtoCounts?.unwritableTargets ?? unwritable.length,
        total: 0
    };
    counts.total = counts.declarations + counts.directCalls + counts.uncertainCandidates + counts.unwritableTargets;

    const entries: SignatureImpactEntry[] = [];
    flattenSignatureImpactItems(declarations, 'declaration', entries);
    flattenSignatureImpactItems(directCalls, 'directCall', entries);
    flattenSignatureImpactItems(uncertain, 'uncertain', entries);
    flattenSignatureImpactItems(unwritable, 'unwritable', entries);

    const previewFiles = response.preview?.files ?? [];
    const topFiles = response.files ?? [];
    const orderedUris: string[] = [];
    const addUri = (uri: string | undefined): void => {
        if (uri && !orderedUris.includes(uri)) {
            orderedUris.push(uri);
        }
    };
    entries.forEach(entry => addUri(entry.uri));
    previewFiles.forEach(file => addUri(file.uri));
    topFiles.forEach(file => addUri(file.uri));

    const files: SignatureImpactFileDiff[] = [];
    for (const uri of orderedUris) {
        const previewFile = previewFiles.find(file => file.uri === uri);
        const topFile = topFiles.find(file => file.uri === uri);
        const source = previewFile ?? topFile;
        const rawEdits = (previewFile?.edits?.length ? previewFile.edits : topFile?.edits) ?? [];
        const edits = rawEdits.filter(edit => edit && edit.range);
        const diff = (previewFile?.diff ?? topFile?.diff ?? '').trim();
        const documentVersion = source?.documentVersion;
        files.push({
            uri,
            displayPath: signatureImpactDisplayPath(uri),
            fileName: signatureImpactFileName(uri),
            documentVersion: typeof documentVersion === 'number' ? documentVersion : undefined,
            isOpen: source?.isOpen === true,
            editCount: edits.length,
            entryCount: entries.filter(entry => entry.uri === uri).length,
            diff: diff || undefined,
            edits
        });
    }

    const editableFiles = files.filter(file => file.editCount > 0);
    const newName = ((response.preview?.newName ?? requestedNewName) ?? '').trim();
    const parameter = (response.preview?.parameter ?? response.parameter ?? '').trim();
    const targetTitle = response.target
        ? (response.target.kind ? `${response.target.name}（${response.target.kind}）` : response.target.name)
        : '签名影响';
    const applyReason = signatureImpactApplyDisabledReason(response, newName || undefined, editableFiles);
    return {
        targetTitle,
        parameter,
        newName,
        counts,
        summary: describeSignatureImpactSummary(counts),
        entries,
        files,
        indexIncomplete: response.isIndexComplete === false,
        indexIncompleteReason: (response.indexIncompleteReason ?? '').trim() || undefined,
        applyDisabledReason: applyReason,
        canApply: applyReason === undefined,
        editableFiles
    };
}

export function buildSignatureImpactApplyPlan(
    response: ChangeSignatureImpactResponse,
    requestedNewName: string | undefined,
    currentDocuments: readonly SignatureImpactDocumentState[]
): SignatureImpactApplyPlan {
    const presentation = presentSignatureImpact(response, requestedNewName);
    if (presentation.applyDisabledReason) {
        return { ok: false, reason: presentation.applyDisabledReason, files: [] };
    }
    const inputName = (requestedNewName ?? '').trim();
    const previewName = (response.preview?.newName ?? '').trim();
    if (inputName && previewName && inputName !== previewName) {
        return {
            ok: false,
            reason: '参数名已修改，请先点击“重新计算预览”。',
            files: []
        };
    }
    for (const file of presentation.editableFiles) {
        const current = currentDocuments.find(document => document.uri === file.uri);
        if (!file.isOpen) {
            return {
                ok: false,
                reason: `目标文件 ${file.fileName} 未打开，无法验证版本，已中止整组修改，未写入任何文件。`,
                files: []
            };
        }
        if (!current?.isOpen) {
            return {
                ok: false,
                reason: `目标文件 ${file.fileName} 已关闭，已中止整组修改，未写入任何文件。`,
                files: []
            };
        }
        if (file.documentVersion !== undefined && current.version !== file.documentVersion) {
            return {
                ok: false,
                reason: `版本冲突：${file.fileName} 期望版本 ${file.documentVersion}，当前版本 ${current.version}，` +
                    '已中止整组修改，未写入任何文件。',
                files: []
            };
        }
    }
    return { ok: true, files: presentation.editableFiles };
}

function escapeHtml(text: string): string {
    return text
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

export interface SignatureImpactRenderOptions {
    staleReason?: string;
}

export function renderSignatureImpactHtml(
    response: ChangeSignatureImpactResponse,
    requestedNewName: string | undefined,
    nonce: string,
    options?: SignatureImpactRenderOptions
): string {
    const presentation = presentSignatureImpact(response, requestedNewName);
    const applyReason = (options?.staleReason ?? '').trim() || presentation.applyDisabledReason;
    const newName = requestedNewName ?? presentation.newName ?? '';
    const categoryOrder: SignatureImpactCategory[] = ['declaration', 'directCall', 'uncertain', 'unwritable'];

    const categoryHtml = categoryOrder.map(category => {
        const items = presentation.entries.filter(entry => entry.category === category);
        const label = CATEGORY_LABELS[category];
        if (items.length === 0) {
            return `<section class="group"><h3>${escapeHtml(label)}（0）</h3>` +
                '<p class="muted">无</p></section>';
        }
        const buttons = items.map(entry =>
            `<button class="entry" data-action="navigate" data-uri="${escapeHtml(entry.uri)}" ` +
            `data-line="${entry.rangeLine}" data-character="${entry.rangeCharacter}">` +
            `${escapeHtml(entry.displayText)}</button>`).join('');
        return `<section class="group"><h3>${escapeHtml(label)}（${items.length}）</h3>${buttons}</section>`;
    }).join('');

    const diffHtml = presentation.files.length === 0
        ? '<p class="muted">没有可预览的目标文件。</p>'
        : presentation.files.map(file => {
            const header = `<div class="file-header">${escapeHtml(file.displayPath || file.uri)}` +
                `（${file.entryCount} 处影响 · ${file.editCount} 处拟修改` +
                `${file.documentVersion !== undefined ? ` · 文档版本 ${file.documentVersion}` : ''}）</div>`;
            if (file.diff) {
                return `<section class="file">${header}<pre>${escapeHtml(file.diff)}</pre></section>`;
            }
            if (file.editCount > 0) {
                return `<section class="file">${header}<div class="muted">（服务未返回文本差异，仅包含拟修改位置）</div></section>`;
            }
            return `<section class="file">${header}<div class="muted">（无文本差异）</div></section>`;
        }).join('');

    const staleHtml = options?.staleReason
        ? `<div class="banner error">${escapeHtml(options.staleReason)}</div>`
        : '';
    const indexHtml = presentation.indexIncomplete
        ? `<div class="banner warn">工作区索引不完整：${escapeHtml(presentation.indexIncompleteReason ?? '调用点可能未穷举')}</div>`
        : '';
    const reasonHtml = applyReason
        ? `<div id="apply-reason" class="reason">应用不可用：${escapeHtml(applyReason)}</div>`
        : '<div id="apply-reason" class="reason" hidden></div>';
    const subtitle = presentation.parameter ? `参数：${escapeHtml(presentation.parameter)}` : '未识别参数';
    const previewName = presentation.newName ? ` → ${escapeHtml(presentation.newName)}` : '';

    return `<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="UTF-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'nonce-${escapeHtml(nonce)}';">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<title>签名影响与参数改名预览</title>
<style>
body { font-family: var(--vscode-font-family); color: var(--vscode-foreground); padding: 12px; line-height: 1.45; }
h2 { margin: 0 0 4px; font-size: 16px; }
h3 { margin: 12px 0 6px; font-size: 13px; }
.muted { color: var(--vscode-descriptionForeground); }
.summary { font-weight: 600; margin: 8px 0; }
.layout { display: grid; grid-template-columns: minmax(240px, 1fr) minmax(320px, 1.6fr); gap: 12px; margin-top: 10px; }
.panel { border: 1px solid var(--vscode-panel-border); border-radius: 4px; padding: 8px; max-height: 62vh; overflow: auto; }
.entry { display: block; width: 100%; text-align: left; margin: 3px 0; padding: 5px 7px; border: 1px solid var(--vscode-panel-border); border-radius: 3px; background: transparent; color: inherit; cursor: pointer; }
.entry:hover { background: var(--vscode-list-hoverBackground); }
.file { border: 1px solid var(--vscode-panel-border); border-radius: 4px; padding: 8px; margin-bottom: 8px; }
.file-header { font-weight: 600; margin-bottom: 4px; }
pre { margin: 0; font-family: var(--vscode-editor-font-family); font-size: 12px; white-space: pre; overflow-x: auto; }
.banner { padding: 6px 8px; border-radius: 4px; margin: 6px 0; }
.banner.warn { background: var(--vscode-inputValidation-warningBackground); }
.banner.error, .reason { color: var(--vscode-errorForeground); }
.reason { margin-top: 6px; }
.toolbar { display: flex; gap: 8px; align-items: center; margin-top: 10px; flex-wrap: wrap; }
input { padding: 4px 6px; background: var(--vscode-input-background); color: var(--vscode-input-foreground); border: 1px solid var(--vscode-input-border); }
button.action { padding: 4px 10px; }
</style>
</head>
<body>
<h2>${escapeHtml(presentation.targetTitle)}</h2>
<div class="muted">${subtitle}${previewName}</div>
<div class="summary">${escapeHtml(presentation.summary)}</div>
${staleHtml}
${indexHtml}
<div class="layout">
<div class="panel">${categoryHtml}</div>
<div class="panel">${diffHtml}</div>
</div>
<div class="toolbar">
<label for="new-name">新参数名</label>
<input id="new-name" value="${escapeHtml(newName)}" placeholder="输入新参数名后重新计算预览">
<button id="recompute" class="action">重新计算预览</button>
<button id="apply" class="action"${applyReason ? ' disabled' : ''}>应用参数改名</button>
</div>
${reasonHtml}
<script nonce="${escapeHtml(nonce)}">
const vscode = acquireVsCodeApi();
document.querySelectorAll('[data-action="navigate"]').forEach(button => {
    button.addEventListener('click', () => {
        vscode.postMessage({
            type: 'navigate',
            uri: button.dataset.uri,
            line: Number(button.dataset.line),
            character: Number(button.dataset.character)
        });
    });
});
const input = document.getElementById('new-name');
document.getElementById('recompute').addEventListener('click', () => {
    vscode.postMessage({ type: 'recompute', newName: input.value });
});
document.getElementById('apply').addEventListener('click', () => {
    vscode.postMessage({ type: 'apply', newName: input.value });
});
</script>
</body>
</html>`;
}
