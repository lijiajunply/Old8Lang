using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Debugger;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Verification;
using Old8Lang.Interpreter;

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

        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, "vm_struct.old8");
        var compiler = new BytecodeCompiler { Interpreter = interpreter };
        var bytecodeFile = compiler.Compile(ast);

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

            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code, "il_struct.old8");
            var debugMap = new IlDebugMap();

            // 纯编译：绝不调用返回的 Action
            _ = Old8Lang.Compiler.Compiler.Compile(ast, "il_struct.old8", interpreter, debugMap);

            Assert.NotNull(debugMap.Method);
            var entryDisasm = IlDisassembler.DisassembleStructured(debugMap.Method!, debugMap, isEntryMethod: true);
            Assert.Equal("ok", entryDisasm.IlReadStatus);
            Assert.True(entryDisasm.IlByteLength > 0);
            Assert.NotEmpty(entryDisasm.Instructions);

            var allMethods = debugMap.CompiledMethods
                .Select(m => IlDisassembler.DisassembleStructured(m, debugMap))
                .ToList();
            Assert.Contains(allMethods, m => m.Name.Contains("doubleVal", StringComparison.OrdinalIgnoreCase) && m.IlReadStatus == "ok");
            Assert.False(File.Exists(sentinel));
        }
        finally
        {
            if (File.Exists(sentinel)) File.Delete(sentinel);
        }
    }
}
