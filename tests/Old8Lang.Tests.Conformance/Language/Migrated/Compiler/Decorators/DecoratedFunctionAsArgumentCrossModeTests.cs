using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Decorators;

/// <summary>
/// 装饰后函数作为实参的三模式回归测试。
/// </summary>
/// <remarks>
/// IL 模式下带装饰器的同步函数由转发委托调用 <c>IlRuntimeFunctions.InvokeByName</c>，
/// 后者只在解释器管理器的 <c>ImportInfos</c> 里按名查找。编译前的声明预执行会应用
/// 异步函数装饰器（求值装饰器函数），此前这次求值把调用者的 <c>IsFunc</c> 标志
/// 遗留为 true，导致其后声明的顶层函数被登记成局部变量而非全局函数，
/// 转发委托按名查找时抛 <c>NAME_ERROR</c>。本测试固定「异步装饰器已应用在前、
/// 同步装饰函数在其后声明并作为实参」这一顺序。
/// </remarks>
public class DecoratedFunctionAsArgumentCrossModeTests
{
    [Fact]
    public void DecoratedFunctionAsArgument_AfterAsyncDecoratedFunction_ProducesSameResultInAllModes()
    {
        const string code = @"
            func asyncTwice(f:object) -> object {
                return async (x:int) -> {
                    v <- await f(x)
                    return v * 2
                }
            }

            func syncDec(f:object) -> object {
                wrapper <- (x:int) -> {
                    r:int <- f(x)
                    return r + 1
                }
                return wrapper
            }

            func apply(f:object, x:int) -> object {
                return f(x)
            }

            @asyncTwice
            async func fetch(x:int) -> int { return x + 1 }

            @syncDec
            func base(x:int) -> int { return x * 2 }

            Assert.Equal(11, apply(base, 5))
        ";

        RunInAllThreeModes(code);
    }

    [Fact]
    public void DecoratedFunctionAsArgument_WithoutAsyncDecorator_ProducesSameResultInAllModes()
    {
        const string code = @"
            func syncDec(f:object) -> object {
                wrapper <- (x:int) -> {
                    r:int <- f(x)
                    return r + 1
                }
                return wrapper
            }

            func apply(f:object, x:int) -> object {
                return f(x)
            }

            @syncDec
            func base(x:int) -> int { return x * 2 }

            Assert.Equal(11, apply(base, 5))
        ";

        RunInAllThreeModes(code);
    }

    private static void RunInAllThreeModes(string code)
    {
        // 1. 解释器
        var interpreter = new LangInterpreter();
        var interpAst = interpreter.Build(code);
        interpAst.Run(interpreter.Manager);

        // 2. IL 模式
        var ilInterpreter = new LangInterpreter();
        var ilAst = ilInterpreter.Build(code);
        Old8Lang.Compiler.Compiler.Compile(ilAst, "decorated_arg_cross_mode", ilInterpreter)();

        // 3. VM 模式
        var vmInterpreter = new LangInterpreter();
        var vmAst = vmInterpreter.Build(code);
        var bytecodeFile = new BytecodeCompiler().Compile(vmAst);
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }
}
