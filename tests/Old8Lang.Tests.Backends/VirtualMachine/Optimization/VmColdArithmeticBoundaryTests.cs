using System.Reflection;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.VM;
using Old8Lang.Error;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>编译算术入口、守卫回退和原指令定位。每例同时检查原始与持久化字节码。</summary>
public class VmColdArithmeticBoundaryTests
{
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    [Fact]
    public void CandidateOnly_NoInliningIsLimitedToCompiledArithmeticWrappers()
    {
        string[] operations = ["Add", "Sub", "Mul"];
        foreach (var name in operations)
        {
            var wrapper = typeof(VM).GetMethod("Compiled" + name, PrivateInstance,
                [typeof(Instruction), typeof(VmValue), typeof(VmValue)]);
            Assert.NotNull(wrapper);
            Assert.Equal(typeof(VmValue), wrapper.ReturnType);
            Assert.Equal(MethodImplAttributes.NoInlining,
                wrapper.MethodImplementationFlags & MethodImplAttributes.NoInlining);
            Assert.DoesNotContain(typeof(VM).GetMethods(PrivateInstance), method =>
                method.Name == name && method.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining));
        }
    }

    [Fact]
    public void Fold8_RepeatedCallsPreserveLastAdditionPositionAndRecoverAfterOverflow()
    {
        const string code = """
            func fold8(a:int, b:int, c:int, d:int, e:int, f:int, g:int, h:int):int {
                return a + b + c + d + e + f + g + h
            }
            """;
        CheckPolicies(code, "fold8", (vm, file) =>
        {
            var instructions = file.Function("fold8").Instructions;
            Assert.Contains(instructions, i => i.OpCode == OpCode.AddLocals);
            Assert.Equal(6, instructions.Count(i => i.OpCode == OpCode.Add));
            for (var i = 0; i < 8; i++)
                Assert.Equal(i + 28, vm.Call(file, "fold8", i, 1, 2, 3, 4, 5, 6, 7));

            AssertOverflow(() => vm.Call(file, "fold8", int.MaxValue, 0, 0, 0, 0, 0, 0, 1), 2, 39);
            Assert.Equal(int.MinValue, vm.Call(file, "fold8", int.MinValue, 0, 0, 0, 0, 0, 0, 0));
        }, eagerEntries: 10);
    }

    [Theory]
    [InlineData("+", OpCode.AddLocals, 9, int.MaxValue, 1, int.MinValue, -1)]
    [InlineData("-", OpCode.SubLocals, 3, int.MaxValue, -1, int.MinValue, 1)]
    [InlineData("*", OpCode.MulLocals, 18, int.MinValue, -1, int.MinValue, 2)]
    public void LocalAndFusedWriteBack_KeepSignedBoundsAndPositions(
        string op, OpCode opcode, int expected, int high, int highFactor, int low, int lowFactor)
    {
        var code = $$"""
            func calculate(a:int, b:int):int {
                x:int <- a
                x <- x {{op}} b
                return x
            }
            """;
        CheckPolicies(code, "calculate", (vm, file) =>
        {
            AssertGuardedStore(file, opcode, OpCode.StoreLocal);
            Assert.Equal(expected, vm.Call(file, "calculate", 6, 3));
            AssertOverflow(() => vm.Call(file, "calculate", high, highFactor), 3, 9);
            AssertOverflow(() => vm.Call(file, "calculate", low, lowFactor), 3, 9);
        }, eagerEntries: 3);
    }

    [Theory]
    [InlineData("+", OpCode.Add, int.MaxValue, 1, 9)]
    [InlineData("-", OpCode.Sub, int.MinValue, 1, 3)]
    [InlineData("*", OpCode.Mul, int.MaxValue, 2, 18)]
    public void StackArithmetic_OverflowUsesTheOuterInstruction(
        string op, OpCode opcode, int a, int b, int expected)
    {
        var code = $$"""
            func calculate(a:int, b:int):int {
                return (a + 0) {{op}} b
            }
            """;
        CheckPolicies(code, "calculate", (vm, file) =>
        {
            Assert.Contains(file.Function("calculate").Instructions, i => i.OpCode == opcode);
            Assert.Equal(expected, vm.Call(file, "calculate", 6, 3));
            AssertOverflow(() => vm.Call(file, "calculate", a, b), 2, 21);
        }, eagerEntries: 2);
    }

    [Theory]
    [InlineData("+", OpCode.AddLocalConst, int.MaxValue, 7)]
    [InlineData("-", OpCode.SubLocalConst, int.MinValue, 5)]
    public void LocalConstant_GuardedWriteBackUsesOriginalLoad(string op, OpCode opcode, int edge, int expected)
    {
        var code = $$"""
            func calculate(a:int):int {
                x:int <- a
                x <- x {{op}} 1
                return x
            }
            """;
        CheckPolicies(code, "calculate", (vm, file) =>
        {
            AssertGuardedStore(file, opcode, OpCode.StoreLocal);
            AssertOverflow(() => vm.Call(file, "calculate", edge), 3, 9);
            Assert.Equal(expected, vm.Call(file, "calculate", 6));
        }, eagerEntries: 2);
    }

    [Theory]
    [InlineData("+", OpCode.Add, int.MaxValue - 1, int.MaxValue)]
    [InlineData("-", OpCode.Sub, int.MinValue + 1, int.MinValue)]
    public void GlobalWriteBack_CaughtOverflowDoesNotCommitEitherAssignment(
        string op, OpCode opcode, int start, int edge)
    {
        // 有异常表的调用方留在字节码中，只有被调函数符合编译条件。
        var code = $$"""
            total:int <- {{start}}
            func calculate():int {
                total <- total {{op}} 1
                return total
            }
            func attempt() {
                saved:int <- 7
                try {
                    saved <- calculate()
                } catch e:OverflowError {
                    return e.ErrorCode + "|" + e.Line.ToStr() + "|" + saved.ToStr()
                }
                return "missed"
            }
            """;
        CheckPolicies(code, "calculate", (vm, file) =>
        {
            AssertGuardedStore(file, opcode, OpCode.StoreGlobal);
            Assert.Equal(edge, vm.Call(file, "calculate"));
            Assert.Equal("OVERFLOW_ERROR|3|7", vm.Call(file, "attempt"));
            Assert.Equal(edge, vm.GetGlobalVariable("total"));
        }, eagerEntries: 2);
    }

    [Fact]
    public void MonomorphicMethod_InlineOverflowPointsInsideCallee()
    {
        const string code = """
            class Counter {
                public func score(x:int):int {
                    return x + 1
                }
            }
            func drive(n:int):int {
                k <- Counter()
                return k.score(n)
            }
            """;
        CheckPolicies(code, "drive", (vm, file) =>
        {
            Assert.Contains(file.Function("drive").Instructions, i => i.OpCode == OpCode.CallMethod);
            Assert.Equal(42, vm.Call(file, "drive", 41));
            AssertOverflow(() => vm.Call(file, "drive", int.MaxValue), 3, 15);
            // 普通方法分派会为 score 建立缓存项；内联只进入 drive 的委托。
            var score = file.Classes.Single(c => c.Name == "Counter").Methods.Single(m => m.Name == "score");
            Assert.Null(ReadCache(score.Function));
        }, eagerEntries: 2);
    }

    [Theory]
    [InlineData("+", OpCode.AddLocals, 9, 3_000_000_003L, 3.5)]
    [InlineData("-", OpCode.SubLocals, 3, 2_999_999_997L, -1.5)]
    [InlineData("*", OpCode.MulLocals, 18, 9_000_000_000L, 2.5)]
    public void GenericLocals_PreserveOperandOrderAndNumericKinds(
        string op, OpCode opcode, int integer, long wide, double mixed)
    {
        // 通过宿主传入 Int64，越界整数字面量在源语言中会解析为 double。
        var code = $$"""
            func calculate(a, b) {
                return a {{op}} b
            }
            """;
        CheckPolicies(code, "calculate", (vm, file) =>
        {
            Assert.Contains(file.Function("calculate").Instructions, i => i.OpCode == opcode);
            Assert.Equal(integer, Assert.IsType<int>(vm.Call(file, "calculate", 6, 3)));
            Assert.Equal(wide, Assert.IsType<long>(vm.Call(file, "calculate", 3_000_000_000L, 3)));
            Assert.Equal(wide, Assert.IsType<long>(vm.Call(file, "calculate", 3_000_000_000L, 3L)));
            Assert.Equal(mixed, Assert.IsType<double>(vm.Call(file, "calculate", 1, 2.5)));
            Assert.Equal(mixed, Assert.IsType<double>(vm.Call(file, "calculate", 1L, 2.5)));
        }, eagerEntries: 5);
    }

    [Fact]
    public void GenericAdd_PreservesNullDisplayAndIntLongPromotion()
    {
        CheckPolicies("func calculate(a, b) { return a + b }", "calculate", (vm, file) =>
        {
            Assert.Equal("value=null", vm.Call(file, "calculate", "value=", null));
            Assert.Equal(2_147_483_648L, Assert.IsType<long>(vm.Call(file, "calculate", int.MaxValue, 1L)));
        }, eagerEntries: 2);
    }

    [Theory]
    [InlineData("+", "_add", 43, int.MaxValue)]
    [InlineData("-", "_sub", 37, int.MinValue)]
    [InlineData("*", "_mul", 120, int.MaxValue)]
    public void GenericLocals_PropagateOverloadedResultAndCalleeOverflow(
        string op, string method, int expected, int edge)
    {
        var code = $$"""
            class Box {
                public func {{method}}(n:int):int {
                    return 40 {{op}} n
                }
            }
            box <- Box()
            func calculate(a, b) { return a {{op}} b }
            """;
        CheckPolicies(code, "calculate", (vm, file) =>
        {
            var box = vm.GetGlobalVariable("box");
            Assert.Equal(expected, vm.Call(file, "calculate", box, 3));
            AssertOverflow(() => vm.Call(file, "calculate", box, edge), 3, 20);
        }, eagerEntries: 4);
    }

    // Raw SourcePosition.Line is 1-based; SourcePosition.Column is 0-based (offset 0 per SourcePosition.cs).
    private static void AssertOverflow(Func<object?> call, int line, int column)
    {
        Old8Exception error = Assert.Throws<OverflowError>(call);
        Assert.Equal("OVERFLOW_ERROR", error.ErrorCode);
        Assert.Equal((line, column), (error.Position.Line, error.Position.Column));
    }

    private static void AssertGuardedStore(BytecodeFile file, OpCode arithmetic, OpCode store)
    {
        var instructions = file.Function("calculate").Instructions;
        var index = instructions.FindIndex(i => i.OpCode == arithmetic);
        Assert.InRange(index, 0, instructions.Count - 5);
        Assert.Equal([OpCode.LoadAnnotationCleared, OpCode.JumpIfTrue, OpCode.AssertType, store],
            instructions.Skip(index + 1).Take(4).Select(i => i.OpCode));
        Assert.Equal(instructions[index + 1].Operand, instructions[index + 4].Operand);
    }

    // 只读已有缓存。GetCompiledFunctionCached 在未命中时会尝试编译，不能用来证明执行路径。
    private static object? ReadCache(FunctionMetadata function) =>
        typeof(FunctionMetadata).GetField("VmCompiledCache", PrivateInstance)!.GetValue(function);

    private static void CheckPolicies(string code, string target, Action<VM, BytecodeFile> check, long eagerEntries)
    {
        var original = VmTieringHarness.Compile(code);
        BytecodeFile[] files = [original, VmTieringHarness.RoundTrip(original)];
        VmJitPolicy[] policies = [VmJitPolicy.Off, VmJitPolicy.Eager];
        foreach (var file in files)
        foreach (var policy in policies)
        {
            var vm = VmTieringHarness.Start(file, policy);
            var before = vm.GetJitSnapshot().DelegateExecutions;
            check(vm, file);
            var entries = vm.GetJitSnapshot().DelegateExecutions - before;
            var function = file.Function(target);
            if (policy.Mode == VmJitMode.Off)
            {
                Assert.Equal(0, entries);
                Assert.Null(ReadCache(function));
                continue;
            }

            Assert.Equal(eagerEntries, entries);
            var entry = Assert.IsType<VM.CompiledFunctionCacheEntry>(ReadCache(function));
            Assert.Same(function, entry.Compiled?.Function);
        }
    }
}
