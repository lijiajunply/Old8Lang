using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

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
    public void UserFunctionShadowsNativeFunction_AcrossAllThreeModes()
    {
        // VM 曾按硬编码原生函数名表优先分派：同名用户函数被跳过（GetCurrentThreadId 返回真实线程号、
        // ToInt 落到「方法未找到」）。解释器/IL 一直按用户函数解析。
        RunAllThreeModes("""
            func GetCurrentThreadId() -> int { return 99 }
            Assert.Equal(99, GetCurrentThreadId())

            func ToInt(x: string) -> int { return 77 }
            Assert.Equal(77, ToInt("5"))
            """);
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
    public void NegativeIntegerExponent_ReturnsDoubleAcrossAllThreeModes()
    {
        // 解释器契约：int ^ int 的结果能表示为整数时是 Int，否则是 Double。
        // 负常量指数曾让 IL 走 Conv_I4 把 0.5 截断成 Int 0。
        RunAllThreeModes("""
            Assert.Equal(0.5, 2 ^ -1)
            Assert.Equal(true, (2 ^ -1) is double)
            Assert.Equal(8, 2 ^ 3)
            Assert.Equal(true, (2 ^ 3) is int)
            x <- 2 ^ -1
            Assert.Equal("0.5", x.ToStr())
            """);
    }

    [Fact]
    public void DictAnnotationOnEmptyBraces_YieldsDictionaryAcrossAllThreeModes()
    {
        // `{}` 在语法层是空列表字面量；注解要求 dict 时三模式都按空字典解释。
        RunAllThreeModes("""
            d:dict <- {}
            Assert.Equal(0, d.Length)
            d["a"] <- 1
            Assert.Equal(1, d.Length)
            Assert.Equal(1, d["a"])
            Assert.Equal("{\"a\": 1}", d.ToStr())

            e:dictionary <- {}
            Assert.Equal(0, e.Length)
            """);
    }

    [Fact]
    public void VectorValueHashCode_IsDeterministicAcrossProcessesAndModes()
    {
        // 哈希值必须跨进程稳定：HashCode.Combine 带进程级随机种子，
        // 曾导致同一向量在解释器 / IL / VM 各自进程里得到不同哈希。
        // 这里断言固定常量，避免同进程复用种子掩盖问题。
        RunAllThreeModes("""
            import Vector
            a <- Vector.Vector2(3.0, 4.0)
            b <- Vector.Vector2(3.0, 4.0)
            Assert.Equal(a.GetHashCode(), b.GetHashCode())
            Assert.Equal(209190912, a.GetHashCode())
            Assert.Equal(1444413440, Vector.Vector3(3.0, 4.0, 0.0).GetHashCode())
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
    public void IntAnnotationOnDoubleLiteral_IsRejectedAcrossAllThreeModes()
    {
        // IL 曾允许 double -> int 静默截断；三模式必须与解释器的赋值兼容规则一致：
        // 只允许 int -> double 提升，反向需要显式 as int。
        RunAllThreeModes("""
            n <- 0
            try { y: int <- 2.5 } catch (e) { n <- n + 1 }
            Assert.Equal(1, n)
            """);
    }

    [Fact]
    public void DuplicateImport_RunsModuleBodyOnceAcrossAllThreeModes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "o8-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var modulePath = Path.Combine(dir, "count.old8").Replace("\\", "/");
            var logPath = Path.Combine(dir, "log.txt").Replace("\\", "/");
            File.WriteAllText(modulePath, $"import File\nFile.FileAppend(\"{logPath}\", \"x\")\n");

            // 同一模块导入两次：模块体只在首次导入时执行一次。
            // IL 曾把导入块无条件内联两次，顶层副作用执行两遍。
            RunAllThreeModes($$"""
                import "{{modulePath}}"
                import "{{modulePath}}"
                """);

            // 三种模式各执行一次模块体；IL 曾把导入块无条件内联两次，会多写一次。
            Assert.Equal(3, File.ReadAllText(logPath).Count(c => c == 'x'));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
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
