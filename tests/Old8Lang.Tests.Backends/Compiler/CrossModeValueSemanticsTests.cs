using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// G06 值语义批次与 match / for-in 绑定作用域的跨模式回归：
/// 三模式都必须与解释器基线一致，且同名外层绑定不被写穿。
/// </summary>
public class CrossModeValueSemanticsTests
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

    [Fact]
    public void NumericOperatorContracts_MatchAcrossAllThreeModes()
    {
        RunAllThreeModes("""
            Assert.Equal(8, 2 ^ 3)
            Assert.Equal(true, true xor false)
            Assert.Equal(false, 42 is double)
            Assert.Equal(true, 42 is int)
            Assert.Equal(7, 7.9 as int)
            """);
    }

    [Fact]
    public void NullIdentityCheck_MatchesAcrossAllThreeModes()
    {
        RunAllThreeModes("""
            x <- null
            Assert.Equal(true, x is null)
            Assert.Equal(false, x is not null)
            Assert.Equal(true, x is not int)
            """);
    }

    [Fact]
    public void LenOnNonCollection_ErrorsInVmLikeInterpreter()
    {
        const string code = "len(42)";

        var interp = new LangInterpreter();
        Assert.ThrowsAny<Old8Exception>(() => interp.Build(code).Run(interp.Manager));

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var error = Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());
        Assert.Contains("不是列表类型", error.Message);
    }

    [Fact]
    public void TypeGuardAndCaseBindings_DoNotWriteThroughOuterVariables()
    {
        RunAllThreeModes("""
            func aliasParam(v:object, px:int) -> string {
                r <- match v {
                    case px -> px
                }
                return r.ToStr() + "," + px.ToStr()
            }

            func typeNoGuard(v:object, px:int) -> string {
                r <- match v {
                    case px:int -> px
                    case _ -> px
                }
                return r.ToStr() + "," + px.ToStr()
            }

            func typeGuard(v) {
                n <- 100
                r <- match v {
                    case n:int if n > 10 -> n
                    case _ -> n
                }
                return r
            }

            Assert.Equal("70,5", aliasParam(70, 5))
            Assert.Equal("70,5", typeNoGuard(70, 5))
            Assert.Equal("5,5", typeNoGuard([1], 5))
            Assert.Equal(100, typeGuard(5))
            """);
    }

    [Fact]
    public void TupleMatchBindings_DoNotLeakOnFailedOrSuccessfulArms()
    {
        RunAllThreeModes("""
            func tupleArm(v) {
                a <- 10
                r <- match v {
                    case (a, 2) -> 1
                    case _ -> a
                }
                return r.ToStr() + "," + a.ToStr()
            }

            Assert.Equal("1,10", tupleArm((1, 2)))
            Assert.Equal("10,10", tupleArm((1, 3)))
            """);
    }

    [Fact]
    public void ForInLoopVariable_ShadowsOuterBindingAndCapturesPerIteration()
    {
        RunAllThreeModes("""
            i <- 99
            sum <- 0
            for i in [1, 2, 3] {
                sum <- sum + i
            }
            Assert.Equal(6, sum)
            Assert.Equal(99, i)

            f1 <- null
            f2 <- null
            for x in [1, 2] {
                if x == 1 {
                    f1 <- () -> x
                } else {
                    f2 <- () -> x
                }
            }
            Assert.Equal(1, f1())
            Assert.Equal(2, f2())
            """);
    }

    [Fact]
    public void DictionaryClassCast_DoesNotOverwriteSameNamedOuterBinding()
    {
        RunAllThreeModes("""
            class Pair {
                public a:int <- 0
                public b:int <- 0
            }
            b <- 123
            p <- {"a": 7, "b": 8} as Pair
            Assert.Equal(7, p.a)
            Assert.Equal(8, p.b)
            Assert.Equal(123, b)
            """);
    }

    [Fact]
    public void TopLevelTupleDestructuring_DeclaresGlobalSlotsInVm()
    {
        const string code = """
            (a, b) <- (1, 2)
            Assert.Equal(1, a)
            Assert.Equal(2, b)
            """;

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();

        Assert.Contains("a", bytecode.GlobalVariables);
        Assert.Contains("b", bytecode.GlobalVariables);
    }
}
