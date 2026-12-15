import * as vscode from 'vscode';
import { ScopedOld8LangSettings, SettingsHost, SettingsSection } from './settings';

export type VscodeSettingsScope = vscode.Uri | vscode.TextDocument | vscode.WorkspaceFolder | undefined;

const host: SettingsHost<VscodeSettingsScope> = {
    get(section: string, scope?: VscodeSettingsScope): SettingsSection {
        return vscode.workspace.getConfiguration(section, scope) as unknown as SettingsSection;
    }
};

export function old8LangSettings(scope?: VscodeSettingsScope): ScopedOld8LangSettings<VscodeSettingsScope> {
    return new ScopedOld8LangSettings(host, scope);
}

export function old8LangSettingsForPath(
    targetPath: string | undefined,
    fallback?: VscodeSettingsScope
): ScopedOld8LangSettings<VscodeSettingsScope> {
    if (targetPath && targetPath.trim().length > 0) {
        return old8LangSettings(vscode.Uri.file(targetPath));
    }
    return old8LangSettings(fallback);
}
