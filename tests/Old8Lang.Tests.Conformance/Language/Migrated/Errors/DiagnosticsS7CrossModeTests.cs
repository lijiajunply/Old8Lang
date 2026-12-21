using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Errors;

/// <summary>
/// S7 诊断跨模式：格式化/字典摘要一致性、重抛前后帧与 RequestId 稳定、帧字段形状。
/// 帧数量受 S5 捕获门控约束（VM 跨函数传播不采集帧，同函数直接抛出只记录当前帧），此处锁定跨模式一致的部分。
/// </summary>
public class DiagnosticsS7CrossModeTests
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
        var program = interpreter.Build(code, "s7.old8");
        return Capture(() => program.Run(interpreter.Manager));
    }

    private static RunResult RunIl(string code)
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, "s7.old8");
        return Capture(() => Old8Lang.Compiler.Compiler.Compile(program, "s7.old8", interpreter)());
    }

    private static RunResult RunVm(string code)
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, "s7.old8");
        return Capture(() =>
        {
            var bytecode = new Old8Lang.Bytecode.BytecodeCompiler().Compile(program);
            new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute();
        });
    }

    [Fact]
    public void FormatChainNotesAndToDict_IdenticalAcrossModes()
    {
        const string code = """
            try {
                try {
                    throw ValueError("inner")
                } catch (inner) {
                    inner.AddNote("n1")
                    throw StateError("outer") from inner
                }
            } catch (e) {
                d <- e.ToDict()
                PrintLine("td:" + d.Count.ToStr() + ":" + d["Type"] + ":" + d["Cause"]["Type"] + ":" + d["Cause"]["Message"] + ":" + d["Truncated"].ToStr())
                PrintLine(e.Format())
            }
            """;

        var interpreter = RunInterpreter(code);
        Assert.Null(interpreter.Error);
        var il = RunIl(code);
        Assert.Null(il.Error);
        var vm = RunVm(code);
        Assert.Null(vm.Error);

        Assert.Equal(interpreter.Output, il.Output);
        Assert.Equal(interpreter.Output, vm.Output);

        var text = interpreter.Output;
        Assert.Contains("td:9:StateError:ValueError:inner:false", text);
        var header = text.IndexOf("StateError [STATE_ERROR] outer", StringComparison.Ordinal);
        var link = text.IndexOf("原因", StringComparison.Ordinal);
        var cause = text.IndexOf("ValueError [VALUE_ERROR] inner", StringComparison.Ordinal);
        var note = text.IndexOf("备注  n1", StringComparison.Ordinal);
        Assert.True(header >= 0, text);
        Assert.True(header < link, text);
        Assert.True(link < cause, text);
        Assert.True(cause < note, text);
    }

    [Fact]
    public void RethrowKeepsFramesRequestIdAndLine_SyncAndAsync()
    {
        const string code = """
            g_id <- ""
            sworkCount <- -1
            aworkCount <- -1

            func sinner() { throw ValueError("sx") }

            func swork() {
                try { sinner() } catch (e) {
                    sworkCount <- e.Frames.Count
                    g_id <- e.RequestId
                    PrintLine("s-in:" + e.Line.ToStr() + ":" + e.Frames.Count.ToStr())
                    throw
                }
            }

            try { swork() } catch (e) {
                PrintLine("s-out:" + e.Line.ToStr() + ":" + e.Frames.Count.ToStr() + ":" + (e.Frames.Count == sworkCount).ToStr() + ":" + (e.RequestId == g_id).ToStr())
            }

            async func ainner() { throw ValueError("ax") }

            async func awork() {
                try { await ainner() } catch (e) {
                    aworkCount <- e.Frames.Count
                    g_id <- e.RequestId
                    PrintLine("a-in:" + e.Line.ToStr() + ":" + e.Frames.Count.ToStr())
                    throw
                }
            }

            try { await awork() } catch (e) {
                PrintLine("a-out:" + e.Line.ToStr() + ":" + e.Frames.Count.ToStr() + ":" + (e.Frames.Count == aworkCount).ToStr() + ":" + (e.RequestId == g_id).ToStr())
            }
            """;

        // -f/-il 快照调用帧（2 帧）；VM 快路径按 S5 门控不采集帧（0 帧），
        // 但行号、重抛前后帧数不变、RequestId 不变在三模式一致。
        const string expectedManaged = """
            s-in:5:2
            s-out:5:2:true:true
            a-in:20:2
            a-out:20:2:true:true
            """;
        const string expectedVm = """
            s-in:5:0
            s-out:5:0:true:true
            a-in:20:0
            a-out:20:0:true:true
            """;

        var interpreter = RunInterpreter(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expectedManaged, interpreter.Output);

        var il = RunIl(code);
        Assert.Null(il.Error);
        Assert.Equal(expectedManaged, il.Output);

        var vm = RunVm(code);
        Assert.Null(vm.Error);
        Assert.Equal(expectedVm, vm.Output);
    }

    [Fact]
    public void NotesAppend_TimestampAndRequestId_SurviveBareRethrow_AllModes()
    {
        const string code = """
            try {
                try { throw ValueError("n") } catch (e) {
                    e.AddNote("a")
                    e.AddNote("a")
                    g_ts <- e.Timestamp
                    g_id <- e.RequestId
                    throw
                }
            } catch (e) {
                PrintLine("n:" + e.Notes.Count.ToStr() + ":" + e.Notes[0] + ":" + e.Notes[1] + ":" + (e.Timestamp == g_ts).ToStr() + ":" + (e.RequestId == g_id).ToStr())
            }
            """;

        const string expected = "n:2:a:a:true:true";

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
    public void FramesMemberShapeAndToDictWidth_AllModes()
    {
        const string code = """
            func shape() {
                try {
                    throw ValueError("x")
                } catch (e) {
                    bad <- 0
                    for f in e.Frames {
                        if f.Count != 7 { bad <- bad + 1 }
                        if typeof(f.IsAsync).Name != "Bool" { bad <- bad + 1 }
                        if typeof(f.Line).Name != "Int" { bad <- bad + 1 }
                    }
                    PrintLine("shape:" + e.Frames.Count.ToStr() + ":" + bad.ToStr() + ":dict:" + e.ToDict().Count.ToStr())
                }
            }

            shape()
            """;

        // -f/-il 快照调用帧（1 帧）；VM 同函数直接抛出的快路径只记录当前帧（1 帧），
        // 跨函数传播时不采集帧（见 RethrowKeepsFramesRequestIdAndLine 的 0 帧断言）。
        const string expectedManaged = "shape:1:0:dict:9";
        const string expectedVm = "shape:1:0:dict:9";

        var interpreter = RunInterpreter(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expectedManaged, interpreter.Output);

        var il = RunIl(code);
        Assert.Null(il.Error);
        Assert.Equal(expectedManaged, il.Output);

        var vm = RunVm(code);
        Assert.Null(vm.Error);
        Assert.Equal(expectedVm, vm.Output);
    }
}