using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Functions;

/// <summary>
/// 类方法体内声明的泛型嵌套具名函数（Todo 159）。
///
/// 回归缺陷：普通嵌套具名函数在类方法体内已改走闭包路径，但泛型嵌套函数声明
/// 只在 <c>GenericFunctions</c> 登记模板，调用点由 <c>GenericMethodSpecializer</c>
/// 生成另一模块的 <c>DynamicMethod</c> 特化后被类方法（<c>MethodBuilder</c>）直接
/// <c>Call</c>，IL 发射抛 <c>InvalidOperationException: Unable to import a global
/// method or field from a different module</c>；解释器与虚拟机正常。
///
/// 修复：类方法体（<c>InClassEnv</c> 非空且不在 <c>DynamicMethod</c> 内）无法引用
/// 该特化的令牌时，先在栈底放同签名委托（经注册表运行期取回），实参照常转换后
/// <c>Callvirt Invoke</c>。用例覆盖隐式推断、显式类型实参、多实例化（int/string）
/// 三模式一致。
/// </summary>
public class NestedGenericNamedFunctionInClassMethodTests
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
            interpreter.Build(code), "nested_generic_named_test.old8", interpreter);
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

    public static IEnumerable<object[]> GenericNestedCases()
    {
        // 1. 隐式推断类型实参（缺陷最小复现）
        yield return
        [
            """
            class C {
                func run() -> int {
                    func identity<T>(x: T) -> T { return x }
                    return identity(5)
                }
            }
            result <- C().run()
            """,
            5
        ];

        // 2. 显式类型实参
        yield return
        [
            """
            class C {
                func run() -> int {
                    func identity<T>(x: T) -> T { return x }
                    return identity<int>(7)
                }
            }
            result <- C().run()
            """,
            7
        ];

        // 3. 同一特化重复调用（特化缓存与委托桥接共存）
        yield return
        [
            """
            class C {
                func run() -> int {
                    func identity<T>(x: T) -> T { return x }
                    return identity<int>(2) + identity<int>(3)
                }
            }
            result <- C().run()
            """,
            5
        ];

        // 4. 显式多实例化：int 与 string 两个特化落在同一类方法体
        yield return
        [
            """
            class C {
                func run() -> int {
                    func identity<T>(x: T) -> T { return x }
                    a <- identity<int>(11)
                    b <- identity<string>("hi")
                    ok <- (b == "hi").ToInt()
                    return a + ok
                }
            }
            result <- C().run()
            """,
            12
        ];

        // 5. 隐式多实例化：实参类型分别推断出 int 与 string 特化
        yield return
        [
            """
            class C {
                func run() -> int {
                    func identity<T>(x: T) -> T { return x }
                    a <- identity(11)
                    b <- identity("hi")
                    ok <- (b == "hi").ToInt()
                    return a + ok
                }
            }
            result <- C().run()
            """,
            12
        ];

        // 6. 类方法内 lambda 体中的泛型嵌套函数（闭包上下文保持直调路径）
        yield return
        [
            """
            class C {
                func run() -> int {
                    f <- () -> {
                        func identity<T>(x: T) -> T { return x }
                        return identity(9)
                    }
                    return f()
                }
            }
            result <- C().run()
            """,
            9
        ];
    }

    [Theory]
    [MemberData(nameof(GenericNestedCases))]
    public void GenericNestedNamedFunctionInClassMethod_MatchesAcrossInterpreterIlAndVm(string code, int expected)
    {
        Assert.Equal(expected, RunInterpreterInt(code));
        Assert.Equal(expected, RunIlInt(code));
        Assert.Equal(expected, RunVmInt(code));
    }
}
