using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Xunit.Abstractions;

namespace Old8Lang.Tests.LanguageServer.Completion.Integration;

/// <summary>
/// 内置函数补全功能测试
/// 测试 Old8Lang 标准库和扩展库的内置函数补全
/// </summary>
public class CompletionHandler_BuiltInFunctionsTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    [Fact]
    public async Task PrintFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var printLine = items.FirstOrDefault(i => i.Label == "PrintLine");
        var print = items.FirstOrDefault(i => i.Label == "Print");

        Assert.Contains(items, i => i.Label == "PrintLine");         Assert.NotNull(printLine);
        Assert.Contains(items, i => i.Label == "Print");         Assert.NotNull(print);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task MathFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var sqrt = items.FirstOrDefault(i => i.Label == "Sqrt");
        var abs = items.FirstOrDefault(i => i.Label == "Abs");
        var max = items.FirstOrDefault(i => i.Label == "Max");
        var min = items.FirstOrDefault(i => i.Label == "Min");

        Assert.Contains(items, i => i.Label == "Sqrt");         Assert.NotNull(sqrt);
        Assert.Contains(items, i => i.Label == "Abs");         Assert.NotNull(abs);
        Assert.Contains(items, i => i.Label == "Max");         Assert.NotNull(max);
        Assert.Contains(items, i => i.Label == "Min");         Assert.NotNull(min);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task StringFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var len = items.FirstOrDefault(i => i.Label == "Len");
        var concat = items.FirstOrDefault(i => i.Label == "Concat");
        var substring = items.FirstOrDefault(i => i.Label == "Substring");
        var contains = items.FirstOrDefault(i => i.Label == "Contains");
        var toStr = items.FirstOrDefault(i => i.Label == "ToStr");
        var replace = items.FirstOrDefault(i => i.Label == "Replace");

        Assert.Contains(items, i => i.Label == "Len");         Assert.NotNull(len);
        Assert.Contains(items, i => i.Label == "Concat");         Assert.NotNull(concat);
        Assert.Contains(items, i => i.Label == "Substring");         Assert.NotNull(substring);
        Assert.Contains(items, i => i.Label == "Contains");         Assert.NotNull(contains);
        Assert.Contains(items, i => i.Label == "ToStr");         Assert.NotNull(toStr);
        Assert.Contains(items, i => i.Label == "Replace");         Assert.NotNull(replace);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task CollectionFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var add = items.FirstOrDefault(i => i.Label == "Add");
        var remove = items.FirstOrDefault(i => i.Label == "Remove");
        var count = items.FirstOrDefault(i => i.Label == "Count");
        var isEmpty = items.FirstOrDefault(i => i.Label == "IsEmpty");
        var clear = items.FirstOrDefault(i => i.Label == "Clear");

        Assert.Contains(items, i => i.Label == "Add");         Assert.NotNull(add);
        Assert.Contains(items, i => i.Label == "Remove");         Assert.NotNull(remove);
        Assert.Contains(items, i => i.Label == "Count");         Assert.NotNull(count);
        Assert.Contains(items, i => i.Label == "IsEmpty");         Assert.NotNull(isEmpty);
        Assert.Contains(items, i => i.Label == "Clear");         Assert.NotNull(clear);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task ConversionFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var toInt = items.FirstOrDefault(i => i.Label == "ToInt");
        var toDouble = items.FirstOrDefault(i => i.Label == "ToDouble");
        var toStr = items.FirstOrDefault(i => i.Label == "ToStr");
        var toBool = items.FirstOrDefault(i => i.Label == "ToBool");
        var toChar = items.FirstOrDefault(i => i.Label == "ToChar");

        Assert.Contains(items, i => i.Label == "ToInt");         Assert.NotNull(toInt);
        Assert.Contains(items, i => i.Label == "ToDouble");         Assert.NotNull(toDouble);
        Assert.Contains(items, i => i.Label == "ToStr");         Assert.NotNull(toStr);
        Assert.Contains(items, i => i.Label == "ToBool");         Assert.NotNull(toBool);
        Assert.Contains(items, i => i.Label == "ToChar");         Assert.NotNull(toChar);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task TypeFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var typeofFunc = items.FirstOrDefault(i => i.Label == "TypeOf");
        var isType = items.FirstOrDefault(i => i.Label == "IsType");

        Assert.Contains(items, i => i.Label == "TypeOf");         Assert.NotNull(typeofFunc);
        Assert.Contains(items, i => i.Label == "IsType");         Assert.NotNull(isType);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task AsyncFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var delay = items.FirstOrDefault(i => i.Label == "Delay");
        var whenAll = items.FirstOrDefault(i => i.Label == "WhenAll");
        var whenAny = items.FirstOrDefault(i => i.Label == "WhenAny");
        var awaitFunc = items.FirstOrDefault(i => i.Label is "Await" or "await");

        Assert.Contains(items, i => i.Label == "Delay");         Assert.NotNull(delay);
        Assert.Contains(items, i => i.Label == "WhenAll");         Assert.NotNull(whenAll);
        Assert.Contains(items, i => i.Label == "WhenAny");         Assert.NotNull(whenAny);
        Assert.Contains(items, i => i.Label is "Await" or "await");         Assert.NotNull(awaitFunc);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task FileFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var openFile = items.FirstOrDefault(i => i.Label == "OpenFile");
        var readFile = items.FirstOrDefault(i => i.Label == "ReadFile");
        var writeFile = items.FirstOrDefault(i => i.Label == "WriteFile");
        var closeFile = items.FirstOrDefault(i => i.Label == "CloseFile");
        var deleteFile = items.FirstOrDefault(i => i.Label == "DeleteFile");
        var exists = items.FirstOrDefault(i => i.Label == "FileExists");

        Assert.Contains(items, i => i.Label == "OpenFile");         Assert.NotNull(openFile);
        Assert.Contains(items, i => i.Label == "ReadFile");         Assert.NotNull(readFile);
        Assert.Contains(items, i => i.Label == "WriteFile");         Assert.NotNull(writeFile);
        Assert.Contains(items, i => i.Label == "CloseFile");         Assert.NotNull(closeFile);
        Assert.Contains(items, i => i.Label == "DeleteFile");         Assert.NotNull(deleteFile);
        Assert.Contains(items, i => i.Label == "FileExists");         Assert.NotNull(exists);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task OSFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var osInfo = items.FirstOrDefault(i => i.Label == "OsInfo");
        var platform = items.FirstOrDefault(i => i.Label == "Platform");
        var environ = items.FirstOrDefault(i => i.Label == "Environ");
        var getEnv = items.FirstOrDefault(i => i.Label == "GetEnv");

        Assert.Contains(items, i => i.Label == "OsInfo");         Assert.NotNull(osInfo);
        Assert.Contains(items, i => i.Label == "Platform");         Assert.NotNull(platform);
        Assert.Contains(items, i => i.Label == "Environ");         Assert.NotNull(environ);
        Assert.Contains(items, i => i.Label == "GetEnv");         Assert.NotNull(getEnv);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task TerminalFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var clear = items.FirstOrDefault(i => i.Label == "Clear");
        var write = items.FirstOrDefault(i => i.Label == "Write");
        var writeLine = items.FirstOrDefault(i => i.Label == "WriteLine");
        var read = items.FirstOrDefault(i => i.Label == "Read");

        Assert.Contains(items, i => i.Label == "Clear");         Assert.NotNull(clear);
        Assert.Contains(items, i => i.Label == "Write");         Assert.NotNull(write);
        Assert.Contains(items, i => i.Label == "WriteLine");         Assert.NotNull(writeLine);
        Assert.Contains(items, i => i.Label == "Read");         Assert.NotNull(read);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task JsonFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var parse = items.FirstOrDefault(i => i.Label == "Parse");
        var stringify = items.FirstOrDefault(i => i.Label == "Stringify");
        var jsonType = items.FirstOrDefault(i => i.Label == "JsonType");
        var toJson = items.FirstOrDefault(i => i.Label == "ToJson");

        Assert.Contains(items, i => i.Label == "Parse");         Assert.NotNull(parse);
        Assert.Contains(items, i => i.Label == "Stringify");         Assert.NotNull(stringify);
        Assert.Contains(items, i => i.Label == "JsonType");         Assert.NotNull(jsonType);
        Assert.Contains(items, i => i.Label == "ToJson");         Assert.NotNull(toJson);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task TimeFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var now = items.FirstOrDefault(i => i.Label == "Now");
        var ticks = items.FirstOrDefault(i => i.Label == "Ticks");
        var unixTime = items.FirstOrDefault(i => i.Label == "UnixTime");
        var format = items.FirstOrDefault(i => i.Label == "Format");

        Assert.Contains(items, i => i.Label == "Now");         Assert.NotNull(now);
        Assert.Contains(items, i => i.Label == "Ticks");         Assert.NotNull(ticks);
        Assert.Contains(items, i => i.Label == "UnixTime");         Assert.NotNull(unixTime);
        Assert.Contains(items, i => i.Label == "Format");         Assert.NotNull(format);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task RandomFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var random = items.FirstOrDefault(i => i.Label == "Random");
        var randomInt = items.FirstOrDefault(i => i.Label == "RandomInt");
        var randomDouble = items.FirstOrDefault(i => i.Label == "RandomDouble");

        Assert.Contains(items, i => i.Label == "Random");         Assert.NotNull(random);
        Assert.Contains(items, i => i.Label == "RandomInt");         Assert.NotNull(randomInt);
        Assert.Contains(items, i => i.Label == "RandomDouble");         Assert.NotNull(randomDouble);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task VectorFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var create = items.FirstOrDefault(i => i.Label == "Create");
        var add = items.FirstOrDefault(i => i.Label == "Add");
        var dot = items.FirstOrDefault(i => i.Label == "Dot");
        var cross = items.FirstOrDefault(i => i.Label == "Cross");
        var magnitude = items.FirstOrDefault(i => i.Label == "Magnitude");

        Assert.Contains(items, i => i.Label == "Create");         Assert.NotNull(create);
        Assert.Contains(items, i => i.Label == "Add");         Assert.NotNull(add);
        Assert.Contains(items, i => i.Label == "Dot");         Assert.NotNull(dot);
        Assert.Contains(items, i => i.Label == "Cross");         Assert.NotNull(cross);
        Assert.Contains(items, i => i.Label == "Magnitude");         Assert.NotNull(magnitude);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task CryptographyFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var md5 = items.FirstOrDefault(i => i.Label == "Md5");
        var sha256 = items.FirstOrDefault(i => i.Label == "Sha256");
        var sha512 = items.FirstOrDefault(i => i.Label == "Sha512");
        var aesEncrypt = items.FirstOrDefault(i => i.Label == "AesEncrypt");
        var aesDecrypt = items.FirstOrDefault(i => i.Label == "AesDecrypt");

        Assert.Contains(items, i => i.Label == "Md5");         Assert.NotNull(md5);
        Assert.Contains(items, i => i.Label == "Sha256");         Assert.NotNull(sha256);
        Assert.Contains(items, i => i.Label == "Sha512");         Assert.NotNull(sha512);
        Assert.Contains(items, i => i.Label == "AesEncrypt");         Assert.NotNull(aesEncrypt);
        Assert.Contains(items, i => i.Label == "AesDecrypt");         Assert.NotNull(aesDecrypt);

        _output.WriteLine($"Found {items.Count} items");
    }

    [Fact]
    public async Task AllBuiltInFunctions_ShouldBeAvailable()
    {
        var code = @"";
        var uri = "file:///test.old8";
        var documentManager = new DocumentManager();
        documentManager.UpdateDocument(uri, code);

        var handler = new CompletionHandler(documentManager);
        var request = new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = new Uri(uri) },
            Position = new Position(0, 0)
        };

        var result = await handler.Handle(request, CancellationToken.None);
        Assert.NotNull(result); Assert.NotEmpty(result.Items); Assert.All(result.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));

        var items = result.Items.ToList();
        var functions = items.Where(i => i.Kind == CompletionItemKind.Function).ToList();

        _output.WriteLine($"Total built-in functions: {functions.Count}");
        foreach (var func in functions.Take(20))
        {
            _output.WriteLine($"  - {func.Label}");
        }

        Assert.True(functions.Count > 0);
    }
}
