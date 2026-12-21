using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Errors;

/// <summary>
/// S1 共享错误能力：标准错误构造、基础成员、Data、HttpError.StatusCode 与 Exception.Wrap。
/// </summary>
public partial class ErrorFoundationCrossModeTests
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

    private static RunResult RunInterpreter(string code, string file = "errors.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() => program.Run(interpreter.Manager));
    }

    private static RunResult RunIl(string code, string file = "errors.old8")
    {
        var interpreter = new LangInterpreter();
        var program = interpreter.Build(code, file);
        return Capture(() => Old8Lang.Compiler.Compiler.Compile(program, file, interpreter)());
    }

    private static RunResult RunVm(string code, string file = "errors.old8", string? baseDirectory = null)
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
        string code, string file = "errors.old8")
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
    public void ConstructibleTypes_DefaultAndNamedCodes_AllModes()
    {
        var types = new (string Name, string Code, string[] Extra)[]
        {
            ("RuntimeError", "RUNTIME_ERROR", []),
            ("ValueError", "VALUE_ERROR", []),
            ("TypeError", "TYPE_ERROR", []),
            ("IndexError", "INDEX_ERROR", []),
            ("KeyError", "KEY_ERROR", []),
            ("ZeroDivisionError", "ZERO_DIVISION_ERROR", []),
            ("OverflowError", "OVERFLOW_ERROR", []),
            ("ArgumentError", "ARGUMENT_ERROR", []),
            ("NameError", "NAME_ERROR", []),
            ("AttributeError", "ATTRIBUTE_ERROR", []),
            ("NullReferenceError", "NULL_REFERENCE_ERROR", []),
            ("InvalidOperationError", "INVALID_OPERATION_ERROR", []),
            ("NotImplementedError", "NOT_IMPLEMENTED_ERROR", []),
            ("AssertionError", "ASSERTION_ERROR", []),
            ("ImportError", "IMPORT_ERROR", []),
            ("IOError", "IO_ERROR", []),
            ("FileNotFoundError", "FILE_NOT_FOUND_ERROR", []),
            ("PermissionError", "PERMISSION_ERROR", []),
            ("NetworkError", "NETWORK_ERROR", []),
            ("ConnectionError", "CONNECTION_ERROR", []),
            ("TimeoutError", "TIMEOUT_ERROR", []),
            ("ConfigurationError", "CONFIGURATION_ERROR", []),
            ("StateError", "STATE_ERROR", []),
            ("OperationCancelledError", "OPERATION_CANCELLED_ERROR", []),
            ("HttpError", "HTTP_ERROR", ["404"]),
        };

        var source = new System.Text.StringBuilder();
        var expected = new System.Text.StringBuilder();
        foreach (var (name, code, extra) in types)
        {
            var args = extra.Length == 0 ? "\"m\"" : "\"m\", " + string.Join(", ", extra);
            source.AppendLine($"e_{name} <- {name}({args})");
            var namedArgs = extra.Length == 0
                ? $"\"n\", errorCode: \"My_{name}\""
                : $"\"n\", {string.Join(", ", extra)}, errorCode: \"My_{name}\"";
            source.AppendLine($"n_{name} <- {name}({namedArgs})");
            source.AppendLine($"PrintLine(\"d:{name}:\" + typeof(e_{name}) + \":\" + e_{name}.Message + \":\" + e_{name}.ErrorCode + \":\" + typeof(e_{name}.Value) + \":\" + e_{name}.Line.ToStr())");
            source.AppendLine($"PrintLine(\"n:{name}:\" + typeof(n_{name}) + \":\" + n_{name}.ErrorCode)");
            expected.AppendLine($"d:{name}:{name}:m:{code}:Null:0");
            expected.AppendLine($"n:{name}:{name}:My_{name}");
        }
        source.AppendLine("h100 <- HttpError(\"low\", 100)");
        source.AppendLine("h599 <- HttpError(\"high\", 599, errorCode: \"H599\")");
        source.AppendLine("PrintLine(\"h:\" + h100.StatusCode.ToStr() + \":\" + h599.StatusCode.ToStr() + \":\" + h599.ErrorCode)");
        expected.AppendLine("h:100:599:H599");

        AssertAllModes(expected.ToString().Trim(), source.ToString());
    }

    [Fact]
    public void ConstructorValidation_PerMode()
    {
        const string code = """
            try { e <- ValueError(); PrintLine("missing-ok") } catch (e) { PrintLine("missing:" + typeof(e) + ":" + e.ErrorCode + ":" + (e.Line > 0).ToStr()) }
            try { e <- ValueError("m", "") ; PrintLine("blank-ok") } catch (e) { PrintLine("blank:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- ValueError("m", "   ") ; PrintLine("space-ok") } catch (e) { PrintLine("space:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- ValueError(123) ; PrintLine("int-ok") } catch (e) { PrintLine("int:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- ValueError("m", 123) ; PrintLine("codeint-ok") } catch (e) { PrintLine("codeint:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- ValueError(null) ; PrintLine("nullmsg-ok") } catch (e) { PrintLine("nullmsg:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- ValueError("m", null) ; PrintLine("nullcode-ok") } catch (e) { PrintLine("nullcode:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- ValueError("m", "c", "extra") ; PrintLine("extra-ok") } catch (e) { PrintLine("extra:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- ValueError(message: "m", bad: 1) ; PrintLine("badname-ok") } catch (e) { PrintLine("badname:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- ValueError("m", message: "m2") ; PrintLine("dup-ok") } catch (e) { PrintLine("dup:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- ValueError(message: "a", message: "b") ; PrintLine("dupname-ok") } catch (e) { PrintLine("dupname:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- HttpError("m") ; PrintLine("h-missing-ok") } catch (e) { PrintLine("h-missing:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- HttpError("m", 99) ; PrintLine("h-99-ok") } catch (e) { PrintLine("h-99:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- HttpError("m", 600) ; PrintLine("h-600-ok") } catch (e) { PrintLine("h-600:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- HttpError("m", "404") ; PrintLine("h-str-ok") } catch (e) { PrintLine("h-str:" + typeof(e) + ":" + e.ErrorCode) }
            try { e <- HttpError("m", 100, errorCode: "ok") ; PrintLine("h100:" + e.StatusCode.ToStr() + ":" + e.ErrorCode) } catch (e) { PrintLine("h100-err:" + typeof(e)) }
            """;

        const string expected = """
            missing:ArgumentError:ARGUMENT_ERROR:true
            blank:ValueError:VALUE_ERROR
            space:ValueError:VALUE_ERROR
            int:TypeError:TYPE_ERROR
            codeint:TypeError:TYPE_ERROR
            nullmsg:TypeError:TYPE_ERROR
            nullcode:TypeError:TYPE_ERROR
            extra:ArgumentError:ARGUMENT_ERROR
            badname:ArgumentError:ARGUMENT_ERROR
            dup:ArgumentError:ARGUMENT_ERROR
            dupname:ArgumentError:ARGUMENT_ERROR
            h-missing:ArgumentError:ARGUMENT_ERROR
            h-99:ValueError:VALUE_ERROR
            h-600:ValueError:VALUE_ERROR
            h-str:TypeError:TYPE_ERROR
            h100:100:ok
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void Wrap_IdentityDataAndStandaloneFallback_AllModes()
    {
        const string code = """
            err <- ValueError("orig")
            PrintLine("data0:" + err.Data.Count.ToStr())
            w1 <- Exception.Wrap(err)
            w1.Data["x"] <- 7
            PrintLine("same:" + typeof(w1) + ":" + w1.Message + ":" + err.Data.Count.ToStr() + ":" + err.Data["x"].ToStr() + ":" + w1.Data["x"].ToStr())
            w2 <- Exception.Wrap(w1)
            PrintLine("wrap-wrap:" + typeof(w2) + ":" + w2.Data["x"].ToStr())
            try {
                throw err
            } catch (e) {
                PrintLine("caught:" + typeof(e) + ":" + e.Message)
                e.Data["y"] <- 9
            }
            PrintLine("after:" + err.Data.Count.ToStr() + ":" + err.Data["y"].ToStr())
            err2 <- ValueError("red")
            try {
                throw err2
            } catch (e1) {
            }
            PrintLine("independent:" + err2.Data.Count.ToStr())
            standalone <- Exception.Wrap("stand")
            PrintLine("stand:" + typeof(standalone) + ":" + standalone.Type + ":" + standalone.Message + ":" + standalone.ErrorCode + ":" + standalone.Value + ":pos=[" + standalone.Position + "]:line=" + standalone.Line.ToStr() + ":frames=" + standalone.Frames.Count.ToStr())
            nul <- Exception.Wrap(null)
            PrintLine("null:" + typeof(nul) + ":" + nul.Message + ":" + (nul.Value == null).ToStr() + ":line=" + nul.Line.ToStr())
            wi <- Exception.Wrap(42)
            PrintLine("int:" + wi.Message + ":" + wi.Value + ":line=" + wi.Line.ToStr())
            """;

        const string expected = """
            data0:0
            same:ValueError:orig:1:7:7
            wrap-wrap:ValueError:7
            caught:ValueError:orig
            after:2:9
            independent:0
            stand:RuntimeError:RuntimeError:stand:RUNTIME_ERROR:stand:pos=[]:line=0:frames=0
            null:RuntimeError:null:true:line=0
            int:42:42:line=0
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void Wrap_NestedScalar_RestoresOuterRecord_AllModes()
    {
        const string code = """
            try {
                throw "dup"
            } catch (outer) {
                try {
                    throw "dup"
                } catch (inner) {
                    wi <- Exception.Wrap(inner)
                    PrintLine("inner:" + wi.Line.ToStr() + ":" + wi.Message)
                }
                wo <- Exception.Wrap(outer)
                PrintLine("outer:" + wo.Line.ToStr() + ":" + (wi.Line != wo.Line).ToStr())
                wagain <- Exception.Wrap("dup")
                PrintLine("again:" + wagain.Line.ToStr() + ":sameouter=" + (wagain.Line == wo.Line).ToStr())
            }
            """;

        const string expected = """
            inner:5:dup
            outer:2:true
            again:2:sameouter=true
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void Wrap_CollectionsCustomObject_AreNotCopiedOrFormatted_AllModes()
    {
        const string code = """
            l <- {1, 2, 3}
            wl <- Exception.Wrap(l)
            PrintLine("list:" + typeof(wl.Value) + ":" + wl.Message + ":" + wl.Value.Count.ToStr())
            wl.Value[0] <- 9
            PrintLine("list-mut:" + l[0].ToStr())
            d <- {"a": 1}
            d["self"] <- d
            wd <- Exception.Wrap(d)
            PrintLine("dict:" + typeof(wd.Value) + ":" + wd.Message)
            wd.Value["b"] <- 2
            PrintLine("dict-mut:" + d["b"].ToStr())
            class NoDisplay {
                public X <- 3
                public func ToStr() -> string {
                    throw ValueError("display-called")
                }
            }
            o <- NoDisplay()
            wo <- Exception.Wrap(o)
            PrintLine("obj:" + typeof(wo.Value) + ":" + wo.Message + ":" + wo.Line.ToStr() + ":" + wo.Frames.Count.ToStr())
            wo.Value.X <- 8
            PrintLine("obj-mut:" + o.X.ToStr())
            """;

        const string expected = """
            list:List:<List>:3
            list-mut:9
            dict:Dictionary:<Dictionary>
            dict-mut:2
            obj:NoDisplay:<NoDisplay>:0:0
            obj-mut:8
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void GeneratedThrowAbort_IsNotCatchable_FinallyRuns_AllModes()
    {
        const string code = """
            func gen() {
                try {
                    yield 1
                    yield 2
                } catch (e) {
                    PrintLine("CAUGHT:" + ("" + typeof(e)) + ":" + ("" + e))
                } finally {
                    PrintLine("FINALLY")
                }
            }
            func take() {
                for x in gen() {
                    PrintLine("x:" + ("" + x))
                    break
                }
                PrintLine("after")
            }
            take()
            """;

        const string expected = """
            x:1
            FINALLY
            after
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void Wrap_NamedArgument_AndCallDiagnostics_AllModes()
    {
        const string code = """
            w <- Exception.Wrap(value: "named")
            PrintLine(w.Message)
            try {
                Exception.Wrap()
            } catch (e) {
                PrintLine("missing:" + typeof(e) + ":" + e.ErrorCode)
            }
            try {
                Exception.Wrap(1, 2)
            } catch (e) {
                PrintLine("extra:" + typeof(e) + ":" + e.ErrorCode)
            }
            try {
                Exception.Wrap(bad: 1)
            } catch (e) {
                PrintLine("badname:" + typeof(e) + ":" + e.ErrorCode)
            }
            """;

        const string expected = """
            named
            missing:ArgumentError:ARGUMENT_ERROR
            extra:ArgumentError:ARGUMENT_ERROR
            badname:ArgumentError:ARGUMENT_ERROR
            """;

        AssertAllModes(expected, code);
    }
}
