using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Functions;

/// <summary>
/// 类方法体内声明的嵌套具名函数词法捕获「方法局部变量」。
///
/// 回归缺陷：块内函数声明会被提升到同块赋值语句之前编译。类方法体的
/// <c>LocalManager</c> 没有登记 <c>OwnBody</c>，闭包预扫描
/// （<c>PreparePendingCaptureCells</c>）看不到方法体里稍后赋值的局部变量，
/// 于是 <c>class C { func run() { y &lt;- 5; func inner() -> int { return y } } }</c>
/// 在 IL 模式报「变量 'y' 未声明」；解释器/虚拟机与同位置的 lambda 形态均正常。
/// 用例同时覆盖三模式一致、读取/写回/多闭包共享/声明先于赋值，以及 lambda 形态不回归。
/// </summary>
public class ClassMethodNestedNamedFunctionLocalCaptureTests
{
    private static int RunInterpreterInt(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
        return Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("result"))).Value;
    }

    private static int RunIlInt(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(
            interpreter.Build(code), "class_method_named_capture_test.old8", interpreter);
        action();
        return Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("result"))).Value;
    }

    private static int RunVmInt(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code));
        var vm = new Bytecode.VM.VirtualMachine(bytecode);
        vm.Execute();
        return Convert.ToInt32(vm.GetGlobalVariable("result"));
    }

    public static IEnumerable<object[]> LocalCaptureCases()
    {
        // 1. 缺陷最小复现：局部变量在嵌套函数声明之前赋值
        yield return
        [
            """
            class C {
                func run() -> int {
                    y <- 5
                    func inner() -> int { return y }
                    return inner()
                }
            }
            result <- C().run()
            """,
            5
        ];

        // 2. 同位置的 lambda 形态保持正常（防止回归）
        yield return
        [
            """
            class C {
                func run() -> int {
                    y <- 5
                    f <- (x: int) -> x + y
                    return f(1)
                }
            }
            result <- C().run()
            """,
            6
        ];

        // 3. 捕获方法形参（形参不在 LocalVar 里，走捕获槽位）
        yield return
        [
            """
            class C {
                func run(n: int) -> int {
                    func inner() -> int { return n + 1 }
                    return inner()
                }
            }
            result <- C().run(4)
            """,
            5
        ];

        // 4. 嵌套函数写回方法局部变量，调用方能看到新值
        yield return
        [
            """
            class C {
                func run() -> int {
                    y <- 5
                    func inc() -> int { y <- y + 1; return y }
                    return inc()
                }
            }
            result <- C().run()
            """,
            6
        ];

        // 5. 同一方法内两个嵌套具名函数共享同一局部变量
        yield return
        [
            """
            class C {
                func run() -> int {
                    a <- 3
                    func first() -> int { return a }
                    func second() -> int { return a * 2 }
                    return first() + second()
                }
            }
            result <- C().run()
            """,
            9
        ];

        // 6. 声明先于赋值（更贴近「声明被提升」的原始形态）
        yield return
        [
            """
            class C {
                func run() -> int {
                    func inner() -> int { return y }
                    y <- 6
                    return inner()
                }
            }
            result <- C().run()
            """,
            6
        ];

        // 7. 局部变量捕获与 this 捕获共存
        yield return
        [
            """
            class C {
                value <- 100
                func run() -> int {
                    y <- 5
                    func inner() -> int { return this.value + y }
                    return inner()
                }
            }
            result <- C().run()
            """,
            105
        ];
    }

    [Theory]
    [MemberData(nameof(LocalCaptureCases))]
    public void NestedNamedFunctionLocalCapture_MatchesAcrossInterpreterIlAndVm(string code, int expected)
    {
        Assert.Equal(expected, RunInterpreterInt(code));
        Assert.Equal(expected, RunIlInt(code));
        Assert.Equal(expected, RunVmInt(code));
    }
}
