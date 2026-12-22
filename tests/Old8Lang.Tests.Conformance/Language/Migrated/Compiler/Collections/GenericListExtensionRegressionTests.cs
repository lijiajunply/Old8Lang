
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Collections;

public class GenericListExtensionRegressionTests
{
    [Fact]
    public void GenericListExtension_ConditionalObjectReturn_PreservesRuntimeType()
    {
        const string code = @"
extension list<T> {
    func phaseOneMaybeReceiver(flag: bool) -> object {
        if flag { return 7 }
        return this
    }
}
items <- {1, 2}
result <- items.phaseOneMaybeReceiver(true)
Assert.Equal(7, result)
Assert.Equal(8, result + 1)
Assert.Equal(1, result.CompareTo(6))
";
        Assert.Empty(MigratedConformanceBridge.Il(code, "test").Trim());
    }

    [Fact]
    public void GenericListExtension_SelfReferentialArrayDoesNotOverflow()
    {
        const string code = @"
extension list<T> {
    func phaseOneCyclicArray() -> int { return 1 }
}
items <- [null]
items[0] <- items
receiver <- {items}
Assert.Equal(1, receiver.phaseOneCyclicArray())
Assert.Equal(1, items.Length())
";
        var manager = MigratedHostInspection.CompileAndRunIlWithManager(code, "test", "test");
        var items = Assert.IsType<AST.Expression.Value.ArrayLangValue>(
            manager.GetValue(new AST.Expression.LangId("items")));
        var receiver = Assert.IsType<AST.Expression.Value.ListLangValue>(
            manager.GetValue(new AST.Expression.LangId("receiver")));
        Assert.Same(items, items.RunResult[0]);
        Assert.Same(items, receiver.Values[0]);
    }

    [Fact]
    public void GenericListExtension_RejectsMixedElementsThatViolateConstraint()
    {
        const string code = @"
extension list<T> where T: struct {
    func phaseOneMixedConstraint() -> int { return 1 }
}
values <- {1, ""text""}
values.phaseOneMixedConstraint()
";
        Assert.Throws<Error.TypeError>(() => MigratedConformanceBridge.Il(code, "test"));
    }

    [Fact]
    public void IntegerExtension_StillAcceptsNativeValueAndArguments()
    {
        const string code = @"
extension int {
    func phaseOneAdd(x: int) -> int { return this + x }
}
value <- 3
Assert.Equal(8, value.phaseOneAdd(5))
";
        Assert.Empty(MigratedConformanceBridge.Il(code, "test").Trim());
    }

    [Fact]
    public void GenericListExtension_MutationsUpdateOriginalAndAliases()
    {
        const string code = @"
extension list<T> {
    func phaseOneAppend() -> void {
        this.Add(4)
    }
}
items <- {1, 2, 3}
alias <- items
items.phaseOneAppend()
Assert.Equal(4, items.Count())
Assert.Equal(4, alias[3])
";
        Assert.Empty(MigratedConformanceBridge.Il(code, "test").Trim());
    }

    [Fact]
    public void GenericListExtension_ReceivesNativeListAndReturnsValue()
    {
        const string code = @"
extension list<T> {
    func phaseOneListSum() -> int {
        total <- 0
        for item in this {
            total <- total + item
        }
        return total
    }
}
items <- {1, 2, 3}
Assert.Equal(6, items.phaseOneListSum())
";
        Assert.Empty(MigratedConformanceBridge.Il(code, "test").Trim());
    }

    [Fact]
    public void GenericListExtension_PreservesNestedAliasesAndReturnedReceiver()
    {
        const string code = @"
extension list<T> {
    func phaseOneGrowFirst(value: int) -> list<T> {
        this[0].Add(value)
        return this
    }
}
nested <- {{1, 2}}
innerAlias <- nested[0]
returned <- nested.phaseOneGrowFirst(3)
returned.phaseOneGrowFirst(4)
Assert.Equal({{1, 2, 3, 4}}, nested)
Assert.Equal({1, 2, 3, 4}, innerAlias)
";
        Assert.Empty(MigratedConformanceBridge.Il(code, "test").Trim());
    }

    [Fact]
    public void GenericListExtension_PreservesMutableArgumentAliases()
    {
        const string code = @"
extension list<T> {
    func phaseOneAppendTo(other: list<int>) -> void {
        other.Add(9)
    }
}
receiver <- {1}
argument <- {2}
alias <- argument
receiver.phaseOneAppendTo(argument)
Assert.Equal(2, alias.Count())
Assert.Equal(9, argument[1])
";
        Assert.Empty(MigratedConformanceBridge.Il(code, "test").Trim());
    }

    [Fact]
    public void GenericListExtension_EnforcesTargetElementConstraints()
    {
        const string validCode = @"
extension list<T> where T: struct {
    func phaseOneValueOnly() -> int { return 1 }
}
values <- {1}
Assert.Equal(1, values.phaseOneValueOnly())
";
        Assert.Empty(MigratedConformanceBridge.Il(validCode, "test").Trim());

        const string invalidCode = @"
extension list<T> where T: struct {
    func phaseOneStructOnly() -> int { return 1 }
}
values <- {""text""}
values.phaseOneStructOnly()
";
        Assert.Throws<Error.TypeError>(() =>
            MigratedConformanceBridge.Il(invalidCode, "test"));

        const string targetBindingCode = @"
extension list<T> {
    func phaseOneTypedReturn() -> T { return ""wrong"" }
}
values <- {1}
values.phaseOneTypedReturn()
";
        Assert.Throws<Error.TypeError>(() =>
            MigratedConformanceBridge.Il(targetBindingCode, "test"));
    }

