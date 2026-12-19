using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Completion.Context;

public class CompletionHandler_StandardLibraryInstanceTests
{
    [Fact]
    public async Task TopLevelStandardLibraryInstanceMemberCompletion()
    {
        var items = await CompleteAsync("""
            import "Net"
            app <- Net.WebApiServer()
            app.|
            """);

        Assert.Contains(items, item => item.Label == "Get");
        Assert.Contains(items, item => item.Label == "Post");
        Assert.Contains(items, item => item.Label == "Run");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task PlainImportStandardLibraryConstructorVariableMemberCompletion()
    {
        var items = await CompleteAsync("""
            import "Net"
            app <- Net.WebApiServer()
            func main() -> void {
                app.|
            }
            """);

        Assert.Contains(items, item => item.Label == "Get");
        Assert.Contains(items, item => item.Label == "Post");
        Assert.Contains(items, item => item.Label == "Run");
        Assert.Contains(items, item => item.Label == "Stop");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Keyword);
    }

    [Fact]
    public async Task AliasedStandardLibraryConstructorVariableMemberCompletion()
    {
        var items = await CompleteAsync("""
            import "Net" as net
            app <- net.WebApiServer()
            func main() -> void {
                app.Ge|
            }
            """);

        Assert.Contains(items, item => item.Label == "Get");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task PlainImportModuleMemberCompletion()
    {
        var items = await CompleteAsync("""
            import "Net"
            func main() -> void {
                server <- Net.|
            }
            """);

        Assert.Contains(items, item => item.Label == "WebApiServer");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task PlainImportMemberPrefixStandaloneStatementCompletion()
    {
        var items = await CompleteAsync("""
            import "Net"
            app <- Net.WebApiServer()
            func main() -> void {
                app.Ge|
            }
            """);

        Assert.Contains(items, item => item.Label == "Get");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task OptionalAccessOnStandardLibraryInstanceKeepsMembers()
    {
        var items = await CompleteAsync("""
            import "Net"
            app <- Net.WebApiServer()
            func main() -> void {
                app?.Sto|
            }
            """);

        Assert.Contains(items, item => item.Label == "Stop");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task PlainImportGuiModuleMemberCompletion()
    {
        var items = await CompleteAsync("""
            import "Gui"
            func main() -> void {
                Gui.|
            }
            """);

        Assert.Contains(items, item => item.Label == "VStack");
        Assert.Contains(items, item => item.Label == "Button");
        Assert.Contains(items, item => item.Label == "Run");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task ClassInstanceStandaloneMemberCompletion()
    {
        var items = await CompleteAsync("""
            class User {
                public name <- ""
                func Greet() -> void {
                }
            }
            func main() -> void {
                user <- User()
                user.|
            }
            """);

        Assert.Contains(items, item => item.Label == "name");
        Assert.Contains(items, item => item.Label == "Greet");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task TypedParameterStandaloneMemberCompletion()
    {
        var items = await CompleteAsync("""
            class User {
                public name <- ""
                func Greet() -> void {
                }
            }
            func main(user: User) -> void {
                user.|
            }
            """);

        Assert.Contains(items, item => item.Label == "name");
        Assert.Contains(items, item => item.Label == "Greet");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task TypedIntParameterAndInferredIntVariableMemberCompletion()
    {
        var parameterItems = await CompleteAsync("""
            func Add(a:int, b:int) -> int {
                return a.|
            }
            """);
        Assert.Contains(parameterItems, item => item.Label == "ToStr");
        Assert.Contains(parameterItems, item => item.Label == "ToInt");
        Assert.DoesNotContain(parameterItems, item => item.Label == "PrintLine");

        var variableItems = await CompleteAsync("""
            func Add(a:int, b:int) -> int {
                return a + b
            }
            func main() -> void {
                sum <- Add(2, 3)
                sum.|
            }
            """);
        Assert.Contains(variableItems, item => item.Label == "ToStr");
        Assert.DoesNotContain(variableItems, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task TypedIntParameterMemberCompletionBeforeTrailingOperator()
    {
        var items = await CompleteAsync("""
            func Add(a:int, b:int) -> int {
                return a.| + b
            }
            """);

        Assert.Contains(items, item => item.Label == "ToStr");
        Assert.Contains(items, item => item.Label == "ToInt");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task StringParameterMemberCompletion()
    {
        var items = await CompleteAsync("""
            func Show(text: string) -> void {
                text.|
            }
            """);

        Assert.Contains(items, item => item.Label == "ToUpper");
        Assert.Contains(items, item => item.Label == "Count");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task UntypedParameterGetsCommonValueMethodsOnly()
    {
        var items = await CompleteAsync("""
            func Show(value) -> void {
                value.|
            }
            """);

        Assert.Contains(items, item => item.Label == "ToStr");
        Assert.Contains(items, item => item.Label == "ToInt");
        Assert.DoesNotContain(items, item => item.Label == "PrintLine");
        Assert.DoesNotContain(items, item => item.Kind == CompletionItemKind.Keyword);
    }

    [Fact]
    public async Task GuiFluentViewAndStateMemberCompletion()
    {
        var viewItems = await CompleteAsync("""
            import "Gui"
            func Body() {
                return Gui.VStack([]).|
            }
            """);
        Assert.Contains(viewItems, item => item.Label == "Spacing");
        Assert.Contains(viewItems, item => item.Label == "Padding");
        Assert.DoesNotContain(viewItems, item => item.Label == "PrintLine");

        var stateItems = await CompleteAsync("""
            import "Gui"
            count <- Gui.State(0)
            func main() -> void {
                count.|
            }
            """);
        Assert.Contains(stateItems, item => item.Label == "Get");
        Assert.Contains(stateItems, item => item.Label == "Set");
        Assert.Contains(stateItems, item => item.Label == "Bind");
        Assert.DoesNotContain(stateItems, item => item.Label == "PrintLine");
    }

    [Fact]
    public async Task LocalVariableShadowsPlainImportModuleName()
    {
        var items = await CompleteAsync("""
            import "Net"
            class Holder {
                public name <- ""
            }
            func main() -> void {
                Net <- Holder()
                result <- Net.|
            }
            """);

        Assert.Contains(items, item => item.Label == "name");
        Assert.DoesNotContain(items, item => item.Label == "WebApiServer");
    }

    [Fact]
    public async Task UnknownStandaloneReceiverStillHasNoCompletionAndDocumentStaysUnchanged()
    {
        const string uri = "file:///unknown-standalone.old8";
        const string text = "func main() -> void {\n    unknown.\n}";
        var manager = new DocumentManager();
        var original = manager.UpdateDocument(uri, text);
        var result = await new CompletionHandler(manager).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(1, "    unknown.".Length)
        }, CancellationToken.None);

        Assert.Empty(result.Items);
        Assert.Same(original, manager.GetDocument(uri));
        Assert.Equal(text, manager.GetDocument(uri)!.Text);
    }

    private static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(string marked)
    {
        var marker = marked.IndexOf('|');
        var before = marked[..marker];
        var text = marked.Remove(marker, 1);
        var position = new Position(
            before.Count(character => character == '\n'),
            before.Length - before.LastIndexOf('\n') - 1);
        var uri = "file:///test.old8";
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
