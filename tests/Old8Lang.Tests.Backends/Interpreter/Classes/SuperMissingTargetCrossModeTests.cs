using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// 批次 43 的 super 调用跨模式回归：
/// 1. 合法的 super.init() / super.method() 三模式正常；
/// 2. 父类（含更上层）找不到目标方法时，解释器与虚拟机都报可捕获的 METHOD_NOT_FOUND_ERROR，
///    不再静默通过；IL 在编译期报父类缺方法（阶段差异，单独断言）。
/// </summary>
[Collection("Sequential")]
public class SuperMissingTargetCrossModeTests
{
    private const string ModeInterpreter = "interpreter";
    private const string ModeIl = "il";
    private const string ModeVm = "vm";

    private static void Execute(string code, string mode)
    {
        switch (mode)
        {
            case ModeInterpreter:
            {
                var interpreter = new LangInterpreter();
                interpreter.Build(code).Run(interpreter.Manager);
                return;
            }
            case ModeIl:
            {
                var interpreter = new LangInterpreter();
                var action = Old8Lang.Compiler.Compiler.Compile(
                    interpreter.Build(code), "super_missing_target", interpreter);
                action();
                return;
            }
            default:
            {
                var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
                new VM(bytecode).Execute();
                return;
            }
        }
    }

    private static Old8Exception? CaptureError(string code, string mode)
    {
        try
        {
            Execute(code, mode);
        }
        catch (Exception exception)
        {
            // 反射/委托边界可能再包一层，逐层剥到语言错误。
            while (exception is System.Reflection.TargetInvocationException { InnerException: { } inner })
            {
                exception = inner;
            }

            return exception as Old8Exception;
        }

        return null;
    }

    private static string CaptureOutput(string code, string mode)
    {
        var writer = new StringWriter();
        var original = Console.Out;
        Console.SetOut(writer);
        try
        {
            Execute(code, mode);
        }
        finally
        {
            Console.SetOut(original);
        }

        return writer.ToString();
    }

    [Fact]
    public void LegalSuperCalls_WorkAcrossModes()
    {
        // 合法的 super.init(name) 与 super.hello() 三模式输出一致。
        const string code = """
            class A {
                public name:string <- ""
                func init(n:string) -> void {
                    this.name <- n
                }
                func hello() -> string {
                    return "a:" + this.name
                }
            }
            class B extends A {
                func init(n:string) -> void {
                    super.init(n)
                }
                func hello() -> string {
                    return super.hello() + ":b"
                }
            }
            b <- B("x")
            PrintLine(b.hello())
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            // IL 编译会向标准输出写编译提示，只校验程序自身的输出段。
            Assert.EndsWith($"a:x:b{Environment.NewLine}", CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void MissingParentInit_ReportsMethodNotFoundInInterpreterAndVm()
    {
        // 父类及其祖先都没有 init：解释器不再静默通过，与虚拟机同报 METHOD_NOT_FOUND_ERROR。
        const string code = """
            class A {
                func hello() -> string { return "a" }
            }
            class B extends A {
                init() {
                    super.init()
                }
            }
            b <- B()
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeVm })
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("METHOD_NOT_FOUND_ERROR", error.ErrorCode);
            Assert.Equal("类 'A' 中未找到方法 'init'", error.OriginalMessage);
        }
    }

    [Fact]
    public void MissingParentInit_IsCompileErrorInIl()
    {
        // IL 在编译期完成父类方法检查：报父类 'A' 未找到 init（已知阶段差异，不参与运行期错误码对齐）。
        const string code = """
            class A {
                func hello() -> string { return "a" }
            }
            class B extends A {
                init() {
                    super.init()
                }
            }
            b <- B()
            """;

        var error = CaptureError(code, ModeIl);
        Assert.NotNull(error);
        Assert.Contains("未找到方法 'init'", error.OriginalMessage);
        Assert.Contains("A", error.OriginalMessage);
    }

    [Fact]
    public void MissingParentMethod_ReportsMethodNotFoundInInterpreterAndVm()
    {
        // super.nope() 与普通缺失方法同口径：父类链里没有该方法就报 METHOD_NOT_FOUND_ERROR。
        const string code = """
            class A {
                func hello() -> string { return "a" }
            }
            class B extends A {
                func callMissing() -> void {
                    super.nope()
                }
            }
            b <- B()
            b.callMissing()
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeVm })
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("METHOD_NOT_FOUND_ERROR", error.ErrorCode);
            Assert.Equal("类 'A' 中未找到方法 'nope'", error.OriginalMessage);
        }
    }

    [Fact]
    public void MissingParentInit_IsCatchableWithErrorCodeInInterpreterAndVm()
    {
        // 修复后 super.init() 的缺失错误可被语言 try/catch 捕获，错误码与 VM 一致。
        const string code = """
            class A { }
            class B extends A {
                init() {
                    try {
                        super.init()
                    } catch (e) {
                        PrintLine("caught:" + e.ErrorCode)
                    }
                }
            }
            b <- B()
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeVm })
        {
            Assert.EndsWith($"caught:METHOD_NOT_FOUND_ERROR{Environment.NewLine}", CaptureOutput(code, mode));
        }
    }
}
