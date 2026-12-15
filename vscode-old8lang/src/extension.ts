import * as cp from 'child_process';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import * as vscode from 'vscode';
import {
    Executable,
    LanguageClient,
    LanguageClientOptions,
    ServerOptions,
    TransportKind
} from 'vscode-languageclient/node';
import {
    Old8LangDebugAdapterDescriptorFactory,
    Old8LangDebugAdapterTrackerFactory,
    Old8LangDebugConfigurationProvider
} from './debugAdapter';
import { ProfilerPanel } from './profilerPanel';
import { findFunctionLine, parseProfileReport } from './profilerReport';
import { resolveDocumentSaveResult } from './launchSave';
import { runInstallLocalTemplatePackage, runNewProjectWizard } from './newProjectCommand';
import {
    buildCliInvocationPlan,
    buildSessionInvocationPlan,
    buildToolSearchRoots,
    buildTopLevelScriptInvocationPlan,
    CompilerMode,
    ExecutionMode,
    formatProjectContextSummary,
    ProjectContext,
    resolveEnvironmentVariables,
    resolveProjectContext,
    ToolKind,
    ToolResolution
} from './resolution';
import { resolveExtensionTool } from './toolResolution';
import { old8LangSettings, VscodeSettingsScope } from './vscodeSettings';
import { isWorkspaceIndexStatus, summarizeIndexStatus, WorkspaceIndexStatus } from './indexStatus';
import {
    buildTestRunArgs,
    extractTestScriptPath,
    isCaseResultEvent,
    parseTestEvents,
    stripAnsi,
    summarizeTestRun,
    TestDiscoveryResponse
} from './testProtocol';
import { isWorkspaceActionAllowed, UNTRUSTED_WORKSPACE_MESSAGE } from './workspacePolicy';
import { extractSelectionStatement, extractStatementAtOffset, SessionEvent } from './sessionProtocol';
import { InterpreterSessionClient, SessionInvocation } from './interpreterSession';

interface LspPosition {
    line: number;
    character: number;
}

interface LspRange {
    start: LspPosition;
    end: LspPosition;
}

interface LspLocation {
    uri: string;
    range: LspRange;
}

interface Old8LangTaskDefinition extends vscode.TaskDefinition {
    command: CompilerMode;
    /** 要运行的文件；留空时使用 ${file} */
    file?: string;
    /** 追加到命令行末尾的参数 */
    args?: string[];
}

const COMPILER_FLAGS: Record<CompilerMode, string> = {
    interpreter: '-f',
    il: '-il',
    vm: '-vm',
    check: '-s'
};

const COMPILER_LABELS: Record<CompilerMode, string> = {
    interpreter: '运行（解释模式）',
    il: '运行（IL 模式）',
    vm: '运行（虚拟机模式）',
    check: '语法检查'
};

const DIAGNOSTIC_LEVELS: Record<string, vscode.DiagnosticSeverity> = {
    error: vscode.DiagnosticSeverity.Error,
    warning: vscode.DiagnosticSeverity.Warning,
    information: vscode.DiagnosticSeverity.Information,
    hint: vscode.DiagnosticSeverity.Hint
};

let client: LanguageClient | undefined;
let taskProvider: Old8LangTaskProvider | undefined;
let extensionContext: vscode.ExtensionContext | undefined;
let profilerOutput: vscode.OutputChannel | undefined;
let runOutput: vscode.OutputChannel | undefined;
let contextStatusItem: vscode.StatusBarItem | undefined;
let indexStatusItem: vscode.StatusBarItem | undefined;
let clientReadyPromise: Promise<void> | undefined;
let testController: vscode.TestController | undefined;

interface Old8LangTestCaseMeta {
    caseId: string;
    suite: string;
    name: string;
    filePath: string;
    rootDirectory: string;
    scriptName: string;
}

const testCaseMeta = new Map<string, Old8LangTestCaseMeta>();
let sessionOutputChannel: vscode.OutputChannel | undefined;
const interpreterSessions = new Map<string, InterpreterSessionClient>();
const shownWarnings = new Set<string>();

function warnOnce(key: string, message: string): void {
    if (shownWarnings.has(key)) return;
    shownWarnings.add(key);
    void vscode.window.showWarningMessage(message);
}

export function activate(context: vscode.ExtensionContext): void {
    extensionContext = context;

    validateConfiguration();
    contextStatusItem = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 50);
    contextStatusItem.command = 'old8lang.showContext';
    contextStatusItem.show();
    refreshContextStatus();
    context.subscriptions.push(contextStatusItem);

    indexStatusItem = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 49);
    indexStatusItem.command = 'old8lang.showIndexStatus';
    indexStatusItem.text = '$(search) Old8Lang 索引';
    indexStatusItem.tooltip = '点击查看工作区索引状态';
    indexStatusItem.hide();
    context.subscriptions.push(indexStatusItem);

    context.subscriptions.push(
        vscode.workspace.onDidChangeConfiguration(event => {
            if (event.affectsConfiguration('old8lang')) {
                validateConfiguration();
                refreshContextStatus();
                void refreshIndexStatus();
                disposeInterpreterSessions('项目环境或工具配置已变更，解释会话已关闭；下次发送将重新打开。', true);
            }
        }),
        vscode.window.onDidChangeActiveTextEditor(() => {
            refreshContextStatus();
            void refreshIndexStatus();
        }),
        vscode.workspace.onDidChangeWorkspaceFolders(() => {
            refreshContextStatus();
            void refreshIndexStatus();
            disposeInterpreterSessions('工作区已变更，解释会话已回收。', false);
        }),
        vscode.workspace.onDidSaveTextDocument(() => {
            refreshContextStatus();
            void refreshIndexStatus();
            void refreshDiscoveredTests(false);
        }),
        vscode.workspace.onDidChangeTextDocument(event => {
            if (event.document.languageId === 'old8lang' || path.basename(event.document.fileName) === 'o8package.json') {
                refreshContextStatus();
            }
        }),
        vscode.commands.registerCommand('old8lang.showContext', showContextQuickPick),
        vscode.commands.registerCommand('old8lang.showIndexStatus', showIndexStatusQuickPick),
        vscode.commands.registerCommand('old8lang.continueIndexing', () => continueWorkspaceIndexing(500)),
        vscode.commands.registerCommand('old8lang.rebuildIndex', rebuildWorkspaceIndex),
        vscode.commands.registerCommand('old8lang.showTestGuide', showTestSetupGuidance),
        vscode.commands.registerCommand('old8lang.runSelectionInSession', runSelectionInSessionAsync),
        vscode.commands.registerCommand('old8lang.resetInterpreterSession', resetInterpreterSessionAsync),
        vscode.commands.registerCommand('old8lang.cancelInterpreterExecution', cancelInterpreterExecutionAsync),
        vscode.commands.registerCommand('old8lang.stopInterpreterSession', stopInterpreterSessionAsync),
        vscode.commands.registerCommand('old8lang.showReferences', showReferences),
        vscode.commands.registerCommand('old8lang.newProject', () => runNewProjectWizard()),
        vscode.commands.registerCommand('old8lang.installTemplatePackage', () => runInstallLocalTemplatePackage()),
        vscode.commands.registerCommand('old8lang.runFile', () => runActiveFile()),
        vscode.commands.registerCommand('old8lang.debugFile', () => debugActiveFile()),
        vscode.commands.registerCommand('old8lang.checkFile', () => runActiveFile('check')),
        vscode.commands.registerCommand('old8lang.profileFile', () => profileActiveFile()),
        vscode.commands.registerCommand('old8lang.runProjectEntry', () => runProjectEntry()),
        vscode.commands.registerCommand('old8lang.restartLanguageServer', restartClient),
        vscode.debug.registerDebugConfigurationProvider('old8lang', new Old8LangDebugConfigurationProvider()),
        vscode.debug.registerDebugAdapterDescriptorFactory('old8lang', new Old8LangDebugAdapterDescriptorFactory(context)),
        vscode.debug.registerDebugAdapterTrackerFactory('old8lang', new Old8LangDebugAdapterTrackerFactory(() => client))
    );

    taskProvider = new Old8LangTaskProvider();
    context.subscriptions.push(vscode.tasks.registerTaskProvider('old8lang', taskProvider));

    registerTestController();
    startClient();
}

export function deactivate(): Thenable<void> | undefined {
    if (!client) {
        return undefined;
    }

    const running = client;
    client = undefined;

    disposeInterpreterSessions('扩展关闭，解释会话已回收。', false);

    // 不等待 stop 完成，让 VSCode 自己终止进程，避免关闭超时错误
    running.stop().catch(err => {
        console.log('Old8Lang language server shutdown:', err?.message ?? 'completed');
    });

    return undefined;
}

function startClient(): void {
    if (!extensionContext) {
        return;
    }

    const serverOptions = resolveServerOptions(extensionContext);
    if (!serverOptions) {
        return;
    }

    const clientOptions: LanguageClientOptions = {
        documentSelector: [{ scheme: 'file', language: 'old8lang' }],
        synchronize: {
            fileEvents: vscode.workspace.createFileSystemWatcher('**/*.old8')
        },
        initializationOptions: {},
        connectionOptions: {
            maxRestartCount: 3,
            cancellationStrategy: undefined
        },
        middleware: {
            handleDiagnostics: (uri, diagnostics, next) => {
                next(uri, filterDiagnostics(diagnostics, uri));
            }
        }
    };

    client = new LanguageClient(
        'old8langLanguageServer',
        'Old8Lang Language Server',
        serverOptions,
        clientOptions
    );

    const starting = client.start();
    clientReadyPromise = starting.then(() => undefined);
    starting.then(() => {
        void refreshIndexStatus();
        void refreshDiscoveredTests(false);
    }).catch(err => {
        client = undefined;
        clientReadyPromise = undefined;
        void vscode.window.showErrorMessage(
            `Old8Lang Language Server 启动失败：${err?.message ?? err}`);
    });
}

