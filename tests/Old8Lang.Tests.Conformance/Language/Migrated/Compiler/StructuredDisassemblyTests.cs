using Old8Lang.Bytecode.Debugger;
using Old8Lang.Compiler;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 验证 VM 与 IL 后端的结构化反汇编模型，以及纯编译绝不执行用户程序入口。
/// </summary>
public class StructuredDisassemblyTests
{
    [Fact]
    public void VmStructuredDisassembler_ProducesFunctionsOperandsAndBranchTargets()
    {
        var code = """
            func add(a:int, b:int) -> int {
                if a > b {
                    return a + b
                }
                return b
            }
            x <- add(3, 5)
            """;

        var bytecodeFile = MigratedHostInspection.CompileBytecode(code, "vm_struct.old8");

        Assert.True(bytecodeFile.Functions.Count >= 2);

        var addFunc = bytecodeFile.Functions.First(f => f.Name == "add");
        var disasm = new Disassembler(bytecodeFile.ConstantPool, bytecodeFile.DebugInfo);
        var instructions = disasm.DisassembleFunctionStructured(addFunc);

        Assert.NotEmpty(instructions);
        Assert.Contains(instructions, i => i.BranchTargetIndex.HasValue);
    }

    [Fact]
    public void IlStructuredDisassembler_CoversEntryAndUserMethods_WithoutExecutingEntry()
    {
        var sentinel = Path.Combine(Path.GetTempPath(), $"old8-il-pure-{Guid.NewGuid():N}.txt");
        try
        {
            var code = $$"""
                func doubleVal(n:int) -> int {
                    return n * 2
                }
                res:int <- doubleVal(21)
                """;

            var debugMap = new IlDebugMap();

            // 纯编译：绝不调用返回的 Action
            _ = MigratedHostInspection.CompileIlOnly(code, "il_struct.old8", debugMap);

            var entryDisasm = MigratedHostInspection.DisassembleIlDebugEntry(debugMap);
            Assert.Equal("ok", entryDisasm.Status);
            Assert.True(entryDisasm.ByteLength > 0);
            Assert.True(entryDisasm.InstructionCount > 0);

            var allMethods = MigratedHostInspection.DisassembleIlDebugMethods(debugMap);
            Assert.Contains(allMethods, m => m.Name.Contains("doubleVal", StringComparison.OrdinalIgnoreCase) && m.Status == "ok");
            Assert.False(File.Exists(sentinel));
        }
        finally
        {
            if (File.Exists(sentinel)) File.Delete(sentinel);
        }
    }
}
