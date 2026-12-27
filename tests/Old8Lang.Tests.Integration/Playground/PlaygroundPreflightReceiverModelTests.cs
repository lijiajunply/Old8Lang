using System.Reflection;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

/// <summary>
/// 预检的接收者模型必须与 VM 的真实栈增量和执行顺序一致。
/// 源码用例验证普通程序照常运行；字节码夹具直接读取模型推断出的类型，不代表源码可达性。
/// </summary>
public class PlaygroundPreflightReceiverModelTests
{
    private const string Unknown = "Unknown:";
    private const string FlowInstance = "UserInstance:Flow";

    private const string FlowClass = """
        class Flow {
            func Then(x) {
                return x
            }
        }

        """;

    [Theory]
    [InlineData("PrintLine(Flow().Then({\"a\": 1})[\"a\"])", "1\n")]
    [InlineData("PrintLine(Flow().Then({\"a\": 1, \"b\": 2})[\"b\"])", "2\n")]
    [InlineData("PrintLine(Flow().Then({\"a\": {\"b\": 3}})[\"a\"][\"b\"])", "3\n")]
    [InlineData("seed <- {\"a\": 1}\nPrintLine(Flow().Then({...seed, \"b\": 4})[\"b\"])", "4\n")]
    [InlineData("PrintLine(Flow().Then(...[{\"a\": 5}])[\"a\"])", "5\n")]
    [InlineData("d <- {\"a\": 1}\nok <- true\nPrintLine(Flow().Then(ok ? 1 : 2))", "1\n")]
    public void DictionaryLiteral_KeepsReceiver(string usage, string expected) => AssertRuns(FlowClass + usage, expected);

    [Theory]
    [InlineData("PrintLine(Flow().Then([n for n in [1, 2]]).Count())", "2\n")]
    [InlineData("PrintLine(Flow().Then([n for n in [1, 2, 3] if n > 1]).Count())", "2\n")]
    [InlineData("PrintLine(Flow().Then([a + b for a in [1, 2] for b in [3, 4]]).Count())", "4\n")]
    [InlineData("for n in [7] {\n    PrintLine(n)\n}\nok <- true\nPrintLine(Flow().Then(ok ? 1 : 2))", "7\n1\n")]
    public void Iteration_KeepsReceiver(string usage, string expected) => AssertRuns(FlowClass + usage, expected);

    [Theory]
    [InlineData("from n in items select n")]
    [InlineData("from n in items where n > 1 select n")]
    [InlineData("from n in items orderby n descending select n")]
    [InlineData("from n in items group n by n % 2")]
    public void LinqStatement_DoesNotAffectLaterCall(string query) =>
        AssertRuns(FlowClass + $"items <- [1, 2]\nq <- {query}\nok <- true\nPrintLine(Flow().Then(ok ? 1 : 2))", "1\n");

    [Theory]
    [InlineData("class Vec {\n    public x\n    func init(x) {\n        this.x <- x\n    }\n    func _add(other) {\n        return Vec(this.x + other.x)\n    }\n}\nflow <- Flow()\nv <- Vec(1) + Vec(2)\nPrintLine(flow.Then(v.x))", "3\n")]
    [InlineData("func numbers() {\n    yield 1\n    yield 2\n}\nflow <- Flow()\ntotal <- 0\nfor n in numbers() {\n    total <- total + n\n}\nPrintLine(flow.Then(total))", "3\n")]
    [InlineData("func run() {\n    item <- Flow()\n    defer PrintLine(\"done\")\n    return item.Then(1)\n}\nPrintLine(run())", "done\n1\n")]
    [InlineData("func run() {\n    item <- Flow()\n    while true {\n        try {\n            break\n        } finally {\n            PrintLine(\"cleanup\")\n        }\n    }\n    return item.Then(5)\n}\nPrintLine(run())", "cleanup\n5\n")]
    public void ImplicitUserCode_ThatDoesNotRebindReceiver_IsStillAllowed(string usage, string expected) =>
        AssertRuns(FlowClass + usage, expected);

