import { resolveTool, ToolKind, ToolResolution } from './resolution';

export interface ToolSettingsReader {
    get<T>(key: string): T | undefined;
    get<T>(key: string, defaultValue: T): T;
    getTrimmed(key: string, fallback?: string): string;
    getGlobalTrimmed(key: string, fallback?: string): string;
    isExplicitlyConfigured(key: string): boolean;
    getDotnetPath(): string;
}

export interface ExtensionToolResolutionInput {
    kind: ToolKind;
    isTrusted: boolean;
    settings: ToolSettingsReader;
    bundledDir?: string;
    pathEnv?: string;
    workspaceRoots?: string[];
    workingDirectory?: string;
}

export function resolveExtensionTool(input: ExtensionToolResolutionInput): ToolResolution {
    const isCli = input.kind === 'cli';
    const prefix = isCli ? 'compiler' : 'languageServer';
    const projectDefault = isCli ? 'apps/Old8Lang.App' : 'Old8Lang.LanguageServer';

    if (!input.isTrusted) {
        return resolveTool({
            kind: input.kind,
            explicitPath: input.settings.getGlobalTrimmed(`${prefix}.path`),
            explicitProject: '',
            explicitProjectConfigured: false,
            dotnetPath: input.settings.getGlobalTrimmed('dotnet.path') || 'dotnet',
            bundledDir: input.bundledDir,
            pathEnv: '',
            searchRoots: [],
            workingDirectory: undefined,
            repositoryRootOverride: '',
            trustedToolSourcesOnly: true
        });
    }

    return resolveTool({
        kind: input.kind,
        explicitPath: input.settings.get<string>(`${prefix}.path`) ?? '',
        explicitProject: input.settings.getTrimmed(`${prefix}.project`, projectDefault),
        explicitProjectConfigured: input.settings.isExplicitlyConfigured(`${prefix}.project`),
        dotnetPath: input.settings.getDotnetPath(),
        bundledDir: input.bundledDir,
        pathEnv: input.pathEnv ?? '',
        searchRoots: input.workspaceRoots ?? [],
        workingDirectory: input.workingDirectory,
        repositoryRootOverride: input.settings.get<string>('repositoryRoot') ?? ''
    });
}
