namespace Old8Lang.Tests.Conformance.Api;

/// <summary>标准输入、动态执行、空接收者与静态类错误行为。预期取自 Docs/API_REFERENCE.md。</summary>
[Trait("Category", "Conformance")]
public class ApiInputAndDynamicContractTests
{
    private const string DynamicDoc = "Docs/API_REFERENCE.md#26-进程与执行";
    private const string MockDoc = "Docs/API_REFERENCE.md#63-mock-模拟对象";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        // 空行是有效输入，不能跳过，也不能当作输入结束。
        Contract.Ok("API-GLB-066-C1", "API-GLB-066:boundary", """
            a <- ReadLine()
            b <- ReadLine()
            PrintLine("[" + a + "][" + b + "]")
            """, "[][second]") with { StandardInput = "\nsecond\n" },

        Contract.Ok("API-GLB-066-C2", "API-GLB-066:invalid_args_negative", """
            try {
                ReadLine(1)
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode is string)
            }
            PrintLine(ReadLine())
            """, """
            true
            kept
            """) with { StandardInput = "kept\n" },

        // 省略提示、提示为空串时不输出任何内容。
        Contract.Ok("API-GLB-067-C1", "API-GLB-067:boundary", """
            a <- Input()
            b <- Input("")
            c <- Input("name: ")
            PrintLine("[" + a + "][" + b + "][" + c + "]")
            """, "name: [][x][y]") with { StandardInput = "\nx\ny\n" },

        Contract.Ok("API-GLB-067-C2", "API-GLB-067:invalid_args_negative", """
            try {
                Input("a", "b")
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode is string)
            }
            """, "true") with { StandardInput = "x\n" },

        OnlyInterpreter(Contract.Ok("API-GLB-063-C1", "API-GLB-063:normal", """
            x <- 1
            Exec("x <- x + 1\nx <- x * 5")
            PrintLine(x)
            """, "10"), "1\n"),

        OnlyInterpreter(Contract.Ok("API-GLB-063-C2", "API-GLB-063:boundary", """
            Exec("")
            PrintLine("empty")
            try {
                Exec("x <- ")
                PrintLine("ignored")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            empty
            SYNTAX_ERROR
            """), "empty\nignored\n"),

