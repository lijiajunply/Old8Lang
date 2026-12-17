using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Baseline;

/// <summary>
/// S0 旧行为特征：异常原值、catch 头与作用域、匹配/过滤、finally、错误成员、重抛与模块同名。
/// 断言刻意锁定当前三模式输出及已知差异，作为后续增强的迁移对照。
/// </summary>
[Collection("Sequential")]
public partial class ExceptionBaselineCrossModeTests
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
        var original = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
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
            Console.SetOut(original);
        }

        return new RunResult(Normalize(writer.ToString()), error);
    }

    private static RunResult RunInterpreter(string code, string file = "baseline.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() => program.Run(interpreter.Manager));
    }

    private static RunResult RunIl(string code, string file = "baseline.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() => Old8Lang.Compiler.Compiler.Compile(program, file, interpreter)());
    }

    private static RunResult RunVm(string code, string file = "baseline.old8", string? baseDirectory = null)
    {
        var interpreter = new LangInterpreter();
        var bytecode = new Old8Lang.Bytecode.BytecodeCompiler().Compile(interpreter.Build(code, file));
        return Capture(() => new Old8Lang.Bytecode.VM.VirtualMachine(bytecode, baseDirectory: baseDirectory).Execute());
    }

    private static (RunResult Interpreter, RunResult Il, RunResult Vm) RunAllModes(
        string code, string file = "baseline.old8")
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
    public void RawPayloads_PreserveTypeValueAndMutableReference()
    {
        const string code = """
            class ProbeBox {
                public v:int
                public func init(v:int) -> void {
                    this.v <- v
                }
            }

            try {
                throw null
            } catch (e) {
                PrintLine("null:" + (e == null).ToStr() + ":" + ("" + typeof(e)))
            }

            try {
                throw ""
            } catch (e) {
                PrintLine("empty-str:" + (e == "").ToStr() + ":" + ("" + typeof(e)))
            }

            try {
                throw 42
            } catch (e) {
                PrintLine("int:" + (e == 42).ToStr() + ":" + ("" + typeof(e)))
            }

            try {
                throw true
            } catch (e) {
                PrintLine("bool:" + (e == true).ToStr() + ":" + ("" + typeof(e)))
            }

            try {
                throw [1, 2, 3]
            } catch (e) {
                PrintLine("array:" + e[1].ToStr() + ":" + ("" + typeof(e)))
                e[1] <- 9
                PrintLine("array-mut:" + e[1].ToStr())
            }

            try {
                throw {1, 2, 3}
            } catch (e) {
                PrintLine("list:" + e[1].ToStr() + ":" + ("" + typeof(e)))
                e[1] <- 8
                PrintLine("list-mut:" + e[1].ToStr())
            }

            try {
                throw {"k": 7}
            } catch (e) {
                PrintLine("dict:" + e["k"].ToStr() + ":" + ("" + typeof(e)))
                e["k"] <- 11
                PrintLine("dict-mut:" + e["k"].ToStr())
            }

            shared <- ProbeBox(5)
            try {
                throw shared
            } catch (e) {
                PrintLine("object:" + e.v.ToStr() + ":" + ("" + typeof(e)))
                e.v <- 13
                PrintLine("object-mut:" + e.v.ToStr())
            }
            PrintLine("outer-object:" + shared.v.ToStr())
            """;

        const string expected = """
            null:true:Null
            empty-str:true:String
            int:true:Int
            bool:true:Bool
            array:2:Array
            array-mut:9
            list:2:List
            list-mut:8
            dict:7:Dictionary
            dict-mut:11
            object:5:ProbeBox
            object-mut:13
            outer-object:13
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void RawPayloadEquality_LeftAndRightOrder_AllModes()
    {
        const string code = """
            class ProbeBox {
                public v:int
                public func init(v:int) -> void {
                    this.v <- v
                }
            }

            try {
                throw null
            } catch (e) {
                PrintLine("null:" + (e == null).ToStr() + ":" + (null == e).ToStr())
            }

            try {
                throw ""
            } catch (e) {
                PrintLine("empty-str:" + (e == "").ToStr() + ":" + ("" == e).ToStr())
            }

            try {
                throw 42
            } catch (e) {
                PrintLine("int:" + (e == 42).ToStr() + ":" + (42 == e).ToStr())
            }

            try {
                throw true
            } catch (e) {
                PrintLine("bool:" + (e == true).ToStr() + ":" + (true == e).ToStr())
            }

            shared <- ProbeBox(5)
            try {
                throw shared
            } catch (e) {
                PrintLine("object:" + (e == shared).ToStr() + ":" + (shared == e).ToStr())
            }
            """;

        const string expected = """
            null:true:true
            empty-str:true:true
            int:true:true
            bool:true:true
            object:true:true
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void CatchHeads_BareEmptySingleAndDiscard_ExecuteInAllModes()
    {
        const string code = """
            try {
                throw "b1"
            } catch {
                PrintLine("bare:" + (exception == "b1").ToStr())
            }
            try {
                throw "b2"
            } catch () {
                PrintLine("empty:" + (exception == "b2").ToStr())
            }
            try {
                throw "b3"
            } catch (single) {
                PrintLine("single:" + (single == "b3").ToStr())
            }
            try {
                throw "b4"
            } catch (_) {
                PrintLine("discard-hit")
            }
            """;

        AssertAllModes("bare:true\nempty:true\nsingle:true\ndiscard-hit", code);
    }

    [Fact]
    public void CatchBindings_RestoreOuterSameNameBindings_AllModes()
    {
        const string code = """
            e <- "outer"
            try {
                throw "e"
            } catch (e) {
                PrintLine("before:" + e.ToStr())
            }
            PrintLine("after:" + e.ToStr())
            exception <- "outer-ex"
            try {
                throw "b"
            } catch {
                PrintLine("implicit:" + exception.ToStr())
            }
            PrintLine("implicit-after:" + exception.ToStr())
            """;

        AssertAllModes("before:e\nafter:outer\nimplicit:b\nimplicit-after:outer-ex", code);
    }

    [Fact]
    public void CatchBindings_UndeclaredAfterCatch_NameErrorOrCompileError_PerMode()
    {
        const string code = """
            try {
                throw "e"
            } catch (e) {
                PrintLine("before:" + e.ToStr())
            }
            PrintLine("after:" + e.ToStr())
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Equal("before:e", interpreter.Output);
        var interpreterError = Assert.IsAssignableFrom<Old8Exception>(interpreter.Error);
        Assert.Equal("NAME_ERROR", interpreterError.ErrorCode);

        Assert.Equal("before:e", vm.Output);
        var vmError = Assert.IsAssignableFrom<Old8Exception>(vm.Error);
        Assert.Equal("NAME_ERROR", vmError.ErrorCode);

        Assert.NotNull(il.Error);
        Assert.Contains("变量 'e' 未声明", il.Error!.Message);
        Assert.Equal("", il.Output);
    }

    [Fact]
    public void DiscardCatch_DoesNotBindUnderscoreOrImplicitException_PerMode()
    {
        const string code = """
            try {
                throw "d2"
            } catch (_) {
                PrintLine("hit")
                PrintLine(exception.ToStr())
            }
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Equal("hit", interpreter.Output);
        var interpreterError = Assert.IsAssignableFrom<Old8Exception>(interpreter.Error);
        Assert.Equal("NAME_ERROR", interpreterError.ErrorCode);

        Assert.Equal("hit", vm.Output);
        var vmError = Assert.IsAssignableFrom<Old8Exception>(vm.Error);
        Assert.Equal("NAME_ERROR", vmError.ErrorCode);

        Assert.Equal("", il.Output);
        Assert.NotNull(il.Error);
        Assert.Contains("exception", il.Error!.Message);
    }

    [Fact]
    public void TypedCatch_OrderParentMatchingAndHostName_AllModes()
    {
        const string code = """
            try {
                x <- 10 / 0
            } catch (ZeroDivisionError e) {
                PrintLine("zd-first:" + e.ErrorCode)
            } catch (RuntimeError e) {
                PrintLine("rt-wrong:" + e.ErrorCode)
            }

            try {
                x <- 10 / 0
            } catch (RuntimeError e) {
                PrintLine("rt-first:" + e.ErrorCode)
            } catch (ZeroDivisionError e) {
                PrintLine("zd-wrong:" + e.ErrorCode)
            }

            try {
                x <- 10 / 0
            } catch (DivideByZeroException e) {
                PrintLine("clr-wrong")
            } catch (Exception e) {
                PrintLine("clr-fallback:" + e.ErrorCode)
            }

            try {
                d <- {"a": 1}
                x <- d["missing"]
            } catch (KeyError e) {
                PrintLine("key-first:" + e.ErrorCode)
            }

            try {
                x <- 10 / 2
                throw "plain"
            } catch (RuntimeError e) {
                PrintLine("plain-rt-wrong")
            } catch (Exception e) {
                PrintLine("plain-fallback:" + ("" + typeof(e)) + ":" + e)
            }
            """;

        const string expected = """
            zd-first:ZERO_DIVISION_ERROR
            rt-first:ZERO_DIVISION_ERROR
            clr-fallback:ZERO_DIVISION_ERROR
            key-first:KEY_ERROR
            plain-fallback:String:plain
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void FilterEvaluation_TrueFalseNonBoolAndThrowRejects_AllModes()
    {
        const string code = """
            count <- 0
            func bump(ok:bool) -> bool {
                count <- count + 1
                return ok
            }
            func failFilter(x) -> bool {
                throw "filter-boom"
            }

            try {
                throw "orig"
            } catch (e) where bump(true) {
                PrintLine("true-hit:" + e)
            }
            PrintLine("count-true:" + count.ToStr())

            count <- 0
            try {
                throw "orig"
            } catch (e) where bump(false) {
                PrintLine("false-wrong")
            } catch (e) {
                PrintLine("false-fallback:" + e)
            }
            PrintLine("count-false:" + count.ToStr())

            count <- 0
            try {
                throw "orig"
            } catch (e) where count {
                PrintLine("nonbool-wrong")
            } catch (e) {
                PrintLine("nonbool-fallback:" + e)
            }
            PrintLine("count-nonbool:" + count.ToStr())

            count <- 0
            try {
                try {
                    throw "orig"
                } catch (e) where failFilter(e) {
                    PrintLine("throwfilter-wrong")
                }
            } catch (x) {
                PrintLine("filter-throw:" + ("" + typeof(x)) + ":" + (x == "filter-boom").ToStr())
            }
            PrintLine("count-throw:" + count.ToStr())
            """;

        const string expected = """
            true-hit:orig
            count-true:1
            false-fallback:orig
            count-false:1
            nonbool-fallback:orig
            count-nonbool:0
            filter-throw:String:false
            count-throw:0
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void Finally_OrderReturnAndSecondaryThrow_AllModes()
    {
        const string code = """
            func tryReturn() -> int {
                try {
                    PrintLine("try-before-return")
                    return 7
                } finally {
                    PrintLine("try-finally")
                }
            }

            func catchReturn() -> int {
                try {
                    throw "x"
                } catch (e) {
                    PrintLine("catch-before-return")
                    return 8
                } finally {
                    PrintLine("catch-finally")
                }
            }

            func finallyReturnNormal() -> int {
                try {
                    return 1
                } finally {
                    return 2
                }
            }

            func finallyThrowOverrides() -> int {
                try {
                    throw "orig"
                } catch (e) {
                    PrintLine("catch:" + e)
                    return 1
                } finally {
                    throw "cleanup"
                }
            }

            PrintLine("r1:" + tryReturn().ToStr())
            PrintLine("r2:" + catchReturn().ToStr())
            PrintLine("r3:" + finallyReturnNormal().ToStr())
            try {
                r4 <- finallyThrowOverrides()
                PrintLine("r4-wrong:" + r4.ToStr())
            } catch (e) {
                PrintLine("r4-caught:" + e)
            }

            try {
                try {
                    throw "orig"
                } finally {
                    PrintLine("cleanup-runs")
                    throw "cleanup2"
                }
            } catch (e) {
                PrintLine("outer:" + e)
            }
            """;

        const string expected = """
            try-before-return
            try-finally
            r1:7
            catch-before-return
            catch-finally
            r2:8
            r3:2
            catch:orig
            r4-caught:cleanup
            cleanup-runs
            outer:cleanup2
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void Finally_ReturnBreakContinueIgnoredDuringExceptionPropagation_AllModes()
    {
        const string code = """
            func fReturn() -> int {
                try {
                    throw "orig"
                } finally {
                    return 2
                }
            }
            func fBreak() -> int {
                i <- 0
                while i < 2 {
                    i <- i + 1
                    try {
                        throw "orig"
                    } finally {
                        break
                    }
                }
                return 99
            }
            func fContinue() -> int {
                i <- 0
                while i < 2 {
                    i <- i + 1
                    try {
                        throw "orig"
                    } finally {
                        continue
                    }
                }
                return 99
            }
            try {
                x <- fReturn()
                PrintLine("ret:" + x.ToStr())
            } catch (e) {
                PrintLine("ret-caught-type:" + typeof(e) + ":" + e.ToStr())
            }
            try {
                x <- fBreak()
                PrintLine("brk:" + x.ToStr())
            } catch (e) {
                PrintLine("brk-caught-type:" + typeof(e) + ":" + e.ToStr())
            }
            try {
                x <- fContinue()
                PrintLine("cont:" + x.ToStr())
            } catch (e) {
                PrintLine("cont-caught-type:" + typeof(e) + ":" + e.ToStr())
            }
            """;

        AssertAllModes("ret-caught-type:String:orig\nbrk-caught-type:String:orig\ncont-caught-type:String:orig", code);
    }

    [Fact]
    public void ErrorMembers_NormalEngineError_PerMode()
    {
        const string code = """
            try {
                z <- 1 / 0
            } catch (e) {
                PrintLine("zd-type:" + typeof(e))
                PrintLine("zd-str:" + e.ToStr())
                PrintLine("zd-msg:" + e.Message)
                PrintLine("zd-code:" + e.ErrorCode)
                try {
                    st <- e.StackTrace
                    PrintLine("zd-stack-type:" + typeof(st))
                    PrintLine("zd-stack-len:" + st.Length.ToStr())
                } catch (se) {
                    PrintLine("zd-stack-err:" + typeof(se) + ":" + se.Message)
                }
            }
            try {
                throw "raw"
            } catch (e) {
                PrintLine("raw-type:" + typeof(e))
                PrintLine("raw-str:" + e.ToStr())
                try {
                    PrintLine("raw-msg:" + e.Message)
                } catch (me) {
                    PrintLine("raw-msg-err:" + typeof(me) + ":" + me.Message)
                }
                try {
                    PrintLine("raw-code:" + e.ErrorCode)
                } catch (ce) {
                    PrintLine("raw-code-err:" + typeof(ce) + ":" + ce.Message)
                }
                try {
                    st <- e.StackTrace
                    PrintLine("raw-stack-type:" + typeof(st))
                } catch (se) {
                    PrintLine("raw-stack-err:" + typeof(se) + ":" + se.Message)
                }
            }
            """;

        const string prefix = """
            zd-type:ZeroDivisionError
            zd-str:除零错误
            zd-msg:除零错误
            zd-code:ZERO_DIVISION_ERROR
            """;
        const string suffix = """
            raw-type:String
            raw-str:raw
            raw-msg-err:AttributeError:类型 'String' 没有属性 'Message'
            raw-code-err:AttributeError:类型 'String' 没有属性 'ErrorCode'
            raw-stack-err:AttributeError:类型 'String' 没有属性 'StackTrace'
            """;

        // S1 迁移：错误对象统一暴露 StackTrace（未知为空串），三模式成员面一致；原值载荷仍按原值处理。
        var (interpreter, il, vm) = RunAllModes(code);
        var expected = prefix + "\n" + "zd-stack-type:String\nzd-stack-len:0\n" + suffix;
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(expected, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void ErrorMemberMatrix_NormalEngineError_PerMode()
    {
        const string code = """
            try {
                z <- 1 / 0
            } catch (e) {
                PrintLine("zd-typeof:" + typeof(e))
                PrintLine("zd-tostr:" + e.ToStr())
                try {
                    PrintLine("zd-tostring:" + e.ToString())
                } catch (se) {
                    PrintLine("zd-tostring-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("zd-gettype:" + e.GetType())
                } catch (se) {
                    PrintLine("zd-gettype-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("zd-Message:" + e.Message)
                } catch (se) {
                    PrintLine("zd-Message-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("zd-ErrorCode:" + e.ErrorCode)
                } catch (se) {
                    PrintLine("zd-ErrorCode-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("zd-Type:" + e.Type)
                } catch (se) {
                    PrintLine("zd-Type-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("zd-Position:" + e.Position)
                } catch (se) {
                    PrintLine("zd-Position-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("zd-FriendlyMessage:" + e.FriendlyMessage)
                } catch (se) {
                    PrintLine("zd-FriendlyMessage-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("zd-Timestamp-type:" + typeof(e.Timestamp))
                } catch (se) {
                    PrintLine("zd-Timestamp-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("zd-RequestId-type:" + typeof(e.RequestId))
                } catch (se) {
                    PrintLine("zd-RequestId-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    s <- e.Suggestion
                    PrintLine("zd-Suggestion-type:" + typeof(s))
                } catch (se) {
                    PrintLine("zd-Suggestion-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    x <- e.Exception
                    PrintLine("zd-Exception-type:" + typeof(x))
                } catch (se) {
                    PrintLine("zd-Exception-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    st <- e.StackTrace
                    PrintLine("zd-StackTrace-type:" + typeof(st))
                } catch (se) {
                    PrintLine("zd-StackTrace-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("zd-Unknown:" + e.NoSuchMember)
                } catch (se) {
                    PrintLine("zd-Unknown-err:" + typeof(se) + ":" + se.Message)
                }
            }
            """;

        const string commonHead = """
            zd-typeof:ZeroDivisionError
            zd-tostr:除零错误
            zd-tostring:除零错误
            """;
        const string commonMid = """
            zd-Message:除零错误
            zd-ErrorCode:ZERO_DIVISION_ERROR
            zd-Type:ZeroDivisionError
            """;
        // S1 迁移：typeof/GetType/Type 同源，Timestamp/RequestId 统一为 string，Position/StackTrace 统一可读；
        // 具体位置列仍沿用各后端原有定位点，跨层源位置在 S7 完善。
        var (interpreter, il, vm) = RunAllModes(code, "b06_matrix.old8");
        string CommonTail(string position) => commonHead + "\n" + """
            zd-gettype:ZeroDivisionError
            """ + "\n" + commonMid + "\n" + $$"""
            zd-Position:{{position}}
            zd-FriendlyMessage:除零错误
            zd-Timestamp-type:String
            zd-RequestId-type:String
            zd-Suggestion-type:String
            zd-Exception-type:ZeroDivisionError
            zd-StackTrace-type:String
            zd-Unknown-err:AttributeError:类型 'ZeroDivisionError' 没有属性 'NoSuchMember'
            """;

        Assert.Null(interpreter.Error);
        Assert.Equal(CommonTail("b06_matrix.old8(2:10)"), interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(CommonTail("b06_matrix.old8(2:5)"), il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(CommonTail("b06_matrix.old8(2:14)"), vm.Output);
    }

    [Fact]
    public void RawString_AllErrorMemberReadsFailWithAttributeError_AllModes()
    {
        const string code = """
            try {
                throw "raw"
            } catch (e) {
                PrintLine("raw-typeof:" + typeof(e))
                PrintLine("raw-tostr:" + e.ToStr())
                PrintLine("raw-tostring:" + e.ToString())
                PrintLine("raw-gettype:" + e.GetType())
                try { PrintLine("raw-Message:" + e.Message) } catch (se) { PrintLine("raw-Message-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-ErrorCode:" + e.ErrorCode) } catch (se) { PrintLine("raw-ErrorCode-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-Type:" + e.Type) } catch (se) { PrintLine("raw-Type-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-Position:" + e.Position) } catch (se) { PrintLine("raw-Position-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-FriendlyMessage:" + e.FriendlyMessage) } catch (se) { PrintLine("raw-FriendlyMessage-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-Timestamp:" + e.Timestamp) } catch (se) { PrintLine("raw-Timestamp-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-RequestId:" + e.RequestId) } catch (se) { PrintLine("raw-RequestId-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-Suggestion:" + e.Suggestion) } catch (se) { PrintLine("raw-Suggestion-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-Exception:" + typeof(e.Exception)) } catch (se) { PrintLine("raw-Exception-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-StackTrace:" + typeof(e.StackTrace)) } catch (se) { PrintLine("raw-StackTrace-err:" + typeof(se) + ":" + se.Message) }
                try { PrintLine("raw-Unknown:" + e.NoSuchMember) } catch (se) { PrintLine("raw-Unknown-err:" + typeof(se) + ":" + se.Message) }
            }
            """;

        const string expected = """
            raw-typeof:String
            raw-tostr:raw
            raw-tostring:raw
            raw-gettype:String
            raw-Message-err:AttributeError:类型 'String' 没有属性 'Message'
            raw-ErrorCode-err:AttributeError:类型 'String' 没有属性 'ErrorCode'
            raw-Type-err:AttributeError:类型 'String' 没有属性 'Type'
            raw-Position-err:AttributeError:类型 'String' 没有属性 'Position'
            raw-FriendlyMessage-err:AttributeError:类型 'String' 没有属性 'FriendlyMessage'
            raw-Timestamp-err:AttributeError:类型 'String' 没有属性 'Timestamp'
            raw-RequestId-err:AttributeError:类型 'String' 没有属性 'RequestId'
            raw-Suggestion-err:AttributeError:类型 'String' 没有属性 'Suggestion'
            raw-Exception-err:AttributeError:类型 'String' 没有属性 'Exception'
            raw-StackTrace-err:AttributeError:类型 'String' 没有属性 'StackTrace'
            raw-Unknown-err:AttributeError:类型 'String' 没有属性 'NoSuchMember'
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ErrorMembers_AsyncAndRawPayload_PerMode()
    {
        const string code = """
            async func work() -> int {
                try {
                    z <- 1 / 0
                } catch (e) {
                    PrintLine("azd-type:" + typeof(e))
                    PrintLine("azd-str:" + e.ToStr())
                    PrintLine("azd-msg:" + e.Message)
                    PrintLine("azd-code:" + e.ErrorCode)
                    try {
                        st <- e.StackTrace
                        PrintLine("azd-stack-type:" + typeof(st))
                    } catch (se) {
                        PrintLine("azd-stack-err:" + typeof(se) + ":" + se.Message)
                    }
                }
                try {
                    throw "raw-async"
                } catch (e) {
                    PrintLine("araw-type:" + typeof(e))
                    PrintLine("araw-str:" + e.ToStr())
                    try {
                        PrintLine("araw-msg:" + e.Message)
                    } catch (me) {
                        PrintLine("araw-msg-err:" + typeof(me) + ":" + me.Message)
                    }
                    try {
                        PrintLine("araw-code:" + e.ErrorCode)
                    } catch (ce) {
                        PrintLine("araw-code-err:" + typeof(ce) + ":" + ce.Message)
                    }
                    try {
                        st <- e.StackTrace
                        PrintLine("araw-stack-type:" + typeof(st))
                    } catch (se) {
                        PrintLine("araw-stack-err:" + typeof(se) + ":" + se.Message)
                    }
                }
                await Task.Delay(1)
                return 7
            }
            r <- await work()
            PrintLine("ares:" + r.ToStr())
            """;

        const string head = """
            azd-type:ZeroDivisionError
            azd-str:除零错误
            azd-msg:除零错误
            azd-code:ZERO_DIVISION_ERROR
            """;
        const string tail = """
            araw-type:String
            araw-str:raw-async
            araw-msg-err:AttributeError:类型 'String' 没有属性 'Message'
            araw-code-err:AttributeError:类型 'String' 没有属性 'ErrorCode'
            araw-stack-err:AttributeError:类型 'String' 没有属性 'StackTrace'
            ares:7
            """;

        // S1 迁移：StackTrace 在普通、异步、线程与生成器上下文均统一为可读 string。
        var expected = head + "\n" + "azd-stack-type:String\n" + tail;
        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(expected, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void ErrorMembers_AcrossAwait_RawPayloadVmWrapsCustomError()
    {
        const string code = """
            async func badRawA() -> int {
                await Task.Delay(1)
                throw "await-raw"
            }
            async func badZeroA() -> int {
                await Task.Delay(1)
                z <- 1 / 0
                return 0
            }
            try {
                x <- await badRawA()
                PrintLine("araw-res:" + x.ToStr())
            } catch (e) {
                PrintLine("araw-type:" + typeof(e))
                PrintLine("araw-str:" + e.ToStr())
                try {
                    PrintLine("araw-msg:" + e.Message)
                } catch (me) {
                    PrintLine("araw-msg-err:" + typeof(me) + ":" + me.Message)
                }
                try {
                    PrintLine("araw-code:" + e.ErrorCode)
                } catch (ce) {
                    PrintLine("araw-code-err:" + typeof(ce) + ":" + ce.Message)
                }
            }
            try {
                x <- await badZeroA()
                PrintLine("azero-res:" + x.ToStr())
            } catch (e) {
                PrintLine("azero-type:" + typeof(e))
                PrintLine("azero-str:" + e.ToStr())
                PrintLine("azero-msg:" + e.Message)
                PrintLine("azero-code:" + e.ErrorCode)
                try {
                    st <- e.StackTrace
                    PrintLine("azero-stack-type:" + typeof(st))
                } catch (se) {
                    PrintLine("azero-stack-err:" + typeof(se) + ":" + se.Message)
                }
            }
            """;

        const string rawError =
            "araw-type:String\n" +
            "araw-str:await-raw\n" +
            "araw-msg-err:AttributeError:类型 'String' 没有属性 'Message'\n" +
            "araw-code-err:AttributeError:类型 'String' 没有属性 'ErrorCode'\n";
        const string zeroTail = """
            azero-type:ZeroDivisionError
            azero-str:除零错误
            azero-msg:除零错误
            azero-code:ZERO_DIVISION_ERROR
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(rawError + zeroTail + "\n" + "azero-stack-type:String", interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(rawError + zeroTail + "\n" + "azero-stack-type:String", il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(
            "araw-type:CustomError\naraw-str:await-raw\naraw-msg:await-raw\naraw-code:RUNTIME_ERROR\n" +
            zeroTail + "\n" + "azero-stack-type:String", vm.Output);
    }

    [Fact]
    public void ErrorMembers_Thread_AllModes()
    {
        const string code = """
            func work() -> int {
                try {
                    z <- 1 / 0
                } catch (e) {
                    PrintLine("tzd-type:" + typeof(e))
                    PrintLine("tzd-str:" + e.ToStr())
                    PrintLine("tzd-msg:" + e.Message)
                    PrintLine("tzd-code:" + e.ErrorCode)
                    try {
                        st <- e.StackTrace
                        PrintLine("tzd-stack-type:" + typeof(st))
                    } catch (se) {
                        PrintLine("tzd-stack-err:" + typeof(se) + ":" + se.Message)
                    }
                }
                try {
                    throw "raw-thread"
                } catch (e) {
                    PrintLine("traw-type:" + typeof(e))
                    PrintLine("traw-str:" + e.ToStr())
                    try {
                        PrintLine("traw-msg:" + e.Message)
                    } catch (me) {
                        PrintLine("traw-msg-err:" + typeof(me) + ":" + me.Message)
                    }
                    try {
                        PrintLine("traw-code:" + e.ErrorCode)
                    } catch (ce) {
                        PrintLine("traw-code-err:" + typeof(ce) + ":" + ce.Message)
                    }
                    try {
                        st <- e.StackTrace
                        PrintLine("traw-stack-type:" + typeof(st))
                    } catch (se) {
                        PrintLine("traw-stack-err:" + typeof(se) + ":" + se.Message)
                    }
                }
                return 9
            }
            t <- spawn(work)
            t.Start()
            r <- t.Join()
            PrintLine("tres:" + r.ToStr())
            """;

        const string head = """
            tzd-type:ZeroDivisionError
            tzd-str:除零错误
            tzd-msg:除零错误
            tzd-code:ZERO_DIVISION_ERROR
            """;
        const string tail = """
            traw-type:String
            traw-str:raw-thread
            traw-msg-err:AttributeError:类型 'String' 没有属性 'Message'
            traw-code-err:AttributeError:类型 'String' 没有属性 'ErrorCode'
            traw-stack-err:AttributeError:类型 'String' 没有属性 'StackTrace'
            tres:9
            """;

        var expected = head + "\n" + "tzd-stack-type:String\n" + tail;
        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(expected, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void ErrorMembers_ThreadJoin_PerMode()
    {
        const string code = """
            func badRaw() -> int {
                throw "join-raw"
            }
            func badZero() -> int {
                z <- 1 / 0
                return 0
            }
            try {
                x <- 0
                t1 <- spawn(badRaw)
                t1.Start()
                x <- t1.Join()
                PrintLine("jraw-res:" + x.ToStr())
            } catch (e) {
                PrintLine("jraw-type:" + typeof(e))
                PrintLine("jraw-str:" + e.ToStr())
                try {
                    PrintLine("jraw-msg:" + e.Message)
                } catch (me) {
                    PrintLine("jraw-msg-err:" + typeof(me) + ":" + me.Message)
                }
                try {
                    PrintLine("jraw-code:" + e.ErrorCode)
                } catch (ce) {
                    PrintLine("jraw-code-err:" + typeof(ce) + ":" + ce.Message)
                }
            }
            try {
                x <- 0
                t2 <- spawn(badZero)
                t2.Start()
                x <- t2.Join()
                PrintLine("jzero-res:" + x.ToStr())
            } catch (e) {
                PrintLine("jzero-type:" + typeof(e))
                PrintLine("jzero-str:" + e.ToStr())
                PrintLine("jzero-msg:" + e.Message)
                PrintLine("jzero-code:" + e.ErrorCode)
                try {
                    st <- e.StackTrace
                    PrintLine("jzero-stack-type:" + typeof(st))
                } catch (se) {
                    PrintLine("jzero-stack-err:" + typeof(se) + ":" + se.Message)
                }
            }
            """;

        const string head = """
            jraw-type:String
            jraw-str:join-raw
            jraw-msg-err:AttributeError:类型 'String' 没有属性 'Message'
            jraw-code-err:AttributeError:类型 'String' 没有属性 'ErrorCode'
            """;
        const string normalTail = """
            jzero-type:ZeroDivisionError
            jzero-str:除零错误
            jzero-msg:除零错误
            jzero-code:ZERO_DIVISION_ERROR
            jzero-stack-type:String
            """;
        const string ilTail = """
            jzero-type:InvalidOperationError
            jzero-str:线程执行异常: Attempted to divide by zero.
            jzero-msg:线程执行异常: Attempted to divide by zero.
            jzero-code:INVALID_OPERATION_ERROR
            jzero-stack-type:String
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(head + "\n" + normalTail, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(head + "\n" + ilTail, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(head + "\n" + normalTail, vm.Output);
    }

    [Fact]
    public void ErrorMembers_Generator_AllModes()
    {
        const string code = """
            func gen() {
                try {
                    z <- 1 / 0
                } catch (e) {
                    PrintLine("gzd-type:" + typeof(e))
                    PrintLine("gzd-str:" + e.ToStr())
                    PrintLine("gzd-msg:" + e.Message)
                    PrintLine("gzd-code:" + e.ErrorCode)
                    try {
                        st <- e.StackTrace
                        PrintLine("gzd-stack-type:" + typeof(st))
                    } catch (se) {
                        PrintLine("gzd-stack-err:" + typeof(se) + ":" + se.Message)
                    }
                }
                try {
                    throw "raw-gen"
                } catch (e) {
                    PrintLine("graw-type:" + typeof(e))
                    PrintLine("graw-str:" + e.ToStr())
                    try {
                        PrintLine("graw-msg:" + e.Message)
                    } catch (me) {
                        PrintLine("graw-msg-err:" + typeof(me) + ":" + me.Message)
                    }
                    try {
                        PrintLine("graw-code:" + e.ErrorCode)
                    } catch (ce) {
                        PrintLine("graw-code-err:" + typeof(ce) + ":" + ce.Message)
                    }
                    try {
                        st <- e.StackTrace
                        PrintLine("graw-stack-type:" + typeof(st))
                    } catch (se) {
                        PrintLine("graw-stack-err:" + typeof(se) + ":" + se.Message)
                    }
                }
                yield 3
            }
            for v in gen() {
                PrintLine("gres:" + v.ToStr())
            }
            """;

        const string head = """
            gzd-type:ZeroDivisionError
            gzd-str:除零错误
            gzd-msg:除零错误
            gzd-code:ZERO_DIVISION_ERROR
            """;
        const string tail = """
            graw-type:String
            graw-str:raw-gen
            graw-msg-err:AttributeError:类型 'String' 没有属性 'Message'
            graw-code-err:AttributeError:类型 'String' 没有属性 'ErrorCode'
            graw-stack-err:AttributeError:类型 'String' 没有属性 'StackTrace'
            gres:3
            """;

        var expected = head + "\n" + "gzd-stack-type:String\n" + tail;
        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(expected, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void SingleStatementFinally_RunsInAllModes()
    {
        AssertAllModes("single-finally-try\nsingle-finally", """
            try {
                PrintLine("single-finally-try")
            } finally PrintLine("single-finally")
            """);
    }

    [Fact]
    public void OrphanTry_RunsInInterpreterAndVm_IlCompileRejects()
    {
        const string code = """
            try {
                PrintLine("orphan-try")
            }
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal("orphan-try", interpreter.Output);
        Assert.Null(vm.Error);
        Assert.Equal("orphan-try", vm.Output);
        Assert.Equal("", il.Output);
        Assert.NotNull(il.Error);
        Assert.Contains("Incorrect code generation for exception block.", il.Error!.Message);
    }

    [Fact]
    public void ThrowCaughtError_RetainsEngineIdentityInInnerCatch_AllModes()
    {
        const string code = """
            try {
                z <- 1 / 0
            } catch (e) {
                try {
                    throw e
                } catch (e2) {
                    PrintLine("inner-type:" + typeof(e2))
                    PrintLine("inner-str:" + e2.ToStr())
                    PrintLine("inner-msg:" + e2.Message)
                    PrintLine("inner-code:" + e2.ErrorCode)
                }
            }
            """;

        const string expected = """
            inner-type:ZeroDivisionError
            inner-str:除零错误
            inner-msg:除零错误
            inner-code:ZERO_DIVISION_ERROR
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void UserClassNamedError_ShadowsOutputFunction_AllModes()
    {
        const string classCode = """
            class Error {
                public X <- 1
            }
            e <- Error()
            PrintLine("class-error:" + typeof(e) + ":" + e.X.ToStr())
            """;
        AssertAllModes("class-error:Error:1", classCode);

        const string functionCode = """
            func Error(x) -> string {
                return "shadowed:" + x
            }
            PrintLine(Error("arg"))
            """;
        AssertAllModes("shadowed:arg", functionCode);
    }

    [Fact]
    public void UserClassNamedValueError_ThrowAndTypedCatch_PerMode()
    {
        const string code = """
            class ValueError {
                public X <- 2
            }
            try {
                throw ValueError()
            } catch (ValueError e) {
                PrintLine("class-caught:" + typeof(e) + ":" + e.X.ToStr())
            }
            try {
                throw ValueError()
            } catch (RuntimeError e) {
                PrintLine("class-runtime-wrong")
            } catch (Exception e) {
                PrintLine("class-fallback:" + typeof(e))
            }
            """;

        const string expected = """
            class-caught:ValueError:2
            class-fallback:ValueError
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);

        Assert.NotNull(il.Error);
        Assert.Equal("", il.Output);
        Assert.Contains("RUNTIME_ERROR", il.Error!.ToString());
        Assert.Contains("NativeObject(ValueError)", il.Error!.ToString());
    }

    [Fact]
    public void ModuleExportedClassNamedValueError_Alias_PerMode()
    {
        const string moduleCode = """
            class ValueError {
                public Tag <- "mod-cls"
            }
            func RuntimeError() -> string {
                return "mod-rt-fn"
            }
            """;
        const string mainCode = """
            import "./baseline_class_mod.old8" as mc
            try {
                v <- mc.ValueError()
                PrintLine("mod-class:" + typeof(v) + ":" + v.Tag)
            } catch (e) {
                PrintLine("mod-class-err:" + typeof(e) + ":" + e.Message)
            }
            try {
                PrintLine("mod-rt-fn:" + mc.RuntimeError())
            } catch (e) {
                PrintLine("mod-rt-fn-err:" + typeof(e) + ":" + e.Message)
            }
            """;

        var tempDir = Path.Combine(Path.GetTempPath(), "o8-exc-modclass-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "baseline_class_mod.old8"), moduleCode);
            var mainPath = Path.Combine(tempDir, "main.old8");

            var interpreter = new LangInterpreter();
            var interpreted = Capture(() =>
                interpreter.Build(mainCode, mainPath).Run(interpreter.Manager));

            var ilInterpreter = new LangInterpreter();
            var compiled = Capture(() =>
                Old8Lang.Compiler.Compiler.Compile(
                    ilInterpreter.Build(mainCode, mainPath), mainPath, ilInterpreter)());

            var vmInterpreter = new LangInterpreter();
            var bytecode = new Old8Lang.Bytecode.BytecodeCompiler().Compile(
                vmInterpreter.Build(mainCode, mainPath));
            var vm = Capture(() =>
                new Old8Lang.Bytecode.VM.VirtualMachine(bytecode, baseDirectory: tempDir).Execute());

            Assert.Null(interpreted.Error);
            Assert.Equal("""
                mod-class-err:AttributeError:类型 'baseline_class_mod' 没有属性 'ValueError'
                mod-rt-fn:mod-rt-fn
                """, interpreted.Output);

            Assert.NotNull(compiled.Error);
            Assert.Equal("", compiled.Output);
            Assert.Contains("变量 'ValueError' 未声明", compiled.Error!.Message);

            Assert.Null(vm.Error);
            Assert.Equal("""
                mod-class-err:AttributeError:类型 './baseline_class_mod.old8' 没有属性 'ValueError'
                mod-rt-fn:mod-rt-fn
                """, vm.Output);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BuiltinValueError_Constructible_AllModes()
    {
        // S1 迁移：S0 中内置错误名不可构造（调用抛 NameError）；S1 起标准错误名按
        // T(message [, errorCode]) 构造并返回错误对象，PrintLine 输出简短消息。
        const string code = """
            PrintLine(ValueError("msg"))
            """;

        AssertAllModes("msg", code);
    }

    [Fact]
    public void ModuleSameNamedFunctions_ResolveThroughAlias_AllModes()
    {
        const string moduleCode = """
            func Error(x: string) -> string {
                return "mod-error:" + x
            }
            func ValueError(x: string) -> string {
                return "mod-value:" + x
            }
            tag <- "module-tag"
            """;
        const string mainCode = """
            import "./baseline_mod.old8" as m
            PrintLine("alias-error:" + m.Error("a"))
            PrintLine("alias-value:" + m.ValueError("b"))
            PrintLine("alias-tag:" + m.tag)
            """;

        var tempDir = Path.Combine(Path.GetTempPath(), "o8-exc-baseline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "baseline_mod.old8"), moduleCode);
            var mainPath = Path.Combine(tempDir, "main.old8");

            var interpreter = new LangInterpreter();
            var interpreted = Capture(() =>
                interpreter.Build(mainCode, mainPath).Run(interpreter.Manager));

            var ilInterpreter = new LangInterpreter();
            var compiled = Capture(() =>
                Old8Lang.Compiler.Compiler.Compile(
                    ilInterpreter.Build(mainCode, mainPath), mainPath, ilInterpreter)());

            var vmInterpreter = new LangInterpreter();
            var bytecode = new Old8Lang.Bytecode.BytecodeCompiler().Compile(
                vmInterpreter.Build(mainCode, mainPath));
            var vm = Capture(() =>
                new Old8Lang.Bytecode.VM.VirtualMachine(bytecode, baseDirectory: tempDir).Execute());

            const string expected = "alias-error:mod-error:a\nalias-value:mod-value:b\nalias-tag:module-tag";
            Assert.Null(interpreted.Error);
            Assert.Equal(expected, interpreted.Output);
            Assert.Null(compiled.Error);
            Assert.Equal(expected, compiled.Output);
            Assert.Null(vm.Error);
            Assert.Equal(expected, vm.Output);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
