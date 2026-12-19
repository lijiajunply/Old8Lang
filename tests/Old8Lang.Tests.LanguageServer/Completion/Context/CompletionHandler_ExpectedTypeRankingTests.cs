using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_ExpectedTypeRankingTests
{
    [Fact]
    public async Task TypedVariableInitializerRanksMatchingReturnTypeBeforeMismatchAndKeepsUnknownValues()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func main() -> void {
                mystery <- 1
                value: int <- ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
        Assert.Contains(items, item => item.Label == "makeString");
        Assert.Contains(items, item => item.Label == "mystery");
    }

    [Fact]
    public async Task UntypedInitializerDoesNotChangeFunctionPriorities()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func main() -> void {
                mystery <- 1
                result <- ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.Equal(PriorityOf(matching), PriorityOf(mismatching));
    }

    [Fact]
    public async Task ReturnExpressionRanksMatchingReturnTypeBeforeMismatch()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func target() -> int {
                return ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
        Assert.Contains(items, item => item.Label == "makeString");
    }

    [Fact]
    public async Task PreviousTypedInitializerDoesNotAffectReturnExpression()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func target() -> string {
                value: int <- 1
                return ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeString");
        var mismatching = Assert.Single(items, item => item.Label == "makeInt");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task SimpleFunctionArgumentRanksMatchingParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func takeInt(value: int) -> void {
            }
            func main() -> void {
                mystery <- 1
                takeInt(ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
        Assert.Contains(items, item => item.Label == "makeString");
        Assert.Contains(items, item => item.Label == "mystery");
    }

    [Fact]
    public async Task SecondFunctionArgumentUsesItsParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func takeSecond(first: string, second: int) -> void {
            }
            func main() -> void {
                takeSecond("a", ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task InnerCallArgumentTypeTakesPrecedenceOverOuterReturnType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func takeInt(value: int) -> int {
                return value
            }
            func target() -> string {
                return takeInt(ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task ReturnInsideNestedBlockUsesEnclosingFunctionReturnType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func target() -> int {
                if true {
                    return ma|
                }
                return 1
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task ReturnTypeIgnoresArrowInsideCallbackParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func apply(callback: (int) -> int) -> string {
                return ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeString");
        var mismatching = Assert.Single(items, item => item.Label == "makeInt");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task SecondArgumentAfterListLiteralUsesItsParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func takeSecond(first: list, second: int) -> void {
            }
            func main() -> void {
                takeSecond([1, 2], ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task MatchingTypedVariableRanksAheadOfMismatchAndUnknownValuesStay()
    {
        var items = await CompleteAsync("""
            func main() -> void {
                intCandidate: int <- 1
                stringCandidate: string <- "a"
                dynamicCandidate <- 1
                value: int <- ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "intCandidate");
        var mismatching = Assert.Single(items, item => item.Label == "stringCandidate");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
        Assert.Contains(items, item => item.Label == "stringCandidate");
        Assert.Contains(items, item => item.Label == "dynamicCandidate");
    }

    [Fact]
    public async Task TypedInitializerRanksMatchingClassCandidateAheadOfOtherClass()
    {
        var items = await CompleteAsync("""
            class Holder {
                public value: int <- 1
            }
            class Other {
                public value: int <- 1
            }
            func target() -> void {
                selected: Holder <- ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "Holder");
        var mismatching = Assert.Single(items, item => item.Label == "Other");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
        Assert.Contains(items, item => item.Label == "Other");
    }

    [Fact]
    public async Task UnionExpectedTypeRanksAllMatchingBranchesBeforeOthers()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func makeBool() -> bool {
                return true
            }
            func target() -> int | string {
                return ma§
            }
            """, '§');

        var makeInt = Assert.Single(items, item => item.Label == "makeInt");
        var makeString = Assert.Single(items, item => item.Label == "makeString");
        var makeBool = Assert.Single(items, item => item.Label == "makeBool");
        Assert.True(PriorityOf(makeInt) < PriorityOf(makeBool));
        Assert.True(PriorityOf(makeString) < PriorityOf(makeBool));
        Assert.Contains(items, item => item.Label == "makeBool");
    }

    [Fact]
    public async Task OptionalExpectedTypeRanksUnderlyingTypeBeforeMismatch()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func main() -> void {
                value: int? <- ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task InstanceMethodArgumentRanksMatchingParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Calculator {
                public func takeInt(value: int) -> void {
                }
            }
            func main() -> void {
                calculator <- Calculator()
                calculator.takeInt(ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task StaticMethodArgumentRanksMatchingParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Calculator {
                public static func takeInt(value: int) -> void {
                }
            }
            func main() -> void {
                Calculator.takeInt(ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task OptionalAccessMethodArgumentRanksMatchingParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Calculator {
                public func takeInt(value: int) -> void {
                }
            }
            func main() -> void {
                calculator <- Calculator()
                calculator?.takeInt(ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task ConstructorArgumentRanksMatchingInitParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Calculator {
                public func init(value: int) {
                }
            }
            func main() -> void {
                calculator <- Calculator(ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task TypedFieldInitializerRanksMatchingTypeBeforeMismatch()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Holder {
                public value: int <- ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task ThisMethodArgumentRanksMatchingParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Calculator {
                public func takeInt(value: int) -> void {
                }
                public func run() -> void {
                    this.takeInt(ma|)
                }
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task InheritedThisMethodArgumentRanksMatchingParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Base {
                public func takeInt(value: int) -> void {
                }
            }
            class Derived extends Base {
                public func run() -> void {
                    this.takeInt(ma|)
                }
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task SuperMethodArgumentRanksMatchingParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Base {
                public func takeInt(value: int) -> void {
                }
            }
            class Derived extends Base {
                public func run() -> void {
                    super.takeInt(ma|)
                }
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task NamedArgumentUsesNamedParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func take(first: string, second: int) -> void {
            }
            func main() -> void {
                take(second: ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task ReorderedNamedArgumentsUseNamedParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func take(first: string, second: int) -> void {
            }
            func main() -> void {
                take(second: 1, first: ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeString");
        var mismatching = Assert.Single(items, item => item.Label == "makeInt");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task MemberNamedArgumentUsesNamedParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Calculator {
                public func takeInt(value: int) -> void {
                }
            }
            func main() -> void {
                calculator <- Calculator()
                calculator.takeInt(value: ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task ConstructorNamedArgumentUsesNamedParameterType()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            class Calculator {
                public func init(value: int) {
                }
            }
            func main() -> void {
                calculator <- Calculator(value: ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task SameLineSemicolonTypedAssignmentDoesNotLeakIntoReturn()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func target() -> string {
                value: int <- 1; return ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeString");
        var mismatching = Assert.Single(items, item => item.Label == "makeInt");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task SameLineSemicolonTypedAssignmentDoesNotLeakIntoFollowingExpression()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func main() -> void {
                value: int <- 1; PrintLine(ma|)
            }
            """);

        var makeInt = Assert.Single(items, item => item.Label == "makeInt");
        var makeString = Assert.Single(items, item => item.Label == "makeString");
        Assert.Equal(PriorityOf(makeInt), PriorityOf(makeString));
    }

    [Fact]
    public async Task MatchingFunctionRanksBeforeMismatchedLocalVariable()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func main() -> void {
                text: string <- "x"
                value: int <- ma|
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "text");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
        Assert.Contains(items, item => item.Label == "text");
        Assert.Contains(items, item => item.Label == "makeString");
    }

    [Fact]
    public async Task DictionaryArgumentDoesNotHideTypedInitializerExpectation()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func main() -> void {
                value: int <- take({ key: 1 }, ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeInt");
        var mismatching = Assert.Single(items, item => item.Label == "makeString");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    [Fact]
    public async Task DictionaryArgumentDoesNotHideReturnTypeExpectation()
    {
        var items = await CompleteAsync("""
            func makeInt() -> int {
                return 1
            }
            func makeString() -> string {
                return "a"
            }
            func target() -> string {
                return take({ key: 1 }, ma|)
            }
            """);

        var matching = Assert.Single(items, item => item.Label == "makeString");
        var mismatching = Assert.Single(items, item => item.Label == "makeInt");
        Assert.True(PriorityOf(matching) < PriorityOf(mismatching));
    }

    private static int PriorityOf(CompletionItem item) =>
        int.Parse(item.SortText!.Split('_')[0], System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(
        string marked,
        char markerChar = '|')
    {
        var marker = marked.IndexOf(markerChar);
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var position = new Position(
            before.Count(character => character == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        const string uri = "file:///expected-type-ranking.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, text);
        var parsed = manager.GetDocument(uri);
        Assert.NotNull(parsed);
        Assert.True(
            parsed.Ast is not null,
            string.Join(" | ", parsed.Diagnostics.Select(diagnostic =>
                $"{diagnostic.Line}:{diagnostic.Column}:{diagnostic.Message}")));
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = position
        }, CancellationToken.None);
        return result.Items.ToList();
    }
}
