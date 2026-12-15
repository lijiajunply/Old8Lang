import {
    CompilerMode,
    ExecutionMode,
    ProjectContext,
    resolveExecutionMode
} from './resolution';

export interface SettingsInspection {
    readonly globalValue?: unknown;
    readonly workspaceValue?: unknown;
    readonly workspaceFolderValue?: unknown;
}

export interface SettingsSection {
    get<T>(key: string): T | undefined;
    get<T>(key: string, defaultValue: T): T;
    inspect<T>(key: string): SettingsInspection | undefined;
    update?(key: string, value: unknown, target: unknown): Thenable<void>;
}

export interface SettingsHost<TScope = unknown> {
    get(section: string, scope?: TScope): SettingsSection;
}

const EXECUTION_MODES: readonly CompilerMode[] = ['interpreter', 'il', 'vm'];

/**
 * 按资源作用域读取 old8lang 设置。多根工作区必须传入目标文档或工作区目录的 URI，
 * 否则 `.vscode/settings.json` 的资源级配置不会生效。
 */
export class ScopedOld8LangSettings<TScope = unknown> {
    constructor(
        private readonly host: SettingsHost<TScope>,
        public readonly scope?: TScope
    ) {}

    private section(): SettingsSection {
        return this.host.get('old8lang', this.scope);
    }

    public get<T>(key: string): T | undefined;
    public get<T>(key: string, defaultValue: T): T;
    public get<T>(key: string, defaultValue?: T): T | undefined {
        if (defaultValue === undefined) {
            return this.section().get<T>(key);
        }
        return this.section().get<T>(key, defaultValue);
    }

    public inspect<T>(key: string): SettingsInspection | undefined {
        return this.section().inspect<T>(key);
    }

    public isExplicitlyConfigured(key: string): boolean {
        const inspected = this.inspect<unknown>(key);
        if (!inspected) return false;
        return [inspected.globalValue, inspected.workspaceValue, inspected.workspaceFolderValue]
            .some(value => typeof value === 'string' && value.trim().length > 0);
    }

    public getTrimmed(key: string, fallback = ''): string {
        const value = this.get<unknown>(key);
        const text = typeof value === 'string' ? value : fallback;
        return text.trim();
    }

    /** 只读取用户/全局配置项，忽略工作区与工作区文件夹提供的值。 */
    public getGlobal<T>(key: string): T | undefined {
        const inspected = this.inspect<T>(key);
        return inspected?.globalValue as T | undefined;
    }

    public getGlobalTrimmed(key: string, fallback = ''): string {
        const value = this.getGlobal<unknown>(key);
        const text = typeof value === 'string' ? value : fallback;
        return text.trim();
    }

    public getSelectedEnvironment(): string | undefined {
        const configured = this.getTrimmed('environment');
        return configured || undefined;
    }

    public getDotnetPath(): string {
        const configured = this.getTrimmed('dotnet.path');
        return configured || 'dotnet';
    }

    public getConfiguredMode(): CompilerMode {
        const configured = this.get<string>('compiler.mode', 'interpreter') ?? 'interpreter';
        return EXECUTION_MODES.includes(configured as CompilerMode)
            ? configured as CompilerMode
            : 'interpreter';
    }

    public getEffectiveMode(context: ProjectContext, explicitOverride?: string): ExecutionMode {
        const explicitMode = explicitOverride
            ?? (this.isExplicitlyConfigured('compiler.mode')
                ? this.get<string>('compiler.mode')
                : undefined);
        return resolveExecutionMode(context, {
            explicitMode,
            environment: this.getSelectedEnvironment(),
            fallback: 'interpreter'
        });
    }

    public async update(key: string, value: unknown, target: unknown): Promise<void> {
        const section = this.section();
        if (!section.update) {
            throw new Error('当前配置作用域不支持写入。');
        }
        await section.update(key, value, target);
    }
}
