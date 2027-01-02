namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private readonly object _sessionKey;

    /// <summary>稳定的执行会话标识；同一主 VM 及其派生 worker 共享。</summary>
    public object? SessionKey => _sessionKey;
}