async function restartClient(): Promise<void> {
    const current = client;
    client = undefined;
    clientReadyPromise = undefined;

    if (current) {
        try {
            await current.stop();
        } catch {
            // 忽略关闭错误，继续重启
        }
    }

    startClient();
    void vscode.window.showInformationMessage('Old8Lang Language Server 已重新启动。');
}

function resolveServerOptions(context: vscode.ExtensionContext): ServerOptions | undefined {
    const roots = workspaceRoots();
    const documentPath = activeDocumentPath();
    const cwd = documentPath ? path.dirname(documentPath) : roots[0];
    const scope = documentPath ? vscode.Uri.file(documentPath) : activeDocumentUri() ?? firstWorkspaceUri();
    const tool = resolveToolForExtension('lsp', context, roots, cwd, scope);
    if (!tool.isAvailable || !tool.command) {
        if (tool.error) {
            warnOnce(`language-server-${tool.source ?? 'missing'}-${tool.error}`,
                `${tool.error} 语法高亮与代码片段仍可使用。`);
        }
        return undefined;
    }

    return {
        run: toExecutable(tool.command, tool.prefixArgs, cwd ?? roots[0]),
        debug: toExecutable(tool.command, tool.prefixArgs, cwd ?? roots[0])
    };
}

function toExecutable(command: string, args: string[], cwd: string | undefined): Executable {
    return {
        command,
        args,
        transport: TransportKind.stdio,
        options: cwd ? { cwd } : undefined
    };
}

function filterDiagnostics(diagnostics: vscode.Diagnostic[], scope?: VscodeSettingsScope): vscode.Diagnostic[] {
    const level = old8LangSettings(scope).getTrimmed('diagnostics.level', 'hint') || 'hint';
    const maximum = DIAGNOSTIC_LEVELS[level] ?? vscode.DiagnosticSeverity.Hint;

    return diagnostics.filter(diagnostic =>
        diagnostic.severity === undefined || diagnostic.severity <= maximum);
}

function workspaceRoots(): string[] {
    return (vscode.workspace.workspaceFolders ?? []).map(folder => folder.uri.fsPath);
}

function activeDocumentUri(): vscode.Uri | undefined {
    const editor = vscode.window.activeTextEditor;
    return editor && editor.document.uri.scheme === 'file' ? editor.document.uri : undefined;
}

function firstWorkspaceUri(): vscode.Uri | undefined {
    return vscode.workspace.workspaceFolders?.[0]?.uri;
}

function activeDocumentPath(): string | undefined {
    const uri = activeDocumentUri();
    return uri?.fsPath;
}

function scopeForContext(context: ProjectContext, preferred?: vscode.Uri): vscode.Uri {
    if (preferred && preferred.scheme === 'file' && isPathWithin(preferred.fsPath, context.rootDirectory)) {
        return preferred;
    }
    return vscode.Uri.file(context.rootDirectory);
}

function scopeForPath(filePath: string | undefined): vscode.Uri | undefined {
    if (filePath && filePath.trim().length > 0 && !filePath.includes('${')) {
        return vscode.Uri.file(filePath);
    }
    return activeDocumentUri() ?? firstWorkspaceUri();
}

function ensureTrustedWorkspace(): boolean {
    if (isWorkspaceActionAllowed(vscode.workspace.isTrusted)) {
        return true;
    }
    void vscode.window.showWarningMessage(UNTRUSTED_WORKSPACE_MESSAGE);
    return false;
}

function resolveToolForExtension(
    kind: ToolKind,
    context: vscode.ExtensionContext | undefined,
    roots: string[] = workspaceRoots(),
    workingDirectory?: string,
    scope?: VscodeSettingsScope
): ToolResolution {
    return resolveExtensionTool({
        kind,
        isTrusted: vscode.workspace.isTrusted,
        settings: old8LangSettings(scope),
        bundledDir: context ? context.asAbsolutePath('server') : extensionContext?.asAbsolutePath('server'),
        pathEnv: process.env.PATH ?? '',
        workspaceRoots: roots,
        workingDirectory
    });
}

function resolveProjectForDocument(documentPath: string | undefined): ProjectContext | undefined {
    const resolution = resolveProjectContext({
        documentPath,
        workspaceRoots: workspaceRoots()
    });
    if (!resolution.context) {
        showErrorMessage(resolution.error ?? '无法解析项目上下文。');
        return undefined;
    }
    return resolution.context;
}

function showErrorMessage(message: string, ...actions: string[]): Thenable<string | undefined> {
    return vscode.window.showErrorMessage(message, ...actions);
}

async function promptRepairToolPath(kind: ToolKind, error: string, scope?: VscodeSettingsScope): Promise<void> {
    const configName = kind === 'cli' ? 'compiler.path' : 'languageServer.path';
    const action = await vscode.window.showErrorMessage(error, '选择工具路径', '打开设置');
    if (action === '打开设置') {
        await vscode.commands.executeCommand('workbench.action.openSettings', `old8lang.${configName}`);
        return;
    }
    if (action !== '选择工具路径') {
        return;
    }

    const picked = await vscode.window.showOpenDialog({
        canSelectMany: false,
        canSelectFiles: true,
        canSelectFolders: false,
        title: kind === 'cli' ? '选择 Old8Lang CLI（Old8Lang.App 或 Old8Lang.App.dll）' : '选择 Old8Lang Language Server'
    });
    if (!picked || picked.length === 0) {
        return;
    }
    await old8LangSettings(scope).update(configName, picked[0].fsPath, vscode.ConfigurationTarget.Global);
}

function refreshContextStatus(): void {
    if (!contextStatusItem) return;
    const documentUri = activeDocumentUri();
    const documentPath = documentUri?.fsPath;
    const resolution = resolveProjectContext({ documentPath, workspaceRoots: workspaceRoots() });
    if (resolution.requiresTargetSelection) {
        contextStatusItem.text = '$(location) 多工作区 · 点击选择目标';
        contextStatusItem.tooltip = resolution.error ?? '请选择目标工作区';
        contextStatusItem.show();
        return;
    }
    const context = resolution.context;
    if (!context) {
        contextStatusItem.hide();
        return;
    }
    if (context.configError) {
        contextStatusItem.text = `$(warning) 项目配置错误 · ${path.basename(context.configPath ?? 'o8package.json')}`;
        contextStatusItem.tooltip = `${context.configError}\n点击查看并修复`;
        contextStatusItem.show();
        return;
    }

    const scope = scopeForContext(context, documentUri);
    const settings = old8LangSettings(scope);
    const environment = settings.getSelectedEnvironment();
    let mode: ExecutionMode;
    try {
        mode = settings.getEffectiveMode(context);
    } catch {
        mode = 'interpreter';
    }
    const summary = formatProjectContextSummary(context, mode, environment);
    const toolRoots = buildToolSearchRoots(context, workspaceRoots());
    const cli = resolveToolForExtension('cli', undefined, toolRoots, context.rootDirectory, scope);
    const lsp = resolveToolForExtension('lsp', undefined, toolRoots, context.rootDirectory, scope);
    contextStatusItem.text = `$(location) ${summary}`;
    contextStatusItem.tooltip = [
        `项目根：${context.rootDirectory}`,
        `环境：${environment ?? '项目默认（未指定，不猜测环境名）'}`,
        `模式：${mode}`,
        `CLI：${cli.summary}`,
        `LSP：${lsp.summary}`,
        '点击选择运行目标并查看详情'
    ].join('\n');
    contextStatusItem.show();
}

function validateConfiguration(): void {
    const folderScopes = (vscode.workspace.workspaceFolders ?? []).map(folder => folder.uri);
    const scopes: Array<vscode.Uri | undefined> = folderScopes.length > 0
        ? folderScopes
        : [activeDocumentUri()];
    if (scopes.length === 0) {
        scopes.push(undefined);
    }
    for (const scope of scopes) {
        validateConfigurationAt(scope);
    }
}

function validateConfigurationAt(scope: vscode.Uri | undefined): void {
    const settings = old8LangSettings(scope);
    const keyPrefix = scope?.fsPath ?? 'window';

    const serverPath = settings.getTrimmed('languageServer.path');
    if (serverPath && !fs.existsSync(serverPath)) {
        warnOnce(`${keyPrefix}:languageServer.path`,
            `old8lang.languageServer.path 指向的文件不存在：${serverPath}`);
    }

    const compilerPath = settings.getTrimmed('compiler.path');
    if (compilerPath && !fs.existsSync(compilerPath)) {
        warnOnce(`${keyPrefix}:compiler.path`,
            `old8lang.compiler.path 指向的文件不存在：${compilerPath}`);
    }

    const mode = settings.get<string>('compiler.mode') ?? 'interpreter';
    if (!(mode in COMPILER_FLAGS) || mode === 'check') {
        warnOnce(`${keyPrefix}:compiler-mode`,
            `old8lang.compiler.mode 的值 "${mode}" 无效，应为 interpreter、il 或 vm。`);
    }

    const level = settings.get<string>('diagnostics.level') ?? 'hint';
    if (!(level in DIAGNOSTIC_LEVELS)) {
        warnOnce(`${keyPrefix}:diagnostics-level`,
            `old8lang.diagnostics.level 的值 "${level}" 无效，应为 error、warning、information 或 hint。`);
    }

    const trace = settings.get<string>('trace.server') ?? 'off';
    if (!['off', 'messages', 'verbose'].includes(trace)) {
        warnOnce(`${keyPrefix}:trace-server`,
            `old8lang.trace.server 的值 "${trace}" 无效，应为 off、messages 或 verbose。`);
    }
}

async function showReferences(
    uri: string,
    position: LspPosition,
    locations: LspLocation[]
): Promise<void> {
    const targetUri = vscode.Uri.parse(uri);
    const positionObject = new vscode.Position(position.line, position.character);
    const locationObjects = (locations ?? []).map(location => new vscode.Location(
        vscode.Uri.parse(location.uri),
        new vscode.Range(
            location.range.start.line,
            location.range.start.character,
            location.range.end.line,
            location.range.end.character)));

    await vscode.commands.executeCommand(
        'editor.action.showReferences',
        targetUri,
        positionObject,
        locationObjects);
}

interface SavedLaunchContext {
    document: vscode.TextDocument;
    context: ProjectContext;
}

