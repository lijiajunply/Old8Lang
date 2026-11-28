import * as vscode from 'vscode';
import { renderProfilerHtml } from './profilerPanelHtml';
import { ProfileReport } from './profilerReport';

/**
 * 以 Webview 展示 --perf-output 生成的 JSON 报告，并支持点击热点函数跳转源码。
 */
export class ProfilerPanel {
    private static current: ProfilerPanel | undefined;

    private readonly panel: vscode.WebviewPanel;
    private sourceFile: string;
    private functionLines: Record<string, number | undefined>;
    private readonly disposables: vscode.Disposable[] = [];

    public static show(
        report: ProfileReport,
        sourceFile: string,
        functionLines: Record<string, number | undefined>
    ): void {
        const column = vscode.ViewColumn.Beside;

        if (ProfilerPanel.current) {
            ProfilerPanel.current.sourceFile = sourceFile;
            ProfilerPanel.current.functionLines = functionLines;
            ProfilerPanel.current.panel.reveal(column);
            ProfilerPanel.current.update(report);
            return;
        }

        const panel = vscode.window.createWebviewPanel(
            'old8lang.profiler',
            'Old8Lang 性能与内存分析',
            column,
            {
                enableScripts: true,
                retainContextWhenHidden: true
            });

        ProfilerPanel.current = new ProfilerPanel(panel, sourceFile, functionLines, report);
    }

    private constructor(
        panel: vscode.WebviewPanel,
        sourceFile: string,
        functionLines: Record<string, number | undefined>,
        report: ProfileReport
    ) {
        this.panel = panel;
        this.sourceFile = sourceFile;
        this.functionLines = functionLines;

        this.panel.webview.onDidReceiveMessage(
            message => this.handleMessage(message),
            undefined,
            this.disposables);

        this.panel.onDidDispose(
            () => {
                for (const disposable of this.disposables) {
                    disposable.dispose();
                }

                if (ProfilerPanel.current === this) {
                    ProfilerPanel.current = undefined;
                }
            },
            undefined,
            this.disposables);

        this.update(report);
    }

    private update(report: ProfileReport): void {
        this.panel.title = `Old8Lang 性能分析：${report.executionTimeMs} ms`;
        this.panel.webview.html = renderProfilerHtml(report, {
            fileName: this.sourceFile,
            nonce: createNonce(),
            functionLines: this.functionLines
        });
    }

    private async handleMessage(message: unknown): Promise<void> {
        if (!message || typeof message !== 'object') {
            return;
        }

        const payload = message as { type?: string; line?: number; message?: string };

        if (payload.type === 'notice' && payload.message) {
            void vscode.window.showInformationMessage(payload.message);
            return;
        }

        if (payload.type !== 'reveal' || typeof payload.line !== 'number' || payload.line < 1) {
            return;
        }

        try {
            const document = await vscode.workspace.openTextDocument(this.sourceFile);
            const line = Math.min(payload.line, document.lineCount) - 1;
            await vscode.window.showTextDocument(document, {
                selection: new vscode.Range(line, 0, line, 0),
                preview: false
            });
        } catch (error) {
            void vscode.window.showWarningMessage(
                `无法打开源码文件 ${this.sourceFile}：${error instanceof Error ? error.message : String(error)}`);
        }
    }
}

function createNonce(): string {
    const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789';
    let text = '';
    for (let i = 0; i < 32; i++) {
        text += alphabet[Math.floor(Math.random() * alphabet.length)];
    }

    return text;
}
