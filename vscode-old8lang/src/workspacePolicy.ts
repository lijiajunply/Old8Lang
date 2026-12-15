export const UNTRUSTED_WORKSPACE_MESSAGE =
    '尚未信任当前工作区：仅允许受信工具的静态编辑，已禁止自动执行工作区程序、项目脚本、调试、性能分析、任务或安装模板。请先在 VS Code 中信任此工作区。';

export function isWorkspaceActionAllowed(isTrusted: boolean): boolean {
    return isTrusted;
}
