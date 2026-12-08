using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 类、继承、接口、mixin、泛型类、运算符重载与枚举语法族（SYN-OOP-001..007）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class ClassesConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N1",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Counter {
                    public name:string
                    private secret:int
                    static total:int <- 0

                    func init(n:string) -> void {
                        this.name <- n
                        this.secret <- 10
                        Counter.total <- Counter.total + 1
                    }

                    public func label() -> string {
                        return this.name + ":" + this.secret.ToStr()
                    }
                }
                class Bag {
                    public items <- {1, 2}
                    public func add(v:int) -> void { this.items.Add(v) }
                }
                a <- Counter("a")
                b <- Counter("b")
                a.name <- "x"
                bagA <- Bag()
                bagB <- Bag()
                bagA.add(9)
                PrintLine($"{a.label()},{b.label()},{Counter.total},{bagA.items.Count()},{bagB.items.Count()}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "x:10,b:10,2,3,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-E1",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Box {
                    public value:int <- 1
                    func init() -> void {
                        this.missing <- 5
                    }
                }
                b <- Box()
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "FIELD_NOT_DECLARED_ERROR",
                messageContains: ["missing"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "FIELD_NOT_DECLARED_ERROR",
                    messageContains: ["missing"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-E2",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Secret {
                    private code:int <- 7
                }
                s <- Secret()
                PrintLine(s.code)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ATTRIBUTE_ERROR",
                messageContains: ["code"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["code"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "ACCESS_VIOLATION_ERROR",
                    messageContains: ["code"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-E3",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Weird {
                    public func _() -> int { return 1 }
                }
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR",
                messageContains: ["弃元"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-N1",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Animal {
                    public name:string
                    func init(n:string) -> void { this.name <- n }
                    public func describe() -> string { return "Animal:" + this.name }
                    public func kind() -> string { return "animal" }
                }
                class Dog extends Animal {
                    public breed:string
                    func init(n:string, b:string) -> void {
                        super.init(n)
                        this.breed <- b
                    }
                    public func describe() -> string { return "Dog:" + this.name }
                    public func kind() -> string { return "dog" }
                    public func baseDescribe() -> string { return super.describe() }
                }
                a <- Animal("Generic")
                d <- Dog("Rex", "lab")
                items <- [a, d]
                report <- ""
                for it in items { report <- report + it.describe() + "|" }
                direct <- d.describe() + "," + d.kind() + "," + a.kind() + "," + d.baseDescribe()
                PrintLine($"{report}{direct}")
                """,
            ObservedGlobals = ["report", "direct"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "Animal:Generic|Dog:Rex|Dog:Rex,dog,animal,Animal:Rex\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["report"] = ObservedValue.String("Animal:Generic|Dog:Rex|"),
                    ["direct"] = ObservedValue.String("Dog:Rex,dog,animal,Animal:Rex")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-003-N1",
            FeatureIds = ["SYN-OOP-003"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                interface IDescribable {
                    func describe() -> string
                }
                interface IResettable {
                    func reset() -> string
                }
                interface IResettableNamed extends IResettable {
                    func nameOf() -> string
                }
                class Widget implements IDescribable, IResettableNamed {
                    public tag:string
                    func init(t:string) -> void { this.tag <- t }
                    func describe() -> string { return "Widget:" + this.tag }
                    func reset() -> string { this.tag <- "r"; return this.tag }
                    func nameOf() -> string { return this.tag }
                }
                w <- Widget("w")
                a <- w.describe()
                b <- w.reset()
                c <- w.nameOf()
                PrintLine($"{a},{b},{c}")
                """,
            ObservedGlobals = ["a", "c"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "Widget:w,r,r\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.String("Widget:w"),
                    ["c"] = ObservedValue.String("r")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-004-N1",
            FeatureIds = ["SYN-OOP-004"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                mixin Tagged {
                    public tag:string <- "base"
                    public func describeTag() -> string { return "tag:" + this.tag }
                }
                mixin Counted {
                    public func describeCount() -> string { return "count-" + this.name }
                }
                class Multi with Tagged, Counted {
                    public name:string <- "m"
                }
                m1 <- Multi()
                m2 <- Multi()
                m1.tag <- "one"
                PrintLine($"{m1.describeTag()},{m1.describeCount()},{m2.tag},{m2.name}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "tag:one,count-m,base,m\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N1",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Box<T> {
                    public value:T
                    func init(v:T) -> void { this.value <- v }
                    public func get() -> T { return this.value }
                }
                class Holder<T> {
                    public value:T?
                    func init(v:T?) -> void { this.value <- v }
                    public func get() -> T? { return this.value }
                    public func isNull() -> bool { return this.value == null }
                }
                a <- Box<int>(99)
                b <- Box("ok")
                h1 <- Holder<int>(null)
                h2 <- Holder<string>("x")
                h3 <- Holder<int>(7)
                PrintLine($"{a.get()},{b.get()}|{h1.get()},{h1.isNull()},{h2.get()},{h2.isNull()},{h3.get()},{h3.isNull()}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "99,ok|null,true,x,false,7,false\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-006-N1",
            FeatureIds = ["SYN-OOP-006"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Vec2 {
                    public x:int
                    public y:int
                    func init(x:int, y:int) -> void { this.x <- x; this.y <- y }
                    func _add(other:Vec2) -> Vec2 { return Vec2(this.x + other.x, this.y + other.y) }
                    func _eq(other:Vec2) -> bool { return this.x == other.x and this.y == other.y }
                    func _neg() -> Vec2 { return Vec2(-this.x, -this.y) }
                    func _getitem(idx:int) -> int { if idx == 0 { return this.x } return this.y }
                    func _setitem(idx:int, val:int) -> void { if idx == 0 { this.x <- val } else { this.y <- val } }
                }
                class Wrap<T> {
                    public v:T
                    func init(x:T) -> void { this.v <- x }
                    func _add(other:Wrap<T>) -> int { return 1 }
                }
                v1 <- Vec2(1, 2)
                v2 <- Vec2(3, 4)
                v3 <- v1 + v2
                vNeg <- -v3
                same <- v1 == Vec2(1, 2)
                different <- v1 != v2
                v3[0] <- 40
                g <- Wrap<int>(3) + Wrap<int>(4)
                PrintLine($"{v3.x},{v3.y},{vNeg.x},{vNeg.y},{v3[0]},{v3[1]},{same},{different},{g}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "40,6,-4,-6,40,6,true,true,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-007-N1",
            FeatureIds = ["SYN-OOP-007"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                enum Color {
                    Red,
                    Green,
                    Blue
                }
                enum HttpStatus {
                    OK <- 200,
                    Created <- 201
                }
                enum Priority {
                    Low,
                    Medium <- 5,
                    High
                }
                c <- Color.Green
                s <- HttpStatus.OK
                p <- Priority.High
                same <- c == Color.Green
                diff <- c != Color.Red
                kind <- Type(c)
                PrintLine($"{Color.Red},{c},{Color.Blue},{s},{Priority.Low},{Priority.Medium},{p},{kind},{same},{diff}")
                """,
            ObservedGlobals = ["same"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "0,1,2,200,0,5,6,Int,true,true\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["same"] = ObservedValue.Bool(true)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-007-E1",
            FeatureIds = ["SYN-OOP-007"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                enum Bad {
                    _,
                    Ok
                }
                PrintLine(Bad.Ok)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR",
                messageContains: ["弃元"])
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ClassContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ClassSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
