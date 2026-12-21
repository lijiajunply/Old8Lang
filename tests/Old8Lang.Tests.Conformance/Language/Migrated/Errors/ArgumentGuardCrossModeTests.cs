using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Errors;

/// <summary>
/// S8 参数检查：ArgumentError 四个静态方法在解释、IL、VM 下的分派、边界值与调用点定位。
/// </summary>
public class ArgumentGuardCrossModeTests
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

    private static RunResult RunInterpreter(string code, string file = "guards.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() => program.Run(interpreter.Manager));
    }

    private static RunResult RunIl(string code, string file = "guards.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() => Old8Lang.Compiler.Compiler.Compile(program, file, interpreter)());
    }

    private static RunResult RunVm(string code, string file = "guards.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() =>
        {
            var bytecode = new Old8Lang.Bytecode.BytecodeCompiler().Compile(program);
            new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute();
        });
    }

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
    public void ThrowIfNull_OnlyNullFails_AllModes()
    {
        const string code = """
            try { ArgumentError.ThrowIfNull(null); PrintLine("null:ok") } catch (e) { PrintLine("null:" + typeof(e) + ":" + e.ErrorCode + ":" + (e.Line > 0).ToStr()) }
            try { ArgumentError.ThrowIfNull(0); PrintLine("zero:ok") } catch (e) { PrintLine("zero:" + typeof(e)) }
            try { ArgumentError.ThrowIfNull(false); PrintLine("false:ok") } catch (e) { PrintLine("false:" + typeof(e)) }
            try { ArgumentError.ThrowIfNull(""); PrintLine("emptystr:ok") } catch (e) { PrintLine("emptystr:" + typeof(e)) }
            try { ArgumentError.ThrowIfNull([]); PrintLine("emptylist:ok") } catch (e) { PrintLine("emptylist:" + typeof(e)) }
            d0 <- {}
            try { ArgumentError.ThrowIfNull(d0); PrintLine("emptydict:ok") } catch (e) { PrintLine("emptydict:" + typeof(e)) }
            try { ArgumentError.ThrowIfNull(value: null); PrintLine("named:ok") } catch (e) { PrintLine("named:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfNull(); PrintLine("missing:ok") } catch (e) { PrintLine("missing:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfNull(1, 2); PrintLine("extra:ok") } catch (e) { PrintLine("extra:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfNull(bad: 1); PrintLine("badname:ok") } catch (e) { PrintLine("badname:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfNull(1, value: 1); PrintLine("conflict:ok") } catch (e) { PrintLine("conflict:" + typeof(e) + ":" + e.ErrorCode) }
            """;

        const string expected = """
            null:ArgumentError:ARGUMENT_ERROR:true
            zero:ok
            false:ok
            emptystr:ok
            emptylist:ok
            emptydict:ok
            named:ArgumentError:ARGUMENT_ERROR
            missing:ArgumentError:ARGUMENT_ERROR
            extra:ArgumentError:ARGUMENT_ERROR
            badname:ArgumentError:ARGUMENT_ERROR
            conflict:ArgumentError:ARGUMENT_ERROR
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ThrowIfEmpty_StringsAndCollections_AllModes()
    {
        const string code = """
            func pred(x) { PrintLine("enum:" + x.ToStr()); return x > 0 }
            try { ArgumentError.ThrowIfEmpty(""); PrintLine("emptystr:ok") } catch (e) { PrintLine("emptystr:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfEmpty(" "); PrintLine("space:ok") } catch (e) { PrintLine("space:" + typeof(e)) }
            try { ArgumentError.ThrowIfEmpty([]); PrintLine("emptylist:ok") } catch (e) { PrintLine("emptylist:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfEmpty([1]); PrintLine("list:ok") } catch (e) { PrintLine("list:" + typeof(e)) }
            d0 <- {}
            d1 <- {"k": 1}
            try { ArgumentError.ThrowIfEmpty(d0); PrintLine("emptydict:ok") } catch (e) { PrintLine("emptydict:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfEmpty(d1); PrintLine("dict:ok") } catch (e) { PrintLine("dict:" + typeof(e)) }
            t <- (1, 2)
            try { ArgumentError.ThrowIfEmpty(t); PrintLine("tuple:ok") } catch (e) { PrintLine("tuple:" + typeof(e)) }
            try { ArgumentError.ThrowIfEmpty(null); PrintLine("null:ok") } catch (e) { PrintLine("null:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfEmpty(1); PrintLine("int:ok") } catch (e) { PrintLine("int:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfEmpty(true); PrintLine("bool:ok") } catch (e) { PrintLine("bool:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfEmpty(Where([1, 2], pred)); PrintLine("lazy:ok") } catch (e) { PrintLine("lazy:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfEmpty([1], [2]); PrintLine("extra:ok") } catch (e) { PrintLine("extra:" + typeof(e) + ":" + e.ErrorCode) }
            """;

        const string expected = """
            emptystr:ArgumentError:ARGUMENT_ERROR
            space:ok
            emptylist:ArgumentError:ARGUMENT_ERROR
            list:ok
            emptydict:ArgumentError:ARGUMENT_ERROR
            dict:ok
            tuple:ok
            null:ArgumentError:ARGUMENT_ERROR
            int:TypeError:TYPE_ERROR
            bool:TypeError:TYPE_ERROR
            lazy:TypeError:TYPE_ERROR
            extra:ArgumentError:ARGUMENT_ERROR
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ThrowIfNegative_NumbersOnly_AllModes()
    {
        const string code = """
            try { ArgumentError.ThrowIfNegative(0); PrintLine("zero:ok") } catch (e) { PrintLine("zero:" + typeof(e)) }
            try { ArgumentError.ThrowIfNegative(-0.0); PrintLine("negzero:ok") } catch (e) { PrintLine("negzero:" + typeof(e)) }
            try { ArgumentError.ThrowIfNegative(1); PrintLine("one:ok") } catch (e) { PrintLine("one:" + typeof(e)) }
            try { ArgumentError.ThrowIfNegative(1.5); PrintLine("frac:ok") } catch (e) { PrintLine("frac:" + typeof(e)) }
            try { ArgumentError.ThrowIfNegative(-1); PrintLine("neg:ok") } catch (e) { PrintLine("neg:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfNegative(-1.5); PrintLine("negfrac:ok") } catch (e) { PrintLine("negfrac:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfNegative(true); PrintLine("bool:ok") } catch (e) { PrintLine("bool:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfNegative("x"); PrintLine("str:ok") } catch (e) { PrintLine("str:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfNegative(value: -2); PrintLine("named:ok") } catch (e) { PrintLine("named:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfNegative(); PrintLine("missing:ok") } catch (e) { PrintLine("missing:" + typeof(e) + ":" + e.ErrorCode) }
            """;

        const string expected = """
            zero:ok
            negzero:ok
            one:ok
            frac:ok
            neg:ArgumentError:ARGUMENT_ERROR
            negfrac:ArgumentError:ARGUMENT_ERROR
            bool:TypeError:TYPE_ERROR
            str:TypeError:TYPE_ERROR
            named:ArgumentError:ARGUMENT_ERROR
            missing:ArgumentError:ARGUMENT_ERROR
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ThrowIfOutOfRange_ClosedIntervalAndBounds_AllModes()
    {
        const string code = """
            try { ArgumentError.ThrowIfOutOfRange(1, 1, 3); PrintLine("low:ok") } catch (e) { PrintLine("low:" + typeof(e)) }
            try { ArgumentError.ThrowIfOutOfRange(3, 1, 3); PrintLine("high:ok") } catch (e) { PrintLine("high:" + typeof(e)) }
            try { ArgumentError.ThrowIfOutOfRange(2, 2, 2); PrintLine("equal:ok") } catch (e) { PrintLine("equal:" + typeof(e)) }
            try { ArgumentError.ThrowIfOutOfRange(0, 1, 3); PrintLine("below:ok") } catch (e) { PrintLine("below:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(4, 1, 3); PrintLine("above:ok") } catch (e) { PrintLine("above:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(2, 3, 1); PrintLine("reversed:ok") } catch (e) { PrintLine("reversed:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(2, 3.0, 1.0); PrintLine("reversedreal:ok") } catch (e) { PrintLine("reversedreal:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(1.5, 1, 3); PrintLine("mixed:ok") } catch (e) { PrintLine("mixed:" + typeof(e)) }
            try { ArgumentError.ThrowIfOutOfRange(3.5, 1, 3); PrintLine("mixedbad:ok") } catch (e) { PrintLine("mixedbad:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(2, 1.0, 3.0); PrintLine("realmix:ok") } catch (e) { PrintLine("realmix:" + typeof(e)) }
            try { ArgumentError.ThrowIfOutOfRange("x", 1, 3); PrintLine("str:ok") } catch (e) { PrintLine("str:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(true, 1, 3); PrintLine("bool:ok") } catch (e) { PrintLine("bool:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(2, "1", 3); PrintLine("strmin:ok") } catch (e) { PrintLine("strmin:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(max: 3, value: 2, min: 1); PrintLine("named:ok") } catch (e) { PrintLine("named:" + typeof(e)) }
            try { ArgumentError.ThrowIfOutOfRange(2, 1); PrintLine("missing:ok") } catch (e) { PrintLine("missing:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(2, 1, 3, 9); PrintLine("extra:ok") } catch (e) { PrintLine("extra:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(2, 1, bad: 3); PrintLine("badname:ok") } catch (e) { PrintLine("badname:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(2, 1, value: 3); PrintLine("conflict:ok") } catch (e) { PrintLine("conflict:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(2, 1, min: 3, max: 2); PrintLine("dup:ok") } catch (e) { PrintLine("dup:" + typeof(e) + ":" + e.ErrorCode) }
            """;

        const string expected = """
            low:ok
            high:ok
            equal:ok
            below:ArgumentError:ARGUMENT_ERROR
            above:ArgumentError:ARGUMENT_ERROR
            reversed:ArgumentError:ARGUMENT_ERROR
            reversedreal:ArgumentError:ARGUMENT_ERROR
            mixed:ok
            mixedbad:ArgumentError:ARGUMENT_ERROR
            realmix:ok
            str:TypeError:TYPE_ERROR
            bool:TypeError:TYPE_ERROR
            strmin:TypeError:TYPE_ERROR
            named:ok
            missing:ArgumentError:ARGUMENT_ERROR
            extra:ArgumentError:ARGUMENT_ERROR
            badname:ArgumentError:ARGUMENT_ERROR
            conflict:ArgumentError:ARGUMENT_ERROR
            dup:ArgumentError:ARGUMENT_ERROR
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ArgumentsEvaluatedOnce_AndErrorsPointAtCallSite_AllModes()
    {
        const string code = """
            class Counter {
                public N <- 0
            }
            c <- Counter()
            func bump(x) {
                c.N <- c.N + 1
                return x
            }
            try { ArgumentError.ThrowIfNull(bump(7)); PrintLine("pass:ok") } catch (e) { PrintLine("pass:" + typeof(e)) }
            try { ArgumentError.ThrowIfEmpty(bump("")); PrintLine("empty:ok") } catch (e) { PrintLine("empty:" + typeof(e)) }
            try { ArgumentError.ThrowIfNegative(bump(-1)); PrintLine("neg:ok") } catch (e) { PrintLine("neg:" + typeof(e)) }
            try { ArgumentError.ThrowIfOutOfRange(bump(9), 1, 3); PrintLine("range:ok") } catch (e) { PrintLine("range:" + typeof(e) + ":" + e.ErrorCode) }
            try { ArgumentError.ThrowIfOutOfRange(bump(2), bump(1), bump(3)); PrintLine("multi:ok") } catch (e) { PrintLine("multi:" + typeof(e)) }
            PrintLine("calls:" + c.N.ToStr())
            try { ArgumentError.ThrowIfNull(null) } catch (e) { PrintLine("site:" + typeof(e) + ":" + (e.Line > 0).ToStr() + ":" + (e.Column > 0).ToStr()) }
            """;

        const string expected = """
            pass:ok
            empty:ArgumentError
            neg:ArgumentError
            range:ArgumentError:ARGUMENT_ERROR
            multi:ok
            calls:7
            site:ArgumentError:true:true
            """;

        AssertAllModes(expected, code);
    }
}