    [Fact]
    public void NewDict_ConsumesOneTuplePerPair()
    {
        var main = Function(
            new(OpCode.NewObject, "Flow"),
            new(OpCode.LoadNull), new(OpCode.LoadNull), new(OpCode.NewTuple, 2),
            new(OpCode.LoadNull), new(OpCode.LoadNull), new(OpCode.NewTuple, 2),
            new(OpCode.NewDict, 2),
            new(OpCode.Nop));

        Assert.Equal(["BuiltIn:dict", FlowInstance, Unknown], StackAtEnd(main, 3));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData("2")]
    public void NewDict_WithInvalidOperand_IsUnknown(object? operand)
    {
        var main = Function(
            new(OpCode.NewObject, "Flow"), new(OpCode.LoadNull), new(OpCode.NewDict, operand), new(OpCode.Nop));

        Assert.Equal(["BuiltIn:dict", Unknown], StackAtEnd(main, 2));
    }

    [Theory]
    [InlineData(OpCode.IteratorMoveNext, "BuiltIn:bool")]
    [InlineData(OpCode.IteratorCurrent, Unknown)]
    public void IteratorStep_KeepsIteratorAndPushesResult(OpCode step, string result)
    {
        var main = Function(
            new(OpCode.NewObject, "Flow"), new(OpCode.LoadGlobal, "items"), new(OpCode.GetIterator), new(step), new(OpCode.Nop));

        Assert.Equal([result, Unknown, FlowInstance], StackAtEnd(main, 3));
    }

    [Fact]
    public void GetIterator_ReplacesCollection()
    {
        var main = Function(
            new(OpCode.NewObject, "Flow"), new(OpCode.LoadGlobal, "items"), new(OpCode.GetIterator), new(OpCode.Nop));

        Assert.Equal([Unknown, FlowInstance], StackAtEnd(main, 2));
    }

    [Fact]
    public void Merge_WithDifferentDepths_KeepsOnlyCommonTop()
    {
        var main = Function(
            new(OpCode.LoadTrue),
            new(OpCode.JumpIfFalse, 5),
            new(OpCode.NewList, 0),
            new(OpCode.NewObject, "Flow"),
            new(OpCode.Jump, 6),
            new(OpCode.NewObject, "Flow"),
            new(OpCode.Nop));

        Assert.Equal([FlowInstance, Unknown], StackAtEnd(main, 2));
    }

    [Fact]
    public void Merge_WithDifferentTopTypes_IsUnknownButKeepsSharedItemBelow()
    {
        var main = Function(
            new(OpCode.NewObject, "Flow"),
            new(OpCode.LoadTrue),
            new(OpCode.JumpIfFalse, 5),
            new(OpCode.NewList, 0),
            new(OpCode.Jump, 6),
            new(OpCode.NewObject, "Flow"),
            new(OpCode.Nop));

        Assert.Equal([Unknown, FlowInstance], StackAtEnd(main, 2));
    }

    [Fact]
    public void Merge_OnLoopThatGrowsStack_Converges()
    {
        var main = Function(
            new(OpCode.NewObject, "Flow"),
            new(OpCode.LoadTrue),
            new(OpCode.JumpIfFalse, 5),
            new(OpCode.NewObject, "Flow"),
            new(OpCode.Jump, 1),
            new(OpCode.Nop));

        Assert.Equal([FlowInstance, Unknown], StackAtEnd(main, 2));
    }

    [Theory]
    [InlineData("_add", OpCode.Add, null, "op int")]
    [InlineData("_add", OpCode.Add, null, "any int")]
    [InlineData("_sub", OpCode.Sub, null, "op int")]
    [InlineData("_mul", OpCode.Mul, null, "op int")]
    [InlineData("_div", OpCode.Div, null, "op int")]
    [InlineData("_mod", OpCode.Mod, null, "op int")]
    [InlineData("_pow", OpCode.Pow, null, "op int")]
    [InlineData("_neg", OpCode.Neg, null, "op")]
    [InlineData("_not", OpCode.Not, null, "op")]
    [InlineData("_eq", OpCode.Equal, null, "op int")]
    [InlineData("_eq", OpCode.NotEqual, null, "op int")]
    [InlineData("_gt", OpCode.Greater, null, "op int")]
    [InlineData("_lt", OpCode.Less, null, "op int")]
    [InlineData("_ge", OpCode.GreaterEqual, null, "op int")]
    [InlineData("_gt", OpCode.GreaterEqual, null, "op int")]
    [InlineData("_le", OpCode.LessEqual, null, "op int")]
    [InlineData("_eq", OpCode.LessEqual, null, "op int")]
    [InlineData("_eq", OpCode.In, null, "int list")]
    [InlineData("_getitem", OpCode.GetIndex, null, "op int")]
    [InlineData("_setitem", OpCode.SetIndex, null, "op int int")]
    [InlineData("__o8prop_get_Total", OpCode.GetField, "Total", "op")]
    [InlineData("__o8prop_set_Total", OpCode.SetField, "Total", "op int")]
    [InlineData("__o8prop_init_Total", OpCode.SetField, "\u0001Total", "op int")]
    [InlineData("Dispose", OpCode.DisposeResource, null, "op")]
    [InlineData("Other", OpCode.DisposeResource, null, "any")]
    [InlineData("Other", OpCode.IteratorMoveNext, null, "any")]
    public void ImplicitUserCode_InvalidatesSharedGlobalOnly(string member, OpCode opCode, object? operand, string operands)
    {
        var (shared, local, guard) = FactsAfter(member, new Instruction(opCode, operand), operands);

        Assert.Equal(Unknown, shared);
        Assert.Equal(FlowInstance, local);
        Assert.Equal(FlowInstance, guard);
    }

