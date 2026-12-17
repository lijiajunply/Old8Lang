using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>
/// 异常对象、业务异常、联合捕获与内置错误构造在语言服务中的补全、签名与诊断。
/// </summary>
public class ExceptionLanguageSupportTests
{
    private const string Uri = "file:///exception-support.old8";
    private const string CaretMarker = "<caret>";

    [Fact]
    public async Task BusinessExceptionParameter_ShowsOwnFieldAndInheritedErrorMembers()
    {
        var code =
            "class PaymentError extends RuntimeError {\n" +
            "    public code: string <- \"PAY\"\n" +
            "}\n" +
            "func handle(payment: PaymentError) -> void {\n" +
            "    own <- payment.<caret>\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.Contains("code", items);
        Assert.Contains("Message", items);
        Assert.Contains("ErrorCode", items);
        Assert.Contains("GetChain", items);
    }

    [Fact]
    public async Task TypedCatchVariable_ShowsConcreteErrorMembers()
    {
        var code =
            "func guard() -> void {\n" +
            "    try {\n" +
            "        ValueError(\"bad\")\n" +
            "    } catch (ValueError e) {\n" +
            "        msg <- e.<caret>\n" +
            "    }\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.Contains("Message", items);
        Assert.Contains("ErrorCode", items);
        Assert.Contains("GetRootCause", items);
        Assert.DoesNotContain("Errors", items);
    }

    [Fact]
    public async Task UntypedCatchVariable_StaysDynamicWithoutErrorMembers()
    {
        var code =
            "func guard() -> void {\n" +
            "    try {\n" +
            "        throw \"oops\"\n" +
            "    } catch (e) {\n" +
            "        raw <- e.<caret>\n" +
            "    }\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.DoesNotContain("Message", items);
        Assert.DoesNotContain("ErrorCode", items);
    }

    [Fact]
    public async Task UnionCatchVariable_ShowsOnlyCommonMembers()
    {
        var code =
            "class ReadFailure {\n" +
            "    public common <- 1\n" +
            "    public onlyRead <- 2\n" +
            "}\n" +
            "class WriteFailure {\n" +
            "    public common <- 3\n" +
            "    public onlyWrite <- 4\n" +
            "}\n" +
            "func guard() -> void {\n" +
            "    try {\n" +
            "        throw ReadFailure()\n" +
            "    } catch (ReadFailure | WriteFailure e) {\n" +
            "        value <- e.<caret>\n" +
            "    }\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.Contains("common", items);
        Assert.DoesNotContain("onlyRead", items);
        Assert.DoesNotContain("onlyWrite", items);
    }

    [Fact]
    public async Task AggregateErrorVariable_ShowsAggregateMembers()
    {
        var code =
            "func collect() -> void {\n" +
            "    agg <- AggregateError(\"many\", [ValueError(\"a\")])\n" +
            "    n <- agg.<caret>\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.Contains("Errors", items);
        Assert.Contains("Count", items);
        Assert.Contains("Flatten", items);
        Assert.Contains("Message", items);
    }

    [Fact]
    public async Task HttpErrorVariable_ShowsStatusCode()
    {
        var code =
            "func call() -> void {\n" +
            "    err <- HttpError(\"bad\", 500)\n" +
            "    s <- err.<caret>\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.Contains("StatusCode", items);
        Assert.Contains("Message", items);
    }

    [Fact]
    public async Task ExceptionStaticCompletion_OffersWrapOnly()
    {
        var code =
            "func wrapIt(value) -> void {\n" +
            "    wrapped <- Exception.<caret>\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.Contains("Wrap", items);
        Assert.DoesNotContain("Message", items);
    }

    [Fact]
    public async Task ArgumentErrorStaticCompletion_OffersGuards()
    {
        var code =
            "func check(value) -> void {\n" +
            "    ArgumentError.<caret>ThrowIfNull(value)\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.Contains("ThrowIfNull", items);
        Assert.Contains("ThrowIfEmpty", items);
        Assert.Contains("ThrowIfNegative", items);
        Assert.Contains("ThrowIfOutOfRange", items);
    }

    [Fact]
    public async Task CatchType_DefinitionTargetsClassDeclaration()
    {
        var code =
            "class PaymentError extends RuntimeError {\n" +
            "    public code: string <- \"PAY\"\n" +
            "}\n" +
            "func run() -> void {\n" +
            "    try {\n" +
            "        throw PaymentError(\"x\")\n" +
            "    } catch (<caret>PaymentError e) {\n" +
            "    }\n" +
            "}\n";

        var (manager, position, _) = Prepare(code);
        var handler = new DefinitionHandler(manager);
        var result = await handler.Handle(new DefinitionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = position
        }, CancellationToken.None);

