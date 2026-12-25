export const UNTRUSTED_WORKSPACE_MESSAGE =
    '尚未信任当前工作区：仅允许受信工具的静态编辑，已禁止自动执行工作区程序、项目脚本、调试、性能分析、任务或安装模板。请先在 VS Code 中信任此工作区。';

/** 语言服务器只在这些目录中运行 DSL 插件；每次发送完整列表，空列表表示全部不信任。 */
export function workspaceTrustPayload(isTrusted: boolean, roots: string[]): { trustedRoots: string[] } {
    return { trustedRoots: isTrusted ? roots : [] };
}

export function isWorkspaceActionAllowed(isTrusted: boolean): boolean {
    return isTrusted;
}
