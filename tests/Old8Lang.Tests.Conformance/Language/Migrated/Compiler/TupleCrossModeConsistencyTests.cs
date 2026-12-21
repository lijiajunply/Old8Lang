using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 元组跨模式一致性回归：
/// 1. <c>Sort(comparator)</c> 在虚拟机模式不能再被忽略；
/// 2. <c>-&gt; tuple</c> 返回注解在 IL 模式要能承载 2 元与 3 元元组。
/// </summary>
public class TupleCrossModeConsistencyTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "tuple", ilInterp)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    }

    [Fact]
    public void TupleSort_ComparatorIsHonoredInAllModes()
    {
        const string code = """
            t <- (3, 1, 2)
            Assert.Equal("[3, 2, 1]", t.Sort((a, b) -> b - a).ToStr())
            Assert.Equal("[1, 2, 3]", t.Sort().ToStr())

            u <- (5, 2)
            Assert.Equal("[5, 2]", u.Sort((a, b) -> b - a).ToStr())
            Assert.Equal("[2, 5]", u.Sort().ToStr())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void TupleReturnAnnotation_SupportsTwoAndThreeElementTuples()
    {
        const string code = """
            func pair() -> tuple {
                return (1, 2)
            }
            Assert.Equal(1, pair()[0])
            Assert.Equal(2, pair()[1])

            func triple() -> tuple {
                return (7, 8, 9)
            }
            Assert.Equal(7, triple()[0])
            Assert.Equal(9, triple()[2])
            Assert.Equal(3, triple().Count())
            """;

        RunAllThreeModes(code);
    }
}
