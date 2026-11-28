using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// 三端彻底对齐回归测试（解释器 / IL / 虚拟机行为一致性）。
/// </summary>
[Collection("Sequential")]
public class ThreeModeAlignmentTests
{
    private static void RunAllThreeModes(string code)
    {
        // 1. 解释器模式
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        // 2. IL 编译模式
        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "three_mode_alignment", ilInterp);
        ilAction();

        // 3. 虚拟机模式
        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }

    [Fact]
    public void GenericFunction_ExplicitTypeParameterForwarding_WorksAcrossAllThreeModes()
    {
        const string code = """
            func id<T>(v:T) -> T {
                return v
            }

            func relay<T>(v:T) -> T {
                return id<T>(v)
            }

            Assert.Equal(42, relay<int>(42))
            Assert.Equal("hello", relay<string>("hello"))
            Assert.Equal(3.5, relay(3.5))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Class_ThisStaticFieldReadAndWrite_WorksAcrossAllThreeModes()
    {
        const string code = """
            class Counter {
                public static count:int <- 0

                public func inc() -> int {
                    this.count <- this.count + 1
                    return this.count
                }
            }

            c1 <- Counter()
            c2 <- Counter()
            Assert.Equal(1, c1.inc())
            Assert.Equal(2, c2.inc())
            Assert.Equal(2, Counter.count)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Assert_TryCatchCapturesAssertionError_AcrossAllThreeModes()
    {
        const string code = """
            caught <- false
            msg <- ""
            try {
                Assert.Equal(1, 2, "mismatch")
            } catch (e) {
                caught <- true
                msg <- e.ToStr()
            }
            Assert.True(caught)
            Assert.Contains(msg, "mismatch")

            Assert.Throws(() -> {
                throw "boom"
            })
            Assert.NotThrows(() -> {
                x <- 1 + 1
            })
            Assert.ContainsItem({1, 2, 3}, 2)
            Assert.NotContainsItem({1, 2, 3}, 9)
            Assert.Empty({})
            Assert.NotEmpty({1})
            Assert.Length({1, 2, 3}, 3)
            Assert.Matches("abc123", "^[a-z]+[0-9]+$")
            Assert.InstanceOf(123, "Int")
            Assert.NotInstanceOf(123, "String")
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Numeric_SqrtInstanceMethod_WorksAndRejectsNegative_AcrossAllThreeModes()
    {
        const string code = """
            Assert.Equal(2.0, (4).Sqrt())
            Assert.Equal(3.0, (9.0).Sqrt())

            failed <- false
            try {
                x <- (-1.0).Sqrt()
            } catch (e) {
                failed <- true
            }
            Assert.True(failed)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Mixin_FieldsAndMethods_WorkAcrossAllThreeModes()
    {
        const string code = """
            mixin Named {
                public tag:string <- "default"
                public count:int <- 10

                public func describe() -> string {
                    return this.tag + ":" + this.count.ToStr()
                }
            }

            class Item with Named {
                public name:string <- ""

                public func init(n:string) {
                    this.name <- n
                }

                public func bump() -> int {
                    this.count <- this.count + 1
                    return this.count
                }
            }

            a <- Item("A")
            b <- Item("B")
            Assert.Equal("default:10", a.describe())
            Assert.Equal(11, a.bump())
            Assert.Equal(10, b.count)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void UndeclaredFieldAssignment_ReportsFieldNotDeclaredError_InAllThreeModes()
    {
        const string code = """
            class C {
                public func init() {
                    this.x <- 1
                }
            }

            c <- C()
            """;

        var interp = new LangInterpreter();
        Assert.Throws<FieldNotDeclaredError>(() => interp.Build(code).Run(interp.Manager));

        var ilInterp = new LangInterpreter();
        Assert.Throws<FieldNotDeclaredError>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "undeclared_field", ilInterp));

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        Assert.Throws<FieldNotDeclaredError>(() => vm.Execute());
    }

    [Fact]
    public void VmStaticClass_NamedArgsAndBareClassValue_WorkInVm()
    {
        const string code = """
            Assert.Equal(actual: 42, expected: 42)
            Assert.True(condition: true, message: "ok")
            t <- Task
            task <- t.FromResult(99)
            Assert.Equal(99, await task)
            a <- Assert
            a.Equal(expected: "hi", actual: "hi")
            """;

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }

    [Fact]
    public void JsonSerialize_ObjectsCollectionsAndScalars_WorkAcrossAllThreeModes()
    {
        const string code = """
            class User {
                public name:string <- "Alice"
                public age:int <- 30
            }

            u <- User()
            uJson <- JsonSerialize(u)
            Assert.Contains(uJson, "Alice")
            Assert.Contains(uJson, "30")

            listJson <- json({1, 2, 3})
            Assert.Contains(listJson, "1")
            Assert.Contains(listJson, "3")

            dictJson <- JsonSerialize({"k": "v"})
            Assert.Contains(dictJson, "k")
            Assert.Contains(dictJson, "v")
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void TaskCompletionSourceAndCancellationTokenSource_WorkAcrossAllThreeModes()
    {
        const string code = """
            tcs <- TaskCompletionSource()
            Assert.True(tcs.TrySetResult(123))
            Assert.False(tcs.TrySetResult(456))
            res <- await tcs.Task
            Assert.Equal(123, res)

            cts <- CancellationTokenSource()
            Assert.False(cts.IsCancellationRequested)
            cts.Cancel()
            Assert.True(cts.IsCancellationRequested)
            cts.Dispose()
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void SyncGenerator_YieldLoopBranchAndEarlyBreak_WorkAcrossAllThreeModes()
    {
        const string code = """
            func rangeGen(n:int) {
                i <- 0
                while i < n {
                    if i % 2 == 0 {
                        yield i
                    }
                    i <- i + 1
                }
            }

            sum <- 0
            for v in rangeGen(10) {
                sum <- sum + v
            }
            Assert.Equal(20, sum)

            func infiniteFrom(start:int) {
                cur <- start
                while true {
                    yield cur
                    cur <- cur + 1
                }
            }

            collected <- {}
            for x in infiniteFrom(5) {
                collected.Add(x)
                if collected.Count() >= 3 {
                    break
                }
            }
            Assert.Equal(3, collected.Count())
            Assert.Equal(5, collected[0])
            Assert.Equal(7, collected[2])
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Extern_ManagedLibAndCSharpDll_WorkAcrossAllThreeModes()
    {
        const string code = """
            extern "Old8LangLib" MathLib Sqrt mySqrt
            extern "Old8LangLib" MathLib { Abs, Floor }
            extern "C#:System.Math" {
                func Pow(x:double, y:double) -> double
            }

            Assert.Equal(4.0, mySqrt(16.0))
            Assert.Equal(5.0, Abs(-5.0))
            Assert.Equal(3.0, Floor(3.9))
            Assert.Equal(8.0, Pow(2.0, 3.0))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Extern_NativeCLib_PInvoke_WorksAcrossAllThreeModes()
    {
        var libName = OperatingSystem.IsMacOS()
            ? "libSystem.B.dylib"
            : OperatingSystem.IsWindows()
                ? "msvcrt.dll"
                : "libc.so.6";

        var code = $$"""
            extern "{{libName}}" {
                func abs(n:int) -> int
            }

            Assert.Equal(42, abs(-42))
            """;

        RunAllThreeModes(code);
    }
}
