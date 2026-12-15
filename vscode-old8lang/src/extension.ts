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
import { isWorkspaceActionAllowed, UNTRUSTED_WORKSPACE_MESSAGE } from './workspacePolicy';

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

    context.subscriptions.push(
        vscode.workspace.onDidChangeConfiguration(event => {
            if (event.affectsConfiguration('old8lang')) {
                validateConfiguration();
                refreshContextStatus();
            }
        }),
        vscode.window.onDidChangeActiveTextEditor(() => refreshContextStatus()),
        vscode.workspace.onDidChangeWorkspaceFolders(() => refreshContextStatus()),
        vscode.workspace.onDidSaveTextDocument(() => refreshContextStatus()),
        vscode.workspace.onDidChangeTextDocument(event => {
            if (event.document.languageId === 'old8lang' || path.basename(event.document.fileName) === 'o8package.json') {
                refreshContextStatus();
            }
        }),
        vscode.commands.registerCommand('old8lang.showContext', showContextQuickPick),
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

    startClient();
}

export function deactivate(): Thenable<void> | undefined {
    if (!client) {
        return undefined;
    }

    const running = client;
    client = undefined;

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

    client.start().catch(err => {
        client = undefined;
        void vscode.window.showErrorMessage(
            `Old8Lang Language Server 启动失败：${err?.message ?? err}`);
    });
}

async function restartClient(): Promise<void> {
    const current = client;
    client = undefined;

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
            new vscode.ShellExecution(invocation.command, args, { cwd: invocation.cwd }),
            []);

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
