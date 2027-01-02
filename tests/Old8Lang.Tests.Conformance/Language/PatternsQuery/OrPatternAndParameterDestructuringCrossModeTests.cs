using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.PatternsQuery;

/// <summary>W5：or 模式（|）与函数/Lambda 形参解构在三模式下的匹配、绑定校验与降级语义。</summary>
[Trait("Category", "Conformance")]
public class OrPatternAndParameterDestructuringCrossModeTests
{
    private static readonly ExecutionMode[] Modes =
    [
        ExecutionMode.Interpreter,
        ExecutionMode.Il,
        ExecutionMode.Vm
    ];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-PAT-007-N1", "SYN-PAT-007:normal", """
            union State {
                Empty
                Failed
                Ok(x: int)
                Err(x: int)
            }
            func classify(x) {
                return switch x {
                    case 1 | 2 | 3 -> "small"
                    case 4 | 5 -> "medium"
                    default -> "other"
                }
            }
            PrintLine(classify(1))
            PrintLine(classify(3))
            PrintLine(classify(5))
            PrintLine(classify(9))

            func text(x) {
                return switch x {
                    case "a" | "b" -> "ab"
                    case -1 | -2 -> "neg"
                    case null -> "null"
                    default -> "?"
                }
            }
            PrintLine(text("b"))
            PrintLine(text(-2))
            PrintLine(text(null))
            PrintLine(text("z"))

            func stateName(s) {
                return switch s {
                    case State.Empty | State.Failed -> "none"
                    case State.Ok(x) | State.Err(x) -> "val=" + x.ToStr()
                }
            }
            PrintLine(stateName(State.Empty))
            PrintLine(stateName(State.Failed))
            PrintLine(stateName(State.Ok(7)))
            PrintLine(stateName(State.Err(8)))

            func lists(xs) {
                return switch xs {
                    case [1, ..r] | [2, ..r] -> "starts:" + r.ToList().Count.ToStr()
                    default -> "no"
                }
            }
            PrintLine(lists([1, 9, 8]))
            PrintLine(lists([2]))
            PrintLine(lists([3, 1]))

            func nested(xs) {
                return switch xs {
                    case [1 | 2, State.Ok(3 | 4)] -> "hit"
                    case [1 | 2, State.Err(_)] -> "err"
                    default -> "no"
                }
            }
            PrintLine(nested([1, State.Ok(4)]))
            PrintLine(nested([2, State.Err(9)]))
            PrintLine(nested([3, State.Ok(4)]))

            func guard(n) {
                return switch n {
                    case 1 | 2 if n > 1 -> "two"
                    case 1 | 2 -> "one-two"
                    default -> "other"
                }
            }
            PrintLine(guard(1))
            PrintLine(guard(2))

            PrintLine(switch {"kind": "b", "value": 6} {
                case {kind: "a", value: v} | {kind: "b", value: v} -> v.ToStr()
                default -> "-"
            })

