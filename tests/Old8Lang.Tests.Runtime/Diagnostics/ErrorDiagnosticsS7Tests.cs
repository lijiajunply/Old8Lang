using System.Globalization;
using System.Text;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Tests.Error;

/// <summary>
/// S7 诊断输出：Format 段落次序与源码片段、帧/链/字节预算，ToDict 白名单与节点预算。
/// </summary>
[Collection("Sequential")]
public class ErrorDiagnosticsS7Tests
{
    private static LangErrorBody Body(string type, string message, string? code = null) =>
        new(type, message, code ?? LangErrorTypes.GetDefaultCode(type));

    [Fact]
    public void Format_OrdersSectionsAndUsesSavedSnippetOnly()
    {
        var position = new SourcePosition(10, 4, "conf.old8");
        Old8Exception.PushCallStack("loadPort", new SourcePosition(10, 4, "conf.old8"));
        Old8Exception.PushCallStack("bridgeInvoke", new SourcePosition(10, 4, "conf.old8"),
            isInternal: true);
        Old8Exception native;
        try
        {
            native = new Old8Exception("CONFIG_PORT", "配置无效", position, null,
                "端口需在 1..65535",
                new SourceContextWindow(["port <- 70000", "checkPort(port)"], 9),
                null, null, new Dictionary<string, string>());
        }
        finally
        {
            Old8Exception.PopCallStack();
            Old8Exception.PopCallStack();
        }

        var body = LangErrorRuntime.GetOrCreateBody(native);
        body.Notes.Add("配置项 server.port");
        var record = LangErrorRuntime.CreateThrownRecord(body, position);

        var causeBody = Body("ValueError", "端口越界");
        record.ExplicitCauseBody = causeBody;
        var capture = new CapturedLangError(body, record);

        var text = LangErrorAccess.Format(capture);
        var lines = text.Split('\n');

        var header = Array.FindIndex(lines, l => l.Contains("[CONFIG_PORT] 配置无效", StringComparison.Ordinal));
        var location = Array.FindIndex(lines, l => l == "conf.old8:10:5");
        var snippet = Array.FindIndex(lines, l => l.Contains("源码", StringComparison.Ordinal));
        var frame = Array.FindIndex(lines, l => l.Contains("loadPort()", StringComparison.Ordinal));
        var suggestion = Array.FindIndex(lines, l => l.Contains("建议  端口需在 1..65535", StringComparison.Ordinal));
        var note = Array.FindIndex(lines, l => l.Contains("备注  配置项 server.port", StringComparison.Ordinal));
        var cause = Array.FindIndex(lines, l => l == "原因");

        Assert.True(header >= 0, text);
        Assert.True(header < location, text);
        Assert.True(location < snippet, text);
        Assert.True(snippet < frame, text);
        Assert.True(frame < suggestion, text);
        Assert.True(suggestion < note, text);
        Assert.True(note < cause, text);
        Assert.Contains("源码   9 | port <- 70000", text);
        Assert.Contains("源码  10 | checkPort(port)", text);
        Assert.DoesNotContain("bridgeInvoke()", text);
    }

    [Fact]
    public void Format_CapsFramesPerLayerAndMarksOmission()
    {
        var body = Body("ValueError", "frames");
        var record = LangErrorRuntime.CreateThrownRecord(body, new SourcePosition(3, 1, "f.old8"));
        record.Frames.Clear();
        for (var i = 0; i < 130; i++)
        {
            record.Frames.Add(new LangErrorFrame
            {
                FunctionName = "f" + i.ToString(CultureInfo.InvariantCulture),
                Line = 3,
                Column = 1,
                FileName = "f.old8",
            });
        }

        var text = LangErrorAccess.Format(new CapturedLangError(body, record));
        var frameLines = text.Split('\n')
            .Count(l => l.StartsWith("  f", StringComparison.Ordinal) && l.Contains("()", StringComparison.Ordinal));
        Assert.Equal(LangErrorAccess.FormatMaxFramesPerLayer, frameLines);
        Assert.Contains("... 已截断（超过 128 帧）", text);
        Assert.Contains("f127()", text);
        Assert.DoesNotContain("f128()", text);
    }