function isPathWithin(child: string, parent: string): boolean {
    const relative = path.relative(path.resolve(parent), path.resolve(child));
    return relative === '' || (!relative.startsWith('..') && !path.isAbsolute(relative));
}

async function showConfigError(context: ProjectContext): Promise<void> {
    if (!context.configError) return;
    const actions = context.configPath ? ['打开配置文件'] : [];
    const action = await vscode.window.showErrorMessage(context.configError, ...actions);
    if (action === '打开配置文件' && context.configPath && fs.existsSync(context.configPath)) {
        await vscode.window.showTextDocument(vscode.Uri.file(context.configPath));
    }
}

async function saveDocumentCheckingVersion(
    document: vscode.TextDocument,
    label: string
): Promise<vscode.TextDocument | undefined> {
    const version = document.version;
    const text = document.getText();
    const opened: vscode.TextDocument[] = [];
    const disposable = vscode.workspace.onDidOpenTextDocument(openedDocument => opened.push(openedDocument));
    let saved: boolean;
    try {
        saved = await document.save();
    } catch (error) {
        void vscode.window.showWarningMessage(`${label} 保存失败：${error instanceof Error ? error.message : String(error)}，已中止启动。`);
        return undefined;
    } finally {
        disposable.dispose();
    }

    const outcome = resolveDocumentSaveResult(document, {
        saved,
        beforeVersion: version,
        beforeText: text,
        opened,
        all: vscode.workspace.textDocuments
    });
    if (!outcome.ok) {
        if (outcome.reason === 'not-on-disk') {
            void vscode.window.showWarningMessage(`${label} 尚未保存到磁盘（未命名文档需先另存），已中止启动。`);
        } else if (outcome.reason === 'changed') {
            void vscode.window.showWarningMessage(`${label} 在保存期间再次变化，已中止启动。`);
        } else if (outcome.reason === 'canceled' && (document.isUntitled || document.uri.scheme !== 'file')) {
            void vscode.window.showWarningMessage(`${label} 尚未保存到磁盘（未命名文档需先另存），已中止启动。`);
        } else {
            void vscode.window.showWarningMessage(`${label} 保存被取消或失败，已中止启动。`);
        }
        return undefined;
    }

    if (outcome.savedAs) {
        try {
            if (!fs.existsSync(outcome.document.uri.fsPath) ||
                fs.readFileSync(outcome.document.uri.fsPath, 'utf8') !== text) {
                void vscode.window.showWarningMessage(`${label} 尚未保存到磁盘（未命名文档需先另存），已中止启动。`);
                return undefined;
            }
        } catch {
            void vscode.window.showWarningMessage(`${label} 尚未保存到磁盘（未命名文档需先另存），已中止启动。`);
            return undefined;
        }
    }
    return outcome.document;
}

async function ensureSavedForLaunch(document: vscode.TextDocument): Promise<SavedLaunchContext | undefined> {
    const original = document;
    const savedDocument = await saveDocumentCheckingVersion(
        original,
        original.isUntitled ? '未命名文档' : original.fileName);
    if (!savedDocument) {
        return undefined;
    }

    const documentPath = savedDocument.uri.fsPath;
    const initial = resolveProjectContext({ documentPath, workspaceRoots: workspaceRoots() });
    if (!initial.context) {
        void vscode.window.showWarningMessage(initial.error ?? '无法解析项目上下文。');
        return undefined;
    }
    if (initial.context.configError) {
        await showConfigError(initial.context);
        return undefined;
    }

    const relatedDirty = vscode.workspace.textDocuments.filter(other =>
        other !== original &&
        other !== savedDocument &&
        other.isDirty &&
        (other.isUntitled || (other.uri.scheme === 'file' && isPathWithin(other.uri.fsPath, initial.context!.rootDirectory))));

    if (relatedDirty.length > 0) {
        const names = relatedDirty.slice(0, 8).map(other => other.isUntitled ? '未命名文档' : vscode.workspace.asRelativePath(other.uri, false));
        if (relatedDirty.length > 8) names.push(`… 另有 ${relatedDirty.length - 8} 个文件`);
        const choice = await vscode.window.showWarningMessage(
            '以下关联文件有未保存的修改，启动前是否一并保存？',
            { modal: true, detail: names.join('\n') },
            '保存并启动',
            '取消启动'
        );
        if (choice !== '保存并启动') {
            void vscode.window.showInformationMessage('已取消启动：未确认保存关联的未保存修改。');
            return undefined;
        }

        for (const other of relatedDirty) {
            const label = other.isUntitled ? '未命名文档' : other.fileName;
            if (!(await saveDocumentCheckingVersion(other, label))) {
                return undefined;
            }
        }
    }

    const fresh = resolveProjectContext({ documentPath, workspaceRoots: workspaceRoots() });
    if (!fresh.context) {
        void vscode.window.showWarningMessage(fresh.error ?? '无法解析项目上下文。');
        return undefined;
    }
    if (fresh.context.configError) {
        await showConfigError(fresh.context);
        return undefined;
    }

    if (savedDocument.isDirty) {
        void vscode.window.showWarningMessage(`${savedDocument.fileName} 在启动前再次变化，已中止启动。`);
        return undefined;
    }
    return { document: savedDocument, context: fresh.context };
}

function getEffectiveMode(context: ProjectContext, scope: VscodeSettingsScope, explicitOverride?: string): ExecutionMode {
    return old8LangSettings(scope).getEffectiveMode(context, explicitOverride);
}

async function resolveCliForContext(
    context: ProjectContext,
    scope?: VscodeSettingsScope
): Promise<ToolResolution | undefined> {
    const roots = buildToolSearchRoots(context, workspaceRoots());
    const effectiveScope = scope ?? scopeForContext(context, activeDocumentUri());
    const tool = resolveToolForExtension('cli', undefined, roots, context.rootDirectory, effectiveScope);
    if (!tool.isAvailable) {
        await promptRepairToolPath('cli', tool.error ?? 'Old8Lang CLI 不可用。', effectiveScope);
        return undefined;
    }
    return tool;
}

interface ResolvedCompilerInvocation {
    command: string;
    args: string[];
    cwd: string;
    mode: CompilerMode;
}

function resolveCompilerInvocationForFile(mode: CompilerMode, file: string): ResolvedCompilerInvocation {
    const hasPlaceholder = file.includes('${');
    const documentPath = hasPlaceholder ? activeDocumentPath() : file;
    const resolution = resolveProjectContext({ documentPath, workspaceRoots: workspaceRoots() });
    if (resolution.requiresTargetSelection) {
        throw new Error(resolution.error ?? '当前窗口包含多个工作区，请打开目标文件后再运行。');
    }
    const context = resolution.context;
    if (!context) {
        throw new Error(resolution.error ?? '无法解析项目上下文。');
    }
    if (context.configError) {
        throw new Error(context.configError);
    }
    const scope = scopeForPath(documentPath) ?? scopeForContext(context, activeDocumentUri());
    const tool = resolveToolForExtension(
        'cli', undefined, buildToolSearchRoots(context, workspaceRoots()), context.rootDirectory, scope);
    if (!tool.isAvailable) {
        throw new Error(tool.error ?? 'Old8Lang CLI 不可用。');
    }
    const plan = buildCliInvocationPlan(tool, mode, file, context, {
        environment: old8LangSettings(scope).getSelectedEnvironment()
    });
    return { command: plan.command, args: plan.args, cwd: plan.cwd, mode };
}

function getRunOutput(): vscode.OutputChannel {
    if (!runOutput) {
        runOutput = vscode.window.createOutputChannel('Old8Lang');
    }
    return runOutput;
}

async function runActiveFile(forceMode?: CompilerMode): Promise<void> {
    if (!ensureTrustedWorkspace()) {
        return;
    }

    const editor = vscode.window.activeTextEditor;

    if (!editor || editor.document.languageId !== 'old8lang') {
        void vscode.window.showWarningMessage('请先打开一个 .old8 文件。');
        return;
    }

    if (!taskProvider) {
        void vscode.window.showWarningMessage('Old8Lang 任务提供器尚未初始化。');
        return;
    }

    const saved = await ensureSavedForLaunch(editor.document);
    if (!saved) {
        return;
    }

    const scope = saved.document.uri;
    const settings = old8LangSettings(scope);
    let mode: CompilerMode;
    try {
        mode = forceMode ?? getEffectiveMode(saved.context, scope);
    } catch (error) {
        void vscode.window.showErrorMessage(error instanceof Error ? error.message : String(error));
        return;
    }

    const tool = await resolveCliForContext(saved.context, scope);
    if (!tool) {
        return;
    }

    const plan = buildCliInvocationPlan(tool, mode, saved.document.uri.fsPath, saved.context, {
        environment: settings.getSelectedEnvironment()
    });
    const task = taskProvider.createTask({
        type: 'old8lang',
        command: mode,
        file: saved.document.uri.fsPath
    }, { command: plan.command, args: plan.args, cwd: plan.cwd, mode });

    await vscode.tasks.executeTask(task);
}

