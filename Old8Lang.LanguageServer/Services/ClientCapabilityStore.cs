namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 保存客户端在 initialize 阶段声明的能力，供请求期处理器（可能不是注册期的同一实例）读取。
/// </summary>
public sealed class ClientCapabilityStore
{
    public bool CodeActionDisabledSupport { get; set; }
    public bool CodeActionIsPreferredSupport { get; set; }
    public bool WorkspaceEditDocumentChanges { get; set; }
}
