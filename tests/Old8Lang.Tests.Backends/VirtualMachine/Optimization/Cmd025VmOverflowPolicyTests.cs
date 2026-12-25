using Old8Lang.Bytecode.VM;
using Old8Lang.Error;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>CMD-025：解释器与 VM 的整数溢出在 Eager、关闭 JIT 与字节码往返下语义一致。</summary>
public class Cmd025VmOverflowPolicyTests
{
    private const string Code = """
        func overflowAdd(a:int, b:int):int {
            return a + b
        }
        func safeAccumulate(n:int):int {
            r:int <- 0
            i:int <- 0
            while i < n { r <- r + i; i <- i + 1 }
            return r
        }
        try {
            PrintLine(overflowAdd(2147483647, 1))
        } catch e:OverflowError {
            PrintLine(e.ErrorCode + "|" + e.Line.ToStr())
        }
        PrintLine(overflowAdd(2, 3))
        PrintLine(safeAccumulate(100))
        """;

    private const string OperatorCode = """
        func subOverflow(a:int, b:int):int {
            return a - b
        }
        func mulOverflow(a:int, b:int):int {
            return a * b
        }
        func negOverflow(a:int):int {
            return -a
        }
        func divOverflow(a:int, b:int):int {
            return a / b
        }
        func incOverflow(a:int):int {
            a++
            return a
        }
        func decOverflow(a:int):int {
            a--
            return a
        }
        func addAssignOverflow(a:int, b:int):int {
            a +<- b
            return a
        }
        func subAssignOverflow(a:int, b:int):int {
            a -<- b
            return a
        }
        func mulAssignOverflow(a:int, b:int):int {
            a *<- b
            return a
        }
        func divAssignOverflow(a:int, b:int):int {
            a /<- b
            return a
        }
        func addDirectOverflow(a:int, b:int):int {
            return (a + 0) + b
        }
        func subDirectOverflow(a:int, b:int):int {
            return (a + 0) - b
        }
        func mulDirectOverflow(a:int, b:int):int {
            return (a + 0) * b
        }
        func addConstOverflow(a:int):int {
            return a + 1
        }
        func subConstOverflow(a:int):int {
            return a - 1
        }
        minVal <- -2147483648
        maxVal <- 2147483647
        try { PrintLine(subOverflow(minVal, 1)) } catch e:OverflowError { PrintLine("sub|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(mulOverflow(65536, 65536)) } catch e:OverflowError { PrintLine("mul|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(negOverflow(minVal)) } catch e:OverflowError { PrintLine("neg|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(divOverflow(minVal, -1)) } catch e:OverflowError { PrintLine("div|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(incOverflow(maxVal)) } catch e:OverflowError { PrintLine("inc|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(decOverflow(minVal)) } catch e:OverflowError { PrintLine("dec|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(addAssignOverflow(maxVal, 1)) } catch e:OverflowError { PrintLine("addAssign|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(subAssignOverflow(minVal, 1)) } catch e:OverflowError { PrintLine("subAssign|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(mulAssignOverflow(65536, 65536)) } catch e:OverflowError { PrintLine("mulAssign|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(divAssignOverflow(minVal, -1)) } catch e:OverflowError { PrintLine("divAssign|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(addDirectOverflow(maxVal, 1)) } catch e:OverflowError { PrintLine("addDirect|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(subDirectOverflow(minVal, 1)) } catch e:OverflowError { PrintLine("subDirect|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(mulDirectOverflow(65536, 65536)) } catch e:OverflowError { PrintLine("mulDirect|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(addConstOverflow(maxVal)) } catch e:OverflowError { PrintLine("addConst|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(subConstOverflow(minVal)) } catch e:OverflowError { PrintLine("subConst|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        """;

