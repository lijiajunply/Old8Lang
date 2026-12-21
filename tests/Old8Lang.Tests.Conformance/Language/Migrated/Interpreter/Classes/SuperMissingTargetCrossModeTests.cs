using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Classes;

/// <summary>
/// 批次 43 / 45 / 46 的 super 调用跨模式回归：
/// 1. 合法的 super.init() / super.method() 三模式正常；
/// 2. 父类（含更上层）找不到目标方法时，解释器、IL 与虚拟机都在调用点报可捕获的
///    METHOD_NOT_FOUND_ERROR（批次 45 起 IL 不再是编译期 INVALID_OPERATION_ERROR）；
/// 3. 批次 46：目标存在但实参不匹配报 ARGUMENT_ERROR、没有父类报 INVALID_OPERATION_ERROR、
///    super.父类名(...) 映射到父类构造，三者三模式同码同文。
/// </summary>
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
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            Execute(code, mode);
        }
        finally
        {
            TestOutput.SetOut(original);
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
            Assert.EndsWith($"a:x:b{System.Environment.NewLine}", CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void MissingParentInit_ReportsMethodNotFoundInAllModes()
    {
        // 父类及其祖先都没有 init：三模式同报运行期可捕获的 METHOD_NOT_FOUND_ERROR。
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

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("METHOD_NOT_FOUND_ERROR", error.ErrorCode);
            Assert.Equal("类 'A' 中未找到方法 'init'", error.OriginalMessage);
        }
    }

    [Fact]
    public void MissingParentMethod_Uncaught_StopsScriptAtRuntimeInAllModes()
    {
        // 未被语言 catch 时，三模式都因运行期 METHOD_NOT_FOUND_ERROR 中止，
        // 后续语句不执行（IL 不再在编译期就把程序挡掉）。
        const string code = """
            class A { }
            class B extends A {
                func callMissing() -> void {
                    super.nope()
                }
            }
            b <- B()
            b.callMissing()
            PrintLine("unreachable")
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("METHOD_NOT_FOUND_ERROR", error.ErrorCode);
            Assert.DoesNotContain("unreachable", CaptureOutputIgnoringThrow(code, mode));
        }
    }

    /// <summary>执行并收集输出；异常照常吞下（由 <see cref="CaptureError"/> 单独断言）。</summary>
    private static string CaptureOutputIgnoringThrow(string code, string mode)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            Execute(code, mode);
        }
        catch (Exception)
        {
            // 预期：错误已被 CaptureError 断言，这里只要确认没有打印后续语句。
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString();
    }

    [Fact]
    public void MissingParentInit_ReportsMethodNotFoundAtCallSiteInIl()
    {
        // 批次 45：IL 不再在编译期中断，改为在 super.init() 调用点抛语言异常，
        // 错误带调用点位置（与解释器/VM 的运行期错误同一阶段）。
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
        Assert.Equal("METHOD_NOT_FOUND_ERROR", error.ErrorCode);
        Assert.Equal(6, error.Position.Line);
    }

    [Fact]
    public void MissingParentMethod_ReportsMethodNotFoundInAllModes()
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

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("METHOD_NOT_FOUND_ERROR", error.ErrorCode);
            Assert.Equal("类 'A' 中未找到方法 'nope'", error.OriginalMessage);
        }
    }

    [Fact]
    public void MissingParentInit_IsCatchableWithErrorCodeInAllModes()
    {
        // super.init() 的缺失错误可被语言 try/catch 捕获；批次 45 起 IL 也走运行期，
        // 与解释器/VM 的错误码一致。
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

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith($"caught:METHOD_NOT_FOUND_ERROR{System.Environment.NewLine}", CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void ParentInitArgumentCountMismatch_ReportsArgumentErrorInAllModes()
    {
        // 批次 46：父类 init 存在但实参个数不够时，IL 不再误报 METHOD_NOT_FOUND_ERROR，
        // 三模式同报 ARGUMENT_ERROR 且消息逐字一致（以解释器措辞为准）。
        const string code = """
            class A {
                public x:int <- 0
                func init(v:int) -> void {
                    this.x <- v
                }
            }
            class B extends A {
                init() {
                    try {
                        super.init()
                    } catch (e) {
                        PrintLine("caught:" + e.ErrorCode)
                        PrintLine("msg:" + e.Message)
                    }
                }
            }
            b <- B()
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith(
                $"caught:ARGUMENT_ERROR{System.Environment.NewLine}" +
                $"msg:参数错误：函数 'init' 的参数 'v' 缺少实参且没有默认值{System.Environment.NewLine}",
                CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void ParentInitTooManyArguments_ReportsArgumentErrorInAllModes()
    {
        // 多余实参同样按实参问题报 ARGUMENT_ERROR，三个模式的实参计数口径一致。
        const string code = """
            class A {
                public x:int <- 0
                func init(v:int) -> void {
                    this.x <- v
                }
            }
            class B extends A {
                init() {
                    try {
                        super.init(1, 2)
                    } catch (e) {
                        PrintLine("caught:" + e.ErrorCode)
                        PrintLine("msg:" + e.Message)
                    }
                }
            }
            b <- B()
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith(
                $"caught:ARGUMENT_ERROR{System.Environment.NewLine}" +
                $"msg:参数错误：函数 'init' 期望最多 1 个参数，但实际提供了 2 个参数{System.Environment.NewLine}",
                CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void SuperWithoutParent_ReportsInvalidOperationInAllModes()
    {
        // 批次 46：没有父类的类里使用 super 统一为 INVALID_OPERATION_ERROR，
        // 消息带当前类语言名（不再出现 TYPE_ERROR / LangObject 的宿主名）。
        const string code = """
            class Standalone {
                func go() -> void {
                    try {
                        super.nope()
                    } catch (e) {
                        PrintLine("caught:" + e.ErrorCode)
                        PrintLine("msg:" + e.Message)
                    }
                }
            }
            s <- Standalone()
            s.go()
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith(
                $"caught:INVALID_OPERATION_ERROR{System.Environment.NewLine}" +
                $"msg:类 'Standalone' 没有父类{System.Environment.NewLine}",
                CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void SuperWithoutParent_Uncaught_StopsScriptAtRuntimeInAllModes()
    {
        // 未捕获时运行期中止，错误码为 INVALID_OPERATION_ERROR，后续语句不执行。
        const string code = """
            class Standalone {
                func go() -> void {
                    super.nope()
                }
            }
            s <- Standalone()
            s.go()
            PrintLine("unreachable")
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("INVALID_OPERATION_ERROR", error.ErrorCode);
            Assert.Equal("类 'Standalone' 没有父类", error.OriginalMessage);
            Assert.DoesNotContain("unreachable", CaptureOutputIgnoringThrow(code, mode));
        }
    }

    [Fact]
    public void SuperFieldWithoutParent_ReportsInvalidOperationInAllModes()
    {
        // 批次 47：没有父类的类里读写 super.字段 与 super.方法() 同口径，
        // 三模式统一 INVALID_OPERATION_ERROR，消息带当前类语言名。
        const string code = """
            class Standalone {
                func go() -> void {
                    try {
                        PrintLine(super.val)
                    } catch (e) {
                        PrintLine("read:" + e.ErrorCode + ":" + e.Message)
                    }
                    try {
                        super.val <- 1
                    } catch (e) {
                        PrintLine("write:" + e.ErrorCode + ":" + e.Message)
                    }
                }
            }
            s <- Standalone()
            s.go()
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith(
                $"read:INVALID_OPERATION_ERROR:类 'Standalone' 没有父类{System.Environment.NewLine}" +
                $"write:INVALID_OPERATION_ERROR:类 'Standalone' 没有父类{System.Environment.NewLine}",
                CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void SuperMethodNamedArguments_AreReorderedAndValidatedInAllModes()
    {
        // 批次 47：super.method(命名实参) 按父类形参重排（y: "w", x: "v" -> v/w），
        // 缺失命名实参报 ARGUMENT_ERROR，与普通方法调用一致。
        const string code = """
            class A {
                func hi(x: string, y: string) -> string {
                    return x + "/" + y
                }
            }
            class B extends A {
                func call() -> string {
                    return super.hi(y: "w", x: "v")
                }
                func bad() -> void {
                    try {
                        super.hi(x: "v")
                    } catch (e) {
                        PrintLine("bad:" + e.ErrorCode)
                    }
                }
            }
            b <- B()
            PrintLine(b.call())
            b.bad()
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith(
                $"v/w{System.Environment.NewLine}bad:ARGUMENT_ERROR{System.Environment.NewLine}",
                CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void SuperWithParentClassName_MapsToParentConstructorInAllModes()
    {
        // 批次 46：super.父类名(args) 与解释器一样映射到父类构造（init），
        // IL/VM 不再按字面方法名报 METHOD_NOT_FOUND_ERROR。
        const string code = """
            class Person {
                public name:string <- ""
                func init(n:string) -> void {
                    this.name <- n
                }
            }
            class Student extends Person {
                func init(n:string) -> void {
                    super.Person(n)
                }
                func who() -> string {
                    return "s:" + this.name
                }
            }
            s <- Student("amy")
            PrintLine(s.who())
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith($"s:amy{System.Environment.NewLine}", CaptureOutput(code, mode));
        }
    }
}
