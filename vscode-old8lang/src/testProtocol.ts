/**
 * 测试发现/运行协议的纯逻辑（可在无 VS Code 宿主的环境中单测）。
 */
export interface DiscoveredTestCase {
    id: string;
    suite: string;
    name: string;
    line: number;
    column: number;
    endLine: number;
    endColumn: number;
    suiteLine: number;
    suiteColumn: number;
}

export interface TestDiscoveryResponse {
    file: string;
    projectRoot?: string;
    cases: DiscoveredTestCase[];
}

export interface TestRunEvent {
    protocolVersion: number;
    runId: string;
    kind: string;
    file?: string;
    suite?: string;
    case?: string;
    caseId?: string;
    line?: number;
    column?: number;
    status?: string;
    durationMs?: number;
    error?: string;
    runtimeDiscovered?: boolean;
    total?: number;
    passed?: number;
    failed?: number;
    /** 参数化声明（TestRunner.Each）的用例 ID；仅单组数据的事件有值 */
    parentCaseId?: string;
}

export interface TestRunSummary {
    status: string;
    complete: boolean;
    total: number;
    passed: number;
    failed: number;
    error?: string;
}

/** 从 o8package.json 的脚本命令中取出要运行的测试入口文件（相对项目根）。 */
export function extractTestScriptPath(scriptCommand: string): string | undefined {
    if (!scriptCommand || typeof scriptCommand !== 'string') {
        return undefined;
    }

    const tokens = scriptCommand.trim().split(/\s+/);
    for (const token of tokens) {
        const cleaned = token.replace(/^["']|["']$/g, '');
        if (/\.(old8|ol)$/i.test(cleaned) && !cleaned.includes('$')) {
            return cleaned;
        }
    }

    return undefined;
}

/** 构造 CLI 参数：项目 test 脚本 + 独立事件文件 + 运行 ID + 精确用例筛选。 */
export function buildTestRunArgs(
    scriptName: string,
    filters: readonly string[],
    eventsPath: string,
    runId: string): string[] {
    const args = [
        'run',
        scriptName,
        '--test-events',
        eventsPath,
        '--test-run-id',
        runId
    ];
    for (const filter of filters) {
        args.push('--test-filter', filter);
    }
    return args;
}

/** 解析 JSONL 事件，忽略空行与损坏行（由调用方根据 finish 判断完整性）。 */
export function parseTestEvents(text: string): TestRunEvent[] {
    const events: TestRunEvent[] = [];
    for (const line of text.split(/\r?\n/)) {
        const trimmed = line.trim();
        if (!trimmed) continue;
        try {
            const parsed = JSON.parse(trimmed) as TestRunEvent;
            if (parsed && typeof parsed.protocolVersion === 'number' && typeof parsed.kind === 'string') {
                events.push(parsed);
            }
        } catch {
            // 忽略损坏行
        }
    }
    return events;
}

export function summarizeTestRun(events: readonly TestRunEvent[]): TestRunSummary {
    const finish = [...events].reverse().find(event => event.kind === 'finish');
    if (!finish) {
        return {
            status: 'incomplete',
            complete: false,
            total: events.filter(event => event.kind === 'case').length,
            passed: events.filter(event => event.kind === 'case' && event.status === 'passed').length,
            failed: events.filter(event => event.kind === 'case' && event.status === 'failed').length,
            error: '测试运行未输出完成事件（可能被中断或异常退出）'
        };
    }

    return {
        status: finish.status ?? 'incomplete',
        complete: true,
        total: finish.total ?? 0,
        passed: finish.passed ?? 0,
        failed: finish.failed ?? 0,
        error: finish.error
    };
}

// eslint-disable-next-line no-control-regex
const ANSI_PATTERN = /\u001b\[[0-9;]*[A-Za-z]/g;

export function stripAnsi(text: string | undefined): string {
    return (text ?? '').replace(ANSI_PATTERN, '');
}

export function isCaseResultEvent(event: TestRunEvent): boolean {
    return event.kind === 'case' && (event.status === 'passed' || event.status === 'failed');
}

export interface FailureLocationInput {
    uri: string;
    startLine: number;
    startCharacter: number;
    endLine: number;
    endCharacter: number;
}

export interface FailureLocation {
    uri: string;
    startLine: number;
    startCharacter: number;
    endLine: number;
    endCharacter: number;
    fromDefinition: boolean;
    label: string;
}

/**
 * case 事件的行号来自 Runtime（1-based），发现协议和 VS Code 使用 0-based。
 * 缺少断言位置时退回用例定义，并明确标记来源，避免把定义位置当作断言行。
 */
export function resolveCaseFailureLocation(
    event: TestRunEvent,
    fallback: FailureLocationInput | undefined): FailureLocation | undefined {
    if (typeof event.line === 'number' && event.line > 0) {
        const line = event.line - 1;
        const character = Math.max(0, event.column ?? 0);
        return {
            uri: fallback?.uri ?? '',
            startLine: line,
            startCharacter: character,
            endLine: line,
            endCharacter: character,
            fromDefinition: false,
            label: '断言位置'
        };
    }
    if (!fallback) {
        return undefined;
    }
    return {
        ...fallback,
        fromDefinition: true,
        label: '用例定义'
    };
}

/**
 * 同名用例按 CaseId 精确匹配，避免重复名称命中错误事件。
 * 参数化声明没有自己的事件，合并它的各组数据：任意一组失败即为失败。
 */
export function findCaseResultEvent(events: readonly TestRunEvent[], caseId: string): TestRunEvent | undefined {
    const own = events.find(event => isCaseResultEvent(event) && event.caseId === caseId);
    if (own) {
        return own;
    }

    const data = findDataResultEvents(events, caseId);
    if (data.length === 0) {
        return undefined;
    }
    const failed = data.filter(event => event.status !== 'passed');
    return {
        ...data[0],
        caseId,
        parentCaseId: undefined,
        status: failed.length === 0 ? 'passed' : 'failed',
        durationMs: data.reduce((total, event) => total + (event.durationMs ?? 0), 0),
        error: failed.length === 0 ? undefined : failed.map(event => `${event.case}: ${event.error ?? ''}`).join('\n')
    };
}

/** 参数化声明下各组数据的结果。 */
export function findDataResultEvents(events: readonly TestRunEvent[], declarationId: string): TestRunEvent[] {
    return events.filter(event => isCaseResultEvent(event) && !!event.caseId && event.parentCaseId === declarationId);
}

export interface TestSelection {
    caseId: string;
    parentCaseId?: string;
}

/** 选中文件内全部声明时不加筛选，动态注册的用例才会一起运行；单组数据必须始终筛选。 */
export function selectTestFilters(
    selected: readonly TestSelection[],
    allInFile: readonly TestSelection[],
    explicitSelection: boolean): string[] {
    if (!explicitSelection) {
        return [];
    }

    const ids = new Set(selected.map(item => item.caseId));
    const declarations = allInFile.filter(item => !item.parentCaseId);
    const selectsEverything = declarations.every(item => ids.has(item.caseId));
    return selectsEverything ? [] : [...ids];
}