    private const string BindingCode = """
        func subOverflow(a:int, b:int):int {
            x:int <- 7
            try {
                x <- a - b
            } catch e:OverflowError {
                PrintLine("sub|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + x.ToStr())
            }
            return x
        }
        func mulOverflow(a:int, b:int):int {
            x:int <- 7
            try {
                x <- a * b
            } catch e:OverflowError {
                PrintLine("mul|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + x.ToStr())
            }
            return x
        }
        func negOverflow(a:int):int {
            x:int <- 7
            try {
                x <- -a
            } catch e:OverflowError {
                PrintLine("neg|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + x.ToStr())
            }
            return x
        }
        func divOverflow(a:int, b:int):int {
            x:int <- 7
            try {
                x <- a / b
            } catch e:OverflowError {
                PrintLine("div|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + x.ToStr())
            }
            return x
        }
        func incOverflow(a:int):int {
            try {
                a++
            } catch e:OverflowError {
                PrintLine("inc|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + a.ToStr())
            }
            return a
        }
        func decOverflow(a:int):int {
            try {
                a--
            } catch e:OverflowError {
                PrintLine("dec|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + a.ToStr())
            }
            return a
        }
        func addAssignOverflow(a:int, b:int):int {
            try {
                a +<- b
            } catch e:OverflowError {
                PrintLine("addAssign|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + a.ToStr())
            }
            return a
        }
        func subAssignOverflow(a:int, b:int):int {
            try {
                a -<- b
            } catch e:OverflowError {
                PrintLine("subAssign|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + a.ToStr())
            }
            return a
        }
        func mulAssignOverflow(a:int, b:int):int {
            try {
                a *<- b
            } catch e:OverflowError {
                PrintLine("mulAssign|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + a.ToStr())
            }
            return a
        }
        func divAssignOverflow(a:int, b:int):int {
            try {
                a /<- b
            } catch e:OverflowError {
                PrintLine("divAssign|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr() + "|" + a.ToStr())
            }
            return a
        }
        minVal <- -2147483648
        maxVal <- 2147483647
        PrintLine(subOverflow(minVal, 1).ToStr())
        PrintLine(mulOverflow(65536, 65536).ToStr())
        PrintLine(negOverflow(minVal).ToStr())
        PrintLine(divOverflow(minVal, -1).ToStr())
        PrintLine(incOverflow(maxVal).ToStr())
        PrintLine(decOverflow(minVal).ToStr())
        PrintLine(addAssignOverflow(maxVal, 1).ToStr())
        PrintLine(subAssignOverflow(minVal, 1).ToStr())
        PrintLine(mulAssignOverflow(65536, 65536).ToStr())
        PrintLine(divAssignOverflow(minVal, -1).ToStr())
        """;

    private const string ConstantFoldingCode = """
        func constantDiv():int {
            return (-2147483648) / -1
        }
        func constantNeg():int {
            return -(-2147483648)
        }
        try { PrintLine(constantDiv()) } catch e:OverflowError { PrintLine("constDivFunc|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(constantNeg()) } catch e:OverflowError { PrintLine("constNegFunc|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine((-2147483648) / -1) } catch e:OverflowError { PrintLine("constDivTop|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        try { PrintLine(-(-2147483648)) } catch e:OverflowError { PrintLine("constNegTop|" + e.ErrorCode + "|" + e.Line.ToStr() + ":" + e.Column.ToStr()) }
        """;

    private static (string Output, string? Error, VmJitSnapshot Snapshot) RunCode(
        string code, VmJitPolicy policy, bool roundTrip = true)
    {
        var file = VmTieringHarness.Compile(code);
        if (roundTrip)
            file = VmTieringHarness.RoundTrip(file);
        var output = new StringWriter();
        var vm = VM.Create(file, policy);
        vm.Output = output;
        try
        {
            vm.Execute();
            return (output.ToString().ReplaceLineEndings("\n"), null, vm.GetJitSnapshot());
        }
        catch (Old8Exception error)
        {
            return (output.ToString().ReplaceLineEndings("\n"),
                $"{error.GetType().Name}|{error.ErrorCode}|{error.Position.Line}:{error.Position.Column}",
                vm.GetJitSnapshot());
        }
    }

