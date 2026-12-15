import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';

export type ExecutionMode = 'interpreter' | 'il' | 'vm';
export type CompilerMode = ExecutionMode | 'check';
export type ToolKind = 'cli' | 'lsp';
export type ToolSource = 'explicit' | 'bundled' | 'path' | 'repository';

export interface ToolResolution {
    kind: ToolKind;
    source?: ToolSource;
    command?: string;
    prefixArgs: string[];
    resolvedPath?: string;
    error?: string;
    isAvailable: boolean;
    displayPath: string;
    sourceLabel: string;
    summary: string;
}

export interface ToolResolveOptions {
    kind: ToolKind;
    explicitPath?: string;
    explicitProject?: string;
    explicitProjectConfigured?: boolean;
    dotnetPath?: string;
    bundledDir?: string;
    pathEnv?: string;
    searchRoots?: string[];
    workingDirectory?: string;
    repositoryRootOverride?: string;
    /**
     * 未信任工作区模式：只允许用户级显式工具路径（绝对路径）与随附工具，
     * 跳过源码工程、PATH 与工作区/当前进程目录的自动探测。
     */
    trustedToolSourcesOnly?: boolean;
    platform?: NodeJS.Platform;
    fileExists?: (candidate: string) => boolean;
    isExecutable?: (candidate: string) => boolean;
}

export interface ProjectEnvironment {
    runtime?: string;
    env: Record<string, string>;
}

export interface ProjectContext {
    kind: 'project' | 'folder' | 'singleFile';
    rootDirectory: string;
    configPath?: string;
    configError?: string;
    projectName?: string;
    main?: string;
    runtime?: string;
    environments: Record<string, ProjectEnvironment>;
    environmentNames: string[];
    scripts: Record<string, string>;
}

export interface ProjectContextResolution {
    context?: ProjectContext;
    requiresTargetSelection: boolean;
    candidateRoots: string[];
    error?: string;
}

export interface ProjectContextOptions {
    documentPath?: string;
    workspaceRoots: string[];
    selectedWorkspaceRoot?: string;
    fileExists?: (candidate: string) => boolean;
    readFile?: (candidate: string) => string;
}

export interface CliInvocationPlan {
    command: string;
    args: string[];
    cwd: string;
    tool: ToolResolution;
    displayName: string;
    sourceLabel: string;
}

const SOURCE_LABELS: Record<ToolSource, string> = {
    explicit: '显式配置',
    bundled: '随附工具',
    path: 'PATH',
    repository: '开发仓库'
};

const VALID_MODES = new Set(['interpreter', 'il', 'vm', 'check']);

function defaultFileExists(candidate: string): boolean {
    try {
        return fs.statSync(candidate).isFile();
    } catch {
        return false;
    }
}

function defaultIsExecutable(candidate: string): boolean {
    try {
        const stat = fs.statSync(candidate);
        if (!stat.isFile()) {
            return false;
        }
        if (process.platform === 'win32') {
            return true;
        }
        fs.accessSync(candidate, fs.constants.X_OK);
        return true;
    } catch {
        return false;
    }
}

function fromFile(kind: ToolKind, source: ToolSource, filePath: string, dotnet: string): ToolResolution {
    const resolved = path.resolve(filePath);
    if (resolved.toLowerCase().endsWith('.dll')) {
        return makeResolution(kind, source, dotnet, [resolved], resolved);
    }
    return makeResolution(kind, source, resolved, [], resolved);
}

function makeResolution(
    kind: ToolKind,
    source: ToolSource | undefined,
    command: string | undefined,
    prefixArgs: string[],
    resolvedPath: string | undefined,
    error?: string
): ToolResolution {
    const isAvailable = !error && !!command && command.trim().length > 0;
    const sourceLabel = source ? SOURCE_LABELS[source] : '未解析';
    const displayPath = resolvedPath ?? command ?? '(未找到)';
    return {
        kind,
        source,
        command,
        prefixArgs,
        resolvedPath,
        error,
        isAvailable,
        displayPath,
        sourceLabel,
        summary: isAvailable ? `${sourceLabel}: ${displayPath}` : `不可用: ${error ?? '未找到工具'}`
    };
}

function unavailable(kind: ToolKind, error: string): ToolResolution {
    return makeResolution(kind, undefined, undefined, [], undefined, error);
}

export function findRepositoryRoot(searchRoots: string[], override?: string, fileExists = defaultFileExists): string | undefined {
    if (override && override.trim()) {
        const full = path.resolve(override.trim());
        return fs.existsSync(full) ? full : undefined;
    }

    const roots = searchRoots.filter(root => !!root && root.trim().length > 0);
    roots.push(process.cwd());
    for (const start of roots) {
        let dir = path.resolve(start);
        while (true) {
            if (fileExists(path.join(dir, 'Old8Lang.slnx'))) {
                return dir;
            }
            const parent = path.dirname(dir);
            if (parent === dir) {
                break;
            }
            dir = parent;
        }
    }

    return undefined;
}

function resolveRepository(
    options: ToolResolveOptions,
    assemblyName: string,
    relativeProjectDir: string,
    dotnet: string
): ToolResolution | undefined {
    const repoRoot = findRepositoryRoot(options.searchRoots ?? [], options.repositoryRootOverride, options.fileExists);
    if (!repoRoot) {
        return undefined;
    }

    const exeName = (options.platform ?? process.platform) === 'win32' ? `${assemblyName}.exe` : assemblyName;
    const configs = process.env.NODE_ENV === 'production' ? ['Release', 'Debug'] : ['Debug', 'Release'];
    for (const config of configs) {
        const binDir = path.join(repoRoot, relativeProjectDir, 'bin', config, 'net10.0');
        const dll = path.join(binDir, `${assemblyName}.dll`);
        if ((options.fileExists ?? defaultFileExists)(dll)) {
            return fromFile(options.kind, 'repository', dll, dotnet);
        }
        const exe = path.join(binDir, exeName);
        if ((options.fileExists ?? defaultFileExists)(exe)) {
            return fromFile(options.kind, 'repository', exe, dotnet);
        }
    }

    const projectDir = path.join(repoRoot, relativeProjectDir);
    const csproj = path.join(projectDir, `${assemblyName}.csproj`);
    if (fs.existsSync(projectDir) || (options.fileExists ?? defaultFileExists)(csproj)) {
        const args = ['run', '--no-build', '--project', projectDir, '--'];
        return makeResolution(options.kind, 'repository', dotnet, args, projectDir);
    }

    return undefined;
}

function resolveBundled(options: ToolResolveOptions, assemblyName: string, dotnet: string): ToolResolution | undefined {
    if (!options.bundledDir) {
        return undefined;
    }

    const platform = options.platform ?? process.platform;
    const exeName = platform === 'win32' ? `${assemblyName}.exe` : assemblyName;
    const candidates = [
        path.join(options.bundledDir, exeName),
        path.join(options.bundledDir, `${assemblyName}.dll`)
    ];
    for (const candidate of candidates) {
        if (candidate.toLowerCase().endsWith('.dll')) {
            if ((options.fileExists ?? defaultFileExists)(candidate)) {
                return fromFile(options.kind, 'bundled', candidate, dotnet);
            }
        } else if ((options.isExecutable ?? defaultIsExecutable)(candidate)) {
            return fromFile(options.kind, 'bundled', candidate, dotnet);
        }
    }

    return undefined;
}

function resolveFromPath(options: ToolResolveOptions, dotnet: string): ToolResolution | undefined {
    if (options.kind !== 'cli') {
        return undefined;
    }

    const pathValue = options.pathEnv ?? process.env.PATH ?? '';
    if (!pathValue.trim()) {
        return undefined;
    }

    const platform = options.platform ?? process.platform;
    const names = platform === 'win32'
        ? ['old8lang.exe', 'old8lang.cmd', 'old8lang.bat']
        : ['old8lang'];
    for (const directory of pathValue.split(path.delimiter).map(p => p.trim()).filter(Boolean)) {
        for (const name of names) {
            const candidate = path.join(directory, name);
            if ((options.isExecutable ?? defaultIsExecutable)(candidate)) {
                return fromFile('cli', 'path', candidate, dotnet);
            }
        }
    }

    return undefined;
}

export function resolveTool(options: ToolResolveOptions): ToolResolution {
    const dotnet = (options.dotnetPath ?? '').trim() || 'dotnet';
    const kind = options.kind;
    const trustedOnly = options.trustedToolSourcesOnly === true;
    const toolName = kind === 'cli' ? 'Old8Lang CLI' : 'Language Server';

    const explicitPath = (options.explicitPath ?? '').trim();
    if (explicitPath) {
        if (trustedOnly && !path.isAbsolute(explicitPath)) {
            return unavailable(kind,
                `当前工作区尚未受信任，用户级显式配置的 ${toolName} 路径必须是绝对路径：${explicitPath}。`);
        }
        if ((options.fileExists ?? defaultFileExists)(explicitPath)) {
            return fromFile(kind, 'explicit', explicitPath, dotnet);
        }
        return unavailable(kind,
            `显式配置的 ${kind === 'cli' ? 'CLI' : 'LSP'} 路径不存在：${explicitPath}。请修复设置中的工具路径，或清空后重新自动探测。`);
    }

    if (!trustedOnly && options.explicitProjectConfigured && options.explicitProject?.trim()) {
        const base = (options.searchRoots ?? [])[0] ?? options.workingDirectory ?? process.cwd();
        const project = options.explicitProject.trim();
        const projectPath = path.isAbsolute(project) ? project : path.join(base, project);
        if (!fs.existsSync(projectPath)) {
            return unavailable(kind,
                `显式配置的源码工程路径不存在：${projectPath}。请修复 old8lang.${kind === 'cli' ? 'compiler' : 'languageServer'}.project，或清空后重新自动探测。`);
        }
        return makeResolution(kind, 'repository', dotnet, ['run', '--no-build', '--project', projectPath, '--'], projectPath);
    }

    const assemblyName = kind === 'cli' ? 'Old8Lang.App' : 'Old8Lang.LanguageServer';
    const projectDir = kind === 'cli' ? path.join('apps', 'Old8Lang.App') : 'Old8Lang.LanguageServer';

    const bundled = resolveBundled(options, assemblyName, dotnet);
    if (bundled) {
        return bundled;
    }

    if (!trustedOnly) {
        const onPath = resolveFromPath(options, dotnet);
        if (onPath) {
            return onPath;
        }
    }

    if (trustedOnly) {
        return unavailable(kind,
            `当前工作区尚未受信任，仅允许使用用户级显式配置的绝对工具路径或随附 ${toolName}；已跳过工作区、工作目录与源码仓库自动探测。`);
    }

    if (options.repositoryRootOverride && options.repositoryRootOverride.trim() &&
        !fs.existsSync(path.resolve(options.repositoryRootOverride.trim()))) {
        return unavailable(kind,
            `显式配置的源码仓库目录不存在：${options.repositoryRootOverride}。请修复设置或清空后重新自动探测。`);
    }

    const repository = resolveRepository(options, assemblyName, projectDir, dotnet);
    if (repository) {
        return repository;
    }

    return unavailable(kind,
        `未找到 ${kind === 'cli' ? 'Old8Lang CLI' : 'Old8Lang Language Server'}。请安装 old8lang 并确保它在 PATH 中，或在设置中指定有效的工具路径。`);
}

