using System.Runtime.Loader;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Debugger;
using Old8Lang.Bytecode.Profiler;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Compiler.Verification;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>
/// 弃元（`_`）与变量删除（`del`）的跨模式回归：解释器 / IL / 虚拟机行为一致，
/// 以及 VM 字节码的删除指令结构断言与序列化往返。
/// </summary>
public class DiscardAndDeleteTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "discard_delete", ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private static void AssertAllThreeModesThrow<TException>(string code) where TException : Exception
    {
        var interp = new LangInterpreter();
        Assert.ThrowsAny<TException>(() => interp.Build(code).Run(interp.Manager));

        // IL 模式对未声明变量/只读变量在编译期就报 CompilerException，不与运行时异常同类型。
        var ilException = Record.Exception(() =>
        {
            var ilInterp = new LangInterpreter();
            var compiled = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "discard_delete_throw", ilInterp);
            compiled();
        });
        Assert.NotNull(ilException); Assert.NotNull(ilException);
        Assert.True(ilException is TException or CompilerException);

        var vmInterp = new LangInterpreter();
        Assert.ThrowsAny<TException>(() =>
        {
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
        });
    }

    [Fact]
    public void DiscardAssignment_EvaluatesOnceAndCreatesNoBinding()
    {
        const string code = """
            count <- 0
            func bump() -> int {
                count <- count + 1
                return count
            }
            _ <- bump()
            _ <- bump()
            Assert.Equal(2, count)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void DiscardAssignment_VoidCallStillRunsSideEffects()
    {
        const string code = """
            total <- 0
            func bump() -> void {
                total <- total + 1
            }
            _ <- bump()
            Assert.Equal(1, total)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void DiscardAssignment_PropagatesRightSideErrors()
    {
        AssertAllThreeModesThrow<Old8Exception>("_ <- MissingFunction()\nPrintLine(\"unreachable\")");
    }

    [Fact]
    public void DiscardAssignment_AwaitedAsyncRunsSideEffectAndCreatesNoBinding()
    {
        const string code = """
            total <- 0
            async func bump() -> int {
                total <- total + 1
                return total
            }
            _ <- await bump()
            Assert.Equal(1, total)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void DiscardAssignment_DoesNotImplicitlyAwaitTasks()
    {
        var bytecodeFile = new BytecodeCompiler().Compile(new LangInterpreter().Build("""
            total <- 0
            async func bump() -> int {
                total <- total + 1
                return total
            }
            _ <- bump()
            """));

        Assert.DoesNotContain(
            bytecodeFile.Functions.SelectMany(function => function.Instructions),
            instruction => instruction.OpCode == OpCode.Await);
    }

    [Fact]
    public void DiscardBinding_CannotBeRead()
    {
        AssertAllThreeModesThrow<Old8Exception>("_ <- 1\nPrintLine(_)");
    }

    [Fact]
    public void DiscardLambdaParameters_EveryUnderscoreIsDiscard()
    {
        const string code = """
            f <- (_:int, _:int) -> 42
            Assert.Equal(42, f(1, 2))
            g <- (_:int) -> 41
            Assert.Equal(41, g(41))
            sumIgnoringFirst <- (_:int, b:int) -> b + 1
            Assert.Equal(42, sumIgnoringFirst(100, 41))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void DiscardLambdaParameter_CannotBeRead()
    {
        AssertAllThreeModesThrow<Old8Exception>("""
            f <- (_:int) -> _ + 1
            PrintLine(f(41))
            """);
    }

    [Fact]
    public void NamedFunctionUnderscoreParameter_IsDiscard()
    {
        const string code = """
            func ignoreFirst(_:int, b:int) -> int {
                return b
            }
            Assert.Equal(42, ignoreFirst(1, 42))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void NamedFunctionUnderscoreParameter_CannotBeRead()
    {
        AssertAllThreeModesThrow<Old8Exception>("""
            func readFirst(_:int, b:int) -> int {
                return _
            }
            PrintLine(readFirst(1, 2))
            """);
    }

    [Fact]
    public void TypedUnderscoreDeclaration_IsRejectedAtParseTime()
    {
        Assert.Throws<SyntaxError>(() => new LangInterpreter().Build("_ : int <- 0"));
    }

    [Fact]
    public void ClassFieldNamedUnderscore_IsRejected()
    {
        AssertAllThreeModesThrow<SyntaxError>("""
            class C {
                _ <- 1
            }
            """);
    }

    [Fact]
    public void ClassMethodNamedUnderscore_IsRejected()
    {
        AssertAllThreeModesThrow<SyntaxError>("""
            class C {
                func _() {
                    return 1
                }
            }
            """);
    }

    [Fact]
    public void MemberAccessUnderscore_IsRejected()
    {
        AssertAllThreeModesThrow<SyntaxError>("""
            class C {
                x <- 1
            }
            c <- C()
            PrintLine(c._)
            """);
    }

    [Fact]
    public void MemberAssignmentUnderscore_IsRejected()
    {
        AssertAllThreeModesThrow<SyntaxError>("""
            class C {
                x <- 1
            }
            c <- C()
            c._ <- 2
            """);
    }

    [Fact]
    public void MemberCallUnderscore_IsRejected()
    {
        AssertAllThreeModesThrow<SyntaxError>("""
            class C {
                x <- 1
            }
            c <- C()
            c._()
            """);
    }

    [Fact]
    public void ObjectDestructuringKeyUnderscore_IsRejected()
    {
        AssertAllThreeModesThrow<SyntaxError>("""
            class C {
                x <- 1
            }
            c <- C()
            {_: v} <- c
            """);
    }

    [Fact]
    public void FunctionNamedUnderscore_IsRejected()
    {
        AssertAllThreeModesThrow<SyntaxError>("""
            func _() {
                return 1
            }
            """);
    }

    [Fact]
    public void ClassNamedUnderscore_IsRejected()
    {
        AssertAllThreeModesThrow<SyntaxError>("""
            class _ {
                x <- 1
            }
            """);
    }

    [Fact]
    public void EnumMemberNamedUnderscore_IsRejected()
    {
        AssertAllThreeModesThrow<SyntaxError>("""
            enum E {
                _
            }
            """);
    }

    [Fact]
    public void MemberNamesWithUnderscorePrefix_RemainOrdinary()
    {
        const string code = """
            class C {
                _name <- 40
                __ <- 2
                func _method() {
                    return 0
                }
            }
            c <- C()
            Assert.Equal(42, c._name + c.__ + c._method())

            d <- {"_": 10, "__": 5}
            Assert.Equal(15, d["_"] + d["__"])
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ObjectDestructuringAliasUnderscore_RemainsDiscardInInterpreter()
    {
        // IL/VM 的对象解构本身是既有缺口，此处只验证解释器的合法别名弃元。
        var interp = new LangInterpreter();
        interp.Build("""
            class P {
                name <- "Alice"
            }
            p <- P()
            {name: _} <- p
            """).Run(interp.Manager);
        var visible = interp.Manager.GetVisibleVariables();
        Assert.Contains("p", visible.Keys);
        Assert.DoesNotContain("_", visible.Keys);
    }

    [Fact]
    public void DiscardLambdaParameters_ArityStillEnforced()
    {
        AssertAllThreeModesThrow<ArgumentError>("f <- (_:int, _:int) -> 42\nPrintLine(f(1))");
    }

    [Fact]
    public void NamedUnderscoreIdentifiers_RemainOrdinary()
    {
        const string code = """
            _name <- 40
            __ <- 2
            Assert.Equal(42, _name + __)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ForInUnderscore_IsDiscardLoopBinding()
    {
        const string code = """
            total <- 0
            for _ in {1, 2, 3} {
                total <- total + 1
            }
            Assert.Equal(3, total)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ForInUnderscore_CannotBeRead()
    {
        AssertAllThreeModesThrow<Old8Exception>("""
            for _ in {1, 2} {
                PrintLine(_)
            }
            """);
    }

    [Fact]
    public void AsyncForInUnderscore_IsDiscardLoopBinding()
    {
        const string code = """
            async func nums() {
                yield 1
                yield 2
            }
            total <- 0
            async for _ in nums() {
                total <- total + 1
            }
            Assert.Equal(2, total)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void CatchUnderscore_DoesNotCreateBinding()
    {
        const string code = """
            caught <- false
            try {
                throw "boom"
            } catch (_) {
                caught <- true
            }
            Assert.True(caught)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void DiscardLambdaParameters_AreNotCapturedInBytecodeClosures()
    {
        const string code = """
            outer <- 10
            f <- (_, _) -> outer + 1
            Assert.Equal(11, f(1, 2))
            """;

        var interp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(interp.Build(code));

        Assert.NotEmpty(bytecodeFile.Functions);
        foreach (var function in bytecodeFile.Functions)
        {
            Assert.DoesNotContain("_", function.CapturedVariables);
        }
    }

    [Fact]
    public void DeletingFunctionDeclaration_FailsInAllThreeModes()
    {
        const string code = "func keep() -> int { return 1 }\ndel keep";

        var interp = new LangInterpreter();
        Assert.NotNull(Record.Exception(() => interp.Build(code).Run(interp.Manager))); Assert.NotNull(Record.Exception(() => interp.Build(code).Run(interp.Manager)));

        var ilInterp = new LangInterpreter();
        Assert.NotNull(Record.Exception(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "del_func", ilInterp)())); Assert.NotNull(Record.Exception(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "del_func", ilInterp)()));

        var vmInterp = new LangInterpreter();
        Assert.NotNull(Record.Exception(() =>
        {
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
        })); Assert.NotNull(Record.Exception(() =>
        {
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
        }));
    }

    [Fact]
    public void DeletingImportedModuleBinding_FailsInAllThreeModes()
    {
        const string code = "import Time\ndel Time";

        var interp = new LangInterpreter();
        Assert.Throws<InvalidOperationError>(() => interp.Build(code).Run(interp.Manager));

        var ilInterp = new LangInterpreter();
        Assert.NotNull(Record.Exception(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "del_import", ilInterp)())); Assert.NotNull(Record.Exception(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "del_import", ilInterp)()));

        var vmInterp = new LangInterpreter();
        Assert.NotNull(Record.Exception(() =>
        {
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
        })); Assert.NotNull(Record.Exception(() =>
        {
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
        }));
    }

    [Fact]
    public void DeletingClassDeclaration_FailsInAllThreeModes()
    {
        const string code = "class Person { name <- \"\" }\ndel Person";

        var interp = new LangInterpreter();
        Assert.ThrowsAny<Old8Exception>(() => interp.Build(code).Run(interp.Manager));

        var ilInterp = new LangInterpreter();
        Assert.NotNull(Record.Exception(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "del_class", ilInterp)())); Assert.NotNull(Record.Exception(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "del_class", ilInterp)()));

        var vmInterp = new LangInterpreter();
        Assert.NotNull(Record.Exception(() =>
        {
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
        })); Assert.NotNull(Record.Exception(() =>
        {
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
        }));
    }

    [Fact]
    public void DeletingBuiltinSymbol_FailsInAllThreeModes()
    {
        const string code = "del PrintLine";

        var interp = new LangInterpreter();
        Assert.ThrowsAny<Old8Exception>(() => interp.Build(code).Run(interp.Manager));

        var ilInterp = new LangInterpreter();
        Assert.NotNull(Record.Exception(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "del_builtin", ilInterp)())); Assert.NotNull(Record.Exception(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "del_builtin", ilInterp)()));

        var vmInterp = new LangInterpreter();
        Assert.NotNull(Record.Exception(() =>
        {
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
        })); Assert.NotNull(Record.Exception(() =>
        {
            var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
        }));
    }

    [Theory]
    [InlineData("obj <- {\"a\": 1}\ndel obj.a")]
    [InlineData("a <- 1\nb <- 2\ndel a, b")]
    [InlineData("items <- {1, 2}\ndel items[0]")]
    public void InvalidDeleteTargets_AreRejectedAtParseTime(string code)
    {
        Assert.Throws<SyntaxError>(() => new LangInterpreter().Build(code));
    }

    [Fact]
    public void DeleteThenAssign_RestoresSameBinding()
    {
        const string code = """
            x <- 1
            del x
            x <- 2
            Assert.Equal(2, x)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Delete_KeepsAliasesAndObjectContentsIntact()
    {
        const string code = """
            data <- {1, 2}
            alias <- data
            del data
            alias.Add(3)
            Assert.Equal(3, len(alias))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Delete_FunctionValueVariableThenRestore()
    {
        const string code = """
            f <- () -> 42
            Assert.Equal(42, f())
            del f
            f <- () -> 7
            Assert.Equal(7, f())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ReadingDeletedVariable_ThrowsVariableDeletedError()
    {
        AssertAllThreeModesThrow<VariableDeletedError>("x <- 1\ndel x\nPrintLine(x)");
    }

    [Fact]
    public void DeletedState_IsDistinctFromNullValue()
    {
        const string code = """
            x <- null
            Assert.Equal(null, x)
            del x
            x <- null
            Assert.Equal(null, x)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ComparingDeletedVariableToNull_ThrowsVariableDeletedError()
    {
        AssertAllThreeModesThrow<VariableDeletedError>("x <- null\ndel x\nPrintLine(x == null)");
    }

    [Fact]
    public void DeletingTwice_ThrowsVariableDeletedError()
    {
        AssertAllThreeModesThrow<VariableDeletedError>("x <- 1\ndel x\ndel x");
    }

    [Fact]
    public void ConditionalDelete_ThenRestore_WorksInAllThreeModes()
    {
        const string code = """
            flag <- true
            x <- 1
            if flag {
                del x
            }
            x <- 2
            Assert.Equal(2, x)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void FailedRepeatDelete_KeepsBindingRestorable()
    {
        const string code = """
            x <- 1
            del x
            caught <- false
            try {
                del x
            } catch (e) {
                caught <- true
            }
            Assert.True(caught)
            x <- 2
            Assert.Equal(2, x)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void DeletingMissingName_ThrowsLanguageError()
    {
        AssertAllThreeModesThrow<Old8Exception>("del nope");
    }

    [Fact]
    public void Closure_ObservesDeleteAndRestoreOfSharedBinding()
    {
        const string code = """
            x <- 1
            deleteX <- () -> {
                del x
            }
            restoreX <- () -> {
                x <- 7
            }
            deleteX()
            caught <- false
            try {
                PrintLine(x)
            } catch (e) {
                caught <- true
            }
            Assert.True(caught)
            restoreX()
            Assert.Equal(7, x)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void AsyncFunction_DeleteAndRestoreAcrossStateMachine()
    {
        const string code = """
            async func restore() -> int {
                v:int <- 10
                del v
                v <- 20
                return v
            }
            Assert.Equal(20, await restore())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void SyncGenerator_DeleteAndRestoreAcrossYield()
    {
        const string code = """
            func genValues() -> void {
                v:int <- 1
                del v
                v <- 2
                yield v
                v <- 3
                yield v
            }
            total <- 0
            for item in genValues() {
                total <- total + item
            }
            Assert.Equal(5, total)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ProgramWithoutDelete_EmitsNoDeletionInstructions()
    {
        var bytecodeFile = new BytecodeCompiler().Compile(new LangInterpreter().Build("""
            x <- 1
            y <- x + 1
            func read() -> int {
                return y
            }
            result <- read()
            """));

        OpCode[] deletionOpcodes = [OpCode.EnsureNotDeleted, OpCode.DeleteLocal, OpCode.DeleteGlobal];
        foreach (var function in bytecodeFile.Functions)
        {
            Assert.DoesNotContain(function.Instructions, instruction => deletionOpcodes.Contains(instruction.OpCode));
        }
    }

    [Fact]
    public void ProgramWithDelete_EmitsDeletionAndGuardInstructions()
    {
        var bytecodeFile = new BytecodeCompiler().Compile(new LangInterpreter().Build("""
            x <- 1
            del x
            x <- 2
            PrintLine(x)
            """));

        var opcodes = bytecodeFile.Functions.SelectMany(function => function.Instructions).Select(i => i.OpCode).ToList();
        Assert.True(opcodes.Contains(OpCode.DeleteLocal) || opcodes.Contains(OpCode.DeleteGlobal));
        Assert.Contains(OpCode.EnsureNotDeleted, opcodes);
    }

    [Fact]
    public void IlProgramWithoutDelete_HasNoDeletionRuntimeCalls()
    {
        var interp = new LangInterpreter();
        var debugMap = new IlDebugMap();
        var action = Old8Lang.Compiler.Compiler.Compile(interp.Build("""
            x <- 1
            y <- x + 1
            PrintLine(y)
            """), "no_del", interp, debugMap);
        action();

        var disassembly = IlDisassembler.Disassemble(debugMap.Method!, debugMap);
        if (Old8Lang.Compiler.Compiler.ResolveIlEngine() == Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp)
        {
            Assert.DoesNotContain("IlDeleteIntrinsics", disassembly);
        }
        else
        {
            Assert.DoesNotContain("DeletedBindingRuntime", disassembly);
        }
    }

    [Fact]
    public void IlProgramWithDelete_UsesDeletionRuntimeGuards()
    {
        var interp = new LangInterpreter();
        var debugMap = new IlDebugMap();
        var action = Old8Lang.Compiler.Compiler.Compile(interp.Build("""
            x <- 1
            del x
            x <- 2
            PrintLine(x)
            """), "with_del", interp, debugMap);
        action();

        var disassembly = IlDisassembler.Disassemble(debugMap.Method!, debugMap);
        if (Old8Lang.Compiler.Compiler.ResolveIlEngine() == Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp)
        {
            Assert.Contains("IlDeleteIntrinsics", disassembly);
        }
        else
        {
            Assert.Contains("DeletedBindingRuntime", disassembly);
        }
    }

    [Fact]
    public void Interpreter_DeleteDropsOldValueReferenceForGc()
    {
        var interp = new LangInterpreter();
        var weak = MakeDeletedValueWeakReference(interp);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(weak.IsAlive);
    }

    private static WeakReference MakeDeletedValueWeakReference(LangInterpreter interp)
    {
        interp.Build("x <- [1, 2, 3]").Run(interp.Manager);
        var value = interp.Manager.GetValue(new LangId("x"));
        Assert.NotNull(value); Assert.NotNull(value);
        var weak = new WeakReference(value);
        interp.Build("del x").Run(interp.Manager);
        return weak;
    }

    [Fact]
    public void DeleteSemantics_SurviveBytecodeRoundTrip()
    {
        const string code = """
            x <- 1
            del x
            x <- 2
            Assert.Equal(2, x)
            """;

        var bytecodeFile = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var path = Path.Combine(Path.GetTempPath(), $"o8del_{Guid.NewGuid():N}.o8bc");
        try
        {
            bytecodeFile.SaveToFile(path);
            new Bytecode.VM.VirtualMachine(BytecodeFile.LoadFromFile(path)).Execute();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void DeletedState_SurvivesBytecodeRoundTrip()
    {
        const string code = """
            x <- 1
            del x
            PrintLine(x)
            """;

        var bytecodeFile = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var path = Path.Combine(Path.GetTempPath(), $"o8delerr_{Guid.NewGuid():N}.o8bc");
        try
        {
            bytecodeFile.SaveToFile(path);
            var loaded = BytecodeFile.LoadFromFile(path);
            Assert.Throws<VariableDeletedError>(() => new Bytecode.VM.VirtualMachine(loaded).Execute());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void VmDebuggerAndProfiler_ExecuteDeleteProgramIdentically()
    {
        const string code = """
            x <- 1
            del x
            x <- 2
            Assert.Equal(2, x)
            """;

        var bytecodeFile = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var vm = new Bytecode.VM.VirtualMachine(bytecodeFile);
        var debugger = new VMDebugger(bytecodeFile.DebugInfo);
        debugger.StepInto();
        var pauses = 0;

        vm.Debugger = debugger;
        vm.Profiler = new VMProfiler();
        vm.DebugPaused = (_, _, _) =>
        {
            pauses++;
            debugger.Continue();
        };

        vm.Execute();

        Assert.True(pauses > 0);
    }

    private static (AssemblyLoadContext Context, Type EntryType) CompilePersistedDll(string code)
    {
        var path = Path.Combine(Path.GetTempPath(), $"o8del_{Guid.NewGuid():N}.dll");
        var result = PersistedIlCompiler.CompileToDll(code, new DllCompilationOptions
        {
            OutputPath = path,
            OutputKind = DllOutputKind.ClassLibrary,
            CopyRuntimeDependencies = false
        }, new LangInterpreter());
        Assert.True(result.Success);

        var context = new AssemblyLoadContext($"o8del-{Guid.NewGuid():N}", isCollectible: true);
        var entryType = context.LoadFromAssemblyPath(path).GetType(result.EntryTypeFullName)!;
        return (context, entryType);
    }

    [Fact]
    public void PersistedDll_FunctionLocalDeleteAndRestore()
    {
        var (context, entryType) = CompilePersistedDll("""
            func restoreValue() -> int {
                v:int <- 10
                del v
                v <- 20
                return v
            }
            """);
        try
        {
            var method = entryType.GetMethod("restoreValue")!;
            Assert.Equal(20, method.Invoke(null, []));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void PersistedDll_GlobalDeleteStateSharedAcrossFunctions()
    {
        var (context, entryType) = CompilePersistedDll("""
            x <- 1

            func deleteX() -> void {
                del x
            }

            func restoreX() -> void {
                x <- 7
            }

            func readX() -> int {
                return x
            }
            """);
        try
        {
            entryType.GetMethod("Execute")!.Invoke(null, []);
            var delete = entryType.GetMethod("deleteX")!;
            var restore = entryType.GetMethod("restoreX")!;
            var read = entryType.GetMethod("readX")!;

            delete.Invoke(null, []);
            var ex = Assert.Throws<System.Reflection.TargetInvocationException>(() => read.Invoke(null, []));
            Assert.IsType<VariableDeletedError>(ex.InnerException);

            restore.Invoke(null, []);
            Assert.Equal(7, read.Invoke(null, []));
        }
        finally
        {
            context.Unload();
        }
    }
}
