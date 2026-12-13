using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 冒号继承列表（class A : Base, I, M）三模式行为契约测试，含 VM 字节码往返与错误校验。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class ColonInheritanceConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL1",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            SourceCode = """
                class ForwardChild : Drawable, Logger, Base {
                    public func draw() -> string {
                        return "Forward:" + super.greet()
                    }
                }
                class Base {
                    public tag:string <- "base"
                    public func greet() -> string {
                        return "hi-" + this.tag
                    }
                }
                interface Drawable {
                    func draw() -> string
                }
                mixin Logger {
                    public count:int <- 0
                    public func log(m:string) -> string {
                        this.count <- this.count + 1
                        return this.count.ToStr() + ":" + m
                    }
                    public func who() -> string { return "Logger" }
                }
                mixin Serializer {
                    public func ser() -> string { return "ok" }
                    public func who() -> string { return "Serializer" }
                }
                class ColonFull : Base, Drawable, Logger, Serializer {
                    public func draw() -> string {
                        return "Full:" + super.greet()
                    }
                }
                class LegacyFull extends Base implements Drawable with Logger, Serializer {
                    public func draw() -> string {
                        return "Full:" + super.greet()
                    }
                }
                class OnlyI : Drawable {
                    public func draw() -> string { return "only-i" }
                }
                class MixAB : Logger, Serializer {}
                class MixBA : Serializer, Logger {}

                c1 <- ColonFull()
                c2 <- ColonFull()
                l1 <- LegacyFull()
                fc <- ForwardChild()
                oi <- OnlyI()
                ab <- MixAB()
                ba <- MixBA()

                eq <- c1.draw() == l1.draw() && c1.ser() == l1.ser() && c1.who() == l1.who()
                PrintLine(c1.draw() + "|" + c1.log("a") + "|" + c1.log("b") + "|" + c2.log("c") + "|" + fc.draw() + "|" + oi.draw() + "|" + ab.who() + "|" + ba.who() + "|" + eq.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "Full:hi-base|1:a|2:b|1:c|Forward:hi-base|only-i|Serializer|Logger|true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL2-GEN",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            SourceCode = """
                class Box<T> {
                    public item:T
                    public func init(v:T) -> void {
                        this.item <- v
                    }
                    public func get() -> T {
                        return this.item
                    }
                }
                interface Describable {
                    func desc() -> string
                }
                mixin TagMixin {
                    public func prefix() -> string { return "tag:" }
                }
                class NamedBox<T> where T: struct : Box<T>, Describable, TagMixin {
                    public label:string <- ""
                    public func init(v:T, l:string) -> void {
                        super.init(v)
                        this.label <- l
                    }
                    public func desc() -> string {
                        return this.prefix() + this.label + "=" + this.get().ToStr()
                    }
                }
                nb <- NamedBox<int>(42, "num")
                PrintLine(nb.desc())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "tag:num=42\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL3-NESTED",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Base {
                    public func baseVal() -> int { return 10 }
                }
                mixin PlusMixin {
                    public func addOne(x:int) -> int { return x + 1 }
                }
                class Outer {
                    class Inner : Base, PlusMixin {
                        public func run() -> int {
                            return this.addOne(this.baseVal())
                        }
                    }
                    public static func Make() -> Inner {
                        return Inner()
                    }
                }
                inner <- Outer.Make()
                PrintLine(inner.run().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "11\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL4-IMPORT",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SupportFiles = new Dictionary<string, string>
            {
                ["colon_base_mod.old8"] = """
                    class ModBase {
                        public func greet() -> string { return "mod-base" }
                    }
                    interface ModDrawable {
                        func draw() -> string
                    }
                    mixin ModLogger {
                        public func log(s:string) -> string { return "mod:" + s }
                    }
                    """
            },
            SourceCode = """
                import "colon_base_mod"
                class Sub : ModBase, ModDrawable, ModLogger {
                    public func draw() -> string {
                        return this.log(super.greet())
                    }
                }
                s <- Sub()
                PrintLine(s.draw())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "mod:mod-base\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 既有行为：跨模块导入类在运行期 super 查找尚未合入全局类表，与旧 extends 写法一致。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "CLASS_NOT_FOUND_ERROR",
                    messageContains: ["ModBase"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL5-ERR-MULTIBASE",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class A {}
                class B {}
                class C : A, B {}
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["多个基类"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["多个基类"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["多个基类"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL6-ERR-DUP",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                interface I {}
                class C : I, I {}
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["重复"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["重复"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["重复"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL7-ERR-UNKNOWN",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class C : NoSuchType {}
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["未知类型"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["未知类型"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["未知类型"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL8-ERR-SELF",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class C : C {}
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["循环继承"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["循环继承"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["循环继承"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL9-ERR-NONINHERITABLE",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class C : int {}
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["不可作为"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["不可作为"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["不可作为"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-COL10-ERR-MIX",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Base {}
                interface I {}
                class C : Base implements I {}
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                messageContains: ["不能混写"])
        },
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ColonInheritanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ColonInheritanceSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
