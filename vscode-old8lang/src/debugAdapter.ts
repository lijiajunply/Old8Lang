import * as fs from 'fs';
import * as path from 'path';
import * as vscode from 'vscode';
import { LanguageClient } from 'vscode-languageclient/node';

import {
    ProjectContext,
    resolveEnvironmentVariables,
    resolveProjectContext,
    resolveTool,
    ToolResolution
} from './resolution';
import { old8LangSettings } from './vscodeSettings';
import { isWorkspaceActionAllowed, UNTRUSTED_WORKSPACE_MESSAGE } from './workspacePolicy';

export interface Old8LangDebugConfiguration extends vscode.DebugConfiguration {
    type: 'old8lang';
    request: 'launch';
    name: string;
    program: string;
    args?: string[];
    cwd?: string;
    mode?: 'interpreter' | 'vm' | 'il';
    environment?: string;
    stopOnEntry?: boolean;
    noDebug?: boolean;
    pathMappings?: Old8LangPathMapping[];
}

export interface Old8LangPathMapping {
    localRoot: string;
    remoteRoot: string;
}

export interface Old8LangAttachConfiguration extends vscode.DebugConfiguration {
    type: 'old8lang';
    request: 'attach';
    name: string;
    host?: string;
    port: number;
    authToken?: string;
    program?: string;
    cwd?: string;
    pathMappings?: Old8LangPathMapping[];
}

export interface DebugRuntimeInvocation {
    command: string;
    args: string[];
    cwd?: string;
    env?: Record<string, string>;
}

function workspaceRoots(folder?: vscode.WorkspaceFolder): string[] {
    const roots = (vscode.workspace.workspaceFolders ?? []).map(item => item.uri.fsPath);
    if (folder && !roots.includes(folder.uri.fsPath)) {
        roots.unshift(folder.uri.fsPath);
    }
    return roots;
}

function settingsScopeForDebug(
    program: string | undefined,
    folder: vscode.WorkspaceFolder | undefined,
    context?: ProjectContext
): vscode.Uri | undefined {
    if (program && !program.includes('${')) {
        return vscode.Uri.file(program);
    }
    if (folder) {
        return folder.uri;
    }
    if (context) {
        return vscode.Uri.file(context.rootDirectory);
    }
    return vscode.workspace.workspaceFolders?.[0]?.uri;
}

function getConfiguredEnvironment(config: vscode.DebugConfiguration, scope?: vscode.Uri): string | undefined {
    if (Object.prototype.hasOwnProperty.call(config, 'environment')) {
        const value = typeof config.environment === 'string' ? config.environment.trim() : '';
        return value || undefined;
    }
    return old8LangSettings(scope).getSelectedEnvironment();
}

function resolveContextForProgram(program: string | undefined, folder?: vscode.WorkspaceFolder): {
    context?: ProjectContext;
    error?: string;
    requiresTargetSelection: boolean;
} {
    const documentPath = program && !program.includes('${') ? program : undefined;
    const resolution = resolveProjectContext({
        documentPath,
        workspaceRoots: workspaceRoots(folder)
    });
    if (resolution.context) {
        return { context: resolution.context, requiresTargetSelection: false };
    }
    if (resolution.requiresTargetSelection) {
        return { error: resolution.error ?? '当前窗口包含多个工作区，请打开目标文件或指定 program。', requiresTargetSelection: true };
    }
    const root = folder?.uri.fsPath ?? workspaceRoots(folder)[0];
    if (root) {
        const folderResolution = resolveProjectContext({
            workspaceRoots: workspaceRoots(folder),
            selectedWorkspaceRoot: root
        });
        if (folderResolution.context) {
            return { context: folderResolution.context, requiresTargetSelection: false };
        }
    }
    return { error: resolution.error ?? '无法解析项目上下文。', requiresTargetSelection: false };
}

function resolveCliToolForDebug(
    context: ProjectContext | undefined,
    folder: vscode.WorkspaceFolder | undefined,
    cwd: string | undefined,
    program?: string
): { tool?: ToolResolution; error?: string } {
    const scope = settingsScopeForDebug(program, folder, context);
    const settings = old8LangSettings(scope);
    const roots = context
        ? Array.from(new Set([context.rootDirectory, ...workspaceRoots(folder)]))
        : workspaceRoots(folder);
    const bundledDir = path.resolve(__dirname, '..', 'server');
    const tool = resolveTool({
        kind: 'cli',
        explicitPath: settings.get<string>('compiler.path') ?? '',
        explicitProject: settings.getTrimmed('compiler.project', 'apps/Old8Lang.App'),
        explicitProjectConfigured: settings.isExplicitlyConfigured('compiler.project'),
        dotnetPath: settings.getDotnetPath(),
        bundledDir,
        pathEnv: process.env.PATH ?? '',
        searchRoots: roots,
        workingDirectory: cwd,
        repositoryRootOverride: settings.get<string>('repositoryRoot') ?? ''
    });
    if (!tool.isAvailable) {
        return { error: tool.error ?? 'Old8Lang CLI 不可用。' };
    }
    return { tool };
}

