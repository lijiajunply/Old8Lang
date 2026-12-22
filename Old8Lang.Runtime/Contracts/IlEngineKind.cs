namespace Old8Lang.Runtime.Contracts;

/// <summary>IL 模式后端引擎选择。</summary>
public enum IlEngineKind
{
    /// <summary>旧手写 System.Reflection.Emit 管线（R0–R4 默认）。</summary>
    LegacyEmit,

    /// <summary>基于 C# 14 转译与 Roslyn 编译的新后端。</summary>
    RoslynCSharp
}
