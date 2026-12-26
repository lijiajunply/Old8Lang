using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.VM;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>字节码版本变化、内联依赖更新与重新加载后的失效。</summary>
public class VmTierInvalidationTests
{
    private const string Code = """
        func leaf(x:int):int { return x + 1 }
        func leafNew(x:int):int { return x + 100 }
        func run(n:int):int { return leaf(n) + leaf(n) }
        result <- 0
        """;

    [Fact]
    public void ReplacedInstructionList_DropsDelegateAndHeat()
    {
        var file = VmTieringHarness.Compile(Code);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(2));
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(6, vm.Call(file, "leaf", 5));
        }

        Assert.Equal(FunctionTier.Tier1, vm.GetJitSnapshot().Find("leaf")!.Tier);
        file.Function("leaf").Instructions = [.. file.Function("leafNew").Instructions];
        Assert.Equal(105, vm.Call(file, "leaf", 5));
        var leaf = vm.GetJitSnapshot().Find("leaf")!;
        Assert.Equal(FunctionTier.Cold, leaf.Tier);
        Assert.Equal(1, leaf.Entries);
        Assert.Equal(1, vm.GetJitSnapshot().Invalidations);

        Assert.Equal(105, vm.Call(file, "leaf", 5));
        Assert.Equal(FunctionTier.Tier1, vm.GetJitSnapshot().Find("leaf")!.Tier);
    }

    [Fact]
    public void ChangedInstructionCount_DropsDelegate()
    {
        var file = VmTieringHarness.Compile(Code);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1));
        Assert.Equal(6, vm.Call(file, "leaf", 5));
        file.Function("leaf").Instructions.Add(new Instruction(OpCode.Nop));
        Assert.Equal(6, vm.Call(file, "leaf", 5));
        Assert.Equal(1, vm.GetJitSnapshot().Invalidations);
        Assert.Equal(1, vm.GetJitSnapshot().Find("leaf")!.Entries);
    }

    [Fact]
    public void UpdatedInlinedDependency_InvalidatesCaller()
    {
        var file = VmTieringHarness.Compile(Code);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1));
        Assert.Equal(12, vm.Call(file, "run", 5));
        Assert.Equal(0, vm.GetJitSnapshot().Find("leaf")!.Entries);
        var compiled = vm.GetJitSnapshot().CompileSuccesses;

        file.Function("leaf").Instructions = [.. file.Function("leafNew").Instructions];
        Assert.Equal(210, vm.Call(file, "run", 5));
        Assert.Equal(1, vm.GetJitSnapshot().Invalidations);
        Assert.Equal(compiled + 1, vm.GetJitSnapshot().CompileSuccesses);
    }

    [Fact]
    public void InvalidatedRoot_ReleasesCapacity()
    {
        var file = VmTieringHarness.Compile(Code);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(2) with { MaxCompiledRoots = 1 });
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(6, vm.Call(file, "leaf", 5));
        }

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(105, vm.Call(file, "leafNew", 5));
        }

        Assert.Equal(FunctionTier.CapacityBypass, vm.GetJitSnapshot().Find("leafNew")!.Tier);

        // leaf 换版后以两次进入为阈值重新计热，期间名额空出，leafNew 随即晋级。
        file.Function("leaf").Instructions = [.. file.Function("leaf").Instructions];
        Assert.Equal(6, vm.Call(file, "leaf", 5));
        Assert.Equal(105, vm.Call(file, "leafNew", 5));
        Assert.Equal(FunctionTier.Tier1, vm.GetJitSnapshot().Find("leafNew")!.Tier);
        Assert.Equal(FunctionTier.Cold, vm.GetJitSnapshot().Find("leaf")!.Tier);
    }

    [Fact]
    public void Serialization_KeepsFormatAndCarriesNoTierState()
    {
        var file = VmTieringHarness.RoundTrip(VmTieringHarness.Compile(Code));
        var before = Serialize(file);
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1));
        Assert.Equal(12, vm.Call(file, "run", 5));
        Assert.Equal(before, Serialize(file));

        var reloaded = VmTieringHarness.RoundTrip(file);
        var fresh = VmTieringHarness.Start(reloaded, VmTieringHarness.Adaptive(3));
        Assert.Equal(12, fresh.Call(reloaded, "run", 5));
        Assert.Equal(0, fresh.GetJitSnapshot().DelegateExecutions);
        Assert.Equal(1, fresh.GetJitSnapshot().Find("run")!.Entries);
    }

    private static byte[] Serialize(BytecodeFile file)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        file.WriteTo(writer);
        writer.Flush();
        return stream.ToArray();
    }
}
