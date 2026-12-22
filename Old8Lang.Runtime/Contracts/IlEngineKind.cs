namespace Old8Lang.Runtime.Contracts;

/// <summary>IL 模式后端引擎选择。</summary>
public enum IlEngineKind
{
    /// <summary>基于 C# 14 转译与 Roslyn 编译的后端（唯一引擎）。</summary>
    RoslynCSharp
}