    [Theory]
    [InlineData("_add", OpCode.Add, null, "int int")]
    [InlineData("_add", OpCode.Add, null, "flow int")]
    [InlineData("_sub", OpCode.Add, null, "op int")]
    [InlineData("_eq", OpCode.Equal, null, "int any")]
    [InlineData("_eq", OpCode.Equal, null, "any null")]
    [InlineData("_add", OpCode.In, null, "int list")]
    [InlineData("_getitem", OpCode.GetIndex, null, "list int")]
    [InlineData("__o8prop_get_Total", OpCode.GetField, "Name", "op")]
    [InlineData("__o8prop_get_Total", OpCode.SetField, "Total", "op int")]
    [InlineData("Dispose", OpCode.DisposeResource, null, "flow")]
    [InlineData("_add", OpCode.ExecuteDefers, null, "")]
    public void OperationWithoutUserCode_KeepsSharedGlobal(string member, OpCode opCode, object? operand, string operands)
    {
        var (shared, local, guard) = FactsAfter(member, new Instruction(opCode, operand), operands);

        Assert.Equal(FlowInstance, shared);
        Assert.Equal(FlowInstance, local);
        Assert.Equal(FlowInstance, guard);
    }

    [Theory]
    [InlineData("_eq", OpCode.BranchIfNotEqual, "op int", Unknown)]
    [InlineData("_eq", OpCode.BranchIfEqual, "op int", Unknown)]
    [InlineData("_lt", OpCode.BranchIfGreaterEqual, "op int", Unknown)]
    [InlineData("_le", OpCode.BranchIfGreater, "op int", Unknown)]
    [InlineData("_gt", OpCode.BranchIfLessEqual, "op int", Unknown)]
    [InlineData("_ge", OpCode.BranchIfLess, "op int", Unknown)]
    [InlineData("_eq", OpCode.BranchIfNotEqual, "int int", FlowInstance)]
    [InlineData("_gt", OpCode.BranchIfGreaterEqual, "op int", FlowInstance)]
    public void FusedBranch_FollowsOriginalComparison(string member, OpCode opCode, string operands, string expected)
    {
        var (shared, _, guard) = FactsAfter(member, new Instruction(opCode), operands);

        Assert.Equal(expected, shared);
        Assert.Equal(FlowInstance, guard);
    }

    [Theory]
    [InlineData("_add", OpCode.IncLocal, 0)]
    [InlineData("_sub", OpCode.DecLocal, 0)]
    [InlineData("_add", OpCode.AddLocalConst, 1)]
    [InlineData("_sub", OpCode.SubLocalConst, 1)]
    [InlineData("_add", OpCode.AddLocals, 1)]
    [InlineData("_sub", OpCode.SubLocals, 1)]
    [InlineData("_mul", OpCode.MulLocals, 1)]
    [InlineData("_add", OpCode.LoadLocalAddStore, 1)]
    [InlineData("_add", OpCode.AddLocalConstStore, 1)]
    public void FusedLocalArithmetic_FollowsLeftOperand(string member, OpCode opCode, int operand)
    {
        Assert.Equal(Unknown, SharedAfterLocalArithmetic("Op"));
        Assert.Equal(FlowInstance, SharedAfterLocalArithmetic("Flow"));

        string SharedAfterLocalArithmetic(string leftClass) => StackAtEnd(Function(
            new(OpCode.NewObject, leftClass),
            new(OpCode.StoreLocal, 0),
            new(OpCode.LoadNull),
            new(OpCode.StoreLocal, 1),
            new(OpCode.NewObject, "Flow"),
            new(OpCode.StoreGlobal, "shared"),
            new(opCode, operand),
            new(OpCode.LoadGlobal, "shared"),
            new(OpCode.Nop)), 1, member)[0];
    }

