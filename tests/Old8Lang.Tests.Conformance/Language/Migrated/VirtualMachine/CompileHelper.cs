using Old8Lang.Bytecode;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine;

/// <summary>
/// 字节码编译辅助类
/// </summary>
public static class CompileHelper
{
    /// <summary>
    /// 将 Old8Lang 代码编译为字节码文件
    /// </summary>
    public static BytecodeFile CompileToBytecode(string code) =>
        MigratedHostInspection.CompileBytecode(code);
}
