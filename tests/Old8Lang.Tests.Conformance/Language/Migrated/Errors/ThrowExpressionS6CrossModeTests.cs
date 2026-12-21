using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Errors;

/// <summary>
/// S6 throw 表达式：?? 末项、match/switch 结果、三元分支、求值顺序、惰性、原因链与异步操作数。
/// </summary>
public class ThrowExpressionS6CrossModeTests
{
    private sealed record RunResult(string Output, Exception? Error);

    private static string Normalize(string text) => string.Join('\n', text
        .Replace("\r\n", "\n")
        .Replace('\r', '\n')
        .Split('\n')
        .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)
                       && !line.StartsWith("[DEBUG]", StringComparison.Ordinal)))
        .Trim();

    private static RunResult Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        Exception? error = null;
        try
        {
            action();
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return new RunResult(Normalize(writer.ToString()), error);
    }

    private static RunResult RunInterpreter(string code)
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, "s6.old8");
        return Capture(() => program.Run(interpreter.Manager));
    }

    private static RunResult RunIl(string code)
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, "s6.old8");
        return Capture(() => Old8Lang.Compiler.Compiler.Compile(program, "s6.old8", interpreter)());
    }

    private static RunResult RunVm(string code)
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, "s6.old8");
        return Capture(() =>
        {
            var bytecode = new Old8Lang.Bytecode.BytecodeCompiler().Compile(program);
            new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute();
        });
    }

    private static void AssertAllModes(string expected, string code)
    {
        var interpreter = RunInterpreter(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);

        var il = RunIl(code);
        Assert.Null(il.Error);
        Assert.Equal(expected, il.Output);

        var vm = RunVm(code);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void NullishCoalescingLastItem_ReturnsFalsyLeftAndThrowsOnNull_AllModes()
    {
        const string code = """
            func pick(v) {
                return v ?? throw ValueError("missing")
            }
            PrintLine("zero:" + pick(0).ToStr())
            PrintLine("false:" + pick(false).ToStr())
            PrintLine("str:" + pick("").ToStr() + ".")
            PrintLine("five:" + pick(5).ToStr())
            try {
                PrintLine(pick(null))
            } catch (e) {
                PrintLine("caught:" + e.Message)
            }
            """;

        const string expected = """
            zero:0
            false:false
            str:.
            five:5
            caught:missing
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void NullishCoalescingChain_EvaluationOrderAndLaziness_AllModes()
    {
        const string code = """
            func t1() { PrintLine("T1"); return null }
            func t2() { PrintLine("T2"); return null }
            func r() { PrintLine("R"); return 7 }
            PrintLine("v:" + (t1() ?? r()).ToStr())
            try {
                PrintLine((t1() ?? t2() ?? throw ValueError("all-null")).ToStr())
            } catch (e) {
                PrintLine("chain:" + e.Message)
            }
            PrintLine("lazy:" + (0 ?? throw ValueError("x")).ToStr())
            PrintLine("lazy:" + (false ?? throw ValueError("y")).ToStr())
            """;

        const string expected = """
            T1
            R
            v:7
            T1
            T2
            chain:all-null
            lazy:0
            lazy:false
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void TernaryBranches_SelectedAndAllThrow_AllModes()
    {
        const string code = """
            func pick(c) {
                return c ? "yes" : throw StateError("denied")
            }
            PrintLine(pick(true))
            try {
                PrintLine(pick(false))
            } catch (e) {
                PrintLine("t:" + e.Message)
            }
            func allThrow(c) {
                return c ? throw StateError("y") : throw StateError("n")
            }
            try {
                PrintLine(allThrow(false))
            } catch (e) {
                PrintLine("all:" + e.Message)
            }
            PrintLine("done")
            """;

        const string expected = """
            yes
            t:denied
            all:n
            done
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void MatchAndSwitchResults_AllModes()
    {
        const string code = """
            func text(s) {
                return match s {
                    case 200 -> "ok"
                    default -> throw HttpError("fail", statusCode: s)
                }
            }
            PrintLine(text(200))
            try {
                PrintLine(text(500))
            } catch (e) {
                PrintLine("match:" + e.Message)
            }
            func text2(s) {
                return switch s {
                    case 200 -> "ok"
                    default -> throw StateError("bad2")
                }
            }
            PrintLine(text2(200))
            try {
                text2(404)
            } catch (e) {
                PrintLine("switch:" + e.Message)
            }
            """;

        const string expected = """
            ok
            match:fail
            ok
            switch:bad2
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void AllThrowBranches_TypedReturnAndSecondArgument_KeepOuterCallIntact_AllModes()
    {
        const string code = """
            func mark(tag) {
                PrintLine("mark:" + tag)
                return 10
            }
            func combine(a, b) -> int {
                PrintLine("combine:" + a.ToStr() + ":" + b.ToStr())
                return a + b
            }
            func allThrowInt(c) -> int {
                return c ? throw StateError("y") : throw StateError("n")
            }
            try {
                PrintLine(combine(mark("L"), allThrowInt(false)).ToStr())
                PrintLine("wrong")
            } catch (e) {
                PrintLine("caught:" + e.Message)
            }
            try {
                PrintLine(combine(2, true ? throw ValueError("b1") : throw ValueError("b2")).ToStr())
                PrintLine("wrong2")
            } catch (e) {
                PrintLine("nested:" + e.Message)
            }
            PrintLine("after:" + combine(1, 2).ToStr())
            """;

        AssertAllModes("""
            mark:L
            caught:n
            nested:b1
            combine:1:2
            after:3
            """, code);
    }

    [Fact]
    public void AsyncThrowFrom_RightAndCauseEvaluatedOnlyWhenLeftSucceeds_AllModes()
    {
        const string code = """
            async func failLeft() {
                PrintLine("left")
                throw StateError("left-fail")
            }
            async func mkRight() {
                PrintLine("right-construction")
                return ValueError("right")
            }
            async func mkCause() {
                PrintLine("cause")
                return TypeError("cause")
            }
            async func runLeftFailure() {
                return (await failLeft()) ?? throw await mkRight() from await mkCause()
            }
            try {
                PrintLine(await runLeftFailure())
            } catch (e) {
                PrintLine("left:" + e.Message + ":" + (e.Cause == null).ToStr())
            }
            async func runNeeded() {
                return null ?? throw await mkRight() from await mkCause()
            }
            try {
                PrintLine(await runNeeded())
            } catch (e) {
                PrintLine("needed:" + e.Message + ":" + e.Cause.Message)
            }
            """;

        AssertAllModes("""
            left
            left:left-fail:true
            right-construction
            cause
            needed:right:cause
            """, code);
    }

    [Fact]
    public void ThrowExpressionPositions_MatchThrowStatementSemanticsPerMode()
    {
        const string code = """
            func expr(v) {
                return v ?? throw ValueError("expr")
            }
            func stmt() {
                throw ValueError("stmt")
            }
            try { expr(null) } catch (e) { PrintLine("expr:" + e.Line.ToStr()) }
            try { stmt() } catch (e) { PrintLine("stmt:" + e.Line.ToStr()) }
            func caused(v) {
                return v ?? throw ValueError("caused") from ValueError("why")
            }
            try { caused(null) } catch (e) { PrintLine("cause:" + e.Line.ToStr() + ":" + e.Cause.Message) }
            """;

        // 值型 throw 与 throw 语句共用同一抛出点语义：throw 前轻量登记位置，捕获时补齐；
        // 显式 from 三模式都有正确行（S7 跨层源位置）。
        const string expectedInterpreter = """
            expr:2
            stmt:5
            cause:10:why
            """;
        const string expectedVm = """
            expr:2
            stmt:5
            cause:10:why
            """;

        var interpreter = RunInterpreter(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expectedInterpreter, interpreter.Output);

        var il = RunIl(code);
        Assert.Null(il.Error);
        Assert.Equal(expectedInterpreter, il.Output);

        var vm = RunVm(code);
        Assert.Null(vm.Error);
        Assert.Equal(expectedVm, vm.Output);
    }

    [Fact]
    public void CauseAndImplicitContext_AllModes()
    {
        const string code = """
            try {
                try {
                    throw ValueError("root")
                } catch (inner) {
                    PrintLine(null ?? throw StateError("outer"))
                }
            } catch (e) {
                PrintLine("ctx:" + (e.Context == null).ToStr() + ":" + e.Context.Message)
            }
            try {
                PrintLine(null ?? throw ValueError("wrapped") from ValueError("why"))
            } catch (e) {
                PrintLine("from:" + e.Message + ":" + e.Cause.Message + ":" + e.GetChain().Count.ToStr())
            }
            try {
                PrintLine(null ?? throw ValueError("suppressed") from null)
            } catch (e) {
                PrintLine("null:" + (e.Cause == null).ToStr())
            }
            """;

        const string expected = """
            ctx:false:root
            from:wrapped:why:2
            null:true
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void AsyncOperands_StagingAndUnselectedBranch_AllModes()
    {
        const string code = """
            async func id(v) {
                return v
            }
            async func mkerr(tag) {
                PrintLine("mk:" + tag)
                return ValueError(tag)
            }
            async func run1() {
                a <- await id(null)
                return a ?? throw await mkerr("payload")
            }
            async func run2() {
                a <- await id(7)
                return a ?? throw await mkerr("skip")
            }
            async func run3(c) {
                v <- await id(c)
                return v ? "yes" : throw await mkerr("branch")
            }
            try {
                PrintLine(await run1())
            } catch (e) {
                PrintLine("run1:" + e.Message)
            }
            PrintLine("run2:" + (await run2()).ToStr())
            try {
                PrintLine(await run3(false))
            } catch (e) {
                PrintLine("run3:" + e.Message)
            }
            """;

        const string expected = """
            mk:payload
            run1:payload
            run2:7
            mk:branch
            run3:branch
            """;

        AssertAllModes(expected, code);
    }
}