    [Fact]
    public void Format_CapsChainDepthAndMarksCycle()
    {
        var head = Body("ValueError", "m0");
        var current = head;
        for (var i = 1; i < 40; i++)
        {
            var next = Body("ValueError", "m" + i.ToString(CultureInfo.InvariantCulture));
            current.Cause = next;
            current = next;
        }

        var text = LangErrorAccess.Format(new CapturedLangError(head));
        Assert.Contains("m31", text);
        Assert.DoesNotContain("m32", text);
        Assert.Contains("... 已截断（超过 32 层）", text);
        // 旧式 body.Cause 链按显式原因连接，每层之前输出"原因"连接文字
        Assert.Equal(LangErrorAccess.FormatMaxChainLayers - 1,
            text.Split('\n').Count(l => l == "原因"));

        var loopA = Body("ValueError", "cycle-a");
        var loopB = Body("ValueError", "cycle-b");
        loopA.Cause = loopB;
        loopB.Cause = loopA;
        var cycleText = LangErrorAccess.Format(new CapturedLangError(loopA));
        Assert.EndsWith("... 已截断", cycleText, StringComparison.Ordinal);
    }

    [Fact]
    public void Format_TruncatesAtUtf8BudgetOnCharBoundaries()
    {
        var body = Body("ValueError", string.Concat(Enumerable.Repeat("😀汉", 20000)));
        var text = LangErrorAccess.Format(new CapturedLangError(body));
        var bytes = Encoding.UTF8.GetByteCount(text);

        Assert.True(bytes <= LangErrorAccess.FormatMaxUtf8Bytes,
            $"byte length {bytes} exceeds budget");
        Assert.Contains("... 已截断（显示预算 64 KiB）", text);
        Assert.Equal(text, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void ToDict_WhitelistAndAggregateWidthBudget()
    {
        var body = Body("ValueError", "plain");
        var dict = LangErrorAccess.ToDict(new CapturedLangError(body, null));

        Assert.Equal(
            ["Type", "ErrorCode", "Message", "Line", "Column", "Cause", "Context", "Errors", "Truncated"],
            dict.Keys.ToArray());
        Assert.Equal("plain", dict["Message"]);
        Assert.Null(dict["Cause"]);
        Assert.Null(dict["Context"]);
        Assert.Equal(0, dict["Line"]);
        Assert.Empty(Assert.IsType<List<object?>>(dict["Errors"]));
        Assert.Equal(false, dict["Truncated"]);

        var aggregate = Body("AggregateError", "many");
        for (var i = 0; i < 300; i++)
            aggregate.Errors.Add(Body("ValueError", "e" + i.ToString(CultureInfo.InvariantCulture)));
        var aggregateDict = LangErrorAccess.ToDict(new CapturedLangError(aggregate, null));
        var members = Assert.IsType<List<object?>>(aggregateDict["Errors"]);
        Assert.Equal(LangErrorAccess.ToDictMaxNodes - 1, members.Count);
        Assert.Equal(true, aggregateDict["Truncated"]);
        var last = Assert.IsType<Dictionary<string, object?>>(members[^1]);
        Assert.Equal(false, last["Truncated"]);
    }

    [Fact]
    public void ToDict_CapsCauseDepthAndMarksCutNode()
    {
        var head = Body("ValueError", "m0");
        var current = head;
        for (var i = 1; i < 40; i++)
        {
            var next = Body("ValueError", "m" + i.ToString(CultureInfo.InvariantCulture));
            current.Cause = next;
            current = next;
        }

        var dict = LangErrorAccess.ToDict(new CapturedLangError(head, null));
        var depth = 0;
        var node = dict;
        while (node["Cause"] is Dictionary<string, object?> child)
        {
            node = child;
            depth++;
        }

        Assert.Equal(LangErrorAccess.ToDictMaxDepth - 1, depth);
        Assert.Equal(true, node["Truncated"]);
        Assert.Null(node["Cause"]);
    }

    [Fact]
    public void MemberSnapshots_AreIndependent_AndDataKeepsIdentity()
    {
        var body = Body("ValueError", "snap");
        body.Notes.Add("n1");
        body.Notes.Add("n1");
        var record = LangErrorRuntime.CreateThrownRecord(body, new SourcePosition(4, 1, "s.old8"));
        var capture = new CapturedLangError(body, record);

        var notes1 = Assert.IsType<List<string>>(LangErrorAccess.ReadProperty(capture, "Notes").Value);
        notes1.Add("mutated");
        var notes2 = Assert.IsType<List<string>>(LangErrorAccess.ReadProperty(capture, "Notes").Value);
        Assert.Equal(["n1", "n1"], notes2);
        Assert.Equal(2, body.Notes.Count);

        var frames1 = Assert.IsType<List<LangErrorFrame>>(LangErrorAccess.ReadProperty(capture, "Frames").Value);
        frames1.Clear();
        var frames2 = Assert.IsType<List<LangErrorFrame>>(LangErrorAccess.ReadProperty(capture, "Frames").Value);
        Assert.Equal(record.Frames.Count, frames2.Count);

        var aggregate = Body("AggregateError", "agg");
        aggregate.Errors.Add(Body("ValueError", "inner"));
        var errors1 = Assert.IsType<List<LangErrorBody>>(
            LangErrorAccess.ReadProperty(new CapturedLangError(aggregate), "Errors").Value);
        errors1.Clear();
        var errors2 = Assert.IsType<List<LangErrorBody>>(
            LangErrorAccess.ReadProperty(new CapturedLangError(aggregate), "Errors").Value);
        Assert.Single(errors2);

        var data1 = LangErrorAccess.ReadProperty(capture, "Data").Value;
        var data2 = LangErrorAccess.ReadProperty(capture, "Data").Value;
        Assert.NotNull(data1);
        Assert.Same(data1, data2);
    }

    [Fact]
    public void Format_WithoutSourceMapping_OmitsFileAndSnippet_AndSkipsDataCallbacks()
    {
        var body = Body("ValueError", "no-map");
        var record = LangErrorRuntime.CreateThrownRecord(body, new SourcePosition(0, 0, null));
        var capture = new CapturedLangError(body, record);

        var text = LangErrorAccess.Format(capture);
        Assert.Contains("ValueError [VALUE_ERROR] no-map", text);
        Assert.DoesNotContain("源码", text);
        Assert.DoesNotContain(".old8", text);
        Assert.Equal(string.Empty, LangErrorAccess.PositionText(record));

        // Data 已按需推迟创建：格式化不触碰 Data，用户对象的 ToStr 回调不会被调用。
        Assert.False(body.HasData);
    }

    [Fact]
    public void CreateThrownRecord_FiltersInternalFramesAndKeepsAsyncFlag()
    {
        var position = new SourcePosition(7, 2, "frames.old8");
        Old8Exception.PushCallStack("bridgeInvoke", position, isInternal: true);
        Old8Exception.PushCallStack("userAsync", position, isAsync: true);
        try
        {
            var body = Body("ValueError", "v");
            var record = LangErrorRuntime.CreateThrownRecord(body, position);
            var frame = Assert.Single(record.Frames);
            Assert.Equal("userAsync", frame.FunctionName);
            Assert.True(frame.IsAsync);
            Assert.True(record.FramesCaptured);
        }
        finally
        {
            Old8Exception.PopCallStack();
            Old8Exception.PopCallStack();
        }
    }
}