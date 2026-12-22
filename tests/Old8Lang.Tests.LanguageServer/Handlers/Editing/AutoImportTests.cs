using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.Tests.LanguageServer.Handlers.Editing;

/// <summary>
/// D 批自动导入（快速修复与补全附加编辑）测试。
/// </summary>
public class AutoImportTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "old8lang-auto-import-" + Guid.NewGuid().ToString("N"));

    public AutoImportTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略临时目录清理失败
        }
    }

    private string Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, content);
        return path;
    }

    private static string ToUri(string path) => DocumentUri.FromFileSystemPath(path).ToString();

    private static Diagnostic ToLspDiagnostic(Old8Lang.LanguageServer.Models.DiagnosticInfo info)
    {
        var position = new Position(Math.Max(0, info.Line - 1), Math.Max(0, info.Column));
        return new Diagnostic
        {
            Severity = info.Severity switch
            {
                Old8Lang.LanguageServer.Models.DiagnosticSeverity.Error => DiagnosticSeverity.Error,
                Old8Lang.LanguageServer.Models.DiagnosticSeverity.Warning => DiagnosticSeverity.Warning,
                Old8Lang.LanguageServer.Models.DiagnosticSeverity.Information => DiagnosticSeverity.Information,
                _ => DiagnosticSeverity.Hint
            },
            Range = new Range(position, position),
            Message = info.Message
        };
    }

    private static string ApplyEdit(string original, TextEdit edit)
    {
        var start = OffsetOf(original, edit.Range.Start.Line, edit.Range.Start.Character);
        var end = OffsetOf(original, edit.Range.End.Line, edit.Range.End.Character);
        return original[..start] + (edit.NewText) + original[end..];
    }

    private static int OffsetOf(string text, int line, int character)
    {
        var currentLine = 0;
        var index = 0;
        while (currentLine < line && index < text.Length)
        {
            if (text[index] == '\r') index++;
            if (index < text.Length && text[index] == '\n')
            {
                index++;
                currentLine++;
            }
            else if (index < text.Length && text[index] == '\r')
            {
                index++;
                currentLine++;
            }
            else
            {
                index++;
            }
        }

        return index + character;
    }

    private (DocumentManager Manager, WorkspaceIndex Index, string MainUri, string MainText, Old8Lang.LanguageServer.Models.DocumentParseResult Document)
        SetUp(string mainText, params (string Path, string Content)[] files)
    {
        Write("o8package.json", "{\"projectName\":\"auto\"}");
        foreach (var (path, content) in files)
        {
            Write(path, content);
        }

        var mainPath = Write("main.old8", mainText);
        var manager = new DocumentManager();
        var index = new WorkspaceIndex(manager);
        index.SetRoots([_root]);
        manager.AttachWorkspaceIndex(index);
        var document = manager.UpdateDocument(ToUri(mainPath), mainText);
        return (manager, index, ToUri(mainPath), mainText, document);
    }

    [Fact]
    public async Task QuickFix_SpeculativeName_InsertsImportAfterHeaderAndMacro()
    {
        var main =
            "// header comment\r\n" +
            "func demo() -> void {\r\n" +
            "    PrintLine(greet())\r\n" +
            "}\r\n";
        var (manager, _, mainUri, mainText, document) = SetUp(
            main,
            ("lib.old8", "func greet() -> string {\n    return \"hi\"\n}\n"));

        var info = Assert.Single(document.Diagnostics, d => d.Message.Contains("未找到显式 import"));
        Assert.Equal(Old8Lang.LanguageServer.Models.DiagnosticSeverity.Information, info.Severity);

        var diagnostic = ToLspDiagnostic(info);
        var handler = new CodeActionHandler(manager);
        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(mainUri) },
            Range = diagnostic.Range,
            Context = new CodeActionContext { Diagnostics = new Container<Diagnostic>(diagnostic) }
        }, CancellationToken.None);

        var action = result!
            .Where(item => item.IsCodeAction)
            .Select(item => item.CodeAction!)
            .SingleOrDefault(item => item.Title.Contains("从 \"./lib.old8\" 导入 'greet'"));

        Assert.NotNull(action);
        var edit = Assert.Single(action.Edit!.Changes![new Uri(mainUri)]);
        var applied = ApplyEdit(mainText, edit);
        Assert.StartsWith(
            "// header comment\r\nimport { greet } from \"./lib.old8\"\r\nfunc demo()",
            applied);
        Assert.Contains("\r\n", edit.NewText);
        Assert.DoesNotContain("\n", edit.NewText.Replace("\r\n", string.Empty));
    }

    [Fact]
    public async Task QuickFix_AmbiguousExport_OffersBothSources()
    {
        var main = "func demo() -> void {\n    PrintLine(pick())\n}\n";
        var (manager, _, mainUri, _, document) = SetUp(
            main,
            ("first.old8", "func pick() -> int {\n    return 1\n}\n"),
            ("second.old8", "func pick() -> int {\n    return 2\n}\n"));

        var info = Assert.Single(document.Diagnostics, d => d.Message.Contains("未定义的符号 'pick'"));
        var diagnostic = ToLspDiagnostic(info);
        var handler = new CodeActionHandler(manager);
        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(mainUri) },
            Range = diagnostic.Range,
            Context = new CodeActionContext { Diagnostics = new Container<Diagnostic>(diagnostic) }
        }, CancellationToken.None);

        var titles = result!
            .Where(item => item.IsCodeAction)
            .Select(item => item.CodeAction!.Title)
            .Where(title => title.Contains("导入 'pick'"))
            .ToList();

        Assert.Contains(titles, title => title.Contains("./first.old8"));
        Assert.Contains(titles, title => title.Contains("./second.old8"));
    }

    [Fact]
    public async Task QuickFix_ReusesExistingModuleAlias()
    {
        var main =
            "import \"./lib.old8\" as lib\n" +
            "func demo() -> void {\n" +
            "    PrintLine(greet())\n" +
            "}\n";
        var (manager, _, mainUri, mainText, document) = SetUp(
            main,
            ("lib.old8", "func greet() -> string {\n    return \"hi\"\n}\n"));

        var info = Assert.Single(document.Diagnostics, d => d.Message.Contains("未找到显式 import"));
        var diagnostic = ToLspDiagnostic(info);
        var handler = new CodeActionHandler(manager);
        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(mainUri) },
            Range = diagnostic.Range,
            Context = new CodeActionContext { Diagnostics = new Container<Diagnostic>(diagnostic) }
        }, CancellationToken.None);

        var action = result!
            .Where(item => item.IsCodeAction)
            .Select(item => item.CodeAction!)
            .SingleOrDefault(item => item.Title.Contains("通过模块别名 'lib' 访问 'greet'"));

        Assert.NotNull(action);
        var edit = Assert.Single(action.Edit!.Changes![new Uri(mainUri)]);
        Assert.Equal("lib.greet", edit.NewText);
        var applied = ApplyEdit(mainText, edit);
        Assert.Contains("    PrintLine(lib.greet())", applied);
        Assert.DoesNotContain("import { greet }", applied);
    }

    [Fact]
    public void Planner_InsertsBeforeConditionalBlockPreservingHeader()
    {
        var text =
            "// header\n" +
            "#define DEBUG\n" +
            "#if DEBUG\n" +
            "func demo() -> void {\n" +
            "    PrintLine(greet())\n" +
            "}\n" +
            "#endif\n";
        var uri = "file:///planner.old8";
        var document = new Old8Lang.LanguageServer.Models.DocumentParseResult
        {
            Uri = uri,
            Text = text,
            Diagnostics = []
        };
        var currentFile = new IndexedFile
        {
            Uri = uri,
            FilePath = "/tmp/planner.old8",
            Text = text,
            Tokens = [],
            Symbols = new Dictionary<string, Old8Lang.LanguageServer.Models.SymbolInfo>()
        };

        var edit = AutoImportPlanner.CreateImportEdit(document, currentFile, "./lib.old8", "greet");

        Assert.Equal(2, edit.Range.Start.Line);
        Assert.Equal(0, edit.Range.Start.Character);
        Assert.Equal("import { greet } from \"./lib.old8\"\n", edit.NewText);
    }

    [Fact]
    public void Planner_AppendsAfterExistingImports()
    {
        var text =
            "// header\n" +
            "import \"first.old8\"\n" +
            "import \"./second.old8\"\n" +
            "func demo() -> void {\n" +
            "}\n";
        var uri = "file:///planner.old8";
        var document = new Old8Lang.LanguageServer.Models.DocumentParseResult
        {
            Uri = uri,
            Text = text,
            Diagnostics = []
        };
        var imports = new List<Old8Lang.LanguageServer.Models.ModuleImportInfo>
        {
            new()
            {
                ModuleName = "first.old8",
                StatementLocation = new Old8Lang.LanguageServer.Models.SourceLocation { Uri = uri, Line = 1, Column = 0 },
                EndLocation = new Old8Lang.LanguageServer.Models.SourceLocation { Uri = uri, Line = 1, Column = 17 },
                ModuleNameLocation = new Old8Lang.LanguageServer.Models.SourceLocation { Uri = uri, Line = 1, Column = 7 },
                ModuleAliasLocation = new Old8Lang.LanguageServer.Models.SourceLocation { Uri = uri, Line = 1, Column = 0 }
            },
            new()
            {
                ModuleName = "./second.old8",
                StatementLocation = new Old8Lang.LanguageServer.Models.SourceLocation { Uri = uri, Line = 2, Column = 0 },
                EndLocation = new Old8Lang.LanguageServer.Models.SourceLocation { Uri = uri, Line = 2, Column = 21 },
                ModuleNameLocation = new Old8Lang.LanguageServer.Models.SourceLocation { Uri = uri, Line = 2, Column = 7 },
                ModuleAliasLocation = new Old8Lang.LanguageServer.Models.SourceLocation { Uri = uri, Line = 2, Column = 0 }
            }
        };
        var currentFile = new IndexedFile
        {
            Uri = uri,
            FilePath = "/tmp/planner.old8",
            Text = text,
            Tokens = [],
            Symbols = new Dictionary<string, Old8Lang.LanguageServer.Models.SymbolInfo>(),
            Imports = imports
        };

        var edit = AutoImportPlanner.CreateImportEdit(document, currentFile, "./lib.old8", "greet");

        Assert.Equal(3, edit.Range.Start.Line);
        Assert.Equal("import { greet } from \"./lib.old8\"\n", edit.NewText);
    }

    [Fact]
    public async Task Completion_OffersAutoImportWithAdditionalTextEdit()
    {
        var main =
            "func demo() -> void {\n" +
            "    PrintLine(gre)\n" +
            "}\n";
        var (manager, index, mainUri, _, _) = SetUp(
            main,
            ("lib.old8", "func greet() -> string {\n    return \"hi\"\n}\n"));

        var handler = new CompletionHandler(manager, index);
        var result = await handler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(mainUri) },
            Position = new Position(1, 16)
        }, CancellationToken.None);

        var item = result.Items.SingleOrDefault(item =>
            item.Label == "greet" && item.AdditionalTextEdits is not null);
        Assert.NotNull(item);
        Assert.Contains("自动导入", item.Detail);
        var edit = Assert.Single(item.AdditionalTextEdits!);
        var applied = ApplyEdit(main, edit);
        Assert.StartsWith("import { greet } from \"./lib.old8\"\nfunc demo()", applied);
    }

    [Fact]
    public async Task Completion_ReusesModuleAliasWithoutImportEdit()
    {
        var main =
            "import \"./lib.old8\" as lib\n" +
            "func demo() -> void {\n" +
            "    PrintLine(gre)\n" +
            "}\n";
        var (manager, index, mainUri, _, _) = SetUp(
            main,
            ("lib.old8", "func greet() -> string {\n    return \"hi\"\n}\n"));

        var handler = new CompletionHandler(manager, index);
        var result = await handler.Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.From(mainUri) },
            Position = new Position(2, 16)
        }, CancellationToken.None);

        var item = result.Items.SingleOrDefault(item =>
            item.Label == "greet" && item.Detail != null && item.Detail.Contains("模块别名"));
        Assert.NotNull(item);
        Assert.Equal("lib.greet", item.InsertText);
        Assert.True(item.AdditionalTextEdits is null);
    }
}
