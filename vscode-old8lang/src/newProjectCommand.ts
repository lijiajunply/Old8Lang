import * as cp from 'child_process';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import * as vscode from 'vscode';
import {
    buildCliInvocation,
    buildNewProjectArgs,
    CliInvocation,
    parseTemplateListJson,
    TemplateListItem,
    validateIntParameter,
    validateProjectName
} from './projectCreator';

let projectOutput: vscode.OutputChannel | undefined;

function getProjectOutput(): vscode.OutputChannel {
    if (!projectOutput) {
        projectOutput = vscode.window.createOutputChannel('Old8Lang Project');
    }

    return projectOutput;
}

function resolveCli(cliArgs: string[], workingDirectory?: string): CliInvocation {
    const config = vscode.workspace.getConfiguration('old8lang');
    const workspaceRoot = vscode.workspace.workspaceFolders?.[0]?.uri.fsPath;
    const invocation = buildCliInvocation({
        compilerPath: config.get<string>('compiler.path') ?? '',
        compilerProject: config.get<string>('compiler.project') ?? 'apps/Old8Lang.App',
        dotnetPath: config.get<string>('dotnet.path') ?? 'dotnet',
        workspaceRoot
    }, cliArgs);

    return {
        ...invocation,
        cwd: workingDirectory ?? invocation.cwd ?? os.homedir()
    };
}

function execCli(invocation: CliInvocation, token?: vscode.CancellationToken): Promise<{ exitCode: number; stdout: string; stderr: string }> {
    return new Promise((resolve, reject) => {
        const child = cp.spawn(invocation.command, invocation.args, {
            cwd: invocation.cwd,
            shell: process.platform === 'win32'
        });

        let stdout = '';
        let stderr = '';

        const cancellation = token?.onCancellationRequested(() => {
            child.kill();
        });

        child.stdout?.on('data', (chunk: Buffer) => {
            stdout += chunk.toString('utf8');
        });
        child.stderr?.on('data', (chunk: Buffer) => {
            stderr += chunk.toString('utf8');
        });

        child.on('error', err => {
            cancellation?.dispose();
            reject(err);
        });

        child.on('close', code => {
            cancellation?.dispose();
            resolve({ exitCode: code ?? 1, stdout, stderr });
        });
    });
}