export function parseExecutionMode(value: string | null | undefined): ExecutionMode | undefined {
    const normalized = (value ?? '').trim().toLowerCase();
    if (!normalized) {
        return undefined;
    }
    if (normalized === 'vm' || normalized === 'bytecode') {
        return 'vm';
    }
    if (normalized === 'il' || normalized === 'compiler' || normalized === 'compile' || normalized === 'c') {
        return 'il';
    }
    return 'interpreter';
}

function lineColumnAt(text: string, offset: number): { line: number; column: number } {
    const safeOffset = Math.max(0, Math.min(offset, text.length));
    let line = 1;
    let column = 1;
    for (let i = 0; i < safeOffset; i++) {
        if (text[i] === '\n') {
            line++;
            column = 1;
        } else {
            column++;
        }
    }
    return { line, column };
}

function extractJsonErrorPosition(error: unknown, text: string): { message: string; line?: number; column?: number } {
    const message = error instanceof Error ? error.message : String(error);
    const positionMatch = /position\s+(\d+)/i.exec(message);
    const lineColumnMatch = /line\s+(\d+)\s+column\s+(\d+)/i.exec(message);
    if (lineColumnMatch) {
        return { message, line: Number(lineColumnMatch[1]), column: Number(lineColumnMatch[2]) };
    }
    if (positionMatch) {
        const loc = lineColumnAt(text, Number(positionMatch[1]));
        return { message, line: loc.line, column: loc.column };
    }
    return { message };
}

function loadProjectState(
    projectRoot: string,
    configPath: string,
    fileExists: (candidate: string) => boolean,
    readFile: (candidate: string) => string
): ProjectContext {
    const base: ProjectContext = {
        kind: 'project',
        rootDirectory: projectRoot,
        configPath,
        environments: {},
        environmentNames: [],
        scripts: {}
    };

    let text: string;
    try {
        text = readFile(configPath);
    } catch (error) {
        base.configError = `无法读取项目配置文件：${configPath}（${error instanceof Error ? error.message : String(error)}）`;
        return base;
    }

    let parsed: any;
    try {
        parsed = JSON.parse(text);
    } catch (error) {
        const info = extractJsonErrorPosition(error, text);
        const location = info.line ? `第 ${info.line} 行第 ${info.column ?? 1} 列` : '';
        base.configError = `无法解析项目配置文件：${configPath}${location ? `（${location}）` : ''}：${info.message}`;
        return base;
    }

    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
        base.configError = `项目配置文件不是有效的 JSON 对象：${configPath}`;
        return base;
    }

    const old8lang = parsed.old8lang && typeof parsed.old8lang === 'object' ? parsed.old8lang : {};
    const projectName = typeof parsed.name === 'string'
        ? parsed.name
        : (typeof parsed.projectName === 'string' ? parsed.projectName : undefined);
    const environments: Record<string, ProjectEnvironment> = {};
    if (old8lang.environments && typeof old8lang.environments === 'object' && !Array.isArray(old8lang.environments)) {
        for (const [name, raw] of Object.entries(old8lang.environments)) {
            if (!raw || typeof raw !== 'object') continue;
            const envConfig = raw as Record<string, unknown>;
            const env: Record<string, string> = {};
            const rawEnv = envConfig.env;
            if (rawEnv && typeof rawEnv === 'object' && !Array.isArray(rawEnv)) {
                for (const [key, value] of Object.entries(rawEnv as Record<string, unknown>)) {
                    if (value !== undefined && value !== null) {
                        env[key] = String(value);
                    }
                }
            }
            environments[name] = {
                runtime: typeof envConfig.runtime === 'string' ? envConfig.runtime : undefined,
                env
            };
        }
    }

    const scripts: Record<string, string> = {};
    for (const source of [parsed.scripts, old8lang.scripts]) {
        if (!source || typeof source !== 'object' || Array.isArray(source)) continue;
        for (const [name, value] of Object.entries(source as Record<string, unknown>)) {
            if (typeof value === 'string') {
                scripts[name] = value;
            }
        }
    }

    return {
        ...base,
        projectName,
        main: typeof parsed.main === 'string' ? parsed.main : (typeof old8lang.main === 'string' ? old8lang.main : undefined),
        runtime: typeof old8lang.runtime === 'string' ? old8lang.runtime : undefined,
        environments,
        environmentNames: Object.keys(environments),
        scripts
    };
}