        // 仅解释模式登记函数；其他模式中该名称未定义。
        OnlyInterpreter(Contract.Ok("CMD-096-DEFINE", "API-GLB-008:normal", """
            Compiler("func g() { return 41 }")
            try {
                PrintLine(g())
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "41"), "NAME_ERROR\n")
            .KnownDefect("CMD-096", ExecutionMode.Interpreter),

        Contract.Ok("API-GLB-008-C1", "API-GLB-008:boundary", """
            Compiler()
            PrintLine("ok")
            """, "ok"),

        Contract.Ok("API-GLB-008-C2", "API-GLB-008:invalid_args_negative", """
            try {
                Compiler("a", "b")
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode is string)
            }
            """, "true"),

        Contract.Ok("API-GLB-008-R1", "API-GLB-008:return_value_and_type", """
            r <- Compiler()
            PrintLine("type=" + Type(r).ToStr() + "|str=[" + r.ToStr() + "]")
            """, "type=Value|str=[]"),

        Contract.Ok("API-GLB-063-R1", "API-GLB-063:return_value_and_type", """
            r <- Exec("")
            PrintLine("type=" + Type(r).ToStr() + "|str=[" + r.ToStr() + "]")
            """, "type=Value|str=[]"),

        // 文档写明解释模式下非字符串实参报 TypeError，IL 与虚拟机不执行也不校验实参类型。
        Contract.Ok("API-GLB-063-I1", "API-GLB-063:invalid_args_negative", """
            try {
                Exec(123)
                PrintLine("accepted")
            } catch e {
                PrintLine("error=" + e.ErrorCode)
            }
            """, "accepted") with
        {
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Interpreter] = ModeExpectation.Success(
                    stdout: "error=TYPE_ERROR\n",
                    differenceDocAnchor: "Docs/API_REFERENCE.md#26-进程与执行")
            }
        },

        // 调试转储的输出格式未在文档中规定，记录各模式现状待裁定。
        ShowValuesUndecided("CMD-106-SHOWVALUES", "API-GLB-115:normal", ["API-GLB-115:return_value_and_type"], """
            x <- 1
            r <- ShowValues()
            PrintLine("type=" + Type(r).ToStr() + "|str=[" + r.ToStr() + "]")
            """, "type=Value|str=[]"),

        ShowValuesUndecided("CMD-106-SHOWVALUES-EMPTY", "API-GLB-115:boundary", [], """
            r <- ShowValues()
            PrintLine("type=" + Type(r).ToStr() + "|str=[" + r.ToStr() + "]")
            """, "type=Value|str=[]"),

        Contract.Ok("API-INS-275-C1", "API-INS-275:empty_or_null_negative", """
            t <- null
            try { PrintLine(t.GetMethodNames()) } catch e { PrintLine(e.ErrorCode) }
            try { PrintLine(t.GetFieldNames()) } catch e { PrintLine(e.ErrorCode) }
            try { PrintLine(t.GetBaseType()) } catch e { PrintLine(e.ErrorCode) }
            try { PrintLine(t.GetInterfaces()) } catch e { PrintLine(e.ErrorCode) }
            try { PrintLine(t.IsClass()) } catch e { PrintLine(e.ErrorCode) }
            try { PrintLine(t.IsInterface()) } catch e { PrintLine(e.ErrorCode) }
            try { PrintLine(t.IsPrimitive()) } catch e { PrintLine(e.ErrorCode) }
            try { PrintLine(t.IsGeneric()) } catch e { PrintLine(e.ErrorCode) }
            """, string.Join('\n', Enumerable.Repeat("NULL_REFERENCE_ERROR", 8)))
            .Also([.. Enumerable.Range(276, 7).Select(n => $"API-INS-{n}:empty_or_null_negative")]),

        // WaitAny 只等待结束，不抛出任务的错误；错误在 await 时交付。
        Contract.Ok("API-STC-005-C1", "API-STC-005:error_behavior", """
            bad <- Task.Run(() -> { throw "boom" })
            PrintLine(Task.WaitAny([bad]))
            try {
                await bad
                PrintLine("completed")
            } catch e {
                PrintLine("faulted")
            }
            """, """
            0
            faulted
            """),

        // 已完成的任务不含错误：不触发 Catch；后续回调的错误照常交付。
        Contract.Ok("API-STC-006-C1", "API-STC-006:error_behavior", """
            await Task.Completed().Catch((e) -> PrintLine("caught"))
            PrintLine("done")
            t <- Task.Completed().Then(() -> { throw "boom" })
            try {
                await t
                PrintLine("completed")
            } catch e {
                PrintLine("faulted")
            }
            """, """
            done
            faulted
            """),

        Contract.Ok("API-STC-011-C1", "API-STC-011:error_behavior", """
            try {
                await Task.Factory.StartNew(() -> { throw "boom" })
                PrintLine("completed")
            } catch e {
                PrintLine("faulted")
            }
            try {
                Task.Factory.StartNew(() -> 1, "x")
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            faulted
            TYPE_ERROR
            """),

        Contract.Ok("CMD-086-AWAIT-FROM-EXCEPTION", "API-STC-003:error_behavior", """
            bad <- Task.FromException("boom")
            try {
                await bad
                PrintLine("completed")
            } catch e {
                PrintLine("faulted")
            }
            """, "faulted")
            .KnownDefect("CMD-086", ExecutionMode.Interpreter),

        NoMockInIl(Contract.Ok("API-STC-052-C1", "API-STC-052:error_behavior", """
            m <- Mock.CreateMock("m")
            try { Mock.CreateMock("a", "b"); PrintLine("accepted") } catch e { PrintLine(e.ErrorCode) }
            try { Mock.CreateMockWithReturns("a", {}, 3); PrintLine("accepted") } catch e { PrintLine(e.ErrorCode) }
            try { Mock.CreateStub("a", "b"); PrintLine("accepted") } catch e { PrintLine(e.ErrorCode) }
            try { Mock.CreateSpy("a", "b"); PrintLine("accepted") } catch e { PrintLine(e.ErrorCode) }
            """, """
            ARGUMENT_ERROR
            ARGUMENT_ERROR
            ARGUMENT_ERROR
            ARGUMENT_ERROR
            """)
            .Also("API-STC-053:error_behavior", "API-STC-054:error_behavior", "API-STC-055:error_behavior")),

        NoMockInIl(Contract.Ok("API-STC-060-C2", "API-STC-060:named_args", """
            m <- Mock.CreateMock("m")
            m.Call("f")
            Mock.VerifyLastCallArgs(methodName: "f", mock: m)
            PrintLine("verified")
            m.Call("f", 1)
            try {
                Mock.VerifyLastCallArgs(methodName: "f", mock: m)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            verified
            rejected
            """)),

        NoMockInIl(Contract.Ok("API-STC-061-C1", "API-STC-061:named_args", """
            s <- Mock.CreateStub("s")
            Mock.StubReturns(methodReturns: {"f": 7}, stub: s)
            PrintLine(s.Call("f"))
            try { Mock.StubReturns(5, {"f": 1}); PrintLine("accepted") } catch e { PrintLine(e.ErrorCode) }
            try { Mock.StubReturns(s, 5); PrintLine("accepted") } catch e { PrintLine(e.ErrorCode) }
            PrintLine(s.Call("f"))
            """, """
            7
            TYPE_ERROR
            TYPE_ERROR
            7
            """)
            .Also("API-STC-061:error_behavior")),

        NoMockInIl(Contract.Ok("API-STC-063-C1", "API-STC-063:named_args", """
            m <- Mock.CreateMock("m")
            m.Call("f", 1)
            Mock.PrintCalls(methodName: "f", mock: m)
            try { Mock.PrintCalls(5, "f"); PrintLine("accepted") } catch e { PrintLine(e.ErrorCode) }
            try { Mock.GetCallSummary(5); PrintLine("accepted") } catch e { PrintLine(e.ErrorCode) }
            """, "\n方法 'f' 的调用记录 (共 1 次):\n  [1] (1)\nTYPE_ERROR\nTYPE_ERROR")
            .Also("API-STC-063:error_behavior", "API-STC-062:error_behavior"))
    ];

    private static ConformanceCase ShowValuesUndecided(
        string caseId, string scenario, string[] extraScenarios, string source, string output)
    {
        var caseDef = Contract.Undecided(caseId, scenario, source,
                "ShowValues 的转储输出格式未在文档中规定；解释器仅在 Debug 构建输出 VariateManager 类型名，其他构建与模式没有输出。应统一为何种输出格式？",
                output)
            .Also(extraScenarios);
#if DEBUG
        caseDef = caseDef.ObservedIn(ExecutionMode.Interpreter, ModeExpectation.Success(
            stdout: "Old8Lang.Interpreter.VariateManager\n" + output.ReplaceLineEndings("\n") + "\n",
            differenceDocAnchor: "Debug 构建的解释器输出 VariateManager 类型名"));
#endif
        return caseDef;
    }

    /// <summary>动态执行仅限解释模式：IL 与 VM 不执行传入的代码，也不报错。</summary>
    private static ConformanceCase OnlyInterpreter(ConformanceCase caseDef, string otherModes) => caseDef with
    {
        ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
        {
            [ExecutionMode.Il] = ModeExpectation.Success(otherModes, differenceDocAnchor: DynamicDoc),
            [ExecutionMode.Vm] = ModeExpectation.Success(otherModes, differenceDocAnchor: DynamicDoc)
        }
    };

    /// <summary>IL 不支持 Mock，在第 1 行创建时即报错。</summary>
    private static ConformanceCase NoMockInIl(ConformanceCase caseDef) => caseDef with
    {
        ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
        {
            [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(ExecutionStage.Execute, MockDoc, "RUNTIME_ERROR", expectedLine: 1)
        }
    };

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Api_MatchesReference(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
