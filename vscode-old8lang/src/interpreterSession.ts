import * as cp from 'child_process';
import { buildSessionExecuteRequest, parseSessionEventLine, SessionEvent } from './sessionProtocol';

export interface SessionInvocation {
    command: string;
    args: string[];
    cwd: string;
    env?: Record<string, string>;
}

export interface SessionSink {
    onOutput(event: SessionEvent): void;
    onStderr(text: string): void;
    onInput(prompt?: string): Promise<string | undefined>;
    onExit(reason: string, expected: boolean): void;
}

interface PendingRequest {
    resolve: (event: SessionEvent) => void;
    reject: (error: Error) => void;
}

/** 复用单个 CLI 解释会话子进程，按协议逐条发送片段并等待结果。 */
export class InterpreterSessionClient {
    private process: cp.ChildProcessWithoutNullStreams | undefined;
    private readonly pending = new Map<string, PendingRequest>();
    private nextId = 1;
    private stdoutBuffer = '';
    private expectedExit = false;
    private closed = false;
    private activeExecutions = 0;

    constructor(
        private readonly invocation: SessionInvocation,
        private readonly sink: SessionSink) {
    }

    public get isRunning(): boolean {
        return this.process !== undefined && !this.closed;
    }

    public get hasActiveExecution(): boolean {
        return this.activeExecutions > 0;
    }

    private ensureStarted(): void {
        if (this.process && !this.closed) {
            return;
        }

        const child = cp.spawn(this.invocation.command, this.invocation.args, {
            cwd: this.invocation.cwd,
            shell: process.platform === 'win32',
            env: {
                ...process.env,
                ...(this.invocation.env ?? {})
            },
            stdio: ['pipe', 'pipe', 'pipe']
        });
        this.process = child as cp.ChildProcessWithoutNullStreams;
        this.closed = false;
        this.expectedExit = false;
        this.stdoutBuffer = '';

        child.stdout.setEncoding('utf8');
        child.stdout.on('data', (chunk: string) => this.handleStdout(chunk));
        child.stderr.setEncoding('utf8');
        child.stderr.on('data', (chunk: string) => this.sink.onStderr(chunk));
        child.on('error', error => this.handleExit(`会话进程启动失败：${error.message}`, false));
        child.on('close', (code, signal) => {
            this.handleExit(`会话进程已退出（code=${code ?? 'null'}, signal=${signal ?? 'null'}）`, this.expectedExit);
        });
    }

    private handleStdout(chunk: string): void {
        this.stdoutBuffer += chunk;
        let newline = this.stdoutBuffer.indexOf('\n');
        while (newline >= 0) {
            const line = this.stdoutBuffer.slice(0, newline);
            this.stdoutBuffer = this.stdoutBuffer.slice(newline + 1);
            newline = this.stdoutBuffer.indexOf('\n');
            const event = parseSessionEventLine(line);
            if (!event) continue;
            this.handleEvent(event);
        }
    }

    private handleEvent(event: SessionEvent): void {
        if (event.kind === 'result' && event.id) {
            const pending = this.pending.get(event.id);
            if (pending) {
                this.pending.delete(event.id);
                pending.resolve(event);
            }
            return;
        }

        if (event.kind === 'input') {
            void this.sink.onInput(event.prompt).then(data => {
                this.write({ id: event.id ?? '', type: 'stdin', data: data ?? '' });
            });
            return;
        }

        this.sink.onOutput(event);
    }

    private handleExit(reason: string, expected: boolean): void {
        if (this.closed) return;
        this.closed = true;
        this.process = undefined;
        const pending = [...this.pending.values()];
        this.pending.clear();
        for (const request of pending) {
            request.reject(new Error(reason));
        }
        this.sink.onExit(reason, expected);
    }

    private write(request: unknown): void {
        if (!this.process || this.closed) {
            throw new Error('解释会话进程未运行。');
        }
        this.process.stdin.write(`${JSON.stringify(request)}\n`);
    }

    private request(request: Record<string, unknown>): Promise<SessionEvent> {
        this.ensureStarted();
        const id = String(request.id);
        return new Promise<SessionEvent>((resolve, reject) => {
            this.pending.set(id, { resolve, reject });
            try {
                this.write(request);
            } catch (error) {
                this.pending.delete(id);
                reject(error instanceof Error ? error : new Error(String(error)));
            }
        });
    }

    public async execute(code: string, source: string | undefined, lineOffset: number): Promise<SessionEvent> {
        const id = `exec-${this.nextId++}`;
        this.activeExecutions++;
        try {
            return await this.request(buildSessionExecuteRequest(id, code, source, lineOffset));
        } finally {
            this.activeExecutions = Math.max(0, this.activeExecutions - 1);
        }
    }

    public cancel(): Promise<SessionEvent> {
        const id = `cancel-${this.nextId++}`;
        return this.request({ id, type: 'cancel' });
    }

    public reset(): Promise<SessionEvent> {
        const id = `reset-${this.nextId++}`;
        return this.request({ id, type: 'reset' });
    }

    public dispose(reason = '解释会话已停止'): void {
        const proc = this.process;
        this.expectedExit = true;
        this.closed = true;
        this.process = undefined;
        const pending = [...this.pending.values()];
        this.pending.clear();
        for (const request of pending) {
            request.reject(new Error(reason));
        }
        if (proc) {
            try {
                proc.stdin.write(`${JSON.stringify({ id: `exit-${this.nextId++}`, type: 'exit' })}\n`);
            } catch {
                // 忽略关闭前写入失败
            }
            try {
                proc.kill();
            } catch {
                // 忽略已退出
            }
        }
    }
}
