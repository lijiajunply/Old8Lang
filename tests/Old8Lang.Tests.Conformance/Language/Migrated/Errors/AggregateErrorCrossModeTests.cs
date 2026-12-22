
using Old8Lang.Error;
namespace Old8Lang.Tests.Conformance.Language.Migrated.Errors;

/// <summary>
/// S9 手工 AggregateError：解释、IL、VM 下的构造、Errors/Count、捕获层次、Flatten 与失败边界。
/// </summary>
public class AggregateErrorCrossModeTests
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
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            error = ex;
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return new RunResult(Normalize(writer.ToString()), error);
    }

    private static RunResult FromOutcome(ExecutionMode mode, string code, string file) =>
        ToResult(MigratedConformanceBridge.RunOutcome(mode, code, file));

    private static RunResult ToResult((string Output, Exception? Error) outcome)
    {
        if (outcome.Error is SyntaxError or SemanticError)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(outcome.Error).Throw();
        }

        return new RunResult(Normalize(outcome.Output), outcome.Error);
    }

    private static RunResult RunInterpreter(string code, string file = "aggregate.old8") =>
        FromOutcome(ExecutionMode.Interpreter, code, file);

    private static RunResult RunIl(string code, string file = "aggregate.old8") =>
        FromOutcome(ExecutionMode.Il, code, file);

    private static RunResult RunVm(string code, string file = "aggregate.old8") =>
        FromOutcome(ExecutionMode.Vm, code, file);

    private static void AssertAllModes(string expected, string code)
    {
        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);
        Assert.Null(interpreter.Error);
        Assert.Null(il.Error);
        Assert.Null(vm.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Equal(expected, il.Output);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void ConstructQueryCatchAndFlatten_AllModes()
    {
        const string code = """
            errs <- [ValueError("a"), TypeError("b")]
            agg <- AggregateError("many", errs)
            PrintLine("t:" + typeof(agg).ToStr() + ":" + agg.ErrorCode + ":" + agg.Count.ToStr() + ":" + agg.Errors[0].Message)
            single <- AggregateError("one", [ValueError("only")])
            PrintLine("single:" + typeof(single).ToStr() + ":" + single.Count.ToStr())
            inner <- AggregateError("inner", [ValueError("v1"), ValueError("v2")])
            outer <- AggregateError("outer", [inner, TypeError("t1")])
            flat <- outer.Flatten()
            PrintLine("outer:" + outer.Count.ToStr() + ":" + outer.Errors[0].Count.ToStr() + ":flat:" + flat.Count.ToStr())
            for item in flat.Errors {
                PrintLine("leaf:" + typeof(item).ToStr() + ":" + item.Message)
            }
            dup <- ValueError("dup")
            dupAgg <- AggregateError("dup", [dup, dup])
            PrintLine("dup:" + dupAgg.Count.ToStr() + ":" + dupAgg.Flatten().Count.ToStr())
            try {
                throw agg
            } catch (AggregateError e) {
                PrintLine("caught:" + e.Message + ":" + e.Count.ToStr() + ":" + e.ErrorCode)
                for item in e.Errors {
                    PrintLine("member:" + typeof(item).ToStr() + ":" + item.Message + ":" + item.ErrorCode)
                }
            }
            try {
                throw agg
            } catch (RuntimeError e) {
                PrintLine("runtime:wrong")
            } catch (Exception e) {
                PrintLine("base:" + typeof(e).ToStr())
            }
            """;

        const string expected = """
            t:AggregateError:AGGREGATE_ERROR:2:a
            single:AggregateError:1
            outer:2:2:flat:3
            leaf:ValueError:v1
            leaf:ValueError:v2
            leaf:TypeError:t1
            dup:2:2
            caught:many:2:AGGREGATE_ERROR
            member:ValueError:a:VALUE_ERROR
            member:TypeError:b:TYPE_ERROR
            base:AggregateError
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void InvalidInputsMapToValueTypeAndArgumentErrors_AllModes()
    {
        const string code = """
            func positive(x) { return x > 0 }
            try { AggregateError("empty", []) } catch (e) { PrintLine("empty:" + typeof(e).ToStr() + ":" + e.ErrorCode) }
            try { AggregateError("notlist", 1) } catch (e) { PrintLine("notlist:" + typeof(e).ToStr() + ":" + e.ErrorCode) }
            try { AggregateError("noterror", [1, 2]) } catch (e) { PrintLine("noterror:" + typeof(e).ToStr() + ":" + e.ErrorCode) }
            try { AggregateError("lazy", Where([1, 2], positive)) } catch (e) { PrintLine("lazy:" + typeof(e).ToStr() + ":" + e.ErrorCode) }
            try { AggregateError("missing") } catch (e) { PrintLine("missing:" + typeof(e).ToStr() + ":" + e.ErrorCode) }
            try { AggregateError("extra", [ValueError("x")], 3) } catch (e) { PrintLine("extra:" + typeof(e).ToStr() + ":" + e.ErrorCode) }
            try { AggregateError("conflict", [ValueError("x")], errors: [ValueError("y")]) } catch (e) { PrintLine("conflict:" + typeof(e).ToStr() + ":" + e.ErrorCode) }
            try { AggregateError("unknown", [ValueError("x")], bad: 1) } catch (e) { PrintLine("unknown:" + typeof(e).ToStr() + ":" + e.ErrorCode) }
            """;

        const string expected = """
            empty:ValueError:VALUE_ERROR
            notlist:TypeError:TYPE_ERROR
            noterror:TypeError:TYPE_ERROR
            lazy:TypeError:TYPE_ERROR
            missing:ArgumentError:ARGUMENT_ERROR
            extra:ArgumentError:ARGUMENT_ERROR
            conflict:ArgumentError:ARGUMENT_ERROR
            unknown:ArgumentError:ARGUMENT_ERROR
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ManualAggregate_KeepsChildThrowRecords_AllModes()
    {
        const string code = """
            func failA() {
                throw ValueError("a")
            }
            func failB() {
                throw TypeError("b")
            }
            try {
                failA()
            } catch (ValueError e) {
                first <- e
            }
            try {
                failB()
            } catch (TypeError e) {
                second <- e
            }
            agg <- AggregateError("many", [first, second])
            for item in agg.Errors {
                PrintLine("member:" + item.Message + ":" + item.Line.ToStr())
            }
            for item in agg.Flatten().Errors {
                PrintLine("flat:" + item.Message + ":" + item.Line.ToStr())
            }
            """;

        AssertAllModes("""
            member:a:2
            member:b:5
            flat:a:2
            flat:b:5
            """, code);
    }

    [Fact]
    public void SameThrowableInTwoSlots_ToDictAndFlattenKeepEachRecord_AllModes()
    {
        const string code = """
            err <- ValueError("same")
            try {
                throw err
            } catch (ValueError e) {
                first <- e
            }
            try {
                throw err
            } catch (ValueError e) {
                second <- e
            }
            agg <- AggregateError("dup", [first, second])
            d <- agg.ToDict()
            PrintLine("dict:" + d["Errors"][0]["Line"].ToStr() + ":" + d["Errors"][0]["Column"].ToStr() + ":" + d["Errors"][1]["Line"].ToStr() + ":" + d["Errors"][1]["Column"].ToStr())
            PrintLine("props:" + agg.Errors[0].Line.ToStr() + ":" + agg.Errors[0].Column.ToStr() + ":" + agg.Errors[1].Line.ToStr() + ":" + agg.Errors[1].Column.ToStr())
            flat <- agg.Flatten()
            PrintLine("flat:" + flat.Errors[0].Line.ToStr() + ":" + flat.Errors[1].Line.ToStr())
            fd <- flat.ToDict()
            PrintLine("flatdict:" + fd["Errors"][0]["Line"].ToStr() + ":" + fd["Errors"][1]["Line"].ToStr())
            """;

        AssertAllModes("""
            dict:3:5:8:5
            props:3:5:8:5
            flat:3:8
            flatdict:3:8
            """, code);
    }

    [Fact]
    public void AggregateOnlyMembers_AreGatedOnOtherErrors_AllModes()
    {
        const string code = """
            try {
                throw ValueError("x")
            } catch (e) {
                try { PrintLine("wrong-errors:" + e.Errors.Count.ToStr()) } catch (inner) { PrintLine("errors:" + typeof(inner).ToStr() + ":" + inner.ErrorCode) }
                try { PrintLine("wrong-count:" + e.Count.ToStr()) } catch (inner) { PrintLine("count:" + typeof(inner).ToStr() + ":" + inner.ErrorCode) }
                try { PrintLine("wrong-flatten:" + e.Flatten().ToStr()) } catch (inner) { PrintLine("flatten:" + typeof(inner).ToStr() + ":" + inner.ErrorCode) }
                PrintLine("plain:" + typeof(e).ToStr() + ":" + e.Message)
            }
            agg <- AggregateError("many", [ValueError("a"), TypeError("b")])
            PrintLine("agg:" + typeof(agg).ToStr() + ":" + agg.Count.ToStr() + ":" + agg.Errors.Count.ToStr() + ":" + agg.Flatten().Count.ToStr())
            """;

        AssertAllModes("""
            errors:AttributeError:ATTRIBUTE_ERROR
            count:AttributeError:ATTRIBUTE_ERROR
            flatten:AttributeError:ATTRIBUTE_ERROR
            plain:ValueError:x
            agg:AggregateError:2:2:2
            """, code);
    }

    [Fact]
    public void NamedArgumentsAndWrappedPayload_AllModes()
    {
        const string code = """
            agg <- AggregateError(message: "named", errors: [Exception.Wrap("raw-1"), Exception.Wrap(2)])
            PrintLine("named:" + agg.Message + ":" + agg.Count.ToStr() + ":" + agg.Errors[0].Message + ":" + agg.Errors[1].Message)
            try { throw agg } catch (AggregateError e) { PrintLine("rethrow:" + e.Count.ToStr() + ":" + typeof(e.Errors[0]).ToStr()) }
            """;

        const string expected = """
            named:named:2:raw-1:2
            rethrow:2:RuntimeError
            """;

        AssertAllModes(expected, code);
    }
}