        Assert.NotNull(result);
        var location = result!.First().Location!;
        Assert.Equal(Uri, location.Uri.ToString());
        Assert.Equal(0, location.Range.Start.Line);
        Assert.Equal(6, location.Range.Start.Character);
    }

    [Fact]
    public async Task AggregateErrorConstructor_HasNamedParameterSignature()
    {
        var code =
            "func collect() -> void {\n" +
            "    agg <- AggregateError(<caret>\"many\", [ValueError(\"a\")])\n" +
            "}\n";

        var signature = await SignatureAsync(code);
        Assert.NotNull(signature);
        var label = Assert.Single(signature!.Signatures).Label;
        Assert.Contains("message:string", label);
        Assert.Contains("errors:array", label);
    }

    [Fact]
    public async Task HttpErrorConstructor_OrdersStatusCodeBeforeErrorCode()
    {
        var code =
            "func call() -> void {\n" +
            "    err <- HttpError(<caret>\"bad\", 500)\n" +
            "}\n";

        var signature = await SignatureAsync(code);
        Assert.NotNull(signature);
        var label = Assert.Single(signature!.Signatures).Label;
        Assert.Contains("message:string", label);
        Assert.Contains("statusCode:int", label);
        Assert.Contains("errorCode:string", label);
        Assert.True(label.IndexOf("statusCode:int", StringComparison.Ordinal) <
                    label.IndexOf("errorCode:string", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExceptionWrap_ResolvesStaticSignature()
    {
        var code =
            "func wrapIt(value) -> void {\n" +
            "    wrapped <- Exception.Wrap(<caret>)\n" +
            "}\n";

        var signature = await SignatureAsync(code);
        Assert.NotNull(signature);
        Assert.Contains("value:any", Assert.Single(signature!.Signatures).Label);
    }

    [Fact]
    public void ErrorMembersDiagnostics_AcceptKnownAndRejectUnknown()
    {
        var code =
            "func guard() -> void {\n" +
            "    try {\n" +
            "        ValueError(\"bad\")\n" +
            "    } catch (ValueError e) {\n" +
            "        x <- e.Message\n" +
            "        y <- e.NotAMember\n" +
            "    }\n" +
            "}\n";

        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code);

        var unknown = Assert.Single(document.Diagnostics, d => d.Message.Contains("NotAMember"));
        Assert.Equal(6, unknown.Line);
        Assert.Equal(15, unknown.Column);
        Assert.DoesNotContain(document.Diagnostics, d => d.Message.Contains("'Message'"));
    }

    [Fact]
    public async Task CatchFilter_SeesBoundErrorMembers()
    {
        var code =
            "func guard() -> void {\n" +
            "    try {\n" +
            "        ValueError(\"bad\")\n" +
            "    } catch (ValueError e) where e.<caret>Message == \"bad\" {\n" +
            "        PrintLine(\"matched\")\n" +
            "    }\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.Contains("Message", items);
        Assert.Contains("ErrorCode", items);
    }

    [Fact]
    public async Task ElseBranch_SeesTryLocals()
    {
        var code =
            "class PaymentError extends RuntimeError {\n" +
            "    public code: string <- \"PAY\"\n" +
            "}\n" +
            "func run() -> void {\n" +
            "    try {\n" +
            "        p <- PaymentError(\"x\")\n" +
            "    } catch (RuntimeError e) {\n" +
            "    } else {\n" +
            "        v <- p.<caret>\n" +
            "    }\n" +
            "}\n";

        var items = await CompleteAsync(code);
        Assert.Contains("code", items);
        Assert.Contains("Message", items);
    }

    [Fact]
    public async Task ArgumentErrorThrowIfNull_HasStaticSignature()
    {
        var code =
            "func check(value) -> void {\n" +
            "    ArgumentError.ThrowIfNull(<caret>value)\n" +
            "}\n";

        var signature = await SignatureAsync(code);
        Assert.NotNull(signature);
        Assert.Contains("value:any", Assert.Single(signature!.Signatures).Label);
    }

    [Fact]
    public void ElseUndefinedLocal_ReportsDefiniteAssignmentDiagnostic()
    {
        var code =
            "func guard() -> void {\n" +
            "    try {\n" +
            "        if true {\n" +
            "            value <- 1\n" +
            "        }\n" +
            "    } catch (ValueError e) {\n" +
            "    } else {\n" +
            "        PrintLine(value)\n" +
            "    }\n" +
            "}\n";

        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code);

        var diagnostic = Assert.Single(document.Diagnostics, d => d.Message.Contains("未确定赋值"));
        Assert.Equal(8, diagnostic.Line);
        Assert.Equal(18, diagnostic.Column);
    }

    [Fact]
    public void ElseSwitchWithoutDefault_ReportsDefiniteAssignmentDiagnostic()
    {
        var code =
            "func guard() -> void {\n" +
            "    try {\n" +
            "        switch 1 {\n" +
            "            case 1 { sx <- 1 }\n" +
            "        }\n" +
            "    } catch (e) {\n" +
            "    } else {\n" +
            "        PrintLine(sx.ToStr())\n" +
            "    }\n" +
            "}\n";

        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code);

        var diagnostic = Assert.Single(document.Diagnostics, d => d.Message.Contains("未确定赋值"));
        Assert.Equal(8, diagnostic.Line);
        Assert.Equal(18, diagnostic.Column);
    }

    [Fact]
    public void ElseAsyncForLoopVariable_ReportsDefiniteAssignmentDiagnostic()
    {
        var code =
            "func guard() -> void {\n" +
            "    try {\n" +
            "        async for item in [1, 2] {\n" +
            "            PrintLine(item.ToStr())\n" +
            "        }\n" +
            "    } catch (e) {\n" +
            "    } else {\n" +
            "        PrintLine(item.ToStr())\n" +
            "    }\n" +
            "}\n";

        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code);

        var diagnostic = Assert.Single(document.Diagnostics, d => d.Message.Contains("未确定赋值"));
        Assert.Equal(8, diagnostic.Line);
        Assert.Equal(18, diagnostic.Column);
    }

    [Fact]
    public void ElseNestedInnerElseAndCatchFilter_NoDefiniteAssignmentDiagnostic()
    {
        var code =
            "func guard() -> void {\n" +
            "    x <- 1\n" +
            "    try {\n" +
            "        try {\n" +
            "            y <- x + 1\n" +
            "        } catch (ValueError e) {\n" +
            "            y <- x + 2\n" +
            "        } else {\n" +
            "            y <- x + 3\n" +
            "        }\n" +
            "    } catch (ValueError e) {\n" +
            "    } else {\n" +
            "        PrintLine(y.ToStr())\n" +
            "        try {\n" +
            "            throw ValueError(\"q\")\n" +
            "        } catch (ValueError e) where e.Message != \"\" && x > 0 {\n" +
            "            PrintLine(e.Message)\n" +
            "        }\n" +
            "    }\n" +
            "}\n";

        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code);

        Assert.DoesNotContain(document.Diagnostics, d => d.Message.Contains("未确定赋值"));
    }

    [Fact]
    public void CatchVariableShadowingOuterLocal_ReportsWarningAtBinding()
    {
        var code =
            "func guard() -> void {\n" +
            "    e <- 1\n" +
            "    try {\n" +
            "        throw \"x\"\n" +
            "    } catch (ValueError e) {\n" +
            "        PrintLine(e)\n" +
            "    }\n" +
            "}\n";

        var manager = new DocumentManager();
        var document = manager.UpdateDocument(Uri, code);

        var diagnostic = Assert.Single(document.Diagnostics, d => d.Message.Contains("遮挡"));
        Assert.Equal(Old8Lang.LanguageServer.Models.DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal(5, diagnostic.Line);
        Assert.Equal(24, diagnostic.Column);
    }

    [Fact]
    public async Task HalfTypedCatchAndThrowFrom_DoNotBreakFollowingAnalysis()
    {
        var code =
            "func broken() -> void {\n" +
            "    try {\n" +
            "        throw \"x\" from\n" +
            "    } catch (ValueError |\n" +
            "}\n" +
            "func later() -> void {\n" +
            "    <caret>\n" +
            "}\n";

        var (manager, position, text) = Prepare(code);
        var document = manager.GetDocument(Uri);
        Assert.NotNull(document);
        Assert.Equal(text, document!.Text);

        var handler = new CompletionHandler(manager);
        var result = await handler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = position
        }, CancellationToken.None);

        Assert.NotNull(result);
        Assert.NotEmpty(result.Items);
    }

    private static async Task<List<string>> CompleteAsync(string code)
    {
        var (manager, position, _) = Prepare(code);
        var handler = new CompletionHandler(manager);
        var result = await handler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = position
        }, CancellationToken.None);

        Assert.NotNull(result);
        return result.Items.Select(item => item.Label).ToList();
    }

    private static async Task<SignatureHelp?> SignatureAsync(string code)
    {
        var (manager, position, _) = Prepare(code);
        var handler = new SignatureHelpHandler(manager);
        return await handler.Handle(new SignatureHelpParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(Uri) },
            Position = position
        }, CancellationToken.None);
    }

    private static (DocumentManager Manager, Position Position, string Text) Prepare(string codeWithMarker)
    {
        var markerIndex = codeWithMarker.IndexOf(CaretMarker, StringComparison.Ordinal);
        Assert.True(markerIndex >= 0, "测试源码缺少 <caret> 标记");

        var before = codeWithMarker[..markerIndex];
        var text = before + codeWithMarker[(markerIndex + CaretMarker.Length)..];
        var line = before.Count(c => c == '\n');
        var column = before.Length - (before.LastIndexOf('\n') + 1);

        var manager = new DocumentManager();
        manager.UpdateDocument(Uri, text);
        return (manager, new Position(line, column), text);
    }
}