    [Fact]
    public void GenericDictExtension_PreservesAliasesMutationsAndChaining()
    {
        const string code = @"
extension dict<K, V> {
    func putAndReturn(key: K, val: V) -> dict<K, V> {
        this[key] <- val
        return this
    }
    func mutateNested(other: dict<string, int>) -> void {
        other[""added""] <- 99
    }
}
d <- {""a"": 1}
alias <- d
returned <- d.putAndReturn(""b"", 2)
returned.putAndReturn(""c"", 3)
Assert.Equal(3, d.Count())
Assert.Equal(2, alias[""b""])
Assert.Equal(3, alias[""c""])

other <- {""x"": 10}
otherAlias <- other
d.mutateNested(other)
Assert.Equal(99, otherAlias[""added""])
";
        Assert.Empty(MigratedConformanceBridge.Il(code, "test").Trim());
    }

    [Fact]
    public void GenericArrayExtension_PreservesAliasesMutationsAndChaining()
    {
        const string code = @"
extension array<T> {
    func setFirstAndReturn(val: T) -> array<T> {
        this[0] <- val
        return this
    }
}
arr <- [1, 2, 3]
alias <- arr
returned <- arr.setFirstAndReturn(42)
returned.setFirstAndReturn(100)
Assert.Equal(100, arr[0])
Assert.Equal(100, alias[0])
Assert.Equal(3, arr.Length())
";
        Assert.Empty(MigratedConformanceBridge.Il(code, "test").Trim());
    }

    [Fact]
    public void GenericExtension_EmptyCollections_HandleDynamicInferenceAndTypedReturn()
    {
        const string code = @"
extension list<T> where T: struct {
    func countOrZero() -> int { return this.Count() }
    func fallbackValue(v: int) -> T { return v }
}
extension dict<K, V> where K: class, V: struct {
    func entryCount() -> int { return this.Count() }
}
extension array<T> where T: struct {
    func arrayLen() -> int { return this.Count() }
}
emptyList <- {}
emptyArr <- []
emptyDict: dict <- {}
Assert.Equal(0, emptyList.countOrZero())
Assert.Equal(5, emptyList.fallbackValue(5))
Assert.Equal(0, emptyArr.arrayLen())
Assert.Equal(0, emptyDict.entryCount())
";
        Assert.Empty(MigratedConformanceBridge.Il(code, "test").Trim());
    }

    [Fact]
    public void GenericExtension_MultiTypeParamCrossConstraints_EnforcedAcrossModes()
    {
        const string validCode = @"
extension dict<K, V> where K: V {
    func crossOk() -> int { return this.Count() }
}
d <- {1: 2, 3: 4}
res <- d.crossOk()
Assert.Equal(2, res)
";
        // Interpreter
        Assert.Empty(MigratedConformanceBridge.Interpreter(validCode).Trim());
        // IL
        Assert.Empty(MigratedConformanceBridge.Il(validCode, "test").Trim());
        // VM (including bytecode serialization roundtrip)
        // 宿主内省：直接执行以读取全局变量 res 的宿主值。
        var vm = MigratedHostInspection.CreateVmRoundTrip(validCode);
        vm.Execute();
        Assert.Equal(2, vm.GetGlobalVariable("res"));

        const string invalidCode = @"
extension dict<K, V> where K: V {
    func crossFail() -> int { return this.Count() }
}
d <- {1: 2, 3: ""mismatch""}
d.crossFail()
";
        // Interpreter rejects mismatched later entry
        Assert.Throws<Error.TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, invalidCode));
        // IL rejects mismatched later entry
        Assert.Throws<Error.TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, invalidCode, "test"));
        // VM rejects mismatched later entry
        Assert.Throws<Error.TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, invalidCode));
    }

    [Fact]
    public void GenericExtension_NewClassStructAndParamBinding_EnforcedAcrossModes()
    {
        // new() + class + struct 约束：string 没有无参构造，不满足 new()；int 满足 struct & new()
        const string validNew = @"
extension list<T> where T: struct & new() {
    func extNewValid(item: T) -> T { return item }
}
nums <- {10, 20}
Assert.Equal(30, nums.extNewValid(30))
";
        Assert.Empty(MigratedConformanceBridge.Interpreter(validNew).Trim());
        Assert.Empty(MigratedConformanceBridge.Il(validNew, "test").Trim());

        // 参数绑定违背 T = int
        const string badParam = @"
extension list<T> {
    func extParamCheck(item: T) -> void { this.Add(item) }
}
nums <- {1, 2}
nums.extParamCheck(""not an int"")
";
        Assert.Throws<Error.TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, badParam));
        Assert.Throws<Error.TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, badParam, "test"));

        // class & new() 约束对 Old8Lang 自定义类生效（有/无无参 init）
        const string userClassNewValid = @"
class WithDefault {
    public v: int
    func init() -> void { this.v <- 1 }
}
extension list<T> where T: class & new() {
    func extClassNewOk() -> int { return this.Count() }
}
items <- {WithDefault()}
Assert.Equal(1, items.extClassNewOk())
";
        Assert.Empty(MigratedConformanceBridge.Interpreter(userClassNewValid).Trim());

        const string userClassNewInvalid = @"
class NoDefault {
    public v: int
    func init(x: int) -> void { this.v <- x }
}
extension list<T> where T: class & new() {
    func extClassNewFail() -> int { return this.Count() }
}
items <- {NoDefault(5)}
items.extClassNewFail()
";
        Assert.Throws<Error.TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, userClassNewInvalid));

        // VM class 约束拒绝值类型
        const string vmClassFail = @"
extension list<T> where T: class {
    func vmClassOnly() -> int { return 1 }
}
nums <- {1, 2}
nums.vmClassOnly()
";
        Assert.Throws<Error.TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, vmClassFail));
    }
}