async function profileActiveFile(): Promise<void> {
    if (!ensureTrustedWorkspace()) {
        return;
    }

    const editor = vscode.window.activeTextEditor;

    if (!editor || editor.document.languageId !== 'old8lang') {
        void vscode.window.showWarningMessage('请先打开一个 .old8 文件。');
        return;
    }

    const saved = await ensureSavedForLaunch(editor.document);
    if (!saved) {
        return;
    }

    const scope = saved.document.uri;
    const settings = old8LangSettings(scope);
    const environment = settings.getSelectedEnvironment();
    let mode: CompilerMode;
    try {
        mode = getEffectiveMode(saved.context, scope);
    } catch (error) {
        void vscode.window.showErrorMessage(error instanceof Error ? error.message : String(error));
        return;
    }

    const tool = await resolveCliForContext(saved.context, scope);
    if (!tool) {
        return;
    }

    const sourceFile = saved.document.uri.fsPath;
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'old8lang-profile-'));
    const reportPath = path.join(tempDir, 'profile.json');
    // 详细监控让解释/IL 模式也能给出函数耗时与分配排行；VM 模式本身会并入 VMProfiler 数据。
    const plan = buildCliInvocationPlan(tool, mode, sourceFile, saved.context, {
        environment,
        extraArgs: ['--perf-detailed', '--perf-output', reportPath]
    });
    const args = plan.args;

    const output = getProfilerOutput();
    output.clear();
    output.show(true);
    output.appendLine(`> ${plan.command} ${args.join(' ')}`);
    output.appendLine(`[上下文] cwd=${plan.cwd} · 环境=${environment ?? '项目默认'} · ${plan.displayName}`);

    let exitCode = 0;
    try {
        exitCode = await vscode.window.withProgress({
            location: vscode.ProgressLocation.Notification,
            title: 'Old8Lang 性能与内存分析中…',
            cancellable: true
        }, (_progress, token) => new Promise<number>((resolve, reject) => {
            const child = cp.spawn(plan.command, args, {
                cwd: plan.cwd,
                shell: process.platform === 'win32'
            });

            const cancellation = token.onCancellationRequested(() => {
                child.kill();
            });

            child.stdout?.on('data', (data: Buffer) => output.append(data.toString()));
            child.stderr?.on('data', (data: Buffer) => output.append(data.toString()));
            child.on('error', error => {
                cancellation.dispose();
                reject(error);
            });
            child.on('close', code => {
                cancellation.dispose();
                resolve(code ?? 0);
            });
        }));
    } catch (error) {
        void vscode.window.showErrorMessage(
            `性能分析启动失败：${error instanceof Error ? error.message : String(error)}`);
        return;
    }

    if (!fs.existsSync(reportPath)) {
        void vscode.window.showErrorMessage(
            '性能分析没有生成报告。请检查输出面板里 Old8Lang 的错误信息，确认当前模式是否支持 --perf。');
        return;
    }

    let report;
    try {
        report = parseProfileReport(fs.readFileSync(reportPath, 'utf8'));
    } catch (error) {
        void vscode.window.showErrorMessage(
            `性能报告解析失败：${error instanceof Error ? error.message : String(error)}`);
        return;
    }

    const sourceText = fs.readFileSync(sourceFile, 'utf8');
    const functionLines: Record<string, number | undefined> = {};
    for (const metric of report.functionMetrics ?? []) {
        functionLines[metric.functionName] = findFunctionLine(sourceText, metric.functionName);
    }

    ProfilerPanel.show(report, sourceFile, functionLines);

    if (exitCode !== 0) {
        void vscode.window.showWarningMessage(
            `脚本以退出码 ${exitCode} 结束；性能报告已生成，可结合输出面板查看错误。`);
    }
}

function getProfilerOutput(): vscode.OutputChannel {
    if (!profilerOutput) {
        profilerOutput = vscode.window.createOutputChannel('Old8Lang Profiler');
    }

    return profilerOutput;
}

async function debugActiveFile(): Promise<void> {
    if (!ensureTrustedWorkspace()) {
        return;
    }

    const editor = vscode.window.activeTextEditor;

    if (!editor || editor.document.languageId !== 'old8lang') {
        void vscode.window.showWarningMessage('请先打开一个 .old8 文件。');
        return;
    }

    const saved = await ensureSavedForLaunch(editor.document);
    if (!saved) {
        return;
    }

    const scope = saved.document.uri;
    const settings = old8LangSettings(scope);
    let mode: CompilerMode;
    try {
        mode = getEffectiveMode(saved.context, scope);
    } catch (error) {
        void vscode.window.showErrorMessage(error instanceof Error ? error.message : String(error));
        return;
    }

    if (mode === 'il') {
        const choice = await vscode.window.showQuickPick([
            { label: '使用 VM 临时调试', description: 'IL 不支持源码断点调试，本次不修改配置', value: 'vm' as const },
            { label: '使用解释模式临时调试', description: 'IL 不支持源码断点调试，本次不修改配置', value: 'interpreter' as const },
            { label: '取消', description: 'IL 仍可运行、分析与定位错误', value: undefined }
        ], {
            title: 'IL 模式源码调试',
            placeHolder: '请选择临时调试后端或取消；不会静默切换后端'
        });
        if (!choice || !choice.value) {
            if (choice) {
                void vscode.window.showInformationMessage('已取消从 IL 启动源码调试；IL 仍可运行、分析与定位错误。');
            }
            return;
        }
        mode = choice.value;
    }

    if (!(await resolveCliForContext(saved.context, scope))) {
        return;
    }

    const folder = vscode.workspace.getWorkspaceFolder(saved.document.uri);
    const debugConfig: vscode.DebugConfiguration = {
        type: 'old8lang',
        name: `Old8Lang: 调试当前文件 (${mode === 'vm' ? 'VM' : '解释'})`,
        request: 'launch',
        program: saved.document.uri.fsPath,
        cwd: saved.context.rootDirectory,
        mode,
        stopOnEntry: false
    };
    const environment = settings.getSelectedEnvironment();
    if (environment) {
        debugConfig.environment = environment;
    }

    await vscode.debug.startDebugging(folder, debugConfig);
}

interface TaskBuildInvocation {
    command: string;
    args: string[];
    cwd: string;
    mode: CompilerMode;
}

class Old8LangTaskProvider implements vscode.TaskProvider {
    public provideTasks(): vscode.Task[] {
        if (!isWorkspaceActionAllowed(vscode.workspace.isTrusted)) {
            return [];
        }
        const tasks: vscode.Task[] = [];
        for (const mode of ['interpreter', 'il', 'vm', 'check'] as CompilerMode[]) {
            try {
                tasks.push(this.createTask({ type: 'old8lang', command: mode, file: '${file}' }));
            } catch {
                // 缺少工具时由运行命令给出可修复提示
            }
        }
        return tasks;
    }

    public resolveTask(task: vscode.Task): vscode.Task | undefined {
        if (!isWorkspaceActionAllowed(vscode.workspace.isTrusted)) {
            void vscode.window.showWarningMessage(UNTRUSTED_WORKSPACE_MESSAGE);
            return undefined;
        }
        const definition = task.definition as Old8LangTaskDefinition;
        if (!definition?.command || !(definition.command in COMPILER_FLAGS)) {
            return undefined;
        }

        try {
            return this.createTask({
                ...definition,
                type: 'old8lang',
                file: definition.file ?? '${file}'
            });
        } catch (error) {
            void vscode.window.showErrorMessage(error instanceof Error ? error.message : String(error));
            return undefined;
        }
    }

    public createTask(definition: Old8LangTaskDefinition, resolved?: TaskBuildInvocation): vscode.Task {
        if (!isWorkspaceActionAllowed(vscode.workspace.isTrusted)) {
            throw new Error(UNTRUSTED_WORKSPACE_MESSAGE);
        }
        const mode: CompilerMode = definition.command in COMPILER_FLAGS
            ? definition.command
            : 'interpreter';
        const file = definition.file ?? '${file}';
        const invocation = resolved ?? buildCompilerInvocation(mode, file);
        const args = [...invocation.args, ...(definition.args ?? [])];

        const task = new vscode.Task(
            { ...definition, type: 'old8lang', command: mode },
            vscode.TaskScope.Workspace,
            `Old8Lang: ${COMPILER_LABELS[mode]}`,
            'old8lang',
            new vscode.ShellExecution(invocation.command, args, {
                cwd: invocation.cwd,
                env: { OLD8_EDITOR_DIAGNOSTICS: '1' }
            }),
            ['$old8lang-cli']);

        if (mode === 'check') {
            task.group = vscode.TaskGroup.Build;
        }

        task.presentationOptions = {
            reveal: vscode.TaskRevealKind.Always,
            panel: vscode.TaskPanelKind.Shared,
            clear: true
        };

        return task;
    }
}

function buildCompilerInvocation(mode: CompilerMode, file: string): ResolvedCompilerInvocation {
    return resolveCompilerInvocationForFile(mode, file);
}

async function pickTargetContext(): Promise<ProjectContext | undefined> {
    const folderRoots = workspaceRoots();
    if (folderRoots.length > 1 && !activeDocumentPath()) {
        const pickedFolder = await vscode.window.showWorkspaceFolderPick({ placeHolder: '请选择目标工作区' });
        if (!pickedFolder) {
            return undefined;
        }
        const resolution = resolveProjectContext({
            workspaceRoots: folderRoots,
            selectedWorkspaceRoot: pickedFolder.uri.fsPath
        });
        if (resolution.context?.configError) {
            await showConfigError(resolution.context);
            return undefined;
        }
        return resolution.context;
    }

    const resolution = resolveProjectContext({
        documentPath: activeDocumentPath(),
        workspaceRoots: folderRoots
    });
    if (resolution.requiresTargetSelection) {
        void vscode.window.showWarningMessage(resolution.error ?? '请先打开目标项目中的文件。');
        return undefined;
    }
    if (!resolution.context) {
        void vscode.window.showWarningMessage(resolution.error ?? '无法解析项目上下文。');
        return undefined;
    }
    if (resolution.context.configError) {
        await showConfigError(resolution.context);
        return undefined;
    }
    return resolution.context;
}

async function saveDirtyConfigForContext(context: ProjectContext): Promise<ProjectContext | undefined> {
    if (!context.configPath) return context;
    const configDoc = vscode.workspace.textDocuments.find(document =>
        document.uri.scheme === 'file' && path.resolve(document.uri.fsPath) === path.resolve(context.configPath!));
    if (!configDoc || !configDoc.isDirty) {
        return context;
    }
    const choice = await vscode.window.showWarningMessage(
        `${path.basename(context.configPath)} 有未保存的修改，先保存配置再运行脚本吗？`,
        { modal: true },
        '保存并运行',
        '取消运行'
    );
    if (choice !== '保存并运行') {
        return undefined;
    }
    if (!(await saveDocumentCheckingVersion(configDoc, path.basename(context.configPath)))) {
        return undefined;
    }
    const resolution = resolveProjectContext({
        documentPath: activeDocumentPath(),
        workspaceRoots: workspaceRoots()
    });
    if (!resolution.context || resolution.context.configError) {
        if (resolution.context) await showConfigError(resolution.context);
        return undefined;
    }
    return resolution.context;
}

