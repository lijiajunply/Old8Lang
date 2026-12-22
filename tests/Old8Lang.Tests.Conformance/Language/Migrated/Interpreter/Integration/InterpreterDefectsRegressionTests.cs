using Old8Lang.Error;

using Xunit.Abstractions;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Integration;

/// <summary>
/// 2026-11-28 解释器缺陷与边角缺口回归测试
/// </summary>
public class InterpreterDefectsRegressionTests(ITestOutputHelper output) : ModuleImportTestBase(output)
{
    [Fact]
    public void WhileLoop_IfReturnWithIndexedFieldAccess_DoesNotInfiniteLoop()
    {
        var code = @"
class RM {
    private resources <- {}
    func init() {
        this.resources.Add(""a"")
        this.resources.Add(""b"")
    }
    func has(name:string) -> bool {
        i <- 0
        while i < this.resources.Count() {
            if this.resources[i] == name { return true }
            i <- i + 1
        }
        return false
    }
}
rm <- RM()
foundA <- rm.has(""a"")
foundB <- rm.has(""b"")
foundC <- rm.has(""c"")
";
        MigratedConformanceBridge.Interpreter(code + """

            Assert.Equal(true, foundA)
            Assert.Equal(true, foundB)
            Assert.Equal(false, foundC)
            """);
    }

    [Fact]
    public void MultiLevelInheritance_ChainedSuperCalls_DoNotStackOverflow()
    {
        var code = @"
class Level1 {
    public trace:string <- """"
    func init(v:string) {
        this.trace <- ""L1:"" + v
    }
    func describe() -> string {
        return ""Level1""
    }
}

class Level2 extends Level1 {
    func init(v:string) {
        super.init(v)
        this.trace <- this.trace + ""->L2""
    }
    func describe() -> string {
        return super.describe() + ""->Level2""
    }
}

class Level3 extends Level2 {
    func init(v:string) {
        super.init(v)
        this.trace <- this.trace + ""->L3""
    }
    func describe() -> string {
        return super.describe() + ""->Level3""
    }
}

obj <- Level3(""ok"")
traceResult <- obj.trace
descResult <- obj.describe()
";
        MigratedConformanceBridge.Interpreter(code + """

            Assert.Equal("L1:ok->L2->L3", traceResult)
            Assert.Equal("Level1->Level2->Level3", descResult)
            """);
    }

    [Fact]
    public void CollectionAndTupleLiterals_InLoopAndLinq_ReturnDistinctInstances()
    {
        var code = @"
items <- {
    {""cat"": ""A"", ""sub"": 1, ""val"": 10},
    {""cat"": ""A"", ""sub"": 2, ""val"": 20},
    {""cat"": ""B"", ""sub"": 1, ""val"": 30},
    {""cat"": ""A"", ""sub"": 1, ""val"": 40}
}

grouped <- from x in items group x by (x[""cat""], x[""sub""])
groupCount <- len(grouped)

projected <- from x in items select {""k"": x[""val""]}
firstVal <- projected[0][""k""]
secondVal <- projected[1][""k""]
lastVal <- projected[3][""k""]

rows <- {}
for i <- 0, i < 3, i++ {
    rows.Add({""idx"": i})
}
row0 <- rows[0][""idx""]
row1 <- rows[1][""idx""]
row2 <- rows[2][""idx""]
";
        MigratedConformanceBridge.Interpreter(code + """

            Assert.Equal(3, groupCount)
            Assert.Equal(10, firstVal)
            Assert.Equal(20, secondVal)
            Assert.Equal(40, lastVal)
            Assert.Equal(0, row0)
            Assert.Equal(1, row1)
            Assert.Equal(2, row2)
            """);
    }

    [Fact]
    public void AliasedModuleImports_SameTopLevelVariableName_StayIsolated()
    {
        var modA = @"
offset <- 10
func shift(x:int) -> int {
    return x + offset
}
";
        var modB = @"
offset <- 100
func shift(x:int) -> int {
    return x + offset
}
";
        var main = @"
offset <- 1
import ""iso_alias_a"" as a
import ""iso_alias_b"" as b

resA <- a.shift(5)
resB <- b.shift(5)
localOffset <- offset
";
        CreateTempModuleFile("iso_alias_a.old8", modA);
        CreateTempModuleFile("iso_alias_b.old8", modB);
        var verifiedMain = main + """

            Assert.Equal(15, resA)
            Assert.Equal(105, resB)
            Assert.Equal(1, localOffset)
            """;
        var mainPath = CreateTempModuleFile("iso_alias_main.old8", verifiedMain);

        MigratedConformanceBridge.Interpreter(verifiedMain, mainPath);
    }

    [Fact]
    public void InfiniteRecursion_ThrowsCatchableRecursionErrorBeforeStackOverflow()
    {
        var code = @"
func boom(n:int) -> int {
    return boom(n + 1)
}
boom(0)
";
        Assert.Throws<RecursionError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));
    }

    [Fact]
    public void CallingNonFunctionValue_ThrowsInvalidOperationError()
    {
        var code = @"
num <- 42
res <- num(1)
";
        Assert.Throws<InvalidOperationError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));
    }

    [Fact]
    public void EnumArithmetic_SupportsEnumWithEnumAndNumbers()
    {
        var code = @"
enum Flags {
    Read <- 1,
    Write <- 2,
    Exec <- 4
}

combined <- Flags.Read + Flags.Write + Flags.Exec
diff <- Flags.Exec - Flags.Read
scaled <- Flags.Write * Flags.Exec
intPlusEnum <- 10 + Flags.Write
doublePlusEnum <- 1.5 + Flags.Read
";
        MigratedConformanceBridge.Interpreter(code + """

            Assert.Equal(7, combined)
            Assert.Equal(3, diff)
            Assert.Equal(8, scaled)
            Assert.Equal(12, intPlusEnum)
            Assert.Equal(2.5, doublePlusEnum)
            """);
    }

    [Fact]
    public void GenericTypeParameterConstraint_UserClassInheritance_WorksAcrossValidAndInvalidTypes()
    {
        var validCode = @"
class Animal {
    public name:string <- ""a""
}
class Dog extends Animal {
    public breed:string <- ""husky""
}
class Cage<T, U> where T: U {
    public item:T
    func init(v:T) {
        this.item <- v
    }
}
d <- Dog()
c <- Cage<Dog, Animal>(d)
res <- c.item.breed
";
        MigratedConformanceBridge.Interpreter(validCode + "\nAssert.Equal(\"husky\", res)\n");

        var invalidCode = @"
class Animal {}
class Car {}
class Cage<T, U> where T: U {}
c <- Cage<Car, Animal>()
";
        var ex = Assert.Throws<TypeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, invalidCode));
        Assert.Contains("不满足泛型参数", ex.Message);
    }

    [Fact]
    public void LinqChainedIntoContinuation_WorksAcrossAllThreeModes()
    {
        var code = @"
nums <- {1, 2, 3, 4, 5, 6}
res <- from x in nums
       where x > 1
       select x * 2 into doubled
       where doubled >= 6
       select doubled + 1 into shifted
       where shifted < 13
       select shifted
Assert.Equal(3, res.Count())
Assert.Equal(7, res[0])
Assert.Equal(9, res[1])
Assert.Equal(11, res[2])
";
        // 解释 / IL / VM 三模式
        MigratedConformanceBridge.VerifyAllModes(code);
    }
}
