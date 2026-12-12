using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.VirtualMachine.Statements;

/// <summary>
/// 类型模式守卫在类型不匹配时必须给外层判定补 false，不能让 JumpIfTrue 读空栈。
/// </summary>
[Collection("Sequential")]
public class VMMatchGuardStackRetainedTests
{
    [Fact]
    public void TypePatternGuard_NonMatchingType_FallsThroughToWildcard()
    {
        const string code = """
            func judge(v:object) -> int {
                return match v {
                    case px:int if px > 10 -> px
                    case _ -> 0
                }
            }
            Assert.Equal(0, judge("no"))
            Assert.Equal(20, judge(20))
            Assert.Equal(0, judge(5))
            """;

        new VM(CompileHelper.CompileToBytecode(code)).Execute();
    }
}
