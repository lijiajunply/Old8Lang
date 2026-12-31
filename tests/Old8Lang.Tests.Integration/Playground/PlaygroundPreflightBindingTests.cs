using System.Reflection;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

/// <summary>
/// 预检对原生调用与未绑定命名调用的绑定判定。
/// 源码用例验证真实编译形态；字节码级 fixture 覆盖源码不可达或需要特定操作数组合的指令。
/// </summary>
public class PlaygroundPreflightBindingTests
{
    private const string Async = "浏览器中暂不支持 async/await 与 Task";
    private const string Thread = "浏览器中不支持线程";
    private static readonly string[] spawnNativeCall = [ "Spawn" ];

    [Theory]
    [InlineData("Spawn", "Spawn(() -> 1)")]
    [InlineData("spawn", "spawn(() -> 1)")]
    public void CallNative_SpawnWithSameNameModuleAlias_IsRejected(string alias, string call)
    {
        AssertRejectedUnsupported($$"""
            import "Math" as {{alias}}
            func unreachable() {
                t <- {{call}}
            }
            PrintLine("SHOULD_NOT_PRINT")
            """, 3, Thread);
    }

    [Theory]
    [InlineData("Spawn", "Spawn(() -> 1)")]
    [InlineData("spawn", "spawn(() -> 1)")]
    public void CallNative_SpawnWithSameNameCapture_IsRejected(string alias, string call)
    {
        AssertRejectedUnsupported($$"""
            func outer({{alias}}) {
                return () -> {{call}}
            }
            PrintLine("SHOULD_NOT_PRINT")
            """, 2, Thread);
    }

    [Theory]
    [InlineData("Buffer", "Buffer(1)")]
    [InlineData("CaptureAsync", "CaptureAsync(() -> 1)")]
    [InlineData("TaskCompletionSource", "TaskCompletionSource()")]
    public void UnboundCall_SameNameNonCallableModuleAlias_IsRejected(string alias, string call)
    {
        AssertRejectedUnsupported($$"""
            import "Math" as {{alias}}
            func unreachable() {
                s <- {{call}}
            }
            PrintLine("SHOULD_NOT_PRINT")
            """, 3, Async);
    }

    [Fact]
    public void UnboundCallSpread_SameNameNonCallableModuleAlias_IsRejected()
    {
        AssertRejectedUnsupported("""
            import "Math" as Buffer
            func unreachable() {
                s <- Buffer(...[1])
            }
            PrintLine("SHOULD_NOT_PRINT")
            """, 3, Async);
    }

    [Theory]
    [InlineData("Buffer(1)")]
    [InlineData("Buffer(...[1])")]
    public void UnboundCall_SameNameNonCallableCapture_IsRejected(string call)
    {
        AssertRejectedUnsupported($$"""
            func outer(Buffer) {
                return () -> {{call}}
            }
            PrintLine("SHOULD_NOT_PRINT")
            """, 2, Async);
    }

    [Theory]
    [InlineData("return Buffer(1)")]
    [InlineData("return Buffer(...[1])")]
    public void UnboundCall_SameNameDeletedCapture_IsRejected(string call)
    {
        AssertRejectedUnsupported($$"""
            func outer(Buffer) {
                return () -> {
                    del Buffer
                    {{call}}
                }
            }
            PrintLine("SHOULD_NOT_PRINT")
            """, 4, Async);
    }

    [Theory]
    [InlineData("func Spawn(x) {\n    return x + 1\n}\nPrintLine(Spawn(1))\nPrintLine(Spawn(...[2]))", "2\n3\n")]
    [InlineData("func spawn(x) {\n    return x + 1\n}\nPrintLine(spawn(1))\nPrintLine(spawn(...[2]))", "2\n3\n")]
    public void GenuineBoundUserFunction_NamedLikeThreadGlobal_IsAllowed(string source, string expected)
    {
        AssertRuns(source, expected);
    }

    [Theory]
    [InlineData("func apply(Buffer) {\n    return Buffer(...[1])\n}\nfunc makeSpawn(Spawn) {\n    return Spawn(1)\n}\nPrintLine(apply((x) -> x + 1))\nPrintLine(makeSpawn((x) -> x + 2))", "2\n3\n")]
    [InlineData("Spawn <- (x) -> x + 1\nPrintLine(Spawn(...[1]))", "2\n")]
    public void SafeDynamicCalls_NamedLikeRestrictedGlobals_RunNormally(string source, string expected)
    {
        AssertRuns(source, expected);
    }

    [Fact]
    public void Bytecode_UnboundCallWithDependencyAliasOrUnexecutedImport_FailsClosed()
    {
        var alias = Entry(At(new Instruction(OpCode.Call, new object?[] { 1, "Buffer" }), 11));
        alias.Dependencies.Add(new ModuleDependency("Math") { ModuleAlias = "Buffer" });
        AssertRejectedBytecode(alias, 11, Async);

        var symbol = Entry(At(new Instruction(OpCode.Call, new object?[] { 1, "Buffer" }), 12));
        symbol.Dependencies.Add(new ModuleDependency("Math")
        {
            ImportedSymbols = [new ImportedSymbol("notAFunction", "Buffer")],
        });
        AssertRejectedBytecode(symbol, 12, Async);
    }

    [Fact]
    public void Bytecode_UnboundCallOrSpreadAfterStoreGlobal_FailsClosed()
    {
        var call = Entry(
            new Instruction(OpCode.LoadNull),
            new Instruction(OpCode.StoreGlobal, "Buffer"),
            At(new Instruction(OpCode.Call, new object?[] { 1, "Buffer" }), 13));
        AssertRejectedBytecode(call, 13, Async);

        var spread = Entry(
            new Instruction(OpCode.LoadNull),
            new Instruction(OpCode.StoreGlobal, "Buffer"),
            At(new Instruction(OpCode.CallSpread,
                new object?[] { 0, 1, 0, "Buffer", Array.Empty<string>(), -1, "0" }), 14));
        AssertRejectedBytecode(spread, 14, Async);
    }

    [Fact]
    public void Bytecode_UnboundCallOrSpreadFromCapture_FailsClosed()
    {
        foreach (var spread in new[] { false, true })
        {
            var target = Function("<lambda>", 20,
                spread
                    ? At(new Instruction(OpCode.CallSpread,
                        new object?[] { 0, 1, 0, "Buffer", Array.Empty<string>(), -1, "0" }), 7)
                    : At(new Instruction(OpCode.Call, new object?[] { 1, "Buffer" }), 7),
                new Instruction(OpCode.ReturnVoid));
            target.CapturedVariables.Add("Buffer");
            var entry = Function("<main>", 1,
                At(new Instruction(OpCode.MakeClosure, new object?[] { 0, 1, 0, 0, "Buffer" }), 6),
                new Instruction(OpCode.ReturnVoid));
            var file = new BytecodeFile { EntryPointIndex = 1 };
            file.Functions.Add(target);
            file.Functions.Add(entry);

            AssertRejectedBytecode(file, 7, Async);
        }
    }

    [Fact]
    public void Bytecode_DeletedCaptureCallOrSpread_FailsClosed()
    {
        foreach (var spread in new[] { false, true })
        {
            var target = Function("<lambda>", 20,
                At(new Instruction(OpCode.DeleteGlobal, "Buffer"), 6),
                spread
                    ? At(new Instruction(OpCode.CallSpread,
                        new object?[] { 0, 1, 0, "Buffer", Array.Empty<string>(), -1, "0" }), 7)
                    : At(new Instruction(OpCode.Call, new object?[] { 1, "Buffer" }), 7),
                new Instruction(OpCode.ReturnVoid));
            target.CapturedVariables.Add("Buffer");
            var entry = Function("<main>", 1,
                new Instruction(OpCode.MakeClosure, new object?[] { 0, 1, 0, 0, "Buffer" }),
                new Instruction(OpCode.ReturnVoid));
            var file = new BytecodeFile { EntryPointIndex = 1 };
            file.Functions.Add(target);
            file.Functions.Add(entry);

            AssertRejectedBytecode(file, 7, Async);
        }
    }

    [Fact]
    public void Bytecode_CallNative_IgnoresDeclarationsStoreGlobalAndCapture()
    {
        // 同名用户函数声明也不能让原生调用获得绑定豁免。
        var declared = new BytecodeFile { EntryPointIndex = 1 };
        declared.Functions.Add(Function("Spawn", 1, new Instruction(OpCode.LoadNull), new Instruction(OpCode.Return)));
        declared.Functions.Add(Function("<main>", 1,
            At(new Instruction(OpCode.CallNative, new object?[] { 1, "Spawn" }), 21)));
        AssertRejectedBytecode(declared, 21, Thread);

        // earlier StoreGlobal 支配调用点也不能豁免原生调用。
        var stored = Entry(
            new Instruction(OpCode.LoadNull),
            new Instruction(OpCode.StoreGlobal, "spawn"),
            At(new Instruction(OpCode.CallNative, new object?[] { 1, "spawn" }), 22));
        AssertRejectedBytecode(stored, 22, Thread);

        // 同名捕获同样不能豁免原生调用。
        var target = Function("<lambda>", 20,
            At(new Instruction(OpCode.CallNative, new object?[] { 1, "Spawn" }), 23));
        target.CapturedVariables.Add("Spawn");
        var captured = new BytecodeFile { EntryPointIndex = 1 };
        captured.Functions.Add(target);
        captured.Functions.Add(Function("<main>", 1,
            new Instruction(OpCode.MakeClosure, new object?[] { 0, 1, 0, 0, "Spawn", "Spawn" })));
        AssertRejectedBytecode(captured, 23, Thread);

        // 模块别名/导入名也不能豁免原生调用。
        var imported = Entry(At(new Instruction(OpCode.CallNative, new object?[] { 1, "Spawn" }), 24));
        imported.Dependencies.Add(new ModuleDependency("Math") { ModuleAlias = "Spawn" });
        AssertRejectedBytecode(imported, 24, Thread);
    }

    [Theory]
    [InlineData("bUfFeR", Async)]
    [InlineData("sPaWn", Thread)]
    [InlineData("sleep", Thread)]
    [InlineData("Thread.Sleep", Thread)]
    [InlineData("taskcompletionsource", Async)]
    public void Bytecode_CallNative_RestrictedNamesAreCaseInsensitive(string name, string message)
    {
        var file = Entry(At(new Instruction(OpCode.CallNative, new object?[] { 1, name }), 34));

        AssertRejectedBytecode(file, 34, message);
    }

    [Fact]
    public void Bytecode_CallNative_TaskConstructorAndNamedShape_AreChecked()
    {
        var task = new BytecodeFile { EntryPointIndex = 1 };
        task.Functions.Add(Function("TaskCompletionSource", 1, new Instruction(OpCode.ReturnVoid)));
        task.Functions.Add(Function("<main>", 1,
            At(new Instruction(OpCode.CallNative, new object?[] { 0, "TaskCompletionSource" }), 31)));
        AssertRejectedBytecode(task, 31, Async);

        var named = new BytecodeFile { EntryPointIndex = 1 };
        named.Functions.Add(Function("TaskCompletionSource", 1, new Instruction(OpCode.ReturnVoid)));
        named.Functions.Add(Function("<main>", 1,
            At(new Instruction(OpCode.CallNative,
                new object?[] { 0, 0, "TaskCompletionSource", Array.Empty<string>() }), 32)));
        AssertRejectedBytecode(named, 32, Async);
    }

    [Fact]
    public void Bytecode_CallNative_NonRestrictedTarget_WithRestrictedNamedArgument_IsAllowed()
    {
        var file = Entry(At(new Instruction(OpCode.CallNative,
            new object?[] { 0, 1, "PrintLine", spawnNativeCall }), 41));

        Assert.Empty(Scan(file));
    }

    [Fact]
    public void Bytecode_BoundCallOrSpread_RequiresInRangeMatchingFunctionMetadata()
    {
        var validCall = new BytecodeFile { EntryPointIndex = 1 };
        validCall.Functions.Add(Function("Spawn", 1, new Instruction(OpCode.ReturnVoid)));
        validCall.Functions.Add(Function("<main>", 1,
            At(new Instruction(OpCode.Call, new object?[] { 0, "Spawn", 0 }), 51)));
        Assert.Empty(Scan(validCall));

        var validSpread = new BytecodeFile { EntryPointIndex = 1 };
        validSpread.Functions.Add(Function("Buffer", 1, new Instruction(OpCode.ReturnVoid)));
        validSpread.Functions.Add(Function("<main>", 1,
            At(new Instruction(OpCode.CallSpread,
                new object?[] { 0, 1, 0, "Buffer", Array.Empty<string>(), 0, "0" }), 52)));
        Assert.Empty(Scan(validSpread));

        var outOfRange = new BytecodeFile { EntryPointIndex = 1 };
        outOfRange.Functions.Add(Function("Spawn", 1, new Instruction(OpCode.ReturnVoid)));
        outOfRange.Functions.Add(Function("<main>", 1,
            At(new Instruction(OpCode.Call, new object?[] { 0, "Spawn", 99 }), 53)));
        AssertRejectedBytecode(outOfRange, 53, Thread);

        var mismatched = new BytecodeFile { EntryPointIndex = 1 };
        mismatched.Functions.Add(Function("Other", 1, new Instruction(OpCode.ReturnVoid)));
        mismatched.Functions.Add(Function("<main>", 1,
            At(new Instruction(OpCode.Call, new object?[] { 0, "Spawn", 0 }), 54)));
        AssertRejectedBytecode(mismatched, 54, Thread);

        var mismatchedSpread = new BytecodeFile { EntryPointIndex = 1 };
        mismatchedSpread.Functions.Add(Function("Other", 1, new Instruction(OpCode.ReturnVoid)));
        mismatchedSpread.Functions.Add(Function("<main>", 1,
            At(new Instruction(OpCode.CallSpread,
                new object?[] { 0, 1, 0, "Buffer", Array.Empty<string>(), 0, "0" }), 55)));
        AssertRejectedBytecode(mismatchedSpread, 55, Async);
    }

    [Fact]
    public void Bytecode_DecoratedIndex_DoesNotExemptRestrictedCallOrSpread()
    {
        var call = Entry(At(new Instruction(OpCode.Call, new object?[] { 0, "Buffer", 1 }), 56));
        var decoratedCallTarget = Function("Buffer", 1, new Instruction(OpCode.ReturnVoid));
        decoratedCallTarget.IsDecorated = true;
        call.Functions.Add(decoratedCallTarget);
        AssertRejectedBytecode(call, 56, Async);

        var spread = Entry(At(new Instruction(OpCode.CallSpread,
            new object?[] { 0, 0, 0, "Buffer", Array.Empty<string>(), 1, "0" }), 57));
        var decoratedSpreadTarget = Function("Buffer", 1, new Instruction(OpCode.ReturnVoid));
        decoratedSpreadTarget.IsDecorated = true;
        spread.Functions.Add(decoratedSpreadTarget);
        AssertRejectedBytecode(spread, 57, Async);
    }

    [Fact]
    public void Bytecode_ClosureIndex_DoesNotExemptRestrictedCallOrSpread()
    {
        var call = Entry(At(new Instruction(OpCode.Call, new object?[] { 0, "Buffer", 1 }), 58));
        var closureCallTarget = Function("Buffer", 1, new Instruction(OpCode.ReturnVoid));
        closureCallTarget.NeedsClosureEnvironment = true;
        call.Functions.Add(closureCallTarget);
        AssertRejectedBytecode(call, 58, Async);

        var spread = Entry(At(new Instruction(OpCode.CallSpread,
            new object?[] { 0, 0, 0, "Buffer", Array.Empty<string>(), 1, "0" }), 59));
        var closureSpreadTarget = Function("Buffer", 1, new Instruction(OpCode.ReturnVoid));
        closureSpreadTarget.NeedsClosureEnvironment = true;
        spread.Functions.Add(closureSpreadTarget);
        AssertRejectedBytecode(spread, 59, Async);
    }

    private static void AssertRejectedUnsupported(string source, int line, string message)
    {
        var (result, output) = PlaygroundHarness.Run(source);

        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(string.Empty, output);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(PlaygroundErrorCodes.Unsupported, diagnostic.Code);
        Assert.Equal(line, diagnostic.Line);
        Assert.Equal(message, diagnostic.Message);
    }

    private static void AssertRuns(string source, string expected)
    {
        var (result, output) = PlaygroundHarness.Run(source);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal(expected, output);
    }

    private static void AssertRejectedBytecode(BytecodeFile bytecode, int line, string message)
    {
        var diagnostic = Assert.Single(Scan(bytecode));
        Assert.Equal(PlaygroundErrorCodes.Unsupported, diagnostic.Code);
        Assert.Equal(line, diagnostic.Line);
        Assert.Equal(message, diagnostic.Message);
    }

    private static IReadOnlyList<PlaygroundDiagnostic> Scan(BytecodeFile bytecode)
    {
        var type = typeof(PlaygroundRunner).Assembly.GetType(
            "Old8Lang.Playground.Core.BytecodePreflight", throwOnError: true)!;
        var method = type.GetMethod("Scan", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
        return (IReadOnlyList<PlaygroundDiagnostic>)method.Invoke(null, [bytecode])!;
    }

    private static Instruction At(Instruction instruction, int line) =>
        instruction.WithDebugInfo(null, line, 2);

    private static BytecodeFile Entry(params Instruction[] instructions) => new()
    {
        EntryPointIndex = 0,
        Functions = [Function("<main>", 1, instructions)],
    };

    private static FunctionMetadata Function(string name, int declarationLine, params Instruction[] instructions)
    {
        var function = new FunctionMetadata
        {
            Name = name,
            DeclarationPosition = new SourcePosition(declarationLine, 0),
        };
        function.Instructions.AddRange(instructions);
        return function;
    }
}
