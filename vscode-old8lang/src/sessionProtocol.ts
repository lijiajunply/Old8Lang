/**
 * 解释会话进程协议（协议版本 1）的纯逻辑与顶层语句提取，便于无 VS Code 宿主的单测。
 */
export interface SessionEvent {
    protocolVersion: number;
    kind: string;
    id?: string;
    stream?: string;
    text?: string;
    status?: string;
    error?: string;
    line?: number;
    column?: number;
    source?: string;
    prompt?: string;
    resetCount?: number;
}

export interface StatementExtraction {
    code: string;
    startLine: number;
    endLine: number;
    complete: boolean;
    reason?: string;
}

interface StatementChunk {
    start: number;
    end: number;
    complete: boolean;
}

interface ScanState {
    brace: number;
    paren: number;
    bracket: number;
    inString?: string;
    escape: boolean;
    inLineComment: boolean;
    inBlockComment: boolean;
}

function createState(): ScanState {
    return { brace: 0, paren: 0, bracket: 0, escape: false, inLineComment: false, inBlockComment: false };
}

function scanStatements(text: string): StatementChunk[] {
    const chunks: StatementChunk[] = [];
    const state = createState();
    let start = -1;

    const atTopLevel = (): boolean =>
        state.brace === 0 && state.paren === 0 && state.bracket === 0 && !state.inString && !state.inBlockComment;

    const finish = (end: number): void => {
        if (start < 0) return;
        chunks.push({ start, end, complete: state.brace === 0 && state.paren === 0 && state.bracket === 0 && !state.inString && !state.inBlockComment });
        start = -1;
    };

    for (let i = 0; i < text.length; i++) {
        const ch = text[i];
        const next = text[i + 1];

        if (state.inLineComment) {
            if (ch === '\n') {
                state.inLineComment = false;
                if (atTopLevel()) finish(i);
            }
            continue;
        }

        if (state.inBlockComment) {
            if (ch === '*' && next === '/') {
                state.inBlockComment = false;
                i++;
            }
            continue;
        }

        if (state.inString) {
            if (state.escape) {
                state.escape = false;
            } else if (ch === '\\') {
                state.escape = true;
            } else if (ch === state.inString) {
                state.inString = undefined;
            }
            continue;
        }

        if (ch === '/' && next === '/') {
            state.inLineComment = true;
            i++;
            continue;
        }
        if (ch === '/' && next === '*') {
            state.inBlockComment = true;
            i++;
            continue;
        }
        if (ch === '"' || ch === "'") {
            if (start < 0) start = i;
            state.inString = ch;
            continue;
        }
        if (ch === '{') state.brace++;
        else if (ch === '}') state.brace = Math.max(0, state.brace - 1);
        else if (ch === '(') state.paren++;
        else if (ch === ')') state.paren = Math.max(0, state.paren - 1);
        else if (ch === '[') state.bracket++;
        else if (ch === ']') state.bracket = Math.max(0, state.bracket - 1);

        if (start < 0 && !/\s/.test(ch)) {
            start = i;
        }

        if (ch === '\n' && atTopLevel()) {
            finish(i);
        }
    }

    if (start >= 0) {
        finish(text.length);
    }
    return chunks;
}

function lineOfOffset(text: string, offset: number): number {
    let line = 0;
    for (let i = 0; i < offset && i < text.length; i++) {
        if (text[i] === '\n') line++;
    }
    return line;
}

/** 光标处完整顶层语句；返回 null 表示光标处没有语句。 */
export function extractStatementAtOffset(text: string, offset: number): StatementExtraction | null {
    const chunks = scanStatements(text);
    const chunk = chunks.find(candidate => offset >= candidate.start && offset <= candidate.end + (text[candidate.end] === '\n' || text[candidate.end] === undefined ? 0 : 0));
    if (!chunk) return null;

    const code = text.slice(chunk.start, chunk.end);
    const startLine = lineOfOffset(text, chunk.start);
    const endLine = startLine + (code.match(/\n/g)?.length ?? 0);
    return {
        code,
        startLine,
        endLine,
        complete: chunk.complete,
        reason: chunk.complete ? undefined : '语句花括号/括号未闭合或字符串/注释未结束'
    };
}

/** 用户显式选择优先：直接发送选区内容，并校验括号/字符串完整性。 */
export function extractSelectionStatement(selectedText: string, startLine: number): StatementExtraction {
    const state = createState();
    for (let i = 0; i < selectedText.length; i++) {
        const ch = selectedText[i];
        const next = selectedText[i + 1];
        if (state.inLineComment) {
            if (ch === '\n') state.inLineComment = false;
            continue;
        }
        if (state.inBlockComment) {
            if (ch === '*' && next === '/') {
                state.inBlockComment = false;
                i++;
            }
            continue;
        }
        if (state.inString) {
            if (state.escape) state.escape = false;
            else if (ch === '\\') state.escape = true;
            else if (ch === state.inString) state.inString = undefined;
            continue;
        }
        if (ch === '/' && next === '/') {
            state.inLineComment = true;
            i++;
            continue;
        }
        if (ch === '/' && next === '*') {
            state.inBlockComment = true;
            i++;
            continue;
        }
        if (ch === '"' || ch === "'") {
            state.inString = ch;
            continue;
        }
        if (ch === '{') state.brace++;
        else if (ch === '}') state.brace = Math.max(0, state.brace - 1);
        else if (ch === '(') state.paren++;
        else if (ch === ')') state.paren = Math.max(0, state.paren - 1);
        else if (ch === '[') state.bracket++;
        else if (ch === ']') state.bracket = Math.max(0, state.bracket - 1);
    }

    const complete = state.brace === 0 && state.paren === 0 && state.bracket === 0 && !state.inString && !state.inBlockComment;
    return {
        code: selectedText,
        startLine,
        endLine: startLine + (selectedText.match(/\n/g)?.length ?? 0),
        complete,
        reason: complete ? undefined : '选区中的括号或字符串未闭合'
    };
}

export function buildSessionExecuteRequest(
    id: string,
    code: string,
    source: string | undefined,
    lineOffset: number): Record<string, unknown> {
    return {
        id,
        type: 'execute',
        code,
        source: source ?? '',
        lineOffset
    };
}

export function parseSessionEventLine(line: string): SessionEvent | undefined {
    const trimmed = line.trim();
    if (!trimmed) return undefined;
    try {
        const parsed = JSON.parse(trimmed) as SessionEvent;
        if (!parsed || typeof parsed.protocolVersion !== 'number' || typeof parsed.kind !== 'string') {
            return undefined;
        }
        return parsed;
    } catch {
        return undefined;
    }
}
