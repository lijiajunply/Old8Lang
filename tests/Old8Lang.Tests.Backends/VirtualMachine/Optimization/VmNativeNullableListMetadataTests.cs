using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.VM;
using Old8Lang.Bytecode.Core;
using Old8Lang.InstanceMethods.Implementations.Generic;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>验证真实编译委托及字节码往返的局部声明能附着原生列表元素注解。</summary>
public class VmNativeNullableListMetadataTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompiledLocalList_PreservesDeclaredTypeOnFreeze(bool roundTrip)
    {
        var file = VmTieringHarness.Compile("""
            func makeList(input:any):any {
                a:list<double?> <- input
                return a
            }
            """);
        if (roundTrip) file = VmTieringHarness.RoundTrip(file);
        var vm = VmTieringHarness.Start(file, VmJitPolicy.Eager);
        var before = vm.GetJitSnapshot().DelegateExecutions;
        List<object?> input = [null, 1];
        var native = vm.Call(file, "makeList", input);
        Assert.Same(input, native);
        Assert.InRange(vm.GetJitSnapshot().DelegateExecutions - before, 1, long.MaxValue);
        var frozen = Assert.IsType<ListLangValue>(new ListToImmutableMethod().ExecuteInVM(native, []));
        Assert.Equal("double?", frozen.ElementType);
        var changed = frozen.SetItemImmutable(0, DoubleLangValue.Create(7.5));
        Assert.Equal(7.5, Assert.IsType<DoubleLangValue>(changed.Values[0]).Value);
        Assert.IsType<NullLangValue>(frozen.Values[0]);
    }

    [Fact]
    public void CompiledAssertTypeSlow_ValidatesIdentityAndClearsNonNullableAnnotation()
    {
        var file = VmTieringHarness.Compile("x <- 1");
        var vm = VmTieringHarness.Start(file, VmJitPolicy.Eager);
        List<object?> native = [1, 2];
        var first = vm.CompiledAssertType(new Instruction(OpCode.AssertType, new object[] { "list<double?>", "a" }), file, VmValue.FromObject(native));
        Assert.Same(native, first.AsObject);
        var before = Assert.IsType<ListLangValue>(new ListToImmutableMethod().ExecuteInVM(first.AsObject, []));
        var second = vm.CompiledAssertType(new Instruction(OpCode.AssertType, new object[] { "list<int>", "b" }), file, VmValue.FromObject(native));
        Assert.Same(native, second.AsObject);
        var after = Assert.IsType<ListLangValue>(new ListToImmutableMethod().ExecuteInVM(second.AsObject, []));
        Assert.Equal("double?", before.ElementType);
        Assert.Equal("int", after.ElementType);
        Assert.Equal(7.5, Assert.IsType<DoubleLangValue>(before.SetItemImmutable(0, DoubleLangValue.Create(7.5)).Values[0]).Value);
        Assert.Equal(7, Assert.IsType<IntLangValue>(after.SetItemImmutable(0, DoubleLangValue.Create(7.5)).Values[0]).Value);
    }
}
