using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Collections;

/// <summary>
/// VM 的 <c>Reduce(reducer, initial)</c> 带初值重载必须以初值起算，空集合直接返回初值。
/// 对应 changes/Todo.md「VM：`Reduce(fn, initial)` 忽略初值」。
/// </summary>
public class VMReduceInitialValueTests
{
    [Fact]
    public void ReduceWithInitial_StartsFromInitialValue()
    {
        const string code = @"
            a <- {1, 2, 3}.Reduce((x, y) -> x + y, 10)
            b <- [1, 2, 3].Reduce((x, y) -> x + y, 10)
            c <- {1, 2, 3}.Reduce((x, y) -> x + y)
            d <- [1, 2, 3].Reduce((x, y) -> x + y)
        ";

        var vm = new VM(CompileHelper.CompileToBytecode(code));
        vm.Execute();

        Assert.Equal(16, vm.GetGlobalVariable("a"));
        Assert.Equal(16, vm.GetGlobalVariable("b"));
        Assert.Equal(6, vm.GetGlobalVariable("c"));
        Assert.Equal(6, vm.GetGlobalVariable("d"));
    }

    [Fact]
    public void ReduceWithInitial_OnEmptyCollection_ReturnsInitialValue()
    {
        const string code = @"
            emptyList <- {}
            emptyArray <- []
            zero <- emptyList.Reduce((x:int, y:int) -> x + y, 0)
            seed <- emptyList.Reduce((x:int, y:int) -> x + y, 42)
            arrSeed <- emptyArray.Reduce((x:int, y:int) -> x + y, 7)
        ";

        var vm = new VM(CompileHelper.CompileToBytecode(code));
        vm.Execute();

        Assert.Equal(0, vm.GetGlobalVariable("zero"));
        Assert.Equal(42, vm.GetGlobalVariable("seed"));
        Assert.Equal(7, vm.GetGlobalVariable("arrSeed"));
    }

    [Fact]
    public void ReduceWithInitial_UsesTypedInitialValueAndNamedFunction()
    {
        const string code = @"
            func add(acc:int, item:int) -> int {
                return acc + item
            }
            sum <- {2, 3, 4}.Reduce(add, 100)
            text <- {""b"", ""c""}.Reduce((acc:string, item:string) -> acc + item, ""a"")
        ";

        var vm = new VM(CompileHelper.CompileToBytecode(code));
        vm.Execute();

        Assert.Equal(109, vm.GetGlobalVariable("sum"));
        Assert.Equal("abc", vm.GetGlobalVariable("text"));
    }
}