async function runProjectScript(scriptName: string, initialContext?: ProjectContext): Promise<void> {
    if (!ensureTrustedWorkspace()) {
        return;
    }
    let context = initialContext ?? await pickTargetContext();
    if (!context) return;
    context = await saveDirtyConfigForContext(context);
    if (!context) return;
    if (context.kind !== 'project') {
        void vscode.window.showWarningMessage('只有包含 o8package.json 的项目可以运行顶层脚本。');
        return;
    }

    const scope = scopeForContext(context, activeDocumentUri());
    const tool = await resolveCliForContext(context, scope);
    if (!tool) return;

    let plan;
    try {
        plan = buildTopLevelScriptInvocationPlan(tool, context, scriptName);
    } catch (error) {
        void vscode.window.showErrorMessage(error instanceof Error ? error.message : String(error));
        return;
    }

    const output = getRunOutput();
    output.show(true);
    output.appendLine(`>>> run ${scriptName}（cwd=${plan.cwd}，${plan.sourceLabel}，不会强加调试参数）`);
    output.appendLine(`>>> ${plan.displayName}`);

    const environment = old8LangSettings(scope).getSelectedEnvironment();
    try {
        const exitCode = await vscode.window.withProgress({
            location: vscode.ProgressLocation.Notification,
            title: `Old8Lang: 运行脚本 "${scriptName}"…`,
            cancellable: true
        }, (_progress, token) => new Promise<number>((resolve, reject) => {
            const child = cp.spawn(plan.command, plan.args, {
                cwd: plan.cwd,
                shell: process.platform === 'win32',
                env: {
                    ...process.env,
                    ...resolveEnvironmentVariables(context, environment)
                }
            });
            const cancellation = token.onCancellationRequested(() => child.kill());
            child.stdout?.on('data', (data: Buffer) => output.append(data.toString()));
            child.stderr?.on('data', (data: Buffer) => output.append(data.toString()));
            child.on('error', error => {
                cancellation.dispose();
                reject(error);
            });
            child.on('close', code => {
                cancellation.dispose();
                resolve(code ?? 0);
            });
        }));
        output.appendLine(`>>> 脚本退出码：${exitCode}`);
        if (exitCode !== 0) {
            void vscode.window.showWarningMessage(`项目脚本 "${scriptName}" 以退出码 ${exitCode} 结束。`);
        }
    } catch (error) {
        void vscode.window.showErrorMessage(`脚本执行失败：${error instanceof Error ? error.message : String(error)}`);
    }
}

async function runProjectEntry(): Promise<void> {
    if (!ensureTrustedWorkspace()) {
        return;
    }
    const context = await pickTargetContext();
    if (!context) return;
    if (context.kind !== 'project') {
        void vscode.window.showWarningMessage('当前文件不属于项目，无法运行项目入口。');
        return;
    }
    if (!context.main) {
        void vscode.window.showWarningMessage('o8package.json 未声明 main 入口。');
        return;
    }
    const entryPath = path.isAbsolute(context.main) ? context.main : path.resolve(context.rootDirectory, context.main);
    if (!fs.existsSync(entryPath)) {
        void vscode.window.showErrorMessage(`o8package.json 中配置的 main 入口不存在：${entryPath}`);
        return;
    }

    const openEntry = vscode.workspace.textDocuments.find(document =>
        document.uri.scheme === 'file' && path.resolve(document.uri.fsPath) === path.resolve(entryPath));
    if (openEntry) {
        const saved = await ensureSavedForLaunch(openEntry);
        if (!saved) return;
    } else {
        const relatedDirty = vscode.workspace.textDocuments.filter(other =>
            other.isDirty && (other.isUntitled || (other.uri.scheme === 'file' && isPathWithin(other.uri.fsPath, context.rootDirectory))));
        if (relatedDirty.length > 0) {
            const names = relatedDirty.slice(0, 8).map(other => other.isUntitled ? '未命名文档' : vscode.workspace.asRelativePath(other.uri, false));
            const choice = await vscode.window.showWarningMessage(
                '项目中有未保存的修改，启动前是否为相关文件保存？',
                { modal: true, detail: names.join('\n') },
                '保存并启动',
                '取消启动'
            );
            if (choice !== '保存并启动') return;
            for (const other of relatedDirty) {
                if (!(await saveDocumentCheckingVersion(other, other.isUntitled ? '未命名文档' : other.fileName))) return;
            }
        }
    }

    const freshResolution = resolveProjectContext({ documentPath: entryPath, workspaceRoots: workspaceRoots() });
    if (!freshResolution.context || freshResolution.context.configError) {
        if (freshResolution.context) await showConfigError(freshResolution.context);
        return;
    }
    const freshContext = freshResolution.context;
    if (!taskProvider) return;
    const scope = vscode.Uri.file(entryPath);
    const tool = await resolveCliForContext(freshContext, scope);
    if (!tool) return;
    let mode: CompilerMode;
    try {
        mode = getEffectiveMode(freshContext, scope);
    } catch (error) {
        void vscode.window.showErrorMessage(error instanceof Error ? error.message : String(error));
        return;
    }
    const plan = buildCliInvocationPlan(tool, mode, entryPath, freshContext, {
        environment: old8LangSettings(scope).getSelectedEnvironment()
    });
    const task = taskProvider.createTask({
        type: 'old8lang',
        command: mode,
        file: entryPath
    }, { command: plan.command, args: plan.args, cwd: plan.cwd, mode });
    await vscode.tasks.executeTask(task);
}

async function showContextQuickPick(): Promise<void> {
    const context = await pickTargetContext();
    if (!context) return;

    const documentPath = activeDocumentPath();
    const scope = scopeForContext(context, activeDocumentUri());
    const settings = old8LangSettings(scope);
    const roots = buildToolSearchRoots(context, workspaceRoots());
    const cli = resolveToolForExtension('cli', undefined, roots, context.rootDirectory, scope);
    const lsp = resolveToolForExtension('lsp', undefined, roots, context.rootDirectory, scope);
    let mode: ExecutionMode;
    try {
        mode = settings.getEffectiveMode(context);
    } catch {
        mode = 'interpreter';
    }
    const environment = settings.getSelectedEnvironment();
    const summary = formatProjectContextSummary(context, mode, environment);
    const items: Array<vscode.QuickPickItem & { action?: string; script?: string }> = [];

    if (documentPath && documentPath.toLowerCase().endsWith('.old8')) {
        items.push(
            { label: '$(play) 运行当前文件', description: `${mode} · 当前文件`, action: 'old8lang.runFile' },
            { label: '$(check) 语法检查当前文件', description: 'check', action: 'old8lang.checkFile' },
            { label: '$(pulse) 性能与内存分析当前文件', description: mode, action: 'old8lang.profileFile' },
            { label: '$(debug-alt) 调试当前文件', description: mode === 'il' ? 'IL 不可源码调试，将提示选择临时后端或取消' : mode, action: 'old8lang.debugFile' }
        );
    }
    if (context.kind === 'project' && context.main) {
        items.push({ label: '$(play-circle) 运行项目入口', description: context.main, action: 'old8lang.runProjectEntry' });
    }
    for (const scriptName of Object.keys(context.scripts)) {
        items.push({
            label: `$(terminal) 运行项目脚本：${scriptName}`,
            description: '由脚本决定模式',
            script: scriptName
        });
    }

    const details = [
        `项目根：${context.rootDirectory}`,
        `环境：${environment ?? '项目默认（未指定，不猜测环境名）'}`,
        `模式：${mode}`,
        `CLI：${cli.summary}`,
        `LSP：${lsp.summary}`,
        `调试后端：${mode === 'il' ? 'IL 不支持源码调试，运行调试命令时选择临时后端或取消' : mode}`
    ];
    const picked = await vscode.window.showQuickPick(items, {
        title: `Old8Lang 上下文：${summary}`,
        placeHolder: `${details.slice(0, 4).join(' · ')}（选择运行目标）`,
        matchOnDescription: true
    });
    if (!picked) return;
    if (picked.script) {
        await runProjectScript(picked.script, context);
        return;
    }
    if (picked.action === 'old8lang.runProjectEntry') {
        await runProjectEntry();
    } else if (picked.action) {
        await vscode.commands.executeCommand(picked.action);
    }
}

// 保留统一入口，供命令与测试调用
async function showContextDetails(): Promise<void> {
    await showContextQuickPick();
}

async function sendLspRequest<T>(method: string, params?: unknown): Promise<T | undefined> {
    const current = client;
    if (!current) {
        return undefined;
    }

    try {
        if (clientReadyPromise) {
            await clientReadyPromise;
        }
        if (client !== current) {
            return undefined;
        }
        return params === undefined
            ? await current.sendRequest<T>(method)
            : await current.sendRequest<T>(method, params as never);
    } catch (err) {
        console.log(`Old8Lang LSP request failed (${method}):`, (err as Error)?.message ?? err);
        return undefined;
    }
}

async function sendWorkspaceIndexRequest<T>(method: string, params?: unknown): Promise<T | undefined> {
    return sendLspRequest<T>(method, params);
}

function updateIndexStatusItem(status: WorkspaceIndexStatus): void {
    if (!indexStatusItem) return;
    const summary = summarizeIndexStatus(status);
    indexStatusItem.text = `${summary.needsAttention ? '$(warning)' : '$(search)'} Old8Lang 索引 ${summary.text}`;
    indexStatusItem.tooltip = `${summary.tooltip}\n点击查看或继续/重建索引`;
    indexStatusItem.show();
}

async function refreshIndexStatus(showUnavailable = false): Promise<WorkspaceIndexStatus | undefined> {
    const status = await sendWorkspaceIndexRequest<WorkspaceIndexStatus>('old8lang/workspaceIndexStatus', {});
    if (!status || !isWorkspaceIndexStatus(status)) {
        indexStatusItem?.hide();
        if (showUnavailable) {
            void vscode.window.showWarningMessage('Old8Lang Language Server 尚未就绪或未提供索引状态。');
        }
        return undefined;
    }

    updateIndexStatusItem(status);
    return status;
}

