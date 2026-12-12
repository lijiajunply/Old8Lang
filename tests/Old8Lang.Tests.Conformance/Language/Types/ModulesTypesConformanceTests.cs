using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 模块导入、extern、类型注解与显式转换语法族（SYN-MOD-001..006）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class ModulesTypesConformanceTests
{
    private static string NativeLibcName =>
        OperatingSystem.IsWindows() ? "msvcrt.dll" :
        OperatingSystem.IsMacOS() ? "libc.dylib" : "libc.so.6";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-N1",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:normal", "SYN-MOD-001:stdlib_and_file_import", "SYN-MOD-001:alias_and_selective_import"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import "./modhelper.old8"
                import { helpDouble } from "./modhelper.old8"
                import Math
                import "Csv" as csv
                a <- helpDouble(5)
                b <- Math.Factorial(5)
                parts <- csv.ParseCsvLine("p,q,r")
                second <- helpDouble(2)
                PrintLine($"{a},{b},{parts.Length},{second}")
                """,
            SupportFiles = new Dictionary<string, string>
            {
                ["modhelper.old8"] = """
                    func helpDouble(x:int) -> int { return x * 2 }
                    helpValue <- 21
                    """
            },
            ObservedGlobals = ["a", "second"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "10,120,3,4\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(10),
                    ["second"] = ObservedValue.Int(4)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-E1",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:missing_module_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import "./missing_module.old8"
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "IMPORT_ERROR",
                messageContains: ["missing_module"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "IMPORT_ERROR",
                    messageContains: ["missing_module"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-002-N1",
            FeatureIds = ["SYN-MOD-002"],
            ScenarioIds = ["SYN-MOD-002:normal", "SYN-MOD-002:single_selective_wildcard_alias"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                extern "Old8LangLib" MathLib Sqrt csqrt
                extern "Old8LangLib" MathLib { Factorial }
                extern "C#:System" Math {
                    func Pow(x:double, y:double) -> double as Power,
                    func Sqrt(x:double) -> double as Sq
                }
                a <- csqrt(25.0)
                b <- Factorial(5)
                c <- Power(2.0, 8.0)
                d <- Sq(81.0)
                PrintLine($"{a},{b},{c},{d}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5,120,256,9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-002-E1",
            FeatureIds = ["SYN-MOD-002"],
            ScenarioIds = ["SYN-MOD-002:missing_assembly_or_method_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                extern "NoSuchAssembly.dll" GhostLib Nope ghost
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "IMPORT_ERROR",
                messageContains: ["NoSuchAssembly"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "IMPORT_ERROR",
                    messageContains: ["NoSuchAssembly"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "IO_ERROR",
                    messageContains: ["NoSuchAssembly"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-003-N1",
            FeatureIds = ["SYN-MOD-003"],
            ScenarioIds = ["SYN-MOD-003:normal", "SYN-MOD-003:calling_conventions", "SYN-MOD-003:block_and_alias", "SYN-MOD-003:platform_env_dependent"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = $$"""
                extern "{{NativeLibcName}}" func abs(x:int) -> int as cabs
                extern "{{NativeLibcName}}" cdecl {
                    func abs(x:int) -> int as cabs2
                }
                a <- cabs(-5)
                b <- cabs2(-9)
                PrintLine($"{a},{b}")
                """,
            EnvironmentDependencies = ["native_c_abi"],
            CommonExpectation = ModeExpectation.Success(stdout: "5,9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-003-E1",
            FeatureIds = ["SYN-MOD-003"],
            ScenarioIds = ["SYN-MOD-003:missing_dll_or_symbol_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = $"""
                extern "{NativeLibcName}" func definitely_not_a_symbol_98765() -> int
                x <- definitely_not_a_symbol_98765()
                PrintLine(x)
                """,
            EnvironmentDependencies = ["native_c_abi"],
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["definitely_not_a_symbol_98765"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "RUNTIME_ERROR",
                    messageContains: ["definitely_not_a_symbol_98765"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "METHOD_NOT_FOUND_ERROR",
                    messageContains: ["definitely_not_a_symbol_98765"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-004-N1",
            FeatureIds = ["SYN-MOD-004"],
            ScenarioIds = ["SYN-MOD-004:normal_when_env_ready", "SYN-MOD-004:il_explicit_rejection"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                extern "pymodule:math" {
                    func sqrt(x:double) -> double
                }
                a <- sqrt(9.0)
                PrintLine(a)
                """,
            EnvironmentDependencies = ["python_runtime"],
            CommonExpectation = ModeExpectation.Success(stdout: "3\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["不支持 IL 模式"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-N1",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:normal", "SYN-MOD-005:nullable_value_and_ref_null_contract", "SYN-MOD-005:union_and_intersection_null_contract", "SYN-MOD-005:generic_collection_element_check"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a:int <- 1
                b:int? <- null
                c:string? <- "x"
                d:int|string <- "u"
                e:int|string <- 3
                f:int|string <- null
                items:list<int> <- {1, 2, 3}
                m:dict<string, int> <- {"a": 1, "b": 2}
                func describe(x:int|string) -> string { return x.ToStr() }
                mv <- m["a"]
                j1 <- describe(7)
                j2 <- describe("z")
                PrintLine($"{a},{b},{c},{d},{e},{f},{items.Count()},{mv},{j1},{j2}")
                """,
            ObservedGlobals = ["a", "b", "d", "items"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,null,x,u,3,null,3,1,7,z\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(1),
                    ["b"] = ObservedValue.Null(),
                    ["d"] = ObservedValue.String("u"),
                    ["items"] = ObservedValue.List(ObservedValue.Int(1), ObservedValue.Int(2), ObservedValue.Int(3))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-E1",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:generic_collection_element_check"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                items:list<int> <- {1, "x", 3}
                PrintLine(items.Count())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["列表元素类型不匹配"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["列表元素类型不匹配"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    exceptionTypeName: "VmException",
                    messageContains: ["类型不匹配"],
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-006-N1",
            FeatureIds = ["SYN-MOD-006"],
            ScenarioIds = ["SYN-MOD-006:normal", "SYN-MOD-006:primitive_conversions", "SYN-MOD-006:dict_to_class_conversion", "SYN-MOD-006:precedence_between_mul_and_add"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Point {
                    public x:int <- 0
                    public y:int <- 0
                }
                a <- 123
                b <- a as double
                c <- b as string
                d <- "42" as int
                e <- true as string
                fields <- {"x": 7, "y": 8}
                p <- fields as Point
                prec <- 2 + 3 as double
                r <- 2 * 3 as string
                px <- p.x
                py <- p.y
                PrintLine($"{b},{c},{d},{e},{px},{py},{prec},{r}")
                """,
            ObservedGlobals = ["d", "px", "py"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "123,123,42,True,7,8,5,6\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["d"] = ObservedValue.Int(42),
                    ["px"] = ObservedValue.Int(7),
                    ["py"] = ObservedValue.Int(8)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-006-E1",
            FeatureIds = ["SYN-MOD-006"],
            ScenarioIds = ["SYN-MOD-006:invalid_conversion_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                x <- "abc" as int
                PrintLine(x)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "FORMAT_ERROR",
                messageContains: ["abc"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "CAST_ERROR",
                    messageContains: ["abc"],
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-N2",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-MOD-001:nested_and_repeated_import_idempotent"],
            SourceCode = """
                import "./a.old8"
                import "./modprint.old8"
                import "./modprint.old8"
                PrintLine(af(2).ToStr())
                PrintLine("main")
                """,
            SupportFiles = new Dictionary<string, string>
            {
                ["a.old8"] = """
                    import "./b.old8"
                    func af(x:int) -> int { return bf(x) + 1 }
                    """,
                ["b.old8"] = """
                    func bf(x:int) -> int { return x * 10 }
                    """,
                ["modprint.old8"] = """
                    PrintLine("loaded")
                    """
            },
            CommonExpectation = ModeExpectation.Success(stdout: "loaded\n21\nmain\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 对重复 import 不幂等，模块体被执行两次。
                [ExecutionMode.Il] = ModeExpectation.Success(
                    stdout: "loaded\nloaded\n21\nmain\n",
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-002-N2",
            FeatureIds = ["SYN-MOD-002"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-MOD-002:single_selective_wildcard_alias"],
            SourceCode = """
                extern "Old8LangLib" MathLib *
                PrintLine(Sqrt(16.0).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "4\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-002-E2",
            FeatureIds = ["SYN-MOD-002"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-MOD-002:missing_assembly_or_method_negative"],
            SourceCode = """
                extern "Old8LangLib" MathLib NoSuchFn fnx
                y <- fnx(1)
                PrintLine(y.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["NoSuchFn", "MathLib"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 在编译期解析托管库方法。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["NoSuchFn", "MathLib"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "METHOD_NOT_FOUND_ERROR",
                    messageContains: ["NoSuchFn"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-E2",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-MOD-005:type_mismatch_negative"],
            SourceCode = """
                x:int <- "s"
                PrintLine(x.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["类型不匹配"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 以 VmException 报告赋值类型不符，不带语言错误码。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    exceptionTypeName: "VmException",
                    messageContains: ["类型不匹配"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-N2",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-MOD-005:normal", "SYN-MOD-005:union_and_intersection_null_contract"],
            SourceCode = """
                func process(x:int|string) -> string { return "V:" + x.ToStr() }
                func combine(a:int|string, b:bool|double) -> string { return a.ToStr() + "-" + b.ToStr() }
                func getValue(flag:bool) -> int|string {
                    if flag { return 456 } else { return "text" }
                }
                class Container {
                    public data: int|string|bool
                    func init(v:int|string|bool) { this.data <- v }
                    func setData(v:int|string|bool) -> void { this.data <- v }
                    func getData() -> int|string|bool { return this.data }
                }
                a:int <- 1
                b:string <- "s"
                u1:int|string <- a
                u2:int|string <- b
                n:int?|string? <- null
                nu:int?|string? <- 789
                nu2:int?|string? <- "world"
                u3:int|string <- 123
                back:int <- u3
                c1 <- Container(123)
                c2 <- Container("hello")
                c3 <- Container(true)
                c1.setData("updated")
                r1 <- process(123)
                r2 <- process("hello")
                r3 <- combine(123, true)
                r4 <- combine("hello", 3.14)
                r5 <- getValue(true)
                r6 <- getValue(false)
                PrintLine($"{u1},{u2},{n},{nu},{nu2},{back}|{r1},{r2},{r3},{r4},{r5},{r6}|{c1.data},{c2.getData()},{c3.data}")
                func processArray(arr:array<int | string>) -> int {
                    count <- 0
                    for item in arr {
                        count <- count + 1
                    }
                    return count
                }
                func processValue(value:int | string) -> string {
                    if value is int {
                        doubled <- value * 2
                        return "Doubled: " + doubled.ToStr()
                    } else {
                        return "Uppercase: " + value.ToUpper()
                    }
                }
                arr <- [1, "two", 3, "four"]
                arrCount <- processArray(arr)
                g1 <- processValue(21)
                g2 <- processValue("hello")
                d:dict<string, int|string> <- {"a": 1, "b": "two"}
                dv <- d["b"]
                mixed:list<int|string> <- {1, "two", 3}
                mv <- mixed[1]
                PrintLine($"{arrCount}|{g1},{g2}|{dv}|{mv}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,s,null,789,world,123|V:123,V:hello,123-true,hello-3.14,456,text|updated,hello,true\n4|Doubled: 42,Uppercase: HELLO|two|two\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-N3",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-MOD-005:normal", "SYN-MOD-005:union_and_intersection_null_contract"],
            SourceCode = """
                interface IBase {
                    func baseMethod() -> string
                }
                interface IDerived1 extends IBase {
                    func derived1Method() -> string
                }
                interface IDerived2 extends IBase {
                    func derived2Method() -> string
                }
                class ComplexImpl implements IDerived1, IDerived2 {
                    func baseMethod() -> string {
                        return "Base"
                    }
                    func derived1Method() -> string {
                        return "Derived1"
                    }
                    func derived2Method() -> string {
                        return "Derived2"
                    }
                }
                interface IDrawable {
                    func draw() -> string
                }
                interface IResizable {
                    func resize(width:int, height:int) -> string
                }
                interface IRotatable {
                    func rotate(angle:int) -> string
                }
                class Shape implements IDrawable, IResizable, IRotatable {
                    public name:string
                    func init(n:string) {
                        name <- n
                    }
                    func draw() -> string {
                        return "Drawing " + name
                    }
                    func resize(width:int, height:int) -> string {
                        return name + " resized to " + width.ToStr() + "x" + height.ToStr()
                    }
                    func rotate(angle:int) -> string {
                        return name + " rotated by " + angle.ToStr() + " degrees"
                    }
                }
                interface IA {
                    func methodA() -> string
                }
                class PartialImpl implements IA {
                    func methodA() -> string {
                        return "Method A"
                    }
                }
                interface IProcessor {
                    func process() -> string
                }
                class StringProcessor implements IProcessor {
                    public data:string
                    func init(d:string) {
                        data <- d
                    }
                    func process() -> string {
                        return "Processed: " + data
                    }
                }
                class IntProcessor implements IProcessor {
                    public data:int
                    func init(d:int) {
                        data <- d
                    }
                    func process() -> string {
                        return "Processed: " + data.ToStr()
                    }
                }
                baseObj <- ComplexImpl()
                b <- baseObj.baseMethod()
                d1 <- baseObj.derived1Method()
                d2 <- baseObj.derived2Method()
                shape <- Shape("Rectangle")
                sd <- shape.draw()
                sr <- shape.resize(100, 200)
                srt <- shape.rotate(45)
                pi <- PartialImpl()
                pa <- pi.methodA()
                processor1: StringProcessor | IntProcessor <- StringProcessor("Hello")
                pr1 <- processor1.process()
                processor2: StringProcessor | IntProcessor <- IntProcessor(42)
                pr2 <- processor2.process()
                PrintLine($"{b},{d1},{d2}|{sd}|{sr}|{srt}|{pa}|{pr1},{pr2}")
                interface IEmpty1 {
                }
                interface IEmpty2 {
                }
                class EmptyImpl implements IEmpty1, IEmpty2 {
                    public value: int
                    func init(v: int) {
                        value <- v
                    }
                    func getValue() -> int {
                        return value
                    }
                }
                emptyImpl <- EmptyImpl(42)
                emptyValue <- emptyImpl.getValue()
                emptyList:list<IEmpty1> <- {emptyImpl}
                PrintLine($"{emptyValue},{emptyList.Count()}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "Base,Derived1,Derived2|Drawing Rectangle|Rectangle resized to 100x200|Rectangle rotated by 45 degrees|Method A|Processed: Hello,Processed: 42\n42,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-N4",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-MOD-005:normal", "SYN-MOD-005:generic_collection_element_check"],
            SourceCode = """
                class Person {
                    public name:string
                    public age:int
                }
                class Wrapper<T> {
                    public value:T
                    func init(v:T) {
                        this.value <- v
                    }
                    func unwrap() -> T {
                        return this.value
                    }
                }
                class Box<T> {
                    public value:T
                    func init(v:T) {
                        this.value <- v
                    }
                    func get() -> T {
                        return this.value
                    }
                }
                class Pair<A, B> {
                    public first:A
                    public second:B
                    func init(a:A, b:B) {
                        this.first <- a
                        this.second <- b
                    }
                }
                class Holder {
                    private items:list<int>
                    func setItems(v:list<int>) -> void {
                        this.items <- v
                    }
                    func count() -> int {
                        return this.items.Count()
                    }
                }
                func process(items:list<int>) -> int {
                    return items.Count()
                }
                func getNumbers() -> list<int> {
                    return {1, 2, 3}
                }
                items:list<int> <- {1, 2, 3, 4, 5}
                arr:array<int> <- [10, 20, 30]
                ages:dict<string, int> <- {"Alice": 30, "Bob": 25}
                matrix:list<list<int>> <- {{1,2},{3,4},{5,6}}
                groups:dict<string, list<int>> <- {"even": {2,4,6}, "odd": {1,3,5}}
                alice <- Person()
                alice.name <- "Alice"
                alice.age <- 30
                bob <- Person()
                bob.name <- "Bob"
                bob.age <- 25
                people:list<Person> <- {alice, bob}
                inner <- Box<int>(77)
                outer <- Box<Box<int>>(inner)
                pair <- Pair<Box<int>, Box<string>>(Box<int>(10), Box<string>("ten"))
                h <- Holder()
                h.setItems({7,8,9})
                aliceAge <- ages["Alice"]
                evenFirst <- groups["even"][0]
                oddSecond <- groups["odd"][1]
                deep <- outer.get().get()
                pf <- pair.first.get()
                ps <- pair.second.get()
                cnt <- process({4,5})
                gn <- getNumbers().Count()
                hc <- h.count()
                pname <- people[0].name
                m00 <- matrix[0][0]
                m10 <- matrix[1][0]
                PrintLine($"{items[0]},{items.Count()}|{arr[0]},{arr.Length}|{aliceAge}|{m00},{m10}|{evenFirst},{oddSecond}|{people.Count()},{pname}|{deep},{pf},{ps}|{cnt},{gn},{hc}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,5|10,3|30|1,3|2,3|2,Alice|77,10,ten|2,3,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-006-N2",
            FeatureIds = ["SYN-MOD-006"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-MOD-006:normal", "SYN-MOD-006:primitive_conversions"],
            SourceCode = """
                a <- 123
                b <- a as double
                c <- b as string
                d <- "42" as int
                e <- true as string
                bt <- true as int
                bf <- false as int
                z0 <- 0 as bool
                z5 <- 5 as bool
                sd <- "3.5" as double
                ds <- 2.5 as string
                ns <- null as string
                ca <- "A" as char
                cs <- 'Z' as string
                arr <- [1,2,3]
                asList <- arr as list
                lst <- {4,5}
                asArr <- lst as array
                chain <- ((123 as string) as double) as int
                func convStr(s:string) -> int {
                    return s as int
                }
                func convDouble(v:double) -> string {
                    return (v as int).ToStr()
                }
                r1 <- convStr("456")
                r2 <- convDouble(3.14)
                PrintLine($"{b},{c},{d},{e},{bt},{bf},{z0},{z5},{sd},{ds},{ns},{ca},{cs}|{asList.Count()},{asList[2]},{asArr.Length},{chain}|{r1},{r2}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "123,123,42,True,1,0,false,true,3.5,2.5,null,A,Z|3,3,2,123|456,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-006-D1",
            FeatureIds = ["SYN-MOD-006"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-MOD-006:primitive_conversions"],
            SourceCode = """
                x <- 42.7
                y <- x as int
                z <- 3.7 as int
                PrintLine($"{y},{z}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,3\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 的 double 转 int 按四舍五入而非截断（changes/Todo.md）。
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "43,4\n",
                    differenceDocAnchor: "changes/Todo.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-N5",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:normal", "SYN-MOD-005:nullable_value_and_ref_null_contract"],
            ScenarioKind = ScenarioKind.SideEffect,
            // 全局与字段的 int 槽位拒绝 null 写入且保留旧值；错误可在赋值处被同层 try/catch 捕获。
            SourceCode = """
                func getNull() -> object {
                    return null
                }

                g:int <- 5

                func clearG() -> void {
                    g <- null
                }

                try {
                    clearG()
                } catch (e) {
                    PrintLine("write-rejected")
                }
                PrintLine((g ?? -1).ToStr())

                class C {
                    public x:int <- 5
                    func tryClear() -> string {
                        res <- "no-throw"
                        try {
                            x <- getNull()
                        } catch (e) {
                            res <- "caught:" + x.ToStr()
                        }
                        return res
                    }
                }

                PrintLine(C().tryClear())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "write-rejected\n5\ncaught:5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-E3",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:type_mismatch_negative"],
            ScenarioKind = ScenarioKind.Error,
            // 动态 null 写入带注解局部/闭包/字段时，四种写入路径都报「类型不匹配」。
            SourceCode = """
                func getNull() -> object {
                    return null
                }

                n <- 0
                m <- 0

                try {
                    x:int <- getNull()
                } catch (e) {
                    n <- n + 1
                    if e.ToStr().Contains("类型不匹配") { m <- m + 1 }
                }

                func t1() -> void {
                    y:int <- 5
                    y <- getNull() ?? getNull()
                    PrintLine(y)
                }
                try { t1() } catch (e) {
                    n <- n + 1
                    if e.ToStr().Contains("类型不匹配") { m <- m + 1 }
                }

                func f() -> int {
                    z:int <- 5
                    g <- () -> { z <- getNull() }
                    g()
                    return z
                }
                try { f() } catch (e) {
                    n <- n + 1
                    if e.ToStr().Contains("类型不匹配") { m <- m + 1 }
                }

                class C5 {
                    public w:int <- 5
                    func Clear() -> void {
                        w <- getNull()
                    }
                }
                try { C5().Clear() } catch (e) {
                    n <- n + 1
                    if e.ToStr().Contains("类型不匹配") { m <- m + 1 }
                }

                PrintLine(n.ToStr() + "," + m.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "4,4\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-E4",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:type_mismatch_negative"],
            ScenarioKind = ScenarioKind.Error,
            // 全值类型联合 int|double 不接受 null。
            SourceCode = """
                x:int|double <- null
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["类型不匹配"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 以 VmException 报告赋值类型不符，不带语言错误码。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    exceptionTypeName: "VmException",
                    messageContains: ["类型不匹配"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-E5",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:type_mismatch_negative"],
            ScenarioKind = ScenarioKind.Error,
            // 未知类型名的注解按值类型处理，同样拒绝 null。
            SourceCode = """
                y:NonExistentType <- null
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["类型不匹配"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 以 VmException 报告赋值类型不符，不带语言错误码。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    exceptionTypeName: "VmException",
                    messageContains: ["类型不匹配"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-N6",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:normal", "SYN-MOD-005:generic_collection_element_check"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Person {
                    public name:string
                    public age:int
                }

                class Product {
                    public name:string
                    public price:double
                }

                class TaskClass {
                    public id:int
                    public title:string
                }

                class Student {
                    public name:string
                    public score:int
                }

                func countInts(items:list<int>) -> int {
                    return items.Count()
                }

                func getNumbers() -> list<int> {
                    return {1, 2, 3}
                }

                func countStudents(students:list<Student>) -> int {
                    return students.Count()
                }

                empty:list<int> <- {}
                intList:list<int> <- {1, 2, 3}
                stringList:list<string> <- {"a", "b", "c"}
                doubleList:list<double> <- {1.5, 2.5, 3.5}
                boolList:list<bool> <- {true, false, true}
                listTotal <- intList.Count() + stringList.Count() + doubleList.Count() + boolList.Count()

                intArray:array<int> <- [1, 2, 3, 4, 5]
                stringArray:array<string> <- ["Alice", "Bob"]
                arrayLength <- intArray.Length
                arrayTotal <- intArray[0] + stringArray.Length

                ages:dict<string, int> <- {"Alice": 30, "Bob": 25}
                stringIntDict:dict<string, int> <- {"a": 1, "b": 2}
                intStringDict:dict<int, string> <- {1: "one", 2: "two"}
                dictTotal <- stringIntDict["a"] + intStringDict.Count()

                matrix:list<list<int>> <- {{1, 2}, {3, 4}, {5, 6}}
                groups:dict<string, list<int>> <- {"even": {2, 4, 6}, "odd": {1, 3, 5}}
                arrays:list<array<int>> <- {[1, 2], [3, 4], [5, 6]}
                nestedTotal <- matrix[0][0] + matrix[1][0]
                groupsTotal <- groups["even"][0] + groups["odd"][1]
                arraysTotal <- arrays[0][0] + arrays[1][1]

                myList:list<int> <- {1, 2, 3}
                numbers <- getNumbers()
                paramCount <- countInts(myList)
                returnCount <- numbers.Count()

                plainItems <- {1, 2, 3}
                plainArr <- [10, 20, 30]
                plainTotal <- plainItems[1] + plainArr[2]

                alice <- Person()
                alice.name <- "Alice"
                alice.age <- 30
                bob <- Person()
                bob.name <- "Bob"
                bob.age <- 25
                people:list<Person> <- {alice, bob}

                apple <- Product()
                apple.name <- "Apple"
                apple.price <- 1.5
                banana <- Product()
                banana.name <- "Banana"
                banana.price <- 2.0
                products:array<Product> <- [apple, banana]

                task1 <- TaskClass()
                task1.id <- 1
                task1.title <- "Task 1"
                task2 <- TaskClass()
                task2.id <- 2
                task2.title <- "Task 2"
                taskGroups:dict<string, list<TaskClass>> <- {"todo": {task1, task2}}
                todoTasks <- taskGroups["todo"]

                student1 <- Student()
                student1.name <- "Alice"
                student1.score <- 95
                student2 <- Student()
                student2.name <- "Bob"
                student2.score <- 88
                students:list<Student> <- {student1, student2}

                PrintLine(empty.Count().ToStr() + "|" + listTotal.ToStr() + "|" + arrayLength.ToStr() + "|" + arrayTotal.ToStr())
                PrintLine(ages["Alice"].ToStr() + "|" + dictTotal.ToStr() + "|" + nestedTotal.ToStr() + "|" + groupsTotal.ToStr() + "|" + arraysTotal.ToStr())
                PrintLine(paramCount.ToStr() + "|" + returnCount.ToStr() + "|" + plainTotal.ToStr() + "|" + people.Count().ToStr())
                PrintLine(products.Length.ToStr() + "|" + todoTasks.Count().ToStr() + "|" + countStudents(students).ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "0|12|5|3\n30|3|4|5|5\n3|3|32|2\n2|2|2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-N7",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func intToDouble() -> string {
                    x:double <- 1.0
                    x <- 2
                    return x.ToStr()
                }

                func doubleFromIntLiteral() -> int {
                    x:double <- 1
                    return x
                }

                func takeDouble(x:double) -> string {
                    return x.ToStr()
                }

                PrintLine(intToDouble())
                PrintLine(doubleFromIntLiteral().ToStr())
                PrintLine(takeDouble(1))

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2\n1\n1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-N3",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:normal", "SYN-MOD-001:stdlib_and_file_import", "SYN-MOD-001:alias_and_selective_import"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import "Math"
                import "Math" as m
                import { Sqrt } from "Math"
                func root(x:int) -> double { return Sqrt(x) }
                func nroot(x:int) -> double { return m.Sqrt(x) }
                a <- Math.Pow(baseValue: 2, exponent: 3)
                b <- Math.Pow(exponent: 2, baseValue: 3)
                PrintLine("a=" + a.ToStr() + ",b=" + b.ToStr())
                PrintLine("r=" + root(16).ToStr() + ",n=" + nroot(25).ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "a=8,b=9\nr=4,n=5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-N4",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:normal", "SYN-MOD-001:alias_and_selective_import"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import * from "./wildmod.old8"
                PrintLine("r=" + MathUtils.add(3, 4).ToStr())
                PrintLine("h=" + helperFunction())

                """,
            SupportFiles = new Dictionary<string, string>
            {
                ["wildmod.old8"] = """
                    class MathUtils {
                        public static func add(a:int, b:int) -> int { return a + b }
                    }
                    func helperFunction() -> string { return "Helper function" }

                    """
            },
            CommonExpectation = ModeExpectation.Success(stdout: "r=7\nh=Helper function\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-N5",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:normal", "SYN-MOD-001:alias_and_selective_import"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import alpha, beta from "./forms.old8"
                import { Calculator } from "./forms.old8"
                c <- Calculator()
                PrintLine("a=" + alpha().ToStr() + ",b=" + beta().ToStr() + ",c=" + c.add(3, 4).ToStr())

                """,
            SupportFiles = new Dictionary<string, string>
            {
                ["forms.old8"] = """
                    func alpha() -> int { return 1 }
                    func beta() -> int { return 2 }
                    class Calculator {
                        public func add(a:int, b:int) -> int { return a + b }
                    }

                    """
            },
            CommonExpectation = ModeExpectation.Success(stdout: "a=1,b=2,c=7\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-N6",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:normal", "SYN-MOD-001:nested_and_repeated_import_idempotent"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import { deepFunction } from "./nested/submodule/module"
                PrintLine(deepFunction())

                """,
            SupportFiles = new Dictionary<string, string>
            {
                ["nested/submodule/module.old8"] = """
                    func deepFunction() -> string { return "Deep import successful" }

                    """
            },
            CommonExpectation = ModeExpectation.Success(stdout: "Deep import successful\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-006-N3",
            FeatureIds = ["SYN-MOD-006"],
            ScenarioIds = ["SYN-MOD-006:normal", "SYN-MOD-006:dict_to_class_conversion"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import { Tick } from "./castmod.old8"
                fields <- {"first": 5, "second": 6}
                t <- fields as Tick
                PrintLine("sum=" + t.sum().ToStr())

                """,
            SupportFiles = new Dictionary<string, string>
            {
                ["castmod.old8"] = """
                    class Tick {
                        public first:int <- 1
                        public second:int <- 2
                        func sum() -> int { return this.first + this.second }
                    }

                    """
            },
            CommonExpectation = ModeExpectation.Success(stdout: "sum=11\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-006-N4",
            FeatureIds = ["SYN-MOD-006"],
            ScenarioIds = ["SYN-MOD-006:primitive_conversion_methods"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                s1 <- "100".ToInt()
                s2 <- "-50".ToInt()
                s3 <- "123.456".ToDouble()
                s4 <- "1.23e4".ToDouble()
                s5 <- "true".ToBool()
                s6 <- "False".ToBool()
                b1 <- true.ToDouble()
                b2 <- false.ToInt()
                c1 <- 'A'.ToInt()
                iv <- 42
                i1 <- iv.ToStr()
                dv <- 3.5
                d1 <- dv.ToStr()
                l1 <- [1,2,3].ToList()
                a1 <- {4,5}.ToArray()
                PrintLine($"{s1},{s2},{s3},{s4},{s5},{s6},{b1},{b2},{c1},{i1},{d1},{l1.Count()},{a1.Length}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "100,-50,123.456,12300,true,false,1,0,65,42,3.5,3,2\n")
        },
    ];

    /// <summary>
    /// 环境门控用例（如 Python 运行时）不进入默认 Theory；缺失环境时列入 test.md 的未执行清单。
    /// </summary>
    public static IReadOnlyList<ConformanceCase> ExecutableCases { get; } =
        Cases.Where(c => c.EnvironmentDependencies.All(d => DefaultEnvironmentProbe.Instance.IsAvailable(d)))
            .ToList();

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(ExecutableCases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ModuleTypeContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void EnvironmentGatedCases_DeclareDependenciesAndRejections()
    {
        var pythonCase = Assert.Single(Cases.Where(c => c.FeatureIds.Contains("SYN-MOD-004")));
        Assert.Contains("python_runtime", pythonCase.EnvironmentDependencies);
        Assert.True(pythonCase.ModeOverrides.ContainsKey(ExecutionMode.Il));
        Assert.All(Cases.Where(c => c.EnvironmentDependencies.Count > 0),
            c => Assert.NotEmpty(c.EnvironmentDependencies));
    }

    [Fact]
    public void ModuleTypeSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