function isWithin(child: string, parent: string): boolean {
    const relative = path.relative(path.resolve(parent), path.resolve(child));
    return relative === '' || (!relative.startsWith('..') && !path.isAbsolute(relative));
}

export function resolveProjectContext(options: ProjectContextOptions): ProjectContextResolution {
    const fileExists = options.fileExists ?? defaultFileExists;
    const readFile = options.readFile ?? ((candidate: string) => fs.readFileSync(candidate, 'utf8'));
    const roots = options.workspaceRoots.filter(r => !!r && r.trim().length > 0).map(r => path.resolve(r));

    if (!options.documentPath) {
        if (roots.length === 0) {
            return { requiresTargetSelection: false, candidateRoots: [], error: '未打开工作区或文档，无法解析项目目标。' };
        }
        if (roots.length > 1 && !options.selectedWorkspaceRoot) {
            return {
                requiresTargetSelection: true,
                candidateRoots: roots,
                error: '当前窗口包含多个工作区，请选择目标项目。'
            };
        }
        const root = options.selectedWorkspaceRoot ? path.resolve(options.selectedWorkspaceRoot) : roots[0];
        const configPath = path.join(root, 'o8package.json');
        if (fileExists(configPath)) {
            return { requiresTargetSelection: false, candidateRoots: [root], context: loadProjectState(root, configPath, fileExists, readFile) };
        }
        return {
            requiresTargetSelection: false,
            candidateRoots: [root],
            context: { kind: 'folder', rootDirectory: root, environments: {}, environmentNames: [], scripts: {} }
        };
    }

    const documentPath = path.resolve(options.documentPath);
    const documentDirectory = fileExists(documentPath) || !path.extname(documentPath)
        ? path.dirname(documentPath)
        : path.dirname(documentPath);
    const containingRoot = roots.find(root => isWithin(documentPath, root));

    if (containingRoot) {
        let dir = documentDirectory;
        while (true) {
            const configPath = path.join(dir, 'o8package.json');
            if (fileExists(configPath)) {
                return {
                    requiresTargetSelection: false,
                    candidateRoots: [containingRoot],
                    context: loadProjectState(dir, configPath, fileExists, readFile)
                };
            }
            if (path.resolve(dir) === path.resolve(containingRoot)) {
                break;
            }
            const parent = path.dirname(dir);
            if (parent === dir) {
                break;
            }
            dir = parent;
        }
        return {
            requiresTargetSelection: false,
            candidateRoots: [containingRoot],
            context: { kind: 'folder', rootDirectory: containingRoot, environments: {}, environmentNames: [], scripts: {} }
        };
    }

    let dir = documentDirectory;
    while (true) {
        const configPath = path.join(dir, 'o8package.json');
        if (fileExists(configPath)) {
            return {
                requiresTargetSelection: false,
                candidateRoots: [],
                context: loadProjectState(dir, configPath, fileExists, readFile)
            };
        }
        const parent = path.dirname(dir);
        if (parent === dir) {
            break;
        }
        dir = parent;
    }

    return {
        requiresTargetSelection: false,
        candidateRoots: [],
        context: { kind: 'singleFile', rootDirectory: documentDirectory, environments: {}, environmentNames: [], scripts: {} }
    };
}