export async function runNewProjectWizard(): Promise<void> {
    // 1. 拉取模板列表（内置 + 用户本地已安装）
    let templates: TemplateListItem[];
    try {
        const listResult = await vscode.window.withProgress({
            location: vscode.ProgressLocation.Notification,
            title: 'Old8Lang: 正在加载项目模板列表…',
            cancellable: true
        }, (_progress, token) => execCli(resolveCli(['new', 'list', '--json']), token));

        if (listResult.exitCode !== 0) {
            const detail = (listResult.stderr || listResult.stdout).trim();
            void vscode.window.showErrorMessage(
                `加载 Old8Lang 项目模板失败（退出码 ${listResult.exitCode}）：${detail || '请检查 old8lang.compiler.path 配置。'}`);
            return;
        }

        const payload = parseTemplateListJson(listResult.stdout);
        templates = payload.templates;
        if (payload.warnings.length > 0) {
            getProjectOutput().appendLine(`[警告] ${payload.warnings.join('；')}`);
        }
    } catch (error) {
        void vscode.window.showErrorMessage(
            `无法调用 Old8Lang CLI：${error instanceof Error ? error.message : String(error)}。请检查 old8lang.compiler.path 或 old8lang.dotnet.path 设置。`);
        return;
    }

    if (templates.length === 0) {
        void vscode.window.showWarningMessage('未找到可用的 Old8Lang 项目模板。');
        return;
    }

    // 2. 选择模板
    const pickedTemplate = await vscode.window.showQuickPick(
        templates.map(tpl => ({
            label: tpl.name,
            description: `${tpl.shortName} · ${tpl.source} (${tpl.version})`,
            detail: tpl.runtimeRequirement
                ? `${tpl.description} — ${tpl.runtimeRequirement}`
                : tpl.description,
            template: tpl
        })),
        {
            title: 'Old8Lang: 新建项目 (1/4) - 选择模板',
            placeHolder: '选择要使用的项目模板',
            matchOnDescription: true,
            matchOnDetail: true
        }
    );
    if (!pickedTemplate) {
        return;
    }

    const selected = pickedTemplate.template;

    // 3. 输入项目名称
    const projectName = await vscode.window.showInputBox({
        title: `Old8Lang: 新建项目 (2/4) - 输入项目名称 (${selected.shortName})`,
        prompt: '请输入项目名称（允许字母、数字、点、连字符与下划线）',
        value: selected.shortName === 'webapi' ? 'HelloApi'
            : selected.shortName === 'library' ? 'MyOld8Lib'
                : 'HelloWorld',
        validateInput: value => validateProjectName(value)
    });
    if (!projectName) {
        return;
    }

    // 4. 动态收集模板参数
    const paramValues: Record<string, boolean | string> = {};
    for (const param of selected.parameters ?? []) {
        if (param.type === 'bool') {
            const defaultYes = param.default === true;
            const choice = await vscode.window.showQuickPick(
                [
                    { label: '否', description: defaultYes ? '' : '默认', value: false },
                    { label: '是', description: defaultYes ? '默认' : '', value: true }
                ],
                {
                    title: `Old8Lang: 模板选项 --${param.name}`,
                    placeHolder: param.description || `是否启用 --${param.name}？`
                }
            );
            if (!choice) {
                return;
            }
            paramValues[param.name] = choice.value;
        } else if (param.type === 'int') {
            const rangeText = param.min != null || param.max != null
                ? `（范围 ${param.min ?? ''}..${param.max ?? ''}）`
                : '';
            const raw = await vscode.window.showInputBox({
                title: `Old8Lang: 模板选项 --${param.name}`,
                prompt: `${param.description || param.name}${rangeText}`,
                value: String(param.default),
                validateInput: v => validateIntParameter(v, param)
            });
            if (raw === undefined) {
                return;
            }
            paramValues[param.name] = raw.trim();
        } else if (param.choices && param.choices.length > 0) {
            const choice = await vscode.window.showQuickPick(
                param.choices.map(c => ({
                    label: c,
                    description: c === String(param.default) ? '默认' : ''
                })),
                {
                    title: `Old8Lang: 模板选项 --${param.name}`,
                    placeHolder: param.description || `请选择 --${param.name}`
                }
            );
            if (!choice) {
                return;
            }
            paramValues[param.name] = choice.label;
        } else {
            const raw = await vscode.window.showInputBox({
                title: `Old8Lang: 模板选项 --${param.name}`,
                prompt: param.description || `请输入 --${param.name}`,
                value: String(param.default ?? '')
            });
            if (raw === undefined) {
                return;
            }
            paramValues[param.name] = raw;
        }
    }

    // 5. 选择存放父目录
    const defaultFolder = vscode.workspace.workspaceFolders?.[0]?.uri ?? vscode.Uri.file(os.homedir());
    const selectedFolders = await vscode.window.showOpenDialog({
        title: 'Old8Lang: 新建项目 - 选择存放项目的父目录',
        openLabel: '选择此目录',
        canSelectFiles: false,
        canSelectFolders: true,
        canSelectMany: false,
        defaultUri: defaultFolder
    });
    if (!selectedFolders || selectedFolders.length === 0) {
        return;
    }

    const parentDir = selectedFolders[0].fsPath;
    const targetDir = path.join(parentDir, projectName.trim());

    if (fs.existsSync(targetDir)) {
        const stat = fs.statSync(targetDir);
        if (!stat.isDirectory() || fs.readdirSync(targetDir).length > 0) {
            void vscode.window.showErrorMessage(
                `目标路径 "${targetDir}" 已存在且不为空，请更换项目名或目录。`);
            return;
        }
    }

    // 6. 执行创建
    const cliArgs = buildNewProjectArgs(selected.shortName, projectName.trim(), targetDir, paramValues);
    const invocation = resolveCli(cliArgs, parentDir);
    const output = getProjectOutput();
    output.show(true);
    output.appendLine(`> ${invocation.command} ${invocation.args.join(' ')}`);

    let createResult: { exitCode: number; stdout: string; stderr: string };
    try {
        createResult = await vscode.window.withProgress({
            location: vscode.ProgressLocation.Notification,
            title: `Old8Lang: 正在创建项目 "${projectName}"…`,
            cancellable: true
        }, (_progress, token) => execCli(invocation, token));
    } catch (error) {
        void vscode.window.showErrorMessage(
            `创建项目失败：${error instanceof Error ? error.message : String(error)}`);
        return;
    }

    if (createResult.stdout) {
        output.appendLine(createResult.stdout.trimEnd());
    }
    if (createResult.stderr) {
        output.appendLine(createResult.stderr.trimEnd());
    }

    if (createResult.exitCode !== 0) {
        void vscode.window.showErrorMessage(
            `创建项目失败（退出码 ${createResult.exitCode}），详情请查看“Old8Lang Project”输出面板。`);
        return;
    }

    // 7. 询问打开方式
    const action = await vscode.window.showInformationMessage(
        `已成功创建 Old8Lang 项目 "${projectName}"。`,
        '在当前窗口打开',
        '在新窗口打开'
    );

    if (action === '在当前窗口打开') {
        await vscode.commands.executeCommand('vscode.openFolder', vscode.Uri.file(targetDir), { forceNewWindow: false });
    } else if (action === '在新窗口打开') {
        await vscode.commands.executeCommand('vscode.openFolder', vscode.Uri.file(targetDir), { forceNewWindow: true });
    }
}

export async function runInstallLocalTemplatePackage(): Promise<void> {
    const selectedFolders = await vscode.window.showOpenDialog({
        title: 'Old8Lang: 选择包含 o8templates.json 的本地模板包目录',
        openLabel: '安装模板包',
        canSelectFiles: false,
        canSelectFolders: true,
        canSelectMany: false
    });
    if (!selectedFolders || selectedFolders.length === 0) {
        return;
    }

    const packageDir = selectedFolders[0].fsPath;
    const invocation = resolveCli(['new', 'install', packageDir], path.dirname(packageDir));
    const output = getProjectOutput();
    output.show(true);
    output.appendLine(`> ${invocation.command} ${invocation.args.join(' ')}`);

    try {
        const result = await vscode.window.withProgress({
            location: vscode.ProgressLocation.Notification,
            title: 'Old8Lang: 正在安装本地模板包…',
            cancellable: true
        }, (_progress, token) => execCli(invocation, token));

        if (result.stdout) output.appendLine(result.stdout.trimEnd());
        if (result.stderr) output.appendLine(result.stderr.trimEnd());

        if (result.exitCode === 0) {
            void vscode.window.showInformationMessage('本地模板包安装成功，现在可以在“Old8Lang: 新建项目”中使用。');
        } else {
            void vscode.window.showErrorMessage(`安装模板包失败（退出码 ${result.exitCode}），详情请查看输出面板。`);
        }
    } catch (error) {
        void vscode.window.showErrorMessage(
            `安装模板包失败：${error instanceof Error ? error.message : String(error)}`);
    }
}