async function promptRepairCompilerPath(error: string, scope?: vscode.Uri): Promise<void> {
    const action = await vscode.window.showErrorMessage(error, '选择工具路径', '打开设置');
    if (action === '打开设置') {
        await vscode.commands.executeCommand('workbench.action.openSettings', 'old8lang.compiler.path');
        return;
    }
    if (action !== '选择工具路径') {
        return;
    }
    const picked = await vscode.window.showOpenDialog({
        title: '选择 Old8Lang CLI 工具（Old8Lang.App 或 Old8Lang.App.dll）',
        openLabel: '选择',
        canSelectFiles: true,
        canSelectFolders: false,
        canSelectMany: false
    });
    if (picked && picked.length > 0) {
        await old8LangSettings(scope).update(
            'compiler.path', picked[0].fsPath, vscode.ConfigurationTarget.Global);
    }
}

/**
 * 解析 Old8Lang.App --dap 的启动命令与项目环境，顺序与运行当前文件完全一致：
 * 显式配置 → 随附 server 目录 → PATH 中的 old8lang → 开发仓库；显式配置无效直接报错不静默回退。
 */
export function resolveDapInvocation(
    context: vscode.ExtensionContext,
    workspaceFolder?: vscode.WorkspaceFolder,
    program?: string,
    environmentOverride?: string
): DebugRuntimeInvocation {
    if (!isWorkspaceActionAllowed(vscode.workspace.isTrusted)) {
        throw new Error(UNTRUSTED_WORKSPACE_MESSAGE);
    }
    const resolved = resolveContextForProgram(program, workspaceFolder);
    if (resolved.context?.configError) {
        throw new Error(resolved.context.configError);
    }
    const projectContext = resolved.context;
    const cwd = projectContext?.rootDirectory ?? workspaceFolder?.uri.fsPath;

    const toolCheck = resolveCliToolForDebug(projectContext, workspaceFolder, cwd, program);
    if (!toolCheck.tool) {
        throw new Error(toolCheck.error);
    }
    const tool = toolCheck.tool;
    const scope = settingsScopeForDebug(program, workspaceFolder, projectContext);

    const envVars: Record<string, string> = {};
    if (projectContext) {
        const environment = environmentOverride !== undefined
            ? (environmentOverride.trim() || undefined)
            : getConfiguredEnvironment({} as vscode.DebugConfiguration, scope);
        Object.assign(envVars, resolveEnvironmentVariables(projectContext, environment));
    }

    return {
        command: tool.command!,
        args: [...tool.prefixArgs, '--dap'],
        cwd,
        env: { ...(process.env as Record<string, string>), ...envVars }
    };
}

/**
 * DAP 适配器描述符工厂：以 stdio 子进程启动 `Old8Lang.App --dap`。
 */
export class Old8LangDebugAdapterDescriptorFactory implements vscode.DebugAdapterDescriptorFactory {
    constructor(private readonly context: vscode.ExtensionContext) {}

    public createDebugAdapterDescriptor(
        session: vscode.DebugSession
    ): vscode.ProviderResult<vscode.DebugAdapterDescriptor> {
        if (session.configuration.request === 'attach') {
            const host = (session.configuration.host as string | undefined)?.trim() || '127.0.0.1';
            const port = Number(session.configuration.port);
            return new vscode.DebugAdapterServer(port, host);
        }
        if (!isWorkspaceActionAllowed(vscode.workspace.isTrusted)) {
            void vscode.window.showErrorMessage(UNTRUSTED_WORKSPACE_MESSAGE);
            return undefined;
        }

        let invocation: DebugRuntimeInvocation;
        try {
            invocation = resolveDapInvocation(
                this.context,
                session.workspaceFolder,
                typeof session.configuration.program === 'string' ? session.configuration.program : undefined,
                typeof session.configuration.environment === 'string' ? session.configuration.environment : undefined
            );
        } catch (error) {
            void vscode.window.showErrorMessage(
                `Old8Lang 调试启动失败：${error instanceof Error ? error.message : String(error)}`);
            return undefined;
        }
        const options: vscode.DebugAdapterExecutableOptions = {};
        if (invocation.cwd) options.cwd = invocation.cwd;
        if (invocation.env) options.env = invocation.env;
        return new vscode.DebugAdapterExecutable(invocation.command, invocation.args, options);
    }
}

/**
 * 调试配置提供器：为当前打开的 .old8 文件补全默认 launch 配置。
 * 显式 launch 配置优先；缺少 mode 时保留旧 VM 默认并提示；IL 源码调试必须选择临时后端或取消。
 */
export class Old8LangDebugConfigurationProvider implements vscode.DebugConfigurationProvider {
    public provideDebugConfigurations(): vscode.ProviderResult<vscode.DebugConfiguration[]> {
        return [
            {
                type: 'old8lang',
                request: 'launch',
                name: 'Old8Lang: 调试当前文件',
                program: '${file}',
                cwd: '${workspaceFolder}',
                stopOnEntry: false
            },
            {
                type: 'old8lang',
                request: 'launch',
                name: 'Old8Lang: 调试当前文件（显式 VM）',
                program: '${file}',
                cwd: '${workspaceFolder}',
                mode: 'vm',
                environment: '',
                stopOnEntry: false
            },
            {
                type: 'old8lang',
                request: 'attach',
                name: 'Old8Lang: 附加到远程调试端口',
                host: '127.0.0.1',
                port: 4711,
                authToken: '${input:old8langAuthToken}'
            }
        ];
    }

    public async resolveDebugConfiguration(
        folder: vscode.WorkspaceFolder | undefined,
        config: vscode.DebugConfiguration
    ): Promise<vscode.DebugConfiguration | undefined> {
        if (!config.type && !config.request && !config.name) {
            const editor = vscode.window.activeTextEditor;
            if (editor && editor.document.languageId === 'old8lang') {
                config.type = 'old8lang';
                config.name = 'Old8Lang: 调试当前文件';
                config.request = 'launch';
                config.program = editor.document.uri.fsPath;
                config.stopOnEntry = false;
            }
        }

        if (config.request === 'attach') {
            if (typeof config.port !== 'number' || !Number.isFinite(config.port)) {
                config.port = 4711;
            }
            if (!config.host) {
                config.host = '127.0.0.1';
            }
            return config;
        }

        if (!isWorkspaceActionAllowed(vscode.workspace.isTrusted)) {
            void vscode.window.showErrorMessage(UNTRUSTED_WORKSPACE_MESSAGE);
            return undefined;
        }

        if (!config.program) {
            void vscode.window.showErrorMessage('未指定要调试的 .old8 文件（program）。');
            return undefined;
        }

        const resolved = resolveContextForProgram(config.program, folder);
        if (!resolved.context) {
            void vscode.window.showErrorMessage(resolved.error ?? '无法解析项目上下文。');
            return undefined;
        }
        const projectContext = resolved.context;
        if (projectContext.configError) {
            const action = await vscode.window.showErrorMessage(projectContext.configError, '打开配置文件');
            if (action === '打开配置文件' && projectContext.configPath && fs.existsSync(projectContext.configPath)) {
                await vscode.window.showTextDocument(vscode.Uri.file(projectContext.configPath));
            }
            return undefined;
        }

        const explicitCwd = typeof config.cwd === 'string' && config.cwd.trim().length > 0
            ? config.cwd.trim()
            : undefined;
        config.cwd = explicitCwd ?? projectContext.rootDirectory;

        const rawMode = config.mode === undefined ? '' : String(config.mode).trim();
        if (rawMode) {
            if (!['interpreter', 'vm', 'il'].includes(rawMode)) {
                void vscode.window.showErrorMessage(
                    `无效的调试模式 "${rawMode}"，应为 interpreter、vm 或 il。`);
                return undefined;
            }
            if (rawMode === 'il') {
                const choice = await vscode.window.showQuickPick([
                    { label: '使用 VM 临时调试', description: '不修改 launch 配置', value: 'vm' as const },
                    { label: '使用解释模式临时调试', description: '不修改 launch 配置', value: 'interpreter' as const },
                    { label: '取消', description: 'IL 不支持源码断点调试', value: undefined }
                ], {
                    title: 'Old8Lang IL 模式调试',
                    placeHolder: 'IL 不支持源码断点调试；请选择本次临时后端或取消'
                });
                if (!choice || !choice.value) {
                    if (choice) {
                        void vscode.window.showInformationMessage('已取消从 IL 启动源码调试；IL 仍可运行与检查。');
                    }
                    return undefined;
                }
                config.mode = choice.value;
                void vscode.window.showInformationMessage(
                    `IL 不支持源码断点调试，本次临时使用${choice.value === 'vm' ? ' VM ' : '解释模式'}，未修改 launch 配置。`);
            }
        } else {
            // 旧版本默认使用 VM 调试；未显式配置 mode 的 launch 保持这一行为并告知用户。
            config.mode = 'vm';
            vscode.window.setStatusBarMessage('Old8Lang 调试：launch 未指定 mode，沿用 VM 默认', 6000);
        }

        const scope = settingsScopeForDebug(config.program, folder, projectContext);
        config.environment = getConfiguredEnvironment(config, scope) ?? '';

        const toolCheck = resolveCliToolForDebug(projectContext, folder, config.cwd, config.program);
        if (!toolCheck.tool) {
            await promptRepairCompilerPath(toolCheck.error ?? 'Old8Lang CLI 不可用。', scope);
            return undefined;
        }

        if (typeof config.args !== 'string' && !Array.isArray(config.args)) {
            config.args = [];
        }
        return config;
    }
}