    private static void AssertPolicyParity(
        string code, string expectedOutput, bool expectCompiled, params string[] compiledFunctions)
    {
        var eager = RunCode(code, VmJitPolicy.Eager, roundTrip: false);
        var eagerRoundTrip = RunCode(code, VmJitPolicy.Eager, roundTrip: true);
        var off = RunCode(code, VmJitPolicy.Off, roundTrip: false);
        var offRoundTrip = RunCode(code, VmJitPolicy.Off, roundTrip: true);

        foreach (var outcome in new[] { eager, eagerRoundTrip, off, offRoundTrip })
        {
            Assert.Null(outcome.Error);
            Assert.Equal(expectedOutput, outcome.Output);
        }

        if (expectCompiled)
        {
            Assert.True(eager.Snapshot.DelegateExecutions > 0);
            Assert.True(eagerRoundTrip.Snapshot.DelegateExecutions > 0);
        }

        if (compiledFunctions.Length > 0)
        {
            Assert.True(eager.Snapshot.CompileSuccesses >= compiledFunctions.Length,
                $"expected at least {compiledFunctions.Length} compiled functions, got {eager.Snapshot.CompileSuccesses}");
            Assert.True(eagerRoundTrip.Snapshot.CompileSuccesses >= compiledFunctions.Length,
                $"expected at least {compiledFunctions.Length} compiled functions, got {eagerRoundTrip.Snapshot.CompileSuccesses}");
        }

        Assert.Equal(0, off.Snapshot.DelegateExecutions);
        Assert.Equal(0, offRoundTrip.Snapshot.DelegateExecutions);
    }

    [Fact]
    public void EagerAndOff_AgreeOnOverflowCatchAndNormalPath()
    {
        var eager = RunCode(Code, VmJitPolicy.Eager, roundTrip: true);
        var off = RunCode(Code, VmJitPolicy.Off, roundTrip: true);

        Assert.True(eager.Snapshot.DelegateExecutions > 0);
        Assert.False(off.Snapshot.DelegateExecutions > 0);
        Assert.Null(eager.Error);
        Assert.Null(off.Error);
        Assert.Equal("OVERFLOW_ERROR|2\n5\n4950\n", off.Output);
        Assert.Equal(off.Output, eager.Output);
    }

    [Fact]
    public void EagerOffAndRoundTrip_AgreeOnAllOverflowOperatorsAndPositions()
    {
        const string expected = """
            sub|OVERFLOW_ERROR|2:12
            mul|OVERFLOW_ERROR|5:12
            neg|OVERFLOW_ERROR|8:13
            div|OVERFLOW_ERROR|11:16
            inc|OVERFLOW_ERROR|14:5
            dec|OVERFLOW_ERROR|18:5
            addAssign|OVERFLOW_ERROR|22:5
            subAssign|OVERFLOW_ERROR|26:5
            mulAssign|OVERFLOW_ERROR|30:5
            divAssign|OVERFLOW_ERROR|34:11
            addDirect|OVERFLOW_ERROR|38:22
            subDirect|OVERFLOW_ERROR|41:22
            mulDirect|OVERFLOW_ERROR|44:22
            addConst|OVERFLOW_ERROR|47:12
            subConst|OVERFLOW_ERROR|50:12

            """;

        AssertPolicyParity(OperatorCode, expected, expectCompiled: true,
            "subOverflow", "mulOverflow", "addDirectOverflow", "subDirectOverflow",
            "mulDirectOverflow", "addConstOverflow", "subConstOverflow");
    }

    [Fact]
    public void EagerOffAndRoundTrip_KeepBindingAndPositionAfterFailedWrite()
    {
        const string expected = """
            sub|OVERFLOW_ERROR|4:14|7
            7
            mul|OVERFLOW_ERROR|13:14|7
            7
            neg|OVERFLOW_ERROR|22:15|7
            7
            div|OVERFLOW_ERROR|31:18|7
            7
            inc|OVERFLOW_ERROR|39:9|2147483647
            2147483647
            dec|OVERFLOW_ERROR|47:9|-2147483648
            -2147483648
            addAssign|OVERFLOW_ERROR|55:9|2147483647
            2147483647
            subAssign|OVERFLOW_ERROR|63:9|-2147483648
            -2147483648
            mulAssign|OVERFLOW_ERROR|71:9|65536
            65536
            divAssign|OVERFLOW_ERROR|79:15|-2147483648
            -2147483648

            """;

        AssertPolicyParity(BindingCode, expected, expectCompiled: false);
    }

    [Fact]
    public void EagerOffAndRoundTrip_DoNotFoldConstantDivOrNegOverflow()
    {
        const string expected = """
            constDivFunc|OVERFLOW_ERROR|2:28
            constNegFunc|OVERFLOW_ERROR|5:14
            constDivTop|OVERFLOW_ERROR|9:33
            constNegTop|OVERFLOW_ERROR|10:19

            """;

        AssertPolicyParity(ConstantFoldingCode, expected, expectCompiled: false);
    }
}
