using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Errors;

/// <summary>
/// S4 联合捕获：类型集合任一命中、绑定形式、父子重叠、重复项与后续候选回退。
/// </summary>
public partial class CatchClauseS4CrossModeTests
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

    private static RunResult RunInterpreter(string code, string file = "catch-s4.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() => program.Run(interpreter.Manager));
    }

    private static RunResult RunIl(string code, string file = "catch-s4.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() => Old8Lang.Compiler.Compiler.Compile(program, file, interpreter)());
    }

    private static RunResult RunVm(string code, string file = "catch-s4.old8", string? baseDirectory = null)
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() =>
        {
            var bytecode = new Old8Lang.Bytecode.BytecodeCompiler().Compile(program);
            new Old8Lang.Bytecode.VM.VirtualMachine(bytecode, baseDirectory: baseDirectory).Execute();
        });
    }

    private static (RunResult Interpreter, RunResult Il, RunResult Vm) RunAllModes(
        string code, string file = "catch-s4.old8")
    {
        return (RunInterpreter(code, file), RunIl(code, file), RunVm(code, file));
    }

    private static void AssertAllModes(string expected, string code)
    {
        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Null(il.Error);
        Assert.Null(vm.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Equal(expected, il.Output);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void UnionCatch_TypesChildFallbackOmittedDiscardAndWildcard_AllModes()
    {
        const string code = """
            class AlphaError : RuntimeError {
                public Tag <- "alpha-field"
            }
            class BetaError : RuntimeError {
                public Tag <- "beta-field"
            }
            class ChildAlphaError : AlphaError {
                public Extra <- "child-field"
            }

            try {
                throw ValueError("v-msg", "V_CODE")
            } catch (TypeError | ValueError e) {
                PrintLine("value:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }

            try {
                throw TypeError("t-msg", "T_CODE")
            } catch (ValueError | TypeError e) {
                PrintLine("type:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }

            try {
                throw KeyError("k-msg")
            } catch (ValueError | TypeError e) {
                PrintLine("wrong")
            } catch (KeyError e) {
                PrintLine("fallback:" + typeof(e).Name + ":" + e.ErrorCode)
            }

            try {
                throw ChildAlphaError("c-msg", "C_CODE")
            } catch (AlphaError | BetaError e) {
                PrintLine("child:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Tag + ":" + e.Extra)
            }

            try {
                throw AlphaError("a-msg", "A_CODE")
            } catch (TypeError | AlphaError) {
                PrintLine("omitted:" + typeof(exception).Name + ":" + exception.ErrorCode)
            }

            try {
                throw "raw"
            } catch (BetaError | AlphaError) {
                PrintLine("wrong-raw")
            } catch (BetaError | Exception e) {
                PrintLine("wildcard:" + typeof(e) + ":" + e)
            }
            """;

        const string expected = """
            value:ValueError:V_CODE:v-msg
            type:TypeError:T_CODE:t-msg
            fallback:KeyError:KEY_ERROR
            child:ChildAlphaError:C_CODE:alpha-field:child-field
            omitted:AlphaError:A_CODE
            wildcard:String:raw
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void UnionCatch_DiscardAndLowercaseNamedForm_AllModes()
    {
        const string code = """
            class a : RuntimeError { }
            class b : RuntimeError { }

            try {
                throw ValueError("discard-me")
            } catch (ValueError | _) {
                PrintLine("discard-hit")
            }

            try {
                throw a("named-union", "A")
            } catch (a | b err) {
                PrintLine("named:" + typeof(err).Name + ":" + err.Message)
            }

            try {
                throw ValueError("trailing-discard")
            } catch (ValueError | TypeError _) {
                PrintLine("trailing-discard-hit")
            }
            """;

        const string expected = """
            discard-hit
            named:a:named-union
            trailing-discard-hit
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void UnionCatch_OverlapDuplicateAndFilterCallCount_AllModes()
    {
        const string code = """
            class AlphaError : RuntimeError { }
            class ChildAlphaError : AlphaError { }

            checks <- 0
            func allow(e, result:bool) -> bool {
                checks <- checks + 1
                return result
            }

            try {
                throw ChildAlphaError("child-msg", "CHILD")
            } catch (AlphaError | AlphaError e) where allow(e, true) {
                PrintLine("dup:" + typeof(e).Name + ":" + checks.ToStr())
            }

            checks <- 0
            try {
                throw ChildAlphaError("child-msg", "CHILD")
            } catch (AlphaError | RuntimeError e) where allow(e, false) {
                PrintLine("parent-first-wrong")
            } catch (ChildAlphaError | AlphaError e) where allow(e, true) {
                PrintLine("fallback:" + typeof(e).Name + ":" + checks.ToStr())
            }

            checks <- 0
            try {
                throw AlphaError("alpha-msg", "A")
            } catch (TypeError | BetaError e) where allow(e, true) {
                PrintLine("miss-wrong:" + checks.ToStr())
            } catch (AlphaError e) {
                PrintLine("miss-fallback:" + typeof(e).Name)
            }
            PrintLine("miss-checks:" + checks.ToStr())
            """;

        const string expected = """
            dup:ChildAlphaError:1
            fallback:ChildAlphaError:2
            miss-fallback:AlphaError
            miss-checks:0
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void Filter_U03_FalseNonBoolThrowFallbackKeepsOriginalAndRestoresBinding_AllModes()
    {
        const string code = """
            checks <- 0
            func allow(result:bool) -> bool {
                checks <- checks + 1
                return result
            }
            func throwFilter() -> bool {
                checks <- checks + 1
                throw ValueError("filter-boom", "F")
            }

            e <- "outer"
            try {
                throw ValueError("orig", "ORIG")
            } catch (ValueError e) where allow(false) {
                PrintLine("WRONG-false")
            } catch (ValueError e) where throwFilter() {
                PrintLine("WRONG-throw")
            } catch (ValueError e) {
                PrintLine("seen:" + e.Message + ":" + e.ErrorCode + ":" + checks.ToStr())
            }
            PrintLine("after:" + e)

            checks <- 0
            try {
                throw "orig"
            } catch (e) where 1 {
                PrintLine("WRONG-number")
            } catch (e) where "" {
                PrintLine("WRONG-string")
            } catch (e) where null {
                PrintLine("WRONG-null")
            } catch (e) where allow(true) {
                PrintLine("bool:" + e + ":" + checks.ToStr())
            }

            checks <- 0
            try {
                throw "orig"
            } catch (e) where throwFilter() {
                PrintLine("WRONG-throw-only")
            } catch (e) {
                PrintLine("throw-only:" + e + ":" + checks.ToStr())
            }
            """;

        const string expected = """
            seen:orig:ORIG:2
            after:outer
            bool:orig:1
            throw-only:orig:1
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void Handler_U04_ErrorDoesNotReachSiblingAndClosureKeepsCatchBinding_AllModes()
    {
        const string code = """
            e <- "outer"
            try {
                throw "inner"
            } catch (e) {
                PrintLine("in:" + e)
                fn <- () -> e
            }
            PrintLine("closure:" + fn())
            PrintLine("outer:" + e)

            try {
                try {
                    throw "first"
                } catch (e) {
                    PrintLine("handler:" + e)
                    throw "body-boom"
                } catch (e) {
                    PrintLine("WRONG-sibling")
                }
            } catch (e) {
                PrintLine("outer-catch:" + e)
            }

            try {
                throw "implicit"
            } catch {
                PrintLine("implicit:" + exception)
            }

            try {
                throw "discard"
            } catch (_) {
                PrintLine("discard-hit")
            }
            """;

        const string expected = """
            in:inner
            closure:inner
            outer:outer
            handler:first
            outer-catch:body-boom
            implicit:implicit
            discard-hit
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void CatchBodyDeclarations_StillVisibleAfterCatchWhileBindingRestores_AllModes()
    {
        const string code = """
            e <- "outer"
            try {
                throw "boom"
            } catch (e) {
                bodyLocal <- "kept"
                PrintLine("in:" + e)
            }
            PrintLine("body:" + bodyLocal)
            PrintLine("outer:" + e)
            """;

        AssertAllModes("in:boom\nbody:kept\nouter:outer", code);
    }

    [Fact]
    public void Async_U04_I02_HandlerErrorAndStateMachineControlFlow_AllModes()
    {
        const string code = """
            async func inner(x) -> string {
                await Task.Delay(1)
                return "v" + x.ToStr()
            }
            async func work() -> string {
                for i in [1, 2, 3] {
                    try {
                        if i == 1 {
                            continue
                        }
                        if i == 2 {
                            return await inner(i)
                        }
                        if i == 3 {
                            return "bad"
                        }
                    } catch (e) {
                        return "caught:" + e
                    }
                }
                return "end"
            }
            async func af() -> string {
                try {
                    throw "orig"
                } catch (e) where e != "" {
                    v <- await inner(9)
                    return v + ":" + e
                }
                return "bad"
            }
            async func boomBody() -> string {
                try {
                    try {
                        throw "first"
                    } catch (e) {
                        await Task.Delay(1)
                        throw "body-boom"
                    } catch (e) {
                        return "WRONG-sibling"
                    }
                } catch (e) {
                    return "outer:" + e
                }
                return "bad2"
            }
            PrintLine(await work())
            PrintLine(await af())
            PrintLine(await boomBody())
            PrintLine(await work())
            PrintLine(await af())
            PrintLine(await boomBody())
            """;

        const string expected = """
            v2
            v9:orig
            outer:body-boom
            v2
            v9:orig
            outer:body-boom
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void NestedHandlers_I03_MethodCaptureUnwindAndRepeatedCalls_AllModes()
    {
        const string code = """
            class Catcher {
                public tag <- ""
                init(tag) {
                    this.tag <- tag
                }
                func run(n) -> string {
                    try {
                        try {
                            throw ValueError("m" + n.ToStr())
                        } catch (ValueError e) where e.Message != "" {
                            return this.tag + ":" + e.Message + ":" + e.Line.ToStr()
                        }
                    } catch (e) {
                        return "outer:" + e
                    }
                    return "bad"
                }
            }
            c <- Catcher("t")
            for i in [1, 2, 3] {
                PrintLine(c.run(i))
            }
            func depth(n) -> string {
                if n == 0 {
                    try {
                        throw "bottom"
                    } catch (e) {
                        return "b:" + e
                    }
                }
                try {
                    return depth(n - 1)
                } catch (e) {
                    return "wrap" + n.ToStr() + ":" + e
                }
            }
            PrintLine(depth(3))
            PrintLine(depth(1))
            PrintLine(c.run(7))
            """;

        const string expected = """
            t:m1:9
            t:m2:9
            t:m3:9
            b:bottom
            b:bottom
            t:m7:9
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void GeneratorHosts_I01_InterleavedResumeRethrowAndOrdinaryCatch_Interpreter()
    {
        const string code = """
            func gen(tag) {
                try {
                    throw "e-" + tag
                } catch (e) where e != "" {
                    yield "y1-" + tag + ":" + e
                    if tag == "a" {
                        throw
                    }
                    yield "y2-" + tag + ":" + e
                }
                yield "done-" + tag
            }
            g1 <- gen("a")
            g2 <- gen("b")
            PrintLine(g1())
            PrintLine(g2())
            try {
                r1 <- g1()
                PrintLine(r1)
            } catch (e) {
                PrintLine("g1-rethrow:" + e)
            }
            PrintLine(g2())
            try {
                throw "ordinary"
            } catch (e) {
                PrintLine("ordinary:" + e)
            }
            """;

        const string expected = """
            y1-a:e-a
            y1-b:e-b
            g1-rethrow:e-a
            y2-b:e-b
            ordinary:ordinary
            """;

        var depthBefore = LangErrorRuntime.GetHandlerDepth();
        var interpreter = RunInterpreter(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Equal(depthBefore, LangErrorRuntime.GetHandlerDepth());
    }
}
