using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

public class ExtractVariableTests
{
    private static async Task<CodeAction?> RequestAsync(string code, Range range)
    {
        const string uriText = "file:///extract-variable.old8";
        var manager = new DocumentManager();
        manager.UpdateDocument(uriText, code);
        var handler = new CodeActionHandler(manager);
        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(uriText) },
            Range = range,
            Context = new CodeActionContext { Diagnostics = new Container<Diagnostic>() }
        }, CancellationToken.None);
        return result?
            .Where(item => item.IsCodeAction)
            .Select(item => item.CodeAction!)
            .FirstOrDefault(action => action.Title.StartsWith("提取为变量", StringComparison.Ordinal));
    }

    private static string Apply(string original, IEnumerable<TextEdit> edits)
    {
        var text = original;
        foreach (var edit in edits.OrderByDescending(e => e.Range.Start.Line)
                     .ThenByDescending(e => e.Range.Start.Character))
        {
            var start = OffsetOf(text, edit.Range.Start.Line, edit.Range.Start.Character);
            var end = OffsetOf(text, edit.Range.End.Line, edit.Range.End.Character);
            text = text[..start] + (edit.NewText ?? string.Empty) + text[end..];
        }

        return text;
    }

    private static int OffsetOf(string text, int line, int character)
    {
        var offset = 0;
        for (var i = 0; i < line; i++)
        {
            var next = text.IndexOf('\n', offset);
            if (next < 0) return text.Length;
            offset = next + 1;
        }

        return offset + character;
    }

    [Fact]
    public async Task SimpleAssignmentRhs_ExtractsVariableBeforeStatement()
    {
        var code = "func demo() -> int {\n    alpha <- 1\n    beta <- 2\n    result <- alpha + beta\n    return result\n}\n";
        var line = "    result <- alpha + beta";
        var start = line.IndexOf("alpha", StringComparison.Ordinal);
        var action = await RequestAsync(code, new Range(
            new Position(3, start),
            new Position(3, start + "alpha + beta".Length)));

        Assert.NotNull(action);
        Assert.Contains("extractedValue", action!.Title);
        var edits = action.Edit!.Changes![new Uri("file:///extract-variable.old8")].ToList();
        Assert.Equal(2, edits.Count);
        var applied = Apply(code, edits);
        Assert.Contains("    alpha <- 1\n    beta <- 2\n    extractedValue <- alpha + beta\n    result <- extractedValue\n", applied);
    }

    [Fact]
    public async Task ConflictingName_IsSuffixed()
    {
        var code = "    extractedValue <- 1\n    alpha <- 1\n    beta <- 2\n    result <- alpha + beta\n";
        var line = "    result <- alpha + beta";
        var start = line.IndexOf("alpha", StringComparison.Ordinal);
        var action = await RequestAsync(code, new Range(
            new Position(3, start), new Position(3, start + "alpha + beta".Length)));

        Assert.NotNull(action);
        Assert.Contains("extractedValue2", action!.Title);
    }

    [Fact]
    public async Task UnsafeSelections_AreNotOffered()
    {
        var code =
            "func demo() -> int {\n" +
            "    result <- alpha + beta\n" +
            "    obj.field <- alpha + beta\n" +
            "    if true {\n" +
            "    }\n" +
            "    return alpha + beta\n" +
            "}\n";

        // 切断 token
        var partial = await RequestAsync(code, new Range(new Position(1, 15), new Position(1, 20)));
        Assert.Null(partial);
        // 非简单赋值左侧
        var memberLhs = await RequestAsync(code, new Range(new Position(2, 16), new Position(2, 28)));
        Assert.Null(memberLhs);
        // 控制流条件
        var condition = await RequestAsync(code, new Range(new Position(3, 7), new Position(3, 11)));
        Assert.Null(condition);
        // return 表达式
        var returnExpr = await RequestAsync(code, new Range(new Position(5, 11), new Position(5, 23)));
        Assert.Null(returnExpr);
        // 多行选区
        var multiline = await RequestAsync(code, new Range(new Position(1, 14), new Position(2, 10)));
        Assert.Null(multiline);
        // 含注释的表达式
        var withComment = "    result <- alpha + beta // note\n";
        var commentAction = await RequestAsync(withComment, new Range(new Position(0, 14), new Position(0, 29)));
        Assert.Null(commentAction);
    }
}