            if 3 is 1 | 2 | 3 { PrintLine("is-literal-yes") }
            if 4 is 1 | 2 | 3 { PrintLine("bad") } else { PrintLine("is-literal-no") }
            if State.Empty is State.Empty | State.Failed { PrintLine("is-union-yes") }
            if "hi" is int | string { PrintLine("is-type-yes") }
            if {"kind": "b"} is {kind: "a"} | {kind: "b"} { PrintLine("is-obj-yes") }
            if [1, 2] is [9, .._] | [1, .._] { PrintLine("is-list-yes") }
            if 5 is 1 | 2 | 9 { PrintLine("bad") } else { PrintLine("is-fallthrough") }
            """,
            "small\nsmall\nmedium\nother\nab\nneg\nnull\n?\nnone\nnone\nval=7\nval=8\n" +
            "starts:2\nstarts:0\nno\nhit\nerr\nno\none-two\ntwo\n6\n" +
            "is-literal-yes\nis-literal-no\nis-union-yes\nis-type-yes\nis-obj-yes\nis-list-yes\nis-fallthrough"),

        Contract.Error("SYN-PAT-007-E1", "SYN-PAT-007:negative_syntax", """
            union State {
                Ok(x: int)
                Err(y: int)
            }
            func f(s:State):int {
                return switch s {
                    case State.Ok(x) | State.Err(y) -> 1
                }
            }
            PrintLine(f(State.Ok(1)))
            """, code: "SYNTAX_ERROR", line: 7, stage: ExecutionStage.Parse),

        Contract.Error("SYN-PAT-007-E2", "SYN-PAT-007:negative_syntax", """
            if {"a": 1} is {a: v} | {b: w} { PrintLine("hit") }
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse),

        Contract.Error("SYN-PAT-007-E3", "SYN-PAT-007:negative_syntax", """
            r <- switch 1 {
                case 1 | x -> "hit"
                default -> "no"
            }
            PrintLine(r)
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-FN-011-N1", "SYN-FN-011:normal", """
            func dist((x1, y1), (x2, y2)) {
                dx <- x1 - x2
                dy <- y1 - y2
                return dx * dx + dy * dy
            }
            PrintLine(dist((1, 2), (4, 6)))

            func first((x, _)) { return x }
            PrintLine(first((7, 8)))

            func typedPair((x: int, y: int)) { return x * 10 + y }
            PrintLine(typedPair((2, 3)))

            class Person {
                public name:string
                public age:int
                func init(name:string, age:int) {
                    this.name <- name
                    this.age <- age
                }
            }

            func greet({name, age}) {
                return "Hi " + name + " (" + age.ToStr() + ")"
            }
            PrintLine(greet(Person("Ada", 36)))

            func alias({name: n, age: a}) { return n + ":" + a.ToStr() }
            PrintLine(alias(Person("Bob", 40)))

            func typedFields({name: string, age: int}) {
                return name + "=" + age.ToStr()
            }
            PrintLine(typedFields(Person("Cy", 25)))
            PrintLine(typedFields({"name": "Dict", "age": 5}))

            record Box(val: int) {}
            func unbox({val}) { return val * 2 }
            PrintLine(unbox(Box(7)))

            class Info {
                public city:string
                func init(city:string) { this.city <- city }
            }
            class User {
                public name:string
                public info:Info
                func init(name:string, info:Info) { this.name <- name; this.info <- info }
            }
            func nested({name: n, info: {city: c}}) { return n + "/" + c }
            PrintLine(nested(User("Dee", Info("Tokyo"))))

            func wild({name: _, age: a}) { return a }
            PrintLine(wild({"name": "N", "age": 12}))

            func nestedArr({nums: [a, b]}) { return a + b }
            PrintLine(nestedArr({"nums": [4, 5]}))

            func exprBody((a, b)) -> a * b
            PrintLine(exprBody((3, 4)))

            func withDefault((x, y) <- (8, 9)) { return x + y }
            PrintLine(withDefault())
            PrintLine(withDefault((1, 2)))

            func wholeAnn((x, y): tuple) { return x + y }
            PrintLine(wholeAnn((2, 5)))

            add <- ((a, b)) -> a + b
            PrintLine(add((5, 6)))

            usePerson <- ({name, age}) -> name + age.ToStr()
            PrintLine(usePerson(Person("Eve", 9)))

            func make((a, b)) { return () -> a + b }
            PrintLine(make((8, 9))())

            func arr([a, b, ..rest]) { return a + b + rest.Length }
            PrintLine(arr([1, 2, 3, 4]))
            func listDiscard([a, _, ..rest]) { return a + rest.Length }
            PrintLine(listDiscard([9, 8, 7, 6]))

            async func apair((a, b)) {
                await Task.Delay(1)
                return a + b
            }
            PrintLine(await apair((11, 12)))

            asyncAdd <- async ((a, b)) -> a + b
            PrintLine(await asyncAdd((15, 16)))

            class Calc {
                public func addPair((a, b)) { return a + b }
            }
            PrintLine(Calc().addPair((13, 14)))
            """,
            "25\n7\n23\nHi Ada (36)\nBob:40\nCy=25\nDict=5\n14\nDee/Tokyo\n12\n9\n12\n" +
            "17\n3\n7\n11\nEve9\n17\n5\n11\n23\n31\n27"),

        Contract.Error("SYN-FN-011-E1", "SYN-FN-011:negative_syntax", """
            func bad((x, x)) { return x }
            PrintLine(bad((1, 2)))
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse),

        Contract.Error("SYN-FN-011-E2", "SYN-FN-011:negative_syntax", """
            func bad((x, y), x) { return x }
            PrintLine(bad((1, 2), 3))
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse),

        Contract.Error("SYN-FN-011-E3", "SYN-FN-011:negative_syntax", """
            func bad((1, x)) { return x }
            PrintLine(bad((1, 2)))
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-FN-011-N2", "SYN-FN-011:boundary", """
            func typedPair((x: int, y: int)) { return x + y }
            try { typedPair((1, "a")) } catch e { PrintLine(e.GetType()) }
            func typedObj({age: int}) { return age }
            try { typedObj({"age": "no"}) } catch e { PrintLine(e.GetType()) }
            """, "TypeError\nTypeError"),

        Contract.Ok("SYN-PAT-007-N2", "SYN-PAT-007:boundary", """
            func classify(x) {
                return switch x {
                    case [1 | 2, ..r] -> "list"
                    case {kind: "a" | "b"} -> "obj"
                    case -1 | -2 -> "neg"
                    default -> "none"
                }
            }
            PrintLine(classify([2, 9]))
            PrintLine(classify({"kind": "b"}))
            PrintLine(classify(-2))
            PrintLine(classify(null))
            if 10 is int | string { PrintLine("type") }
            if null is null | int { PrintLine("null") }
            if "x" is "a" | "x" { PrintLine("lit") }
            """, "list\nobj\nneg\nnone\ntype\nnull\nlit"),

        Contract.Ok("SYN-PAT-007-N3", "SYN-PAT-007:normal", """
            func typedText(x) {
                return switch x {
                    case a:int | a:string -> a.ToStr()
                    default -> "other"
                }
            }
            PrintLine(typedText(7))
            PrintLine(typedText("hi"))
            PrintLine(typedText(null))
            if 9 is a:int | a:string { PrintLine(a + 1) }
            if "ok" is a:int | a:string { PrintLine("is:" + a) }
            if null is a:int | a:string { PrintLine("bad") } else { PrintLine("no") }
            """, "7\nhi\nother\n10\nis:ok\nno"),

        Contract.Ok("SYN-FN-011-N3", "SYN-FN-011:normal", """
            func total({items: List<int>}) { return items.Count }
            PrintLine(total({"items": {1, 2, 3}}))
            func maybe({name: string?}) { return name == null ? "none" : name }
            PrintLine(maybe({"name": null}))
            PrintLine(maybe({"name": "Ada"}))
            func alias({name: n: string?}) { return n == null ? "-" : n }
            PrintLine(alias({"name": null}))
            """, "3\nnone\nAda\n-")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void OrPatternsAndParameterDestructuring_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ParameterDestructuring_NamedArgumentRejectedAllModes()
    {
        const string code = """
            func greet({name, age}) { return name + age.ToStr() }
            r <- greet(name: "X")
            PrintLine(r)
            """;
        foreach (var mode in Modes)
        {
            var (_, error) = MigratedConformanceBridge.RunOutcome(mode, code);
            Assert.Contains("名为 'name'", error?.Message ?? "");
            if (error is Old8Exception old8Error)
            {
                Assert.Equal("ARGUMENT_ERROR", old8Error.ErrorCode);
            }
        }
    }
}
