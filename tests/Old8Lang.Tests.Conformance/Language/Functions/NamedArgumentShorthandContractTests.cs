namespace Old8Lang.Tests.Conformance.Language.Functions;

[Trait("Category", "Conformance")]
public class NamedArgumentShorthandContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-FN-001-S1-MIXED", "SYN-FN-001:named_and_default_args", """
            func label(prefix:string, name:string, age:int <- 36):string -> prefix + name + age.ToStr()
            func sample():string {
                name <- "Ada"
                age <- 40
                return label("hi", name:, age: age) + label("hi", name: name, age:)
            }
            PrintLine(sample())
            """, "hiAda40hiAda40"),
        Contract.Ok("SYN-FN-001-S1-ONCE", "SYN-FN-001:named_and_default_args", """
            calls <- 0
            func consume(name:string, other:string):string -> name + other
            func read():string { calls <- calls + 1; return "B" }
            name <- "A"
            PrintLine(consume(name:, other: read()))
            PrintLine(calls)
            """, "AB\n1"),
        Contract.Ok("SYN-FN-001-S1-SPREAD-DEFAULT", "SYN-FN-001:named_and_default_args", """
            func label(prefix:string, name:string, age:int <- 36):string -> prefix + name + age.ToStr()
            prefix <- ["hi"]
            name <- "Ada"
            PrintLine(label(...prefix, name:))
            PrintLine(label(...prefix, name: name))
            """, "hiAda36\nhiAda36"),
        Contract.Ok("SYN-FN-001-S1-METHOD-CONSTRUCTOR", "SYN-FN-001:named_and_default_args", """
            class Greeter {
                public name:string <- ""
                public func init(name:string) { this.name <- name }
                public func label(name:string):string -> this.name + name
            }
            name <- "Ada"
            first <- Greeter(name:)
            second <- Greeter(name: name)
            PrintLine(first.label(name:))
            PrintLine(second.label(name: name))
            """, "AdaAda\nAdaAda"),
        Contract.Ok("SYN-FN-001-S1-SHADOWING", "SYN-FN-001:named_and_default_args", """
            func label(name:string):string -> name
            name <- "outer"
            func sample(name:string):string {
                return label(name:) + ":" + label(name: name)
            }
            PrintLine(sample("inner"))
            PrintLine(label(name:))
            """, "inner:inner\nouter"),
        Contract.Error("SYN-FN-001-S1-UNDEFINED-NOT-FALLBACK", "SYN-FN-001:missing_extra_duplicate_arg_negative", """
            func label(name:string <- "default"):string -> name
            PrintLine(label(name:))
            """, code: "NAME_ERROR", line: 2) with
        {
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(ExecutionStage.Compile,
                    errorCode: "NAME_ERROR", exceptionTypeName: "NameError", expectedLine: 2) with
                {
                    DifferenceDocAnchor = "Docs/MODE_SUPPORT.md#il-模式"
                }
            }
        },
        Contract.Error("SYN-FN-001-S1-UNDEFINED-NOT-FALLBACK-EXPLICIT", "SYN-FN-001:missing_extra_duplicate_arg_negative", """
            func label(name:string <- "default"):string -> name
            PrintLine(label(name: name))
            """, code: "NAME_ERROR", line: 2) with
        {
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(ExecutionStage.Compile,
                    errorCode: "NAME_ERROR", exceptionTypeName: "NameError", expectedLine: 2) with
                {
                    DifferenceDocAnchor = "Docs/MODE_SUPPORT.md#il-模式"
                }
            }
        },
        Contract.Error("SYN-FN-001-S1-DUPLICATE", "SYN-FN-001:missing_extra_duplicate_arg_negative", """
            func label(name:string):string -> name
            name <- "Ada"
            label(name:, name: name)
            """, code: "ARGUMENT_ERROR", line: 3)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, "Docs/MODE_SUPPORT.md#il-模式"),
        Contract.Error("SYN-FN-001-S1-DEFAULT-NOT-FALLBACK", "SYN-FN-001:missing_extra_duplicate_arg_negative", """
            func label(name:string <- "default"):string -> name
            name <- "Ada"
            del name
            PrintLine(label(name:))
            """, code: "VARIABLE_DELETED_ERROR", line: 4),
        Contract.Error("SYN-FN-001-S1-DEFAULT-NOT-FALLBACK-EXPLICIT", "SYN-FN-001:missing_extra_duplicate_arg_negative", """
            func label(name:string <- "default"):string -> name
            name <- "Ada"
            del name
            PrintLine(label(name: name))
            """, code: "VARIABLE_DELETED_ERROR", line: 4),
        Contract.Error("SYN-FN-001-S1-TRAILING", "SYN-FN-001:missing_extra_duplicate_arg_negative", """
            name <- "Ada"
            label(name:,)
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),
        Contract.Error("SYN-FN-001-S1-DISCARD", "SYN-FN-001:missing_extra_duplicate_arg_negative", """
            label(_:)
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void NamedArgumentShorthand_PassesStages(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