async function showIndexStatusQuickPick(): Promise<void> {
    const status = await refreshIndexStatus(true);
    if (!status) return;

    const summary = summarizeIndexStatus(status);
    type IndexAction = 'refresh' | 'continue' | 'rebuild';
    const items: Array<vscode.QuickPickItem & { action?: IndexAction }> = [
        {
            label: `$(info) 已索引 ${status.indexedFileCount} 个文件`,
            description: status.isComplete ? '完整' : '未完成',
            detail: summary.tooltip
        },
        { label: '$(refresh) 刷新索引状态', action: 'refresh' },
        { label: '$(add) 继续索引', description: `追加 500 个文件预算（当前 ${status.fileBudget}）`, action: 'continue' },
        { label: '$(sync) 重建索引', description: '清空缓存并重新扫描工作区', action: 'rebuild' }
    ];

    const picked = await vscode.window.showQuickPick(items, {
        title: 'Old8Lang 工作区索引',
        placeHolder: summary.tooltip.split('\n')[0]
    });
    if (!picked?.action) return;

    if (picked.action === 'continue') {
        await continueWorkspaceIndexing(500);
    } else if (picked.action === 'rebuild') {
        await rebuildWorkspaceIndex();
    } else {
        await refreshIndexStatus();
    }
}

async function continueWorkspaceIndexing(additionalFiles: number): Promise<void> {
    const status = await sendWorkspaceIndexRequest<WorkspaceIndexStatus>('old8lang/workspaceIndexContinue', { additionalFiles });
    if (!status || !isWorkspaceIndexStatus(status)) {
        void vscode.window.showWarningMessage('无法继续索引：Old8Lang Language Server 未就绪。');
        return;
    }

    updateIndexStatusItem(status);
    void vscode.window.showInformationMessage(
        `Old8Lang 索引已扩展到 ${status.indexedFileCount} 个文件${status.isTruncated ? '（仍有未索引文件）' : ''}。`);
}

async function rebuildWorkspaceIndex(): Promise<void> {
    const status = await sendWorkspaceIndexRequest<WorkspaceIndexStatus>('old8lang/workspaceIndexRebuild', {});
    if (!status || !isWorkspaceIndexStatus(status)) {
        void vscode.window.showWarningMessage('无法重建索引：Old8Lang Language Server 未就绪。');
        return;
    }

    updateIndexStatusItem(status);
    void vscode.window.showInformationMessage(`Old8Lang 索引已重建，共 ${status.indexedFileCount} 个文件。`);
}

function registerTestController(): void {
    if (typeof vscode.tests?.createTestController !== 'function') {
        return;
    }

    const controller = vscode.tests.createTestController('old8langTests', 'Old8Lang');
    testController = controller;

    controller.resolveHandler = async item => {
        if (!item) {
            await refreshDiscoveredTests(true);
        }
    };

    controller.refreshHandler = async token => {
        if (token.isCancellationRequested) return;
        await refreshDiscoveredTests(true);
    };

    controller.createRunProfile(
        '运行',
        vscode.TestRunProfileKind.Run,
        (request, token) => runDiscoveredTests(request, token),
        true
    );

    controller.createRunProfile(
        '调试',
        vscode.TestRunProfileKind.Debug,
        (request, token) => debugSelectedTest(request, token),
        false
    );
}

async function debugSelectedTest(
    request: vscode.TestRunRequest,
    token: vscode.CancellationToken): Promise<void> {
    if (!ensureTrustedWorkspace()) {
        return;
    }

    const controller = testController;
    if (!controller) {
        return;
    }

    const selected: SelectedTestCase[] = [];
    if (request.include && request.include.length > 0) {
        request.include.forEach(item => collectSelectedCases(item, selected));
    } else {
        controller.items.forEach(item => collectSelectedCases(item, selected));
    }

    if (selected.length !== 1) {
        void vscode.window.showInformationMessage(
            'Old8Lang 测试调试一次只能调试一个可精确筛选的用例，请先在测试树中选择单个用例。');
        return;
    }

    const entry = selected[0];
    const meta = entry.meta;
    const run = controller.createTestRun(request);
    const runId = `test-debug-${Date.now()}-${Math.floor(Math.random() * 1e6)}`;
    const eventsPath = path.join(os.tmpdir(), `old8lang-${runId}.jsonl`);
    let eventsDisposed = false;

    run.started(entry.item);
    try {
        const openDocument = vscode.workspace.textDocuments.find(document =>
            document.uri.scheme === 'file' && path.resolve(document.uri.fsPath) === path.resolve(meta.filePath));
        if (openDocument && openDocument.isDirty) {
            const saved = await ensureSavedForLaunch(openDocument);
            if (!saved) {
                run.errored(entry.item, new vscode.TestMessage('测试入口尚未保存，已中止测试调试。'));
                return;
            }
        }

        const resolution = resolveProjectContext({ documentPath: meta.filePath, workspaceRoots: workspaceRoots() });
        if (resolution.requiresTargetSelection || !resolution.context || resolution.context.configError) {
            run.errored(entry.item, new vscode.TestMessage(
                resolution.error ?? resolution.context?.configError ?? '无法解析测试入口所属项目。'));
            return;
        }

        const context = resolution.context;
        const folder = vscode.workspace.getWorkspaceFolder(vscode.Uri.file(meta.filePath));
        const sessionName = `Old8Lang 测试调试：${meta.name} (${runId})`;
        const config: vscode.DebugConfiguration = {
            type: 'old8lang',
            request: 'launch',
            name: sessionName,
            program: meta.filePath,
            cwd: context.rootDirectory,
            mode: 'interpreter',
            stopOnEntry: false,
            testFilter: [meta.caseId],
            testEvents: eventsPath,
            testRunId: runId
        };

        let debugSession: vscode.DebugSession | undefined;
        const startedDisposable = vscode.debug.onDidStartDebugSession(session => {
            if (session.name === sessionName) {
                debugSession = session;
            }
        });
        const terminated = new Promise<void>(resolve => {
            const disposable = vscode.debug.onDidTerminateDebugSession(session => {
                if (session.name === sessionName) {
                    disposable.dispose();
                    resolve();
                }
            });
        });
        const cancelDisposable = token.onCancellationRequested(() => {
            if (debugSession) {
                void vscode.debug.stopDebugging(debugSession);
            }
        });

        let started = false;
        try {
            started = await vscode.debug.startDebugging(folder, config);
            if (started) {
                await terminated;
            }
        } finally {
            startedDisposable.dispose();
            cancelDisposable.dispose();
        }

        if (!started) {
            run.errored(entry.item, new vscode.TestMessage('未能启动 Old8Lang 测试调试会话。'));
            return;
        }

        let eventsText = '';
        try {
            if (fs.existsSync(eventsPath)) {
                eventsText = fs.readFileSync(eventsPath, 'utf8');
            }
        } catch {
            // 按未完成处理
        } finally {
            try {
                fs.unlinkSync(eventsPath);
            } catch {
                // 忽略清理
            }
            eventsDisposed = true;
        }

        const events = parseTestEvents(eventsText);
        const summary = summarizeTestRun(events);
        const caseEvents = events.filter(event => isCaseResultEvent(event));
        const caseEvent = caseEvents.find(event => event.caseId === meta.caseId);
        if (caseEvent) {
            if (caseEvent.status === 'passed') {
                run.passed(entry.item, caseEvent.durationMs);
            } else {
                const message = new vscode.TestMessage(stripAnsi(caseEvent.error ?? '测试失败'));
                if (entry.item.uri && entry.item.range) {
                    message.location = new vscode.Location(entry.item.uri, entry.item.range);
                }
                run.failed(entry.item, message, caseEvent.durationMs);
            }
        } else if (token.isCancellationRequested) {
            run.skipped(entry.item);
        } else if (!summary.complete) {
            run.errored(entry.item, new vscode.TestMessage(summary.error ?? '测试调试未完成。'));
        } else if (summary.status === 'no-match') {
            run.errored(entry.item, new vscode.TestMessage('调试筛选未匹配到该用例。'));
        } else if (summary.status === 'failed') {
            run.failed(entry.item, new vscode.TestMessage(stripAnsi(summary.error ?? '测试脚本以失败结束。')));
        } else {
            run.errored(entry.item, new vscode.TestMessage('调试会话未返回该用例结果。'));
        }
    } catch (error) {
        run.errored(entry.item, new vscode.TestMessage(
            error instanceof Error ? error.message : String(error)));
    } finally {
        if (!eventsDisposed) {
            try {
                fs.unlinkSync(eventsPath);
            } catch {
                // 忽略清理
            }
        }
        run.end();
    }
}

