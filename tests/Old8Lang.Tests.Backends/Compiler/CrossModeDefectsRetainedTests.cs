using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// 跨模式缺陷回归中只能按后端机制验证的保留片段：
/// IL 编译期契约、越界序列化执行路径与 IL 专有调试输出。
/// </summary>
public class CrossModeDefectsRetainedTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            bytecode.WriteTo(writer);
        ms.Position = 0;
        using var reader = new BinaryReader(ms);
        var reloaded = BytecodeFile.ReadFrom(reader);
        new VM(reloaded).Execute();
    }

    [Theory]
    [InlineData("[1~10:1.5]", "范围步长必须是整数")]
    [InlineData("[1~'Z']", "范围端点必须同为整数或同为字符")]
    public void RangesRejectNonIntegerStepAndMixedEndpoints(string expression, string message)
    {
        var code = $"values <- {expression}";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        Assert.Contains(message, Assert.ThrowsAny<Old8Exception>(() => ast.Run(interpreter.Manager)).Message);

        var ilInterpreter = new LangInterpreter();
        Assert.Contains(message, Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)()).Message);

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        Assert.Contains(message, Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute()).Message);
    }

    [Fact]
    public void SteppedRange_AwaitsStepInIlMode()
    {
        const string code = """
            async func getStep() -> int {
                await Task.Delay(1)
                return 2
            }

            async func checkRange() -> int {
                values <- [1~10:await getStep()]
                Assert.Equal(5, values.Length)
                return values[4]
            }

            result <- checkRange()
            result.Wait()
            Assert.Equal(9, result.Result)
            """;
        var interpreter = new LangInterpreter();

        Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "test", interpreter)();
    }

    [Fact]
    public void CollectionTypeAnnotation_NestedAndDictionaryRejectedAcrossAllThreeModes()
    {
        var invalidSnippets = new[]
        {
            @"nested: list<list<int>> <- {{1, 2}, {3, ""bad""}}",
            @"mapping: dict<string, int> <- {""a"": 1, ""b"": ""bad""}"
        };

        foreach (var code in invalidSnippets)
        {
            // Interpreter rejects with TypeError
            var interp = new LangInterpreter();
            Assert.Throws<TypeError>(() => interp.Build(code).Run(interp.Manager));

            // IL rejects at compile time (CompilerException / TypeError)
            var ilInterp = new LangInterpreter();
            Assert.ThrowsAny<Exception>(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)());

            // VM rejects at runtime
            var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
            Assert.ThrowsAny<Exception>(() => vm.Execute());
        }
    }

    [Fact]
    public void GenericFunction_RecursiveImplicitCalls_WorkAcrossAllThreeModes()
    {
        // IL 对递归泛型特化会打印 [DEBUG] Reusing existing specialization，仅保留递归路径。
        RunAllThreeModes("""
            func countDown<T>(a:T, b:T) -> T {
                if a <= 0 {
                    return b
                }
                return countDown(a - 1, b)
            }

            Assert.Equal(7, countDown(3, 7))
            """);
    }
}