    [Fact]
    public void ExecuteDefers_AfterRegisteredDefer_InvalidatesSharedGlobal()
    {
        var main = Function(
            new(OpCode.MakeFunction, 1),
            new(OpCode.DeferClosure),
            new(OpCode.NewObject, "Flow"),
            new(OpCode.StoreGlobal, "shared"),
            new(OpCode.ExecuteDefers),
            new(OpCode.LoadGlobal, "shared"),
            new(OpCode.Nop));

        Assert.Equal([Unknown], StackAtEnd(main, 1));
    }

    [Fact]
    public void BuiltInIterator_StepAndDispose_KeepSharedGlobal()
    {
        var main = Function(
            new(OpCode.NewObject, "Flow"),
            new(OpCode.StoreGlobal, "shared"),
            new(OpCode.NewList, 0),
            new(OpCode.GetIterator),
            new(OpCode.IteratorMoveNext),
            new(OpCode.Pop),
            new(OpCode.DisposeResource),
            new(OpCode.LoadGlobal, "shared"),
            new(OpCode.Nop));

        Assert.Equal([FlowInstance], StackAtEnd(main, 1));
    }

    [Theory]
    [InlineData(OpCode.StoreLocal, OpCode.LoadLocal, 0, 0, Unknown)]
    [InlineData(OpCode.StoreGlobal, OpCode.LoadGlobal, "item", "item", Unknown)]
    [InlineData(OpCode.StoreLocal, OpCode.LoadLocal, 0, 1, FlowInstance)]
    [InlineData(OpCode.StoreGlobal, OpCode.LoadGlobal, "item", "other", FlowInstance)]
    public void JumpLeavingProtectedRegion_AppliesFinallyWrites(OpCode store, OpCode load, object target, object written, string expected)
    {
        var main = Function(
            new(OpCode.NewObject, "Flow"),
            new(store, target),
            new(OpCode.Nop),
            new(OpCode.Jump, 7),
            new(OpCode.NewList, 0),
            new(store, written),
            new(OpCode.ReturnVoid),
            new(load, target),
            new(OpCode.Nop));
        main.ExceptionTable.Add(new ExceptionTableEntry { TryStart = 2, TryEnd = 4, FinallyStart = 4, FinallyEnd = 6 });

        Assert.Equal([expected], StackAtEnd(main, 1));
    }

    [Fact]
    public void JumpInsideProtectedRegion_KeepsLocal()
    {
        // 与 for-in 的 break 相同：目标在 try 之后、finally 之前，VM 不展开 finally。
        var main = Function(
            new(OpCode.NewObject, "Flow"),
            new(OpCode.StoreLocal, 0),
            new(OpCode.Nop),
            new(OpCode.Jump, 4),
            new(OpCode.LoadLocal, 0),
            new(OpCode.Nop),
            new(OpCode.NewList, 0),
            new(OpCode.StoreLocal, 0),
            new(OpCode.ReturnVoid));
        main.ExceptionTable.Add(new ExceptionTableEntry { TryStart = 2, TryEnd = 4, FinallyStart = 6, FinallyEnd = 8 });

        Assert.Equal([FlowInstance], StackAt(main, 5, 1));
    }

    [Theory]
    [InlineData(OpCode.StoreLocal, OpCode.LoadLocal, 0, 0, Unknown)]
    [InlineData(OpCode.StoreGlobal, OpCode.LoadGlobal, "item", "item", Unknown)]
    [InlineData(OpCode.StoreLocal, OpCode.LoadLocal, 0, 1, FlowInstance)]
    [InlineData(OpCode.StoreGlobal, OpCode.LoadGlobal, "item", "other", FlowInstance)]
    public void ExceptionReachingOuterCatch_AppliesInnerFinallyWrites(OpCode store, OpCode load, object target, object written, string expected)
    {
        var main = Function(
            new(OpCode.NewObject, "Flow"),
            new(store, target),
            new(OpCode.LoadNull),
            new(OpCode.Throw),
            new(OpCode.NewList, 0),
            new(store, written),
            new(OpCode.ReturnVoid),
            new(OpCode.Pop),
            new(load, target),
            new(OpCode.Nop));
        main.ExceptionTable.Add(new ExceptionTableEntry { TryStart = 2, TryEnd = 4, FinallyStart = 4, FinallyEnd = 6 });
        main.ExceptionTable.Add(new ExceptionTableEntry { TryStart = 2, TryEnd = 6, CatchStart = 7, CatchEnd = 10 });

        Assert.Equal([expected], StackAtEnd(main, 1));
    }