async function refreshDiscoveredTests(showGuidance: boolean): Promise<void> {
    const controller = testController;
    if (!controller) {
        return;
    }

    testCaseMeta.clear();
    const roots = workspaceRoots();
    const projectItems: vscode.TestItem[] = [];
    let foundEntry = false;

    for (const root of roots) {
        const configPath = path.join(root, 'o8package.json');
        if (!fs.existsSync(configPath)) {
            continue;
        }

        const resolution = resolveProjectContext({ documentPath: configPath, workspaceRoots: roots });
        const context = resolution.context;
        if (!context || context.kind !== 'project' || context.configError) {
            continue;
        }

        const testScript = context.scripts['test'];
        if (!testScript) {
            continue;
        }

        const target = extractTestScriptPath(testScript);
        if (!target) {
            continue;
        }

        const filePath = path.resolve(context.rootDirectory, target);
        if (!fs.existsSync(filePath)) {
            continue;
        }

        const discovery = await sendLspRequest<TestDiscoveryResponse>('old8lang/discoverTests', {
            uri: vscode.Uri.file(filePath).toString()
        });
        if (!discovery) {
            continue;
        }

        foundEntry = true;
        const fileUri = vscode.Uri.file(filePath);
        const projectLabel = context.projectName ?? path.basename(context.rootDirectory);
        const projectItem = controller.createTestItem(
            `old8lang:project:${context.rootDirectory}`,
            projectLabel,
            fileUri
        );
        projectItem.description = path.relative(context.rootDirectory, filePath) || target;
        const suiteItems = new Map<string, vscode.TestItem>();

        for (const discovered of discovery.cases) {
            const suiteKey = `${discovered.suiteLine}:${discovered.suiteColumn}:${discovered.suite}`;
            let suiteItem = suiteItems.get(suiteKey);
            if (!suiteItem) {
                suiteItem = controller.createTestItem(
                    `old8lang:suite:${context.rootDirectory}:${suiteKey}`,
                    discovered.suite,
                    fileUri
                );
                suiteItem.range = new vscode.Range(
                    new vscode.Position(discovered.suiteLine, discovered.suiteColumn),
                    new vscode.Position(discovered.suiteLine, discovered.suiteColumn + discovered.suite.length)
                );
                suiteItems.set(suiteKey, suiteItem);
                projectItem.children.add(suiteItem);
            }

            const caseItem = controller.createTestItem(
                `old8lang:case:${context.rootDirectory}:${discovered.id}`,
                discovered.name,
                fileUri
            );
            caseItem.range = new vscode.Range(
                new vscode.Position(discovered.line, discovered.column),
                new vscode.Position(discovered.endLine, discovered.endColumn)
            );
            caseItem.description = discovered.suite;
            suiteItem.children.add(caseItem);
            testCaseMeta.set(caseItem.id, {
                caseId: discovered.id,
                suite: discovered.suite,
                name: discovered.name,
                filePath,
                rootDirectory: context.rootDirectory,
                scriptName: 'test'
            });
        }

        projectItems.push(projectItem);
    }

    controller.items.replace(projectItems);
    if (!foundEntry && showGuidance) {
        showTestSetupGuidance();
    }
}

function showTestSetupGuidance(): void {
    void vscode.window.showInformationMessage(
        '没有找到可发现的 Old8Lang 测试入口。请在 o8package.json 的 scripts 中配置 "test"（例如 "test": "run tests/test_main.old8"），' +
        '测试文件里使用 TestRunner.Describe / It 注册用例；也可运行 "old8lang new console --tests" 生成带测试的模板。'
    );
}

interface SelectedTestCase {
    item: vscode.TestItem;
    meta: Old8LangTestCaseMeta;
}

function collectSelectedCases(item: vscode.TestItem, into: SelectedTestCase[]): void {
    const meta = testCaseMeta.get(item.id);
    if (meta) {
        into.push({ item, meta });
        return;
    }

    item.children.forEach(child => collectSelectedCases(child, into));
}

function findTopLevelItem(item: vscode.TestItem): vscode.TestItem {
    let current = item;
    while (current.parent) {
        current = current.parent;
    }
    return current;
}

async function runDiscoveredTests(
    request: vscode.TestRunRequest,
    token: vscode.CancellationToken): Promise<void> {
    if (!ensureTrustedWorkspace()) {
        return;
    }

    const controller = testController;
    if (!controller) {
        return;
    }

    const run = controller.createTestRun(request);
    try {
        const selected: SelectedTestCase[] = [];
        if (request.include && request.include.length > 0) {
            request.include.forEach(item => collectSelectedCases(item, selected));
        } else {
            controller.items.forEach(item => collectSelectedCases(item, selected));
        }

        if (selected.length === 0) {
            void vscode.window.showInformationMessage('没有可运行的 Old8Lang 测试。');
            return;
        }

        const groups = new Map<string, SelectedTestCase[]>();
        for (const entry of selected) {
            const key = `${entry.meta.rootDirectory}|${entry.meta.filePath}`;
            const list = groups.get(key) ?? [];
            list.push(entry);
            groups.set(key, list);
        }

        for (const [, entries] of groups) {
            if (token.isCancellationRequested) {
                break;
            }

            await runTestCaseGroup(controller, run, request, token, entries);
        }
    } finally {
        run.end();
    }
}

async function runTestCaseGroup(
    controller: vscode.TestController,
    run: vscode.TestRun,
    request: vscode.TestRunRequest,
    token: vscode.CancellationToken,
    entries: SelectedTestCase[]): Promise<void> {
    const meta = entries[0].meta;
    const filePath = meta.filePath;

    for (const entry of entries) {
        run.started(entry.item);
    }

    const openDocument = vscode.workspace.textDocuments.find(document =>
        document.uri.scheme === 'file' && path.resolve(document.uri.fsPath) === path.resolve(filePath));
    if (openDocument && openDocument.isDirty) {
        const saved = await ensureSavedForLaunch(openDocument);
        if (!saved) {
            for (const entry of entries) {
                run.errored(entry.item, new vscode.TestMessage('测试入口尚未保存，已中止测试运行。'));
            }
            return;
        }
    }

    const resolution = resolveProjectContext({ documentPath: filePath, workspaceRoots: workspaceRoots() });
    if (resolution.requiresTargetSelection || !resolution.context || resolution.context.configError) {
        const message = resolution.error ?? resolution.context?.configError ?? '无法解析测试入口所属项目。';
        for (const entry of entries) {
            run.errored(entry.item, new vscode.TestMessage(message));
        }
        return;
    }

    const context = resolution.context;
    const scope = vscode.Uri.file(filePath);
    const tool = await resolveCliForContext(context, scope);
    if (!tool) {
        for (const entry of entries) {
            run.errored(entry.item, new vscode.TestMessage('Old8Lang CLI 不可用。'));
        }
        return;
    }

    let plan;
    try {
        plan = buildTopLevelScriptInvocationPlan(tool, context, meta.scriptName);
    } catch (error) {
        const message = error instanceof Error ? error.message : String(error);
        for (const entry of entries) {
            run.errored(entry.item, new vscode.TestMessage(message));
        }
        return;
    }

    const allForFile = [...testCaseMeta.values()].filter(item => item.filePath === filePath);
    const selectedIds = new Set(entries.map(entry => entry.meta.caseId));
    const filters = (request.include && request.include.length > 0) && selectedIds.size < allForFile.length
        ? [...selectedIds]
        : [];

    const runId = `test-${Date.now()}-${Math.floor(Math.random() * 1e6)}`;
    const eventsPath = path.join(os.tmpdir(), `old8lang-${runId}.jsonl`);
    const args = [...plan.args, ...buildTestRunArgs(meta.scriptName, filters, eventsPath, runId).slice(2)];
    const scopeSettings = old8LangSettings(scope);
    const environment = scopeSettings.getSelectedEnvironment();

    const output = getRunOutput();
    output.appendLine(`>>> 测试：${path.relative(context.rootDirectory, filePath)}（筛选 ${filters.length} 项）`);
    run.appendOutput(`>>> ${plan.command} ${args.join(' ')}\r\n`);

    const exitCode = await new Promise<number>((resolve, reject) => {
        const child = cp.spawn(plan.command, args, {
            cwd: plan.cwd,
            shell: process.platform === 'win32',
            env: {
                ...process.env,
                ...resolveEnvironmentVariables(context, environment)
            }
        });
        const cancellation = token.onCancellationRequested(() => child.kill());
        child.stdout?.on('data', (data: Buffer) => {
            const text = data.toString();
            run.appendOutput(text.replace(/\r?\n/g, '\r\n'));
            output.append(text);
        });
        child.stderr?.on('data', (data: Buffer) => {
            const text = data.toString();
            run.appendOutput(text.replace(/\r?\n/g, '\r\n'));
            output.append(text);
        });
        child.on('error', error => {
            cancellation.dispose();
            reject(error);
        });
        child.on('close', code => {
            cancellation.dispose();
            resolve(code ?? 1);
        });
    }).catch(() => 1);

    let eventsText = '';
    try {
        if (fs.existsSync(eventsPath)) {
            eventsText = fs.readFileSync(eventsPath, 'utf8');
        }
    } catch {
        // 事件文件读取失败按未完成处理
    } finally {
        try {
            fs.unlinkSync(eventsPath);
        } catch {
            // 忽略清理失败
        }
    }

    const events = parseTestEvents(eventsText);
    const summary = summarizeTestRun(events);
    const caseEvents = events.filter(event => isCaseResultEvent(event));
    const handled = new Set<string>();

    for (const entry of entries) {
        const caseEvent = caseEvents.find(event => event.caseId === entry.meta.caseId);
        if (caseEvent) {
            handled.add(entry.item.id);
            if (caseEvent.status === 'passed') {
                run.passed(entry.item, caseEvent.durationMs);
            } else {
                const message = new vscode.TestMessage(stripAnsi(caseEvent.error ?? '测试失败'));
                if (entry.item.uri && entry.item.range) {
                    message.location = new vscode.Location(entry.item.uri, entry.item.range);
                }
                run.failed(entry.item, message, caseEvent.durationMs);
            }
        }
    }

    // 运行期发现的动态用例显示在本次运行输出与临时测试项中
    const topLevel = findTopLevelItem(entries[0].item);
    for (const caseEvent of caseEvents) {
        if (entries.some(entry => entry.meta.caseId === caseEvent.caseId)) {
            continue;
        }

        const dynamicItem = controller.createTestItem(
            `old8lang:dynamic:${runId}:${caseEvent.caseId ?? caseEvent.case}`,
            `${caseEvent.suite ?? '(未分组)'} > ${caseEvent.case ?? '(未命名)'}`,
            vscode.Uri.file(filePath)
        );
        dynamicItem.description = '运行时发现';
        topLevel.children.add(dynamicItem);
        run.started(dynamicItem);
        if (caseEvent.status === 'passed') {
            run.passed(dynamicItem, caseEvent.durationMs);
        } else {
            run.failed(dynamicItem, new vscode.TestMessage(stripAnsi(caseEvent.error ?? '测试失败')), caseEvent.durationMs);
        }
    }

    for (const entry of entries) {
        if (handled.has(entry.item.id)) {
            continue;
        }

        if (token.isCancellationRequested) {
            run.skipped(entry.item);
        } else if (!summary.complete) {
            run.errored(entry.item, new vscode.TestMessage(summary.error ?? '测试运行未完成。'));
        } else if (summary.status === 'no-match') {
            run.errored(entry.item, new vscode.TestMessage('筛选未匹配到该用例，未执行任何测试。'));
        } else if (summary.status === 'no-tests') {
            run.errored(entry.item, new vscode.TestMessage('测试入口没有运行任何用例（是否调用了 TestRunner.RunAll？）。'));
        } else if (summary.status === 'failed' && summary.failed === 0) {
            run.errored(entry.item, new vscode.TestMessage(stripAnsi(summary.error ?? '测试脚本以失败结束。')));
        } else if (exitCode !== 0 && summary.passed === 0) {
            run.errored(entry.item, new vscode.TestMessage(`测试进程以退出码 ${exitCode} 结束，未获得该用例结果。`));
        } else {
            run.skipped(entry.item);
        }
    }

    output.appendLine(`>>> 测试完成：${summary.status}（${summary.passed}/${summary.total} 通过）`);
}