export function resolveExecutionMode(
    context: ProjectContext,
    options: { explicitMode?: string; environment?: string; fallback?: ExecutionMode } = {}
): ExecutionMode {
    const explicit = (options.explicitMode ?? '').trim();
    if (explicit) {
        if (explicit === 'check') {
            return 'interpreter';
        }
        if (VALID_MODES.has(explicit)) {
            return explicit as ExecutionMode;
        }
        throw new Error(`无效的执行模式 "${explicit}"，应为 interpreter、il 或 vm。`);
    }

    if (options.environment) {
        const envRuntime = context.environments[options.environment]?.runtime;
        if (envRuntime) {
            return parseExecutionMode(envRuntime) ?? 'interpreter';
        }
    }

    if (context.runtime) {
        return parseExecutionMode(context.runtime) ?? 'interpreter';
    }

    return options.fallback ?? 'interpreter';
}

export function resolveEnvironmentVariables(context: ProjectContext, environment?: string): Record<string, string> {
    if (!environment) {
        return {};
    }
    const env = context.environments[environment]?.env;
    return env ? { ...env } : {};
}

export function buildToolSearchRoots(context: ProjectContext, workspaceRoots: string[]): string[] {
    const roots = [context.rootDirectory, ...workspaceRoots].filter(Boolean);
    return Array.from(new Set(roots));
}

export function buildCliInvocationPlan(
    tool: ToolResolution,
    mode: CompilerMode,
    filePath: string,
    context: ProjectContext,
    options: { environment?: string; extraArgs?: string[]; preprocessorSymbols?: string[] } = {}
): CliInvocationPlan {
    if (!tool.isAvailable || !tool.command) {
        throw new Error(tool.error ?? 'Old8Lang CLI 不可用。');
    }

    const flag = mode === 'check' ? '-s'
        : mode === 'il' ? '-il'
            : mode === 'vm' ? '-vm' : '-f';
    const args = [...tool.prefixArgs, flag, filePath];
    if (options.environment) {
        args.push('--env', options.environment);
    }
    for (const symbol of options.preprocessorSymbols ?? []) {
        args.push('-D', symbol);
    }
    if (options.extraArgs) {
        args.push(...options.extraArgs);
    }

    return {
        command: tool.command,
        args,
        cwd: context.rootDirectory,
        tool,
        displayName: `${tool.sourceLabel}: ${tool.displayPath}`,
        sourceLabel: '当前文件'
    };
}

export function buildTopLevelScriptInvocationPlan(
    tool: ToolResolution,
    context: ProjectContext,
    scriptName: string
): CliInvocationPlan {
    if (!tool.isAvailable || !tool.command) {
        throw new Error(tool.error ?? 'Old8Lang CLI 不可用。');
    }
    if (context.kind !== 'project') {
        throw new Error('只有包含 o8package.json 的项目可以运行顶层脚本。');
    }

    return {
        command: tool.command,
        args: [...tool.prefixArgs, 'run', scriptName],
        cwd: context.rootDirectory,
        tool,
        displayName: `${tool.sourceLabel}: ${tool.displayPath}`,
        sourceLabel: '由项目脚本决定执行模式'
    };
}

export function buildSessionInvocationPlan(
    tool: ToolResolution,
    context: ProjectContext
): CliInvocationPlan {
    if (!tool.isAvailable || !tool.command) {
        throw new Error(tool.error ?? 'Old8Lang CLI 不可用。');
    }

    return {
        command: tool.command,
        args: [...tool.prefixArgs, 'session'],
        cwd: context.rootDirectory,
        tool,
        displayName: `${tool.sourceLabel}: ${tool.displayPath}`,
        sourceLabel: '解释会话'
    };
}

export function formatProjectContextSummary(context: ProjectContext, mode: ExecutionMode, environment?: string): string {
    const name = context.projectName
        ?? (context.rootDirectory ? path.basename(context.rootDirectory) : '未打开项目');
    const envLabel = environment && environment.trim().length > 0 ? environment : '项目默认';
    const modeLabel = mode === 'vm' ? '虚拟机' : mode === 'il' ? 'IL' : '解释';
    return `${name} · ${envLabel} · ${modeLabel}`;
}