    private static void AssertRuns(string source, string expected)
    {
        var (result, output) = PlaygroundHarness.Run(source);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal(expected, output);
    }

    // 局部 0 与栈底哨兵都是 Flow 实例；shared 同时被主函数和 Op 的成员写入。执行一条指令后读取三者的类型。
    private static (string Shared, string Local, string Guard) FactsAfter(string member, Instruction operation, string operands)
    {
        var pushes = operation.OpCode switch
        {
            OpCode.SetIndex or OpCode.SetField or OpCode.DisposeResource or OpCode.ExecuteDefers
                or >= OpCode.BranchIfNotEqual and <= OpCode.BranchIfLess => 0,
            OpCode.IteratorMoveNext => 2,
            _ => 1,
        };
        List<Instruction> code =
        [
            new(OpCode.NewObject, "Flow"),
            new(OpCode.StoreLocal, 0),
            new(OpCode.NewObject, "Flow"),
            new(OpCode.NewObject, "Flow"),
            new(OpCode.StoreGlobal, "shared"),
        ];
        code.AddRange(operands.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(token => token switch
        {
            "op" => new Instruction(OpCode.NewObject, "Op"),
            "flow" => new Instruction(OpCode.NewObject, "Flow"),
            "int" => new Instruction(OpCode.LoadConst, 0),
            "list" => new Instruction(OpCode.NewList, 0),
            "null" => new Instruction(OpCode.LoadNull),
            _ => new Instruction(OpCode.LoadGlobal, "undeclared"),
        }));
        // 融合分支的两条出路都落到下一条指令。
        if (operation.OpCode is >= OpCode.BranchIfNotEqual and <= OpCode.BranchIfLess)
            operation = new Instruction(operation.OpCode, code.Count + 1);
        code.AddRange([operation, new(OpCode.LoadLocal, 0), new(OpCode.LoadGlobal, "shared"), new(OpCode.Nop)]);

        var facts = StackAtEnd(Function([.. code]), pushes + 3, member);
        return (facts[0], facts[1], facts[^1]);
    }

    private static string[] StackAtEnd(FunctionMetadata main, int depth, string member = "Other") =>
        StackAt(main, main.Instructions.Count - 1, depth, member);

    /// <summary>返回模型在指定指令执行前从栈顶向下各项的“种类:名称”。</summary>
    private static string[] StackAt(FunctionMetadata main, int index, int depth, string member = "Other")
    {
        var writer = Function(new(OpCode.LoadNull), new(OpCode.StoreGlobal, "shared"), new(OpCode.ReturnVoid));
        writer.Name = "Op." + member;
        var file = new BytecodeFile
        {
            EntryPointIndex = 0,
            Functions = [main, writer],
            Classes =
            [
                new ClassMetadata { Name = "Flow" },
                new ClassMetadata { Name = "Op", Methods = [new MethodMetadata { Name = member, Function = writer }] },
            ],
        };
        file.ConstantPool.AddConstant(1);

        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(PlaygroundRunner).Assembly.GetType("Old8Lang.Playground.Core.BytecodePreflight", throwOnError: true)!;
        var preflight = type.GetConstructor(instance, [typeof(BytecodeFile)])!.Invoke([file]);
        var peek = type.GetMethod("PeekReceiver", instance)!;
        return [.. Enumerable.Range(0, depth).Select(offset => Describe(peek.Invoke(preflight, [main, index, offset])!))];
    }

    // 未初始化的局部槽没有名称；Unknown 的名称只是内部标记，不参与判定。
    private static string Describe(object receiver)
    {
        var kind = receiver.GetType().GetProperty("Kind")!.GetValue(receiver)!.ToString()!;
        return kind == "Unknown" ? Unknown : $"{kind}:{receiver.GetType().GetProperty("Name")!.GetValue(receiver)}";
    }

    private static FunctionMetadata Function(params Instruction[] instructions)
    {
        var function = new FunctionMetadata { Name = "<main>" };
        function.Instructions.AddRange(instructions);
        return function;
    }
}