function getSessionOutput(): vscode.OutputChannel {
    if (!sessionOutputChannel) {
        sessionOutputChannel = vscode.window.createOutputChannel('Old8Lang 解释会话');
    }
    return sessionOutputChannel;
}

function disposeInterpreterSessions(reason: string, notify: boolean): void {
    if (interpreterSessions.size === 0) {
        return;
    }

    for (const session of interpreterSessions.values()) {
        session.dispose(reason);
    }
    interpreterSessions.clear();
    if (notify) {
        void vscode.window.showInformationMessage(reason);
    }
}

function activeProjectRootForSessions(): string | undefined {
    const documentUri = activeDocumentUri();
    const resolution = resolveProjectContext({
        documentPath: documentUri?.fsPath,
        workspaceRoots: workspaceRoots()
    });
    return resolution.context?.rootDirectory;
}

async function runSelectionInSessionAsync(): Promise<void> {
    if (!ensureTrustedWorkspace()) {
        return;
    }

    const editor = vscode.window.activeTextEditor;
    if (!editor || editor.document.languageId !== 'old8lang') {
        void vscode.window.showWarningMessage('请先打开一个 .old8 文件，再把选区或当前语句发送到解释会话。');
        return;
    }

    const document = editor.document;
    const selection = editor.selection;
    let extraction;
    if (!selection.isEmpty) {
        const selectedText = document.getText(selection);
        const startLine = document.positionAt(document.offsetAt(selection.start)).line;
        extraction = extractSelectionStatement(selectedText, startLine);
    } else {
        const offset = document.offsetAt(selection.active);
        extraction = extractStatementAtOffset(document.getText(), offset);
        if (!extraction) {
            void vscode.window.showInformationMessage('光标处没有可发送的语句。');
            return;
        }
    }

    if (!extraction.complete) {
        void vscode.window.showWarningMessage(`当前语句不完整：${extraction.reason ?? '请先补全语句或选择完整代码'}。`);
        return;
    }

    const documentPath = document.uri.scheme === 'file' ? document.uri.fsPath : undefined;
    const resolution = resolveProjectContext({ documentPath, workspaceRoots: workspaceRoots() });
    if (resolution.requiresTargetSelection || !resolution.context) {
        void vscode.window.showWarningMessage(resolution.error ?? '无法解析当前文件所属的项目上下文。');
        return;
    }
    const context = resolution.context;
    if (context.configError) {
        await showConfigError(context);
        return;
    }

    const scope = scopeForContext(context, document.uri);
    const tool = await resolveCliForContext(context, scope);
    if (!tool) {
        return;
    }

    let plan;
    try {
        plan = buildSessionInvocationPlan(tool, context);
    } catch (error) {
        void vscode.window.showErrorMessage(error instanceof Error ? error.message : String(error));
        return;
    }

    const settings = old8LangSettings(scope);
    const environment = settings.getSelectedEnvironment();
    const environmentVariables = resolveEnvironmentVariables(context, environment);
    const sessionKey = `${context.rootDirectory}|${plan.command}|${plan.args.join('\u0000')}|${environment ?? ''}|${JSON.stringify(environmentVariables)}`;

    let session = interpreterSessions.get(sessionKey);
    if (!session) {
        const invocation: SessionInvocation = {
            command: plan.command,
            args: plan.args,
            cwd: plan.cwd,
            env: environmentVariables
        };
        const output = getSessionOutput();
        session = new InterpreterSessionClient(invocation, {
            onOutput: event => {
                if (event.kind === 'output' && event.text) {
                    output.append(event.text);
                }
            },
            onStderr: text => output.appendLine(`[stderr] ${text.trimEnd()}`),
            onInput: prompt => Promise.resolve(vscode.window.showInputBox({
                prompt: prompt ?? '解释会话等待输入',
                ignoreFocusOut: true
            })),
            onExit: (reason, expected) => {
                const existing = interpreterSessions.get(sessionKey);
                if (existing === session) {
                    interpreterSessions.delete(sessionKey);
                }
                output.appendLine(`[解释会话已退出] ${reason}`);
                if (!expected) {
                    void vscode.window.showWarningMessage(`Old8Lang 解释会话意外退出：${reason}`);
                }
            }
        });
        interpreterSessions.set(sessionKey, session);
    }

    const output = getSessionOutput();
    output.show(true);
    const relativeName = documentPath && context.rootDirectory && isPathWithin(documentPath, context.rootDirectory)
        ? path.relative(context.rootDirectory, documentPath).replace(/\\/g, '/')
        : (documentPath ? path.basename(documentPath) : '未命名文档');
    output.appendLine(`\n>>> 解释会话 · ${relativeName}:${extraction.startLine + 1}-${extraction.endLine + 1}`);
    output.appendLine('--- 发送的语句 ---');
    output.appendLine(extraction.code);
    output.appendLine('--- 执行结果 ---');

    try {
        const result = await session.execute(
            extraction.code,
            documentPath,
            extraction.startLine);
        if (result.status === 'ok') {
            output.appendLine('>>> 执行完成');
        } else if (result.status === 'cancelled') {
            output.appendLine('>>> 当前片段已取消，解释会话与已有绑定保留');
        } else {
            const error = result.error ?? '执行失败';
            output.appendLine(`>>> 执行失败：${error}`);
            const firstLine = error.split(/\r?\n/)[0];
            const showJump = Boolean(result.source && result.line && result.line > 0);
            const action = await vscode.window.showErrorMessage(
                `解释会话执行失败：${firstLine}`,
                ...(showJump ? ['转到错误位置'] : []));
            if (action === '转到错误位置' && result.source && result.line) {
                const targetPath = result.source;
                const line = Math.max(0, result.line - 1);
                const character = Math.max(0, result.column ?? 0);
                try {
                    const targetDoc = await vscode.workspace.openTextDocument(vscode.Uri.file(targetPath));
                    const targetEditor = await vscode.window.showTextDocument(targetDoc, { preview: false });
                    const position = new vscode.Position(line, character);
                    targetEditor.selection = new vscode.Selection(position, position);
                    targetEditor.revealRange(new vscode.Range(position, position));
                } catch (openError) {
                    void vscode.window.showWarningMessage(
                        `无法打开错误位置：${openError instanceof Error ? openError.message : String(openError)}`);
                }
            }
        }
    } catch (error) {
        const message = error instanceof Error ? error.message : String(error);
        output.appendLine(`>>> 会话请求失败：${message}`);
        void vscode.window.showWarningMessage(`解释会话请求失败：${message}`);
    }
}

function sessionsForActiveProject(): InterpreterSessionClient[] {
    const root = activeProjectRootForSessions();
    if (!root) {
        return [...interpreterSessions.values()];
    }
    const prefix = `${root}|`;
    return [...interpreterSessions.entries()]
        .filter(([key]) => key.startsWith(prefix))
        .map(([, session]) => session);
}

async function resetInterpreterSessionAsync(): Promise<void> {
    const sessions = sessionsForActiveProject();
    if (sessions.length === 0) {
        void vscode.window.showInformationMessage('当前项目没有正在运行的 Old8Lang 解释会话。');
        return;
    }

    const output = getSessionOutput();
    for (const session of sessions) {
        try {
            const result = await session.reset();
            output.appendLine(result.status === 'ok'
                ? '>>> 解释会话已重置（保留进程，清空绑定与定义）'
                : `>>> 解释会话重置失败：${result.error ?? '未知错误'}`);
        } catch (error) {
            const message = error instanceof Error ? error.message : String(error);
            output.appendLine(`>>> 解释会话重置失败：${message}`);
            void vscode.window.showWarningMessage(`解释会话重置失败：${message}`);
        }
    }
}

async function cancelInterpreterExecutionAsync(): Promise<void> {
    if (!ensureTrustedWorkspace()) {
        return;
    }

    const sessions = sessionsForActiveProject().filter(session => session.hasActiveExecution);
    if (sessions.length === 0) {
        void vscode.window.showInformationMessage('当前项目没有正在运行的解释会话片段。');
        return;
    }

    let requested = 0;
    for (const session of sessions) {
        try {
            const result = await session.cancel();
            if (result.status === 'ok') {
                requested++;
            }
        } catch (error) {
            void vscode.window.showWarningMessage(
                `取消解释会话片段失败：${error instanceof Error ? error.message : String(error)}`);
        }
    }

    if (requested > 0) {
        getSessionOutput().appendLine('>>> 已请求取消当前片段（保留解释会话）');
        void vscode.window.showInformationMessage('已请求取消当前解释会话片段。');
    }
}

async function stopInterpreterSessionAsync(): Promise<void> {
    const sessions = sessionsForActiveProject();
    if (sessions.length === 0) {
        void vscode.window.showInformationMessage('当前项目没有正在运行的 Old8Lang 解释会话。');
        return;
    }

    const root = activeProjectRootForSessions();
    for (const [key, session] of [...interpreterSessions.entries()]) {
        if (!root || key.startsWith(`${root}|`)) {
            session.dispose('用户停止了 Old8Lang 解释会话');
            interpreterSessions.delete(key);
        }
    }
    getSessionOutput().appendLine('>>> 解释会话已停止并回收进程');
}
