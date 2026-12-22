namespace Old8Lang.Compiler;

/// <summary>
/// IL 后端的组合注册入口。
/// </summary>
/// <remarks>
/// Roslyn C# 转译后端不通过 Runtime 的 Visitor 工厂注册；保留该入口以兼容组合根的启动顺序。
/// </remarks>
public static class CompilerBackend
{
    /// <summary>注册 IL 后端。重复调用是幂等的。</summary>
    public static void Register()
    {
        // Roslyn 后端是纯编译管线，无需向 Runtime 注册 Visitor 工厂。
    }
}
