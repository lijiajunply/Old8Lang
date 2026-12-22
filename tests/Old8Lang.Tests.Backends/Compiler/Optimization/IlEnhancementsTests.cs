using Old8Lang.Compiler;
using Old8Lang.Compiler.Verification;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Optimization;

public class IlEnhancementsTests
{
    private static void CompileAndRun(string code, IlDebugMap? debugMap = null)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var compiled = Old8Lang.Compiler.Compiler.Compile(ast, "test.old8", interpreter, debugMap);
        compiled();
    }

    [Fact]
    public void NativeMatch_ValueRangeTypeAndGuard_ExecutesWithoutRegistryFallback()
    {
        const string code = """
            func classify(n: int) -> string {
                return match n {
                    case 0 -> "zero"
                    case [1~9] -> "single"
                    case x:int if x < 0 -> "negative"
                    case _ -> "large"
                }
            }

            Assert.Equal("zero", classify(0))
            Assert.Equal("single", classify(5))
            Assert.Equal("negative", classify(-3))
            Assert.Equal("large", classify(42))
            """;

        var debugMap = new IlDebugMap();
        CompileAndRun(code, debugMap);

        var classifyMethod = debugMap.CompiledMethods.FirstOrDefault(m =>
            m.Name == "classify" || m.Name.EndsWith("__fn_classify", StringComparison.Ordinal));
        Assert.NotNull(classifyMethod);
        var disasm = IlDisassembler.Disassemble(classifyMethod, debugMap);
        Assert.DoesNotContain("IlMatchRegistry", disasm);
    }

    [Fact]
    public void FastCollectionHelper_ListAndDictMethods_WorkCorrectly()
    {
        const string code = """
            items <- {10, 20, 30}
            Assert.Equal(3, items.Count())
            Assert.True(items.Contains(20))
            Assert.False(items.IsEmpty())
            Assert.Equal(1, items.IndexOf(20))
            Assert.Equal("10-20-30", items.Join("-"))
            rev <- items.Reverse()
            Assert.Equal(30, rev[0])

            d <- {"a": 1, "b": 2}
            Assert.Equal(2, d.Count())
            Assert.True(d.ContainsKey("a"))
            Assert.False(d.IsEmpty())
            """;

        CompileAndRun(code);
    }

    [Fact]
    public void AsyncFunc_ConsumesInferredParameterTypes()
    {
        const string code = """
            async func addAsync(a, b) -> int {
                return a + b
            }

            async func mainAsync() -> int {
                return await addAsync(17, 25)
            }

            t <- mainAsync()
            Assert.Equal(42, t.Result)
            """;

        CompileAndRun(code);
    }

    [Fact]
    public void DisasmAll_CapturesAllCompiledUserFunctions()
    {
        const string code = """
            func square(x: int) -> int {
                return x * x
            }
            func cube(x: int) -> int {
                return x * x * x
            }
            Assert.Equal(31, square(2) + cube(3))
            """;

        var debugMap = new IlDebugMap();
        CompileAndRun(code, debugMap);

        Assert.NotNull(debugMap.Method);
        Assert.Contains(debugMap.CompiledMethods, m =>
            m.Name == "square" || m.Name.EndsWith("__fn_square", StringComparison.Ordinal));
        Assert.Contains(debugMap.CompiledMethods, m =>
            m.Name == "cube" || m.Name.EndsWith("__fn_cube", StringComparison.Ordinal));
    }
}