/**
 * DAP 通信跟踪器工厂：监听 DAP 暂停栈帧与变量响应，将实时变量快照同步给 LSP 服务端，
 * 使 `textDocument/inlineValue` 既可走标准 DAP 协议映射，也能直接渲染当前暂停帧的变量快照。
 */
export class Old8LangDebugAdapterTrackerFactory implements vscode.DebugAdapterTrackerFactory {
    constructor(private readonly getClient: () => LanguageClient | undefined) {}

    public createDebugAdapterTracker(
        session: vscode.DebugSession
    ): vscode.ProviderResult<vscode.DebugAdapterTracker> {
        if (session.type !== 'old8lang') {
            return undefined;
        }

        const sessionKey = typeof session.id === 'string' && session.id.length > 0
            ? `vscode-${session.id}`
            : `vscode-${Date.now()}-${Math.random().toString(36).slice(2)}`;
        let lastProgramUri = toDocumentUri(session.configuration?.program);
        let activeFrameId = 1;
        let activeStoppedLine = 0;
        let pauseGeneration = 0;
        let paused = false;
        const snapshotUris = new Set<string>();
        const frameInfo = new Map<number, { uri?: string; stoppedLine: number }>();
        const frameVariables = new Map<number, Record<string, string>>();
        const refToFrame = new Map<number, number>(); // variablesReference -> frameId
        const pendingStackTraces = new Map<number, number>(); // request_seq -> generation
        const pendingScopeRequests = new Map<number, { frameId: number; generation: number }>();
        const pendingVarRequests = new Map<number, { frameId: number; generation: number }>();

        const pushSnapshot = (
            uri: string | undefined,
            frameId: number,
            stoppedLine: number,
            vars: Record<string, string>,
            clear: boolean,
            generation: number
        ): void => {
            const client = this.getClient();
            if (!client || !uri) {
                return;
            }

            void client.sendRequest('old8lang/updateDebugSnapshot', {
                uri,
                frameId,
                stoppedLine,
                variables: vars,
                clear,
                sessionId: sessionKey,
                pauseGeneration: generation
            }).catch(() => {
                // 忽略 LSP 未就绪或关闭时的竞态错误
            });
        };

        const clearTrackedSnapshots = (): void => {
            for (const uri of snapshotUris) {
                pushSnapshot(uri, activeFrameId, 0, {}, true, pauseGeneration);
            }
            snapshotUris.clear();
        };

        const resetPauseState = (): void => {
            frameInfo.clear();
            frameVariables.clear();
            refToFrame.clear();
            pendingStackTraces.clear();
            pendingScopeRequests.clear();
            pendingVarRequests.clear();
        };

        return {
            onWillReceiveMessage: (message: Record<string, unknown>) => {
                if (message?.type !== 'request') {
                    return;
                }

                const seq = typeof message.seq === 'number' ? message.seq : -1;
                const command = message.command as string | undefined;
                const args = (message.arguments ?? {}) as Record<string, unknown>;

                if (command === 'stackTrace') {
                    pendingStackTraces.set(seq, pauseGeneration);
                } else if (command === 'scopes' && typeof args.frameId === 'number') {
                    pendingScopeRequests.set(seq, { frameId: args.frameId, generation: pauseGeneration });
                } else if (command === 'variables' && typeof args.variablesReference === 'number') {
                    const frameId = refToFrame.get(args.variablesReference);
                    if (frameId !== undefined) {
                        pendingVarRequests.set(seq, { frameId, generation: pauseGeneration });
                    }
                }
            },

            onDidSendMessage: (message: Record<string, unknown>) => {
                if (message?.type === 'event') {
                    const eventName = message.event as string | undefined;
                    if (eventName === 'stopped') {
                        // 先按旧代次清空上一次暂停的快照，再进入新的代次，避免旧值残留。
                        if (paused || snapshotUris.size > 0) {
                            clearTrackedSnapshots();
                        }
                        resetPauseState();
                        pauseGeneration++;
                        paused = true;
                        return;
                    }

                    if (eventName === 'continued' || eventName === 'terminated' || eventName === 'exited') {
                        if (paused || snapshotUris.size > 0) {
                            clearTrackedSnapshots();
                        }
                        resetPauseState();
                        paused = false;
                    }
                    return;
                }

                if (message?.type !== 'response' || message.success !== true) {
                    return;
                }

                const reqSeq = typeof message.request_seq === 'number' ? message.request_seq : -1;
                const command = message.command as string | undefined;
                const body = (message.body ?? {}) as Record<string, unknown>;

                if (command === 'stackTrace') {
                    const generation = pendingStackTraces.get(reqSeq);
                    pendingStackTraces.delete(reqSeq);
                    if (generation === undefined || generation !== pauseGeneration || !paused) {
                        return;
                    }
                    if (!Array.isArray(body.stackFrames) || body.stackFrames.length === 0) {
                        return;
                    }

                    frameInfo.clear();
                    for (const rawFrame of body.stackFrames as Array<Record<string, unknown>>) {
                        if (typeof rawFrame.id !== 'number') {
                            continue;
                        }
                        const source = rawFrame.source as Record<string, unknown> | undefined;
                        const uri = typeof source?.path === 'string' && source.path.length > 0
                            ? toDocumentUri(source.path)
                            : undefined;
                        const stoppedLine = typeof rawFrame.line === 'number'
                            ? Math.max(0, rawFrame.line - 1)
                            : 0;
                        frameInfo.set(rawFrame.id, { uri, stoppedLine });
                    }

                    const top = body.stackFrames[0] as Record<string, unknown>;
                    if (typeof top.id === 'number') {
                        activeFrameId = top.id;
                    }
                    if (typeof top.line === 'number') {
                        activeStoppedLine = Math.max(0, top.line - 1);
                    }
                    const topInfo = frameInfo.get(activeFrameId);
                    if (topInfo?.uri) {
                        lastProgramUri = topInfo.uri;
                    }
                } else if (command === 'scopes' && Array.isArray(body.scopes)) {
                    const pending = pendingScopeRequests.get(reqSeq);
                    pendingScopeRequests.delete(reqSeq);
                    if (!pending || pending.generation !== pauseGeneration || !paused) {
                        return;
                    }
                    for (const scope of body.scopes as Array<Record<string, unknown>>) {
                        if (typeof scope.variablesReference === 'number' && scope.variablesReference > 0) {
                            refToFrame.set(scope.variablesReference, pending.frameId);
                        }
                    }
                } else if (command === 'variables' && Array.isArray(body.variables)) {
                    const pending = pendingVarRequests.get(reqSeq);
                    pendingVarRequests.delete(reqSeq);
                    if (!pending || pending.generation !== pauseGeneration || !paused) {
                        return;
                    }

                    const merged = { ...(frameVariables.get(pending.frameId) ?? {}) };
                    for (const variable of body.variables as Array<Record<string, unknown>>) {
                        if (typeof variable.name === 'string' && typeof variable.value === 'string') {
                            merged[variable.name] = variable.value;
                        }
                    }
                    frameVariables.set(pending.frameId, merged);
                    const info = frameInfo.get(pending.frameId);
                    const uri = info?.uri ?? (pending.frameId === activeFrameId ? lastProgramUri : undefined);
                    if (!uri) {
                        return;
                    }
                    const stoppedLine = info?.stoppedLine ??
                        (pending.frameId === activeFrameId ? activeStoppedLine : 0);
                    snapshotUris.add(uri);
                    pushSnapshot(uri, pending.frameId, stoppedLine, merged, false, pauseGeneration);
                }
            },

            onWillStopSession: () => {
                clearTrackedSnapshots();
                resetPauseState();
                paused = false;
            }
        };
    }
}

function toDocumentUri(filePath: unknown): string | undefined {
    if (typeof filePath !== 'string' || filePath.trim().length === 0) {
        return undefined;
    }

    try {
        return vscode.Uri.file(filePath).toString();
    } catch {
        return undefined;
    }
}
