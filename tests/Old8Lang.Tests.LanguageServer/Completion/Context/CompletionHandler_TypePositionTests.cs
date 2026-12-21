using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_TypePositionTests
{
    [Fact]
    public async Task ReturnTypePositionOnlyOffersTypeCandidates()
    {
        var items = await CompleteAsync("func build(value: string) -> |");

        Assert.Contains(items, item => item.Label == "string" && item.Kind == CompletionItemKind.Keyword);
        Assert.DoesNotContain(items, item => item.Label == "value");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Snippet);
    }

    [Fact]
    public async Task AsConversionPositionOnlyOffersTypeCandidates()
    {
        var items = await CompleteAsync("x <- 1\ny <- x as |");

        Assert.Contains(items, item => item.Label == "int");
        Assert.Contains(items, item => item.Label == "double");
        Assert.Contains(items, item => item.Label == "string");
        Assert.DoesNotContain(items, item => item.Label == "x");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Snippet);
    }

    [Fact]
    public async Task IsTypeCheckPositionOnlyOffersTypeCandidates()
    {
        var items = await CompleteAsync(
            "func main() -> void {\n    value <- 1\n    if (value is |) {\n    }\n}");

        Assert.Contains(items, item => item.Label == "int");
        Assert.Contains(items, item => item.Label == "string");
        Assert.DoesNotContain(items, item => item.Label == "value");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Snippet);
    }

    [Theory]
    [InlineData("isnot |")]
    [InlineData("is not |")]
    public async Task NegatedTypeCheckPositionOnlyOffersTypeCandidates(string operatorText)
    {
        var items = await CompleteAsync(
            $"func main() -> void {{\n    value <- 1\n    if (value {operatorText}) {{\n    }}\n}}");

        Assert.Contains(items, item => item.Label == "int");
        Assert.Contains(items, item => item.Label == "string");
        Assert.DoesNotContain(items, item => item.Label == "value");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Snippet);
    }

    [Fact]
    public async Task LambdaExpressionBodyArrowKeepsNormalCandidates()
    {
        var items = await CompleteAsync(
            "func main() -> void {\n    value <- 1\n    result <- (x) -> |1\n}");

        Assert.Contains(items, item => item.Label == "value");
        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task MultilineFunctionSignatureReturnTypeOnlyOffersTypeCandidates()
    {
        var items = await CompleteAsync("func build(\n    value: string\n) -> |");

        Assert.Contains(items, item => item.Label == "string" && item.Kind == CompletionItemKind.Keyword);
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Snippet);
    }

    [Fact]
    public async Task MultilineGenericFunctionSignatureReturnTypeOnlyOffersTypeCandidates()
    {
        var items = await CompleteAsync("func build<T>(\n    value: T\n) -> |");

        Assert.Contains(items, item => item.Label == "string" && item.Kind == CompletionItemKind.Keyword);
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Snippet);
    }

    [Theory]
    [InlineData("import \"./library.old8\" as |")]
    [InlineData("import { helper as | } from \"./library.old8\"")]
    public async Task ImportAliasPositionIsNotTreatedAsAsConversion(string marked)
    {
        var items = await CompleteAsync(marked);

        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task LazyImportAliasPositionIsNotTreatedAsAsConversion()
    {
        var items = await CompleteAsync("lazy import \"./library.old8\" as |");

        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task MultilineNamedImportAliasPositionIsNotTreatedAsAsConversion()
    {
        var items = await CompleteAsync("import {\n    helper as |\n} from \"./library.old8\"");

        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task NormalExpressionPositionStillOffersLocalValueAndGlobalFunction()
    {
        var items = await CompleteAsync(
            "func main() -> void {\n    value <- 1\n    result <- value + Pri|\n}");

        Assert.Contains(items, item => item.Label == "value");
        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task FunctionParameterTypeAnnotationOnlyOffersTypeCandidates()
    {
        var items = await CompleteAsync("func build(value: |) -> void {\n    PrintLine(value)\n}");

        Assert.Contains(items, item => item.Label == "string" && item.Kind == CompletionItemKind.Keyword);
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Snippet);
    }

    [Fact]
    public async Task DictionaryValueColonIsNotMistakenForTypeAnnotation()
    {
        var items = await CompleteAsync("func main() -> void {\n    map <- { key: | }\n}");

        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task MultilineDictionaryValueColonIsNotMistakenForTypeAnnotation()
    {
        var items = await CompleteAsync(
            "func main() -> void {\n    map <- {\n        key: |\n    }\n}");

        Assert.Contains(items, item => item.Label == "PrintLine");
    }

    [Theory]
    [InlineData("value: |")]
    [InlineData("class User {\n    public name: |\n}")]
    public async Task DeclarationAndFieldTypeAnnotationOnlyOfferTypeCandidates(string marked)
    {
        var items = await CompleteAsync(marked);

        Assert.Contains(items, item => item.Label == "int" && item.Kind == CompletionItemKind.Keyword);
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Snippet);
    }

    [Fact]
    public void TypeCandidateModelKeepsTypesAndDropsEnumMembersAndOrdinaryKeywords()
    {
        Assert.Equal(true, TypePositionCompletionFilter.IsTypeCandidate(
            new CompletionItem { Label = "User", Kind = CompletionItemKind.Class }));
        Assert.Equal(true, TypePositionCompletionFilter.IsTypeCandidate(
            new CompletionItem { Label = "int", Kind = CompletionItemKind.Keyword }));
        Assert.Equal(false, TypePositionCompletionFilter.IsTypeCandidate(
            new CompletionItem { Label = "Red", Kind = CompletionItemKind.EnumMember }));
        Assert.Equal(false, TypePositionCompletionFilter.IsTypeCandidate(
            new CompletionItem { Label = "if", Kind = CompletionItemKind.Keyword }));
        Assert.Equal(false, TypePositionCompletionFilter.IsTypeCandidate(
            new CompletionItem { Label = "PrintLine", Kind = CompletionItemKind.Function }));
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string marked)
    {
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var position = new Position(
            before.Count(character => character == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        const string uri = "file:///type-position.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uri, text);
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = position
        }, CancellationToken.None);
        return result.Items.ToList();
    }
}
