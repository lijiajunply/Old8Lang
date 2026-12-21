using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Errors;

/// <summary>
/// S3 重抛与异常链：裸重抛、显式重抛、原因/上下文、求值顺序、跨任务/生成器恢复和清理。
/// </summary>
public class ErrorThrowChainCrossModeTests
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
        var program = interpreter.Build(code, "s3.old8");
        return Capture(() => program.Run(interpreter.Manager));
    }

    private static RunResult RunIl(string code)
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, "s3.old8");
        return Capture(() => Old8Lang.Compiler.Compiler.Compile(program, "s3.old8", interpreter)());
    }

    private static RunResult RunVm(string code)
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, "s3.old8");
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
    public void BareAndExplicitRethrow_LocationIdentityAndCause_AllModes()
    {
        const string code = """
            try {
                try {
                    throw ValueError("first")
                } catch (ValueError e) {
                    innerLine <- e.Line
                    innerReq <- e.RequestId
                    PrintLine("inner:" + typeof(e).Name + ":" + e.Message + ":" + e.ErrorCode + ":" + e.Line.ToStr())
                    throw
                }
            } catch (ValueError outer) {
                PrintLine("bare:" + typeof(outer).Name + ":" + outer.Message + ":" + outer.ErrorCode + ":" + outer.Line.ToStr() + ":" + (outer.Line == innerLine).ToStr() + ":" + (outer.RequestId == innerReq).ToStr())
            }
            try {
                try {
                    try {
                        throw ValueError("root")
                    } catch (r) {
                        throw TypeError("second") from r
                    }
                } catch (e) {
                    innerLine2 <- e.Line
                    innerReq2 <- e.RequestId
                    e.AddNote("n1")
                    e.AddNote("n2")
                    throw e
                }
            } catch (outer2) {
                PrintLine("explicit:" + typeof(outer2).Name + ":" + outer2.Message + ":" + outer2.ErrorCode + ":" + outer2.Line.ToStr() + ":" + (outer2.Line == innerLine2).ToStr() + ":" + (outer2.RequestId == innerReq2).ToStr() + ":" + outer2.Notes.Count.ToStr() + ":" + (outer2.Notes[0] == "n1").ToStr() + ":" + outer2.Cause.Message + ":" + outer2.GetChain().Count.ToStr())
            }
            """;

        const string expected = """
            inner:ValueError:first:VALUE_ERROR:3
            bare:ValueError:first:VALUE_ERROR:3:true:true
            explicit:TypeError:second:TYPE_ERROR:25:false:false:2:true:root:2
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void BareRethrow_IgnoresReassignmentAndInnerCatch_AllModes()
    {
        const string code = """
            try {
                try {
                    throw ValueError("orig")
                } catch (e) {
                    e <- ValueError("rebound")
                    if true {
                        for i in [1, 2] {
                            try {
                                throw TypeError("inner")
                            } catch (inner) {
                                PrintLine("inner:" + inner.Message)
                            }
                        }
                    }
                    throw
                }
            } catch (outer) {
                PrintLine("outer:" + typeof(outer).Name + ":" + outer.Message + ":" + outer.Line.ToStr())
            }
            try {
                try {
                    throw ValueError("looped")
                } catch (e) {
                    for i in [1] {
                        throw
                    }
                }
            } catch (outer2) {
                PrintLine("loop:" + outer2.Message + ":" + outer2.Line.ToStr())
            }
            """;

        const string expected = """
            inner:inner
            inner:inner
            outer:ValueError:orig:3
            loop:looped:22
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ExceptionChain_FromImplicitContextAndSuppression_AllModes()
    {
        const string code = """
            try {
                try {
                    try {
                        throw ValueError("A")
                    } catch (e) {
                        throw ValueError("B") from e
                    }
                } catch (e) {
                    throw TypeError("C") from e
                }
            } catch (e) {
                chain <- e.GetChain()
                PrintLine("chain:" + chain.Count.ToStr() + ":" + e.Message + ":" + e.GetRootCause().Message + ":" + e.GetRootCause().ErrorCode)
                for item in chain {
                    PrintLine("c:" + item.Message + ":" + item.ErrorCode + ":" + item.Line.ToStr())
                }
            }
            try {
                try {
                    throw ValueError("root")
                } catch (inner) {
                    throw TypeError("outer")
                }
            } catch (e) {
                PrintLine("implicit:" + (e.Cause == null).ToStr() + ":" + e.Context.Message + ":" + e.Context.ErrorCode + ":" + e.GetChain().Count.ToStr())
            }
            try {
                try {
                    throw ValueError("root2")
                } catch (inner) {
                    throw TypeError("outer2") from ValueError("explicit")
                }
            } catch (e) {
                PrintLine("explicit:" + e.Cause.Message + ":" + e.Context.Message + ":" + e.GetChain().Count.ToStr())
            }
            try {
                try {
                    throw ValueError("root3")
                } catch (inner) {
                    throw TypeError("outer3") from null
                }
            } catch (e) {
                PrintLine("suppressed:" + (e.Cause == null).ToStr() + ":" + e.Context.Message + ":" + e.GetChain().Count.ToStr())
            }
            try {
                try {
                    throw null
                } catch (e) {
                    throw ValueError("null-out") from e
                }
            } catch (e) {
                PrintLine("nullcause:" + (e.Cause == null).ToStr() + ":" + e.GetChain().Count.ToStr())
            }
            try {
                try {
                    throw null
                } catch (e) {
                    throw ValueError("wrap-out") from Exception.Wrap(e)
                }
            } catch (e) {
                PrintLine("wrapcause:" + e.Cause.Type + ":" + (e.Cause.Value == null).ToStr() + ":" + e.GetChain().Count.ToStr())
            }
            """;

        const string expected = """
            chain:3:C:A:VALUE_ERROR
            c:C:TYPE_ERROR:9
            c:B:VALUE_ERROR:6
            c:A:VALUE_ERROR:4
            implicit:true:root:VALUE_ERROR:2
            explicit:explicit:root2:2
            suppressed:true:root3:1
            nullcause:true:1
            wrapcause:RuntimeError:true:2
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ThrowRawValueWithCause_AndEvaluationOrder_AllModes()
    {
        const string code = """
            try {
                throw "raw" from ValueError("why")
            } catch (e) {
                w <- Exception.Wrap(e)
                PrintLine("raw:" + typeof(e) + ":" + e + ":" + w.Message + ":" + w.Cause.Message + ":" + w.Value)
            }
            func leftOk() {
                PrintLine("L-OK")
                return "value1"
            }
            func rightOk() {
                PrintLine("R-OK")
                return ValueError("why-ok")
            }
            try {
                throw leftOk() from rightOk()
            } catch (e) {
                w <- Exception.Wrap(e)
                PrintLine("ok:" + typeof(e) + ":" + w.Message + ":" + w.Cause.Message)
            }
            func leftFail() {
                PrintLine("L-FAIL")
                throw ValueError("left-fail")
            }
            func neverRight() {
                PrintLine("R-NEVER")
                return ValueError("never")
            }
            try {
                throw leftFail() from neverRight()
            } catch (e) {
                PrintLine("left-fail:" + e.Message + ":" + (e.Cause == null).ToStr())
            }
            func left2() {
                PrintLine("L2")
                return "value2"
            }
            func rightFail() {
                PrintLine("R2-FAIL")
                throw ValueError("right-fail")
            }
            try {
                throw left2() from rightFail()
            } catch (e) {
                PrintLine("right-fail:" + e.Message + ":" + (e.Cause == null).ToStr())
            }
            """;

        const string expected = """
            raw:String:raw:raw:why:raw
            L-OK
            R-OK
            ok:String:value1:why-ok
            L-FAIL
            left-fail:left-fail:true
            L2
            R2-FAIL
            right-fail:right-fail:true
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ThrowSelfCycleAndLongChain_AllModes()
    {
        const string code = """
            try {
                throw ValueError("self")
            } catch (e) {
                try {
                    throw e from e
                } catch (inner) {
                    PrintLine("selfcycle:" + typeof(inner).Name + ":" + inner.ErrorCode + ":" + inner.Message + ":" + inner.Line.ToStr())
                }
            }
            try {
                try {
                    throw ValueError("root")
                } catch (e) {
                    throw TypeError("mid") from e
                }
            } catch (e) {
                PrintLine("single:" + e.GetChain().Count.ToStr() + ":" + e.GetRootCause().Message)
            }
            try {
                throw ValueError("alone")
            } catch (e) {
                PrintLine("alone:" + e.GetChain().Count.ToStr() + ":" + (e.GetRootCause().Message == e.Message).ToStr())
            }
            current <- ValueError("leaf")
            for i in [1, 2, 3, 4, 5] {
                try {
                    throw ValueError("step") from current
                } catch (e) {
                    current <- e
                }
            }
            PrintLine("long:" + current.GetChain().Count.ToStr() + ":" + current.GetRootCause().Message)
            """;

        const string expected = """
            selfcycle:ValueError:VALUE_ERROR:self:5
            single:2:root
            alone:1:true
            long:6:leaf
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void AsyncAwaitAndIndependentTasks_RestoreOwnHandlers_AllModes()
    {
        const string code = """
            async func helper(tag) {
                return tag
            }
            async func work(tag) {
                try {
                    throw ValueError(tag)
                } catch (e) {
                    e.AddNote("n-" + tag)
                    PrintLine("before:" + tag + ":" + e.Message)
                    n <- await helper(tag)
                    PrintLine("after:" + tag + ":" + n + ":" + e.Message)
                    throw
                }
            }
            t1 <- work("one")
            t2 <- work("two")
            try {
                await t1
            } catch (e) {
                PrintLine("t1:" + e.Message + ":" + e.Line.ToStr() + ":" + e.Notes.Count.ToStr() + ":" + e.Notes[0] + ":" + e.Frames.Count.ToStr())
            }
            try {
                await t2
            } catch (e) {
                PrintLine("t2:" + e.Message + ":" + e.Line.ToStr() + ":" + e.Notes.Count.ToStr() + ":" + e.Notes[0] + ":" + e.Frames.Count.ToStr())
            }
            """;

        const string expected = """
            before:one:one
            after:one:one:one
            before:two:two
            after:two:two:two
            t1:one:6:1:n-one:1
            t2:two:6:1:n-two:1
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void GeneratorYieldThenBareRethrow_PreservesRecord_AllModes()
    {
        const string code = """
            func gen() {
                try {
                    yield 1
                    throw ValueError("boom")
                } catch (e) {
                    e.AddNote("g-note")
                    yield 2
                    throw
                }
            }
            try {
                for x in gen() {
                    PrintLine("x:" + x.ToStr())
                }
            } catch (e) {
                PrintLine("caught:" + typeof(e).Name + ":" + e.Message + ":" + e.ErrorCode + ":" + e.Line.ToStr() + ":" + e.Notes.Count.ToStr() + ":" + (e.Notes[0] == "g-note").ToStr())
            }
            """;

        const string expected = """
            x:1
            x:2
            caught:ValueError:boom:VALUE_ERROR:4:1:true
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void InnerUnmatchedCatch_CleansUpOnceOuterSeesOriginal_AllModes()
    {
        const string code = """
            count <- 0
            try {
                try {
                    throw ValueError("orig")
                } catch (TypeError e) {
                    PrintLine("wrong")
                } finally {
                    count <- count + 1
                    PrintLine("inner-finally")
                }
            } catch (ValueError e) {
                PrintLine("outer:" + typeof(e).Name + ":" + e.Message + ":" + e.ErrorCode + ":" + e.Line.ToStr() + ":" + count.ToStr())
            }
            """;

        const string expected = """
            inner-finally
            outer:ValueError:orig:VALUE_ERROR:4:1
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void Wrap_CapturedError_SharesNotesAndReevaluationUsesNewValue_AllModes()
    {
        const string code = """
            try {
                throw ValueError("m")
            } catch (e) {
                e.AddNote("n1")
                w1 <- Exception.Wrap(e)
                w2 <- Exception.Wrap(e)
                PrintLine("shared:" + (w1.RequestId == w2.RequestId).ToStr() + ":" + w1.Notes.Count.ToStr())
                w1.AddNote("n2")
                PrintLine("notes:" + e.Notes.Count.ToStr() + ":" + w2.Notes.Count.ToStr() + ":" + (e.Notes[1] == "n2").ToStr())
                e <- ValueError("new")
                w3 <- Exception.Wrap(e)
                PrintLine("rebound:" + w3.Message + ":" + w3.Notes.Count.ToStr() + ":" + (w3.RequestId != w1.RequestId).ToStr())
            }
            """;

        const string expected = """
            shared:true:1
            notes:2:2:true
            rebound:new:0:true
            """;

        AssertAllModes(expected, code);
    }
}
