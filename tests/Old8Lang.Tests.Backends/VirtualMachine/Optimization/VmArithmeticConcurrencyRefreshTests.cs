using System.Reflection;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.VM;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>
/// Protocol regression authored against frozen A1 bd5e0d604e8680b2138a19472e8e56b79269200b.
/// No race is required: a completed worker makes sharing sticky, and one subsequent
/// cached write must advance the real target slot's seqlock version by exactly two.
/// Author stage deliberately does not execute these tests or change production code.
/// </summary>
[Trait("Category", "Performance")]
public class VmArithmeticConcurrencyRefreshTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly TimeSpan CompletionTimeout = TimeSpan.FromSeconds(10);

    public static TheoryData<string, string, OpCode, int, int> LocalOperations => new()
    {
        { "+", "_add", OpCode.AddLocals, 9, 43 },
        { "-", "_sub", OpCode.SubLocals, 3, 37 },
        { "*", "_mul", OpCode.MulLocals, 18, 120 },
        { "+", "_add", OpCode.AddLocalConst, 7, 41 },
        { "-", "_sub", OpCode.SubLocalConst, 5, 39 }
    };

    [Theory]
    [MemberData(nameof(LocalOperations))]
    public async Task GenericLocalOverload_RefreshesBeforeCachedGlobalWrite(
        string op, string method, OpCode opcode, int numeric, int overloaded) =>
        await CheckAsync(op, method, opcode, numeric, overloaded, "generic", VmJitPolicy.Eager, true);

    [Theory]
    [MemberData(nameof(LocalOperations))]
    public async Task FusedLocalGuardedWriteBackOverload_RefreshesBeforeCachedGlobalWrite(
        string op, string method, OpCode opcode, int numeric, int overloaded) =>
        await CheckAsync(op, method, opcode, numeric, overloaded, "fused", VmJitPolicy.Eager, true);

    [Theory]
    [InlineData("+", "_add", OpCode.Add, 9, 43)]
    [InlineData("-", "_sub", OpCode.Sub, 3, 37)]
    [InlineData("*", "_mul", OpCode.Mul, 18, 120)]
    public async Task StackInlineSlowOverload_AlreadyRefreshesBeforeCachedGlobalWrite(
        string op, string method, OpCode opcode, int numeric, int overloaded) =>
        await CheckAsync(op, method, opcode, numeric, overloaded, "stack", VmJitPolicy.Eager, true);

    [Theory]
    [MemberData(nameof(LocalOperations))]
    public async Task NumericFastControl_DoesNotEnableSharingOrAdvanceVersion(
        string op, string method, OpCode opcode, int numeric, int overloaded)
    {
        await CheckAsync(op, method, opcode, numeric, overloaded, "generic", VmJitPolicy.Eager, false);
        await CheckAsync(op, method, opcode, numeric, overloaded, "fused", VmJitPolicy.Eager, false);
    }

    [Theory]
    [MemberData(nameof(LocalOperations))]
    public async Task OffReference_UsesConcurrentSlotProtocolAfterOverload(
        string op, string method, OpCode opcode, int numeric, int overloaded)
    {
        await CheckAsync(op, method, opcode, numeric, overloaded, "generic", VmJitPolicy.Off, true);
        await CheckAsync(op, method, opcode, numeric, overloaded, "fused", VmJitPolicy.Off, true);
    }

    private static async Task CheckAsync(string op, string method, OpCode opcode,
        int numeric, int overloaded, string path, VmJitPolicy policy, bool startWorker)
    {
        bool constant = opcode is OpCode.AddLocalConst or OpCode.SubLocalConst;
        string right = constant ? "1" : "b";
        string arithmetic = path switch
        {
            "fused" => $"x:object <- a\nx <- x {op} {right}\nresult <- x",
            "stack" => $"result <- a {op} (b + 0)",
            _ => $"result <- a {op} {right}"
        };
        var file = VmTieringHarness.Compile($$"""
            target <- 100
            sentinel <- 0
            pending <- null
            workerResult <- 0
            func worker():int {
                sentinel <- 7
                return 7
            }
            class Box {
                public func {{method}}(n:int):int {
                    pending <- Task.Run(worker)
                    try {
                        return 40 {{op}} n
                    } finally {
                        workerResult <- pending.WithTimeout(10000).Result
                    }
                }
            }
            box <- Box()
            func calculate(a, b) {
                saved <- target
                {{arithmetic}}
                observed <- target
                target <- observed + result
                return "" + saved + "|" + observed + "|" + result
            }
            """);
        var function = file.Function("calculate");
        int arithmeticIndex = AssertArithmeticPath(function, opcode, path);
        var callback = file.Classes.Single(c => c.Name == "Box").Methods.Single(m => m.Name == method).Function;
        // This real exception region keeps the callback in bytecode, so the measured
        // delegate-entry delta can identify the parent, without compiling to inspect it.
        Assert.NotEmpty(callback.ExceptionTable);
        var vm = VmTieringHarness.Start(file, policy);
        object state = ReadField(vm, "_globalsState");
        Assert.False(Assert.IsType<bool>(ReadField(state, "IsConcurrent")));

        try
        {
            // Warm the SAME delegate with numbers before sharing exists. In particular,
            // StoreGlobal must already have the target slot; a cache miss would use the
            // correct helper and conceal the missing refresh in the compiled fast path.
            long warmEntries = vm.GetJitSnapshot().DelegateExecutions;
            Assert.Equal($"100|100|{numeric}", vm.Call(file, "calculate", 6, 3));
            Assert.Equal(100 + numeric, vm.GetGlobalVariable("target"));
            Assert.False(Assert.IsType<bool>(ReadField(state, "IsConcurrent")));
            AssertParentEntry(function, vm, policy, warmEntries);
            object? parentCache = ReadCache(function);

            var accesses = function.Instructions.Where(i =>
                (i.OpCode is OpCode.LoadGlobal or OpCode.StoreGlobal) && Equals(i.Operand, "target")).ToArray();
            Assert.Equal([OpCode.LoadGlobal, OpCode.LoadGlobal, OpCode.StoreGlobal],
                accesses.Select(i => i.OpCode));
            object slot = ReadField(accesses[0], "CachedGlobalSlot");
            foreach (var access in accesses)
                Assert.Same(slot, ReadField(access, "CachedGlobalSlot"));
            Assert.Same(state, ReadField(slot, "_state"));
            int version = Assert.IsType<int>(ReadField(slot, "_version"));
            Assert.Equal(0, version);
            Assert.Null(vm.GetGlobalVariable("pending"));

            long entries = vm.GetJitSnapshot().DelegateExecutions;
            int result = startWorker ? overloaded : numeric;
            object? operand = startWorker ? vm.GetGlobalVariable("box") : 6;
            Assert.Equal($"{100 + numeric}|{100 + numeric}|{result}", vm.Call(file, "calculate", operand, 3));
            Assert.Equal(100 + numeric + result, vm.GetGlobalVariable("target"));
            AssertParentEntry(function, vm, policy, entries);
            Assert.Same(parentCache, ReadCache(function));
            Assert.Equal(startWorker, Assert.IsType<bool>(ReadField(state, "IsConcurrent")));

            if (startWorker)
            {
                var task = Assert.IsType<TaskLangValue>(vm.GetGlobalVariable("pending"));
                var value = await task.Task.WaitAsync(CompletionTimeout);
                Assert.Equal(7, Assert.IsType<IntLangValue>(value).Value);
                Assert.Equal(System.Threading.Tasks.TaskStatus.RanToCompletion, task.Task.Status);
                Assert.Equal(7, Assert.IsType<IntLangValue>(vm.GetGlobalVariable("workerResult")).Value);
                Assert.Equal(7, vm.GetGlobalVariable("sentinel"));
                if (ReadCache(callback) is VM.CompiledFunctionCacheEntry callbackCache)
                    Assert.Null(callbackCache.Compiled);
            }
            else
            {
                Assert.Null(vm.GetGlobalVariable("pending"));
                Assert.Equal(0, vm.GetGlobalVariable("workerResult"));
                Assert.Equal(0, vm.GetGlobalVariable("sentinel"));
            }

            // No callbacks, calls, or workers access target after the overload. Only
            // calculate writes it once; the worker writes the separate sentinel.
            // Frozen A1 should fail HERE for generic/fused Eager overload cases:
            // actual version remains version, expected version + 2. Values still match.
            Assert.Equal(version + (startWorker ? 2 : 0), Assert.IsType<int>(ReadField(slot, "_version")));
            Assert.Same(slot, ReadField(accesses[2], "CachedGlobalSlot"));
            Assert.InRange(arithmeticIndex, 1, function.Instructions.Count - 1);
        }
        finally
        {
            // Observe the actual worker even if a protocol/value assertion fails.
            // No fake state or test hook: Task.Run owns its execution resources.
            // The worker is finite and never waits on the parent or touches target.
            if (vm.GetGlobalVariable("pending") is TaskLangValue pending)
                await pending.Task.WaitAsync(CompletionTimeout);
        }
    }

    private static int AssertArithmeticPath(FunctionMetadata function, OpCode opcode, string path)
    {
        var instructions = function.Instructions;
        int index = instructions.FindIndex(i => i.OpCode == opcode);
        Assert.InRange(index, 1, instructions.Count - 5);
        Assert.Contains(instructions.Take(index), i => i.OpCode == OpCode.LoadGlobal && Equals(i.Operand, "target"));
        Assert.Contains(instructions.Skip(index + 1), i => i.OpCode == OpCode.LoadGlobal && Equals(i.Operand, "target"));
        Assert.DoesNotContain(instructions, i => i.OpCode.ToString().StartsWith("Call", StringComparison.Ordinal));

        if (path != "fused")
        {
            Assert.Equal(OpCode.StoreLocal, instructions[index + 1].OpCode);
            return index;
        }

        Assert.Equal([OpCode.LoadAnnotationCleared, OpCode.JumpIfTrue, OpCode.AssertType, OpCode.StoreLocal],
            instructions.Skip(index + 1).Take(4).Select(i => i.OpCode));
        int destination = Assert.IsType<int>(instructions[index].Operand) >> 16 & 0xFFFF;
        Assert.Equal(destination, instructions[index + 1].Operand);
        Assert.Equal(destination, instructions[index + 4].Operand);
        Assert.Equal(index + 4, instructions[index + 2].Operand);
        Assert.Equal(["object", "x"], Assert.IsType<object[]>(instructions[index + 3].Operand));
        // Match the JIT fusion admission conditions, including incoming branch counts.
        var jumpTargets = instructions.Where(i => i.OpCode.ToString().StartsWith("Jump", StringComparison.Ordinal) ||
            i.OpCode.ToString().StartsWith("Branch", StringComparison.Ordinal) || i.OpCode == OpCode.Defer)
            .Select(i => i.Operand).ToArray();
        Assert.DoesNotContain(index + 1, jumpTargets);
        Assert.DoesNotContain(index + 2, jumpTargets);
        Assert.DoesNotContain(index + 3, jumpTargets);
        Assert.Single(jumpTargets, target => Equals(target, index + 4));
        return index;
    }

    private static void AssertParentEntry(FunctionMetadata function, VM vm, VmJitPolicy policy, long before)
    {
        Assert.Equal(before + (policy.Mode == VmJitMode.Off ? 0 : 1), vm.GetJitSnapshot().DelegateExecutions);
        if (policy.Mode == VmJitMode.Off)
            Assert.Null(ReadCache(function));
        else
        {
            var cache = Assert.IsType<VM.CompiledFunctionCacheEntry>(ReadCache(function));
            Assert.Same(function, cache.Compiled?.Function);
        }
    }

    // All reflection is read-only; never call GetCompiledFunctionCached, which can
    // compile a function merely to inspect it. Never write VM/slot/concurrency state.
    private static object? ReadCache(FunctionMetadata function) =>
        typeof(FunctionMetadata).GetField("VmCompiledCache", PrivateInstance)!.GetValue(function);

    private static object ReadField(object instance, string name) =>
        instance.GetType().GetField(name, PrivateInstance)!.GetValue(instance)
        ?? throw new InvalidOperationException($"Expected initialized {instance.GetType().Name}.{name}");
}
