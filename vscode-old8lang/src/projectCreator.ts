import { resolveTool } from './resolution';

export type TemplateParameterType = 'bool' | 'int' | 'string';

export interface TemplateParameterInfo {
    name: string;
    type: TemplateParameterType;
    default: boolean | number | string;
    description: string;
    min?: number | null;
    max?: number | null;
    choices?: string[];
}

export interface TemplateListItem {
    shortName: string;
    name: string;
    description: string;
    source: string;
    sourceKind: string;
    packageId: string;
    version: string;
    runtimeRequirement?: string;
    parameters: TemplateParameterInfo[];
}

export interface TemplateListPayload {
    templates: TemplateListItem[];
    warnings: string[];
}

export interface CliResolutionOptions {
    compilerPath?: string;
    compilerProject?: string;
    compilerProjectConfigured?: boolean;
    repositoryRoot?: string;
    dotnetPath?: string;
    workspaceRoot?: string;
    searchRoots?: string[];
    bundledDir?: string;
    pathEnv?: string;
    workingDirectory?: string;
}

export interface CliInvocation {
    command: string;
    args: string[];
    cwd: string | undefined;
}

const RESERVED_DEVICE_NAMES = new Set([
    'CON', 'PRN', 'AUX', 'NUL',
    'COM1', 'COM2', 'COM3', 'COM4', 'COM5', 'COM6', 'COM7', 'COM8', 'COM9',
    'LPT1', 'LPT2', 'LPT3', 'LPT4', 'LPT5', 'LPT6', 'LPT7', 'LPT8', 'LPT9'
]);

/**
 * 校验项目名（与 Old8Lang.ProjectSystem.Templates.TemplateValidator 规则一致）
 */
export function validateProjectName(name: string): string | undefined {
    if (!name || !name.trim() || name !== name.trim()) {
        return '项目名称不能为空且不能包含首尾空白。';
    }

    if (name.length > 128) {
        return '项目名称过长（最多 128 个字符）。';
    }

    if (name.includes('/') || name.includes('\\') || name.includes(':')) {
        return '项目名称不能包含路径分隔符或冒号。';
    }

    if (/^\.+$/.test(name) || name.endsWith('.')) {
        return '项目名称不能为纯点或以点结尾。';
    }

    const baseName = name.split('.')[0].toUpperCase();
    if (RESERVED_DEVICE_NAMES.has(name.toUpperCase()) || RESERVED_DEVICE_NAMES.has(baseName)) {
        return `项目名称 "${name}" 是跨平台保留设备名，请更换名称。`;
    }

    // 允许 Unicode 字母、数字、点、连字符、下划线
    if (!/^[\p{L}\p{N}._-]+$/u.test(name)) {
        return '项目名称仅允许字母、数字、点(.)、连字符(-)和下划线(_)。';
    }

    return undefined;
}

/**
 * 校验整数型模板参数（严格十进制 + min/max）
 */
export function validateIntParameter(raw: string, param: TemplateParameterInfo): string | undefined {
    const trimmed = raw.trim();
    if (!/^-?\d+$/.test(trimmed)) {
        return `参数 --${param.name} 需要十进制整数。`;
    }

    const value = Number.parseInt(trimmed, 10);
    if (!Number.isSafeInteger(value)) {
        return `参数 --${param.name} 超出有效整数范围。`;
    }

    if (param.min !== undefined && param.min !== null && value < param.min) {
        return `参数 --${param.name} 不能小于 ${param.min}。`;
    }

    if (param.max !== undefined && param.max !== null && value > param.max) {
        return `参数 --${param.name} 不能大于 ${param.max}。`;
    }

    return undefined;
}

/**
 * 解析 `old8lang new list --json` 的标准输出（容忍 dotnet run 前置编译日志）
 */
export function parseTemplateListJson(stdout: string): TemplateListPayload {
    const firstBrace = stdout.indexOf('{');
    const lastBrace = stdout.lastIndexOf('}');
    if (firstBrace < 0 || lastBrace <= firstBrace) {
        throw new Error('CLI 未返回有效的模板列表 JSON。');
    }

    const jsonText = stdout.slice(firstBrace, lastBrace + 1);
    const parsed = JSON.parse(jsonText) as Partial<TemplateListPayload>;
    if (!Array.isArray(parsed.templates)) {
        throw new Error('模板列表 JSON 缺少 templates 数组。');
    }

    return {
        templates: parsed.templates,
        warnings: Array.isArray(parsed.warnings) ? parsed.warnings : []
    };
}

/**
 * 构造 `old8lang new <shortName> -n <name> -o <targetDir> [params...]` 参数数组
 */
export function buildNewProjectArgs(
    shortName: string,
    projectName: string,
    targetDir: string,
    paramValues: Record<string, boolean | string>
): string[] {
    const args: string[] = ['new', shortName, '-n', projectName, '-o', targetDir];

    for (const [key, value] of Object.entries(paramValues)) {
        if (typeof value === 'boolean') {
            if (value) {
                args.push(`--${key}`);
            }
        } else {
            args.push(`--${key}`, value);
        }
    }

    return args;
}

/**
 * 根据扩展配置解析 Old8Lang CLI 调用命令（支持 compiler.path 指向可执行文件/.dll 或 dotnet run --project）
 */
export function buildCliInvocation(
    options: CliResolutionOptions,
    cliArgs: string[]
): CliInvocation {
    const dotnet = (options.dotnetPath ?? '').trim() || 'dotnet';
    const root = options.workspaceRoot;
    const searchRoots = options.searchRoots && options.searchRoots.length > 0
        ? options.searchRoots
        : (root ? [root] : []);

    const tool = resolveTool({
        kind: 'cli',
        explicitPath: options.compilerPath ?? '',
        explicitProject: options.compilerProject ?? '',
        explicitProjectConfigured: options.compilerProjectConfigured ?? Boolean((options.compilerPath ?? '').trim() === '' && (options.compilerProject ?? '').trim() !== ''),
        dotnetPath: dotnet,
        bundledDir: options.bundledDir,
        pathEnv: options.pathEnv ?? process.env.PATH ?? '',
        searchRoots,
        workingDirectory: options.workingDirectory ?? root,
        repositoryRootOverride: options.repositoryRoot ?? ''
    });

    if (!tool.isAvailable) {
        throw new Error(tool.error ?? 'Old8Lang CLI 不可用。');
    }

    return {
        command: tool.command!,
        args: [...tool.prefixArgs, ...cliArgs],
        cwd: options.workingDirectory ?? root
    };
}
