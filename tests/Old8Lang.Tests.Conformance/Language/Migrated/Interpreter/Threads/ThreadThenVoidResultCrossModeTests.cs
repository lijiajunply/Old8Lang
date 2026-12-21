using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Threads;

/// <summary>
/// <c>Thread.Then</c> 的 continuation 返回 void 线程时的结果传播回归。
/// 缺陷背景：<c>ThreadLangValue.Then</c> 在结果传播处调用 <c>VoidLangValue.GetValue()</c>，
/// 后者对 void 抛 <c>INVALID_OPERATION_ERROR</c>，解释器在 continuation 返回
/// <c>spawn(void函数)</c> 时 <c>Join</c> 直接报错；修复后结果保留为 void，
/// 三模式 <c>Join</c> 得到的都是 VoidLangValue（类型 <c>Value</c>、文本为空）。
/// </summary>
public class ThreadThenVoidResultCrossModeTests
{
    private const string VoidContinuationCode = """
        func work() -> void {
            PrintLine("work")
        }
        func work2() -> void {
            PrintLine("work2")
        }
        t <- spawn(work)
        t.Start()
        t2 <- t.Then((r) -> spawn(work2))
        t2.Start()
        res <- t2.Join()
        PrintLine("type=" + res.TypeToString())
        PrintLine("str=[" + res.ToString() + "]")
        """;

    private const string IntContinuationCode = """
        func work() -> int {
            return 7
        }
        func work2() -> int {
            return 41
        }
        t <- spawn(work)
        t.Start()
        t2 <- t.Then((r:int) -> spawn(work2))
        t2.Start()
        res <- t2.Join()
        PrintLine("res=" + res.ToString())
        """;

    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunInterpreter(string code) => Capture(() =>
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    });

    private static string RunIl(string code)
    {
        var output = Capture(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "thread_then_void", interpreter)();
        });

        const string compileBanner = "[编译信息] 编译成功";
        var bannerIndex = output.IndexOf(compileBanner, StringComparison.Ordinal);
        return bannerIndex < 0
            ? output
            : output[(bannerIndex + compileBanner.Length)..].TrimStart('\n', '\r', ' ');
    }

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    private static void AssertAllModes(string code, string expected)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void ThenContinuationReturningVoidThread_JoinYieldsVoidValueInAllModes()
    {
        // 修复前三模式输出：-f 抛 INVALID_OPERATION_ERROR（「尝试访问无效值（VoidValue）」），
        // -il / -vm 均为 type=Value、str=[]。
        AssertAllModes(VoidContinuationCode, "work\nwork2\ntype=Value\nstr=[]\n");
    }

    [Fact]
    public void ThenContinuationReturningIntThread_StillPropagatesValueInAllModes()
    {
        // 对照：非 void continuation 的结果传播不受修复影响。
        AssertAllModes(IntContinuationCode, "res=41\n");
    }
}
