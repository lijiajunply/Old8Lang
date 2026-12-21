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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var printLine = items.FirstOrDefault(i => i.Label == "PrintLine");
        var print = items.FirstOrDefault(i => i.Label == "Print");

        Assert.NotNull(printLine); Assert.NotSame(null, printLine);
        Assert.NotNull(print); Assert.NotSame(null, print);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var sqrt = items.FirstOrDefault(i => i.Label == "Sqrt");
        var abs = items.FirstOrDefault(i => i.Label == "Abs");
        var max = items.FirstOrDefault(i => i.Label == "Max");
        var min = items.FirstOrDefault(i => i.Label == "Min");

        Assert.NotNull(sqrt); Assert.NotSame(null, sqrt);
        Assert.NotNull(abs); Assert.NotSame(null, abs);
        Assert.NotNull(max); Assert.NotSame(null, max);
        Assert.NotNull(min); Assert.NotSame(null, min);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var len = items.FirstOrDefault(i => i.Label == "Len");
        var concat = items.FirstOrDefault(i => i.Label == "Concat");
        var substring = items.FirstOrDefault(i => i.Label == "Substring");
        var contains = items.FirstOrDefault(i => i.Label == "Contains");
        var toStr = items.FirstOrDefault(i => i.Label == "ToStr");
        var replace = items.FirstOrDefault(i => i.Label == "Replace");

        Assert.NotNull(len); Assert.NotSame(null, len);
        Assert.NotNull(concat); Assert.NotSame(null, concat);
        Assert.NotNull(substring); Assert.NotSame(null, substring);
        Assert.NotNull(contains); Assert.NotSame(null, contains);
        Assert.NotNull(toStr); Assert.NotSame(null, toStr);
        Assert.NotNull(replace); Assert.NotSame(null, replace);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var add = items.FirstOrDefault(i => i.Label == "Add");
        var remove = items.FirstOrDefault(i => i.Label == "Remove");
        var count = items.FirstOrDefault(i => i.Label == "Count");
        var isEmpty = items.FirstOrDefault(i => i.Label == "IsEmpty");
        var clear = items.FirstOrDefault(i => i.Label == "Clear");

        Assert.NotNull(add); Assert.NotSame(null, add);
        Assert.NotNull(remove); Assert.NotSame(null, remove);
        Assert.NotNull(count); Assert.NotSame(null, count);
        Assert.NotNull(isEmpty); Assert.NotSame(null, isEmpty);
        Assert.NotNull(clear); Assert.NotSame(null, clear);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var toInt = items.FirstOrDefault(i => i.Label == "ToInt");
        var toDouble = items.FirstOrDefault(i => i.Label == "ToDouble");
        var toStr = items.FirstOrDefault(i => i.Label == "ToStr");
        var toBool = items.FirstOrDefault(i => i.Label == "ToBool");
        var toChar = items.FirstOrDefault(i => i.Label == "ToChar");

        Assert.NotNull(toInt); Assert.NotSame(null, toInt);
        Assert.NotNull(toDouble); Assert.NotSame(null, toDouble);
        Assert.NotNull(toStr); Assert.NotSame(null, toStr);
        Assert.NotNull(toBool); Assert.NotSame(null, toBool);
        Assert.NotNull(toChar); Assert.NotSame(null, toChar);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var typeofFunc = items.FirstOrDefault(i => i.Label == "TypeOf");
        var isType = items.FirstOrDefault(i => i.Label == "IsType");

        Assert.NotNull(typeofFunc); Assert.NotSame(null, typeofFunc);
        Assert.NotNull(isType); Assert.NotSame(null, isType);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var delay = items.FirstOrDefault(i => i.Label == "Delay");
        var whenAll = items.FirstOrDefault(i => i.Label == "WhenAll");
        var whenAny = items.FirstOrDefault(i => i.Label == "WhenAny");
        var awaitFunc = items.FirstOrDefault(i => i.Label == "Await" || i.Label == "await");

        Assert.NotNull(delay); Assert.NotSame(null, delay);
        Assert.NotNull(whenAll); Assert.NotSame(null, whenAll);
        Assert.NotNull(whenAny); Assert.NotSame(null, whenAny);
        Assert.NotNull(awaitFunc); Assert.NotSame(null, awaitFunc);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var openFile = items.FirstOrDefault(i => i.Label == "OpenFile");
        var readFile = items.FirstOrDefault(i => i.Label == "ReadFile");
        var writeFile = items.FirstOrDefault(i => i.Label == "WriteFile");
        var closeFile = items.FirstOrDefault(i => i.Label == "CloseFile");
        var deleteFile = items.FirstOrDefault(i => i.Label == "DeleteFile");
        var exists = items.FirstOrDefault(i => i.Label == "FileExists");

        Assert.NotNull(openFile); Assert.NotSame(null, openFile);
        Assert.NotNull(readFile); Assert.NotSame(null, readFile);
        Assert.NotNull(writeFile); Assert.NotSame(null, writeFile);
        Assert.NotNull(closeFile); Assert.NotSame(null, closeFile);
        Assert.NotNull(deleteFile); Assert.NotSame(null, deleteFile);
        Assert.NotNull(exists); Assert.NotSame(null, exists);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var osInfo = items.FirstOrDefault(i => i.Label == "OsInfo");
        var platform = items.FirstOrDefault(i => i.Label == "Platform");
        var environ = items.FirstOrDefault(i => i.Label == "Environ");
        var getEnv = items.FirstOrDefault(i => i.Label == "GetEnv");

        Assert.NotNull(osInfo); Assert.NotSame(null, osInfo);
        Assert.NotNull(platform); Assert.NotSame(null, platform);
        Assert.NotNull(environ); Assert.NotSame(null, environ);
        Assert.NotNull(getEnv); Assert.NotSame(null, getEnv);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var clear = items.FirstOrDefault(i => i.Label == "Clear");
        var write = items.FirstOrDefault(i => i.Label == "Write");
        var writeLine = items.FirstOrDefault(i => i.Label == "WriteLine");
        var read = items.FirstOrDefault(i => i.Label == "Read");

        Assert.NotNull(clear); Assert.NotSame(null, clear);
        Assert.NotNull(write); Assert.NotSame(null, write);
        Assert.NotNull(writeLine); Assert.NotSame(null, writeLine);
        Assert.NotNull(read); Assert.NotSame(null, read);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var parse = items.FirstOrDefault(i => i.Label == "Parse");
        var stringify = items.FirstOrDefault(i => i.Label == "Stringify");
        var jsonType = items.FirstOrDefault(i => i.Label == "JsonType");
        var toJson = items.FirstOrDefault(i => i.Label == "ToJson");

        Assert.NotNull(parse); Assert.NotSame(null, parse);
        Assert.NotNull(stringify); Assert.NotSame(null, stringify);
        Assert.NotNull(jsonType); Assert.NotSame(null, jsonType);
        Assert.NotNull(toJson); Assert.NotSame(null, toJson);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var now = items.FirstOrDefault(i => i.Label == "Now");
        var ticks = items.FirstOrDefault(i => i.Label == "Ticks");
        var unixTime = items.FirstOrDefault(i => i.Label == "UnixTime");
        var format = items.FirstOrDefault(i => i.Label == "Format");

        Assert.NotNull(now); Assert.NotSame(null, now);
        Assert.NotNull(ticks); Assert.NotSame(null, ticks);
        Assert.NotNull(unixTime); Assert.NotSame(null, unixTime);
        Assert.NotNull(format); Assert.NotSame(null, format);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var random = items.FirstOrDefault(i => i.Label == "Random");
        var randomInt = items.FirstOrDefault(i => i.Label == "RandomInt");
        var randomDouble = items.FirstOrDefault(i => i.Label == "RandomDouble");

        Assert.NotNull(random); Assert.NotSame(null, random);
        Assert.NotNull(randomInt); Assert.NotSame(null, randomInt);
        Assert.NotNull(randomDouble); Assert.NotSame(null, randomDouble);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var create = items.FirstOrDefault(i => i.Label == "Create");
        var add = items.FirstOrDefault(i => i.Label == "Add");
        var dot = items.FirstOrDefault(i => i.Label == "Dot");
        var cross = items.FirstOrDefault(i => i.Label == "Cross");
        var magnitude = items.FirstOrDefault(i => i.Label == "Magnitude");

        Assert.NotNull(create); Assert.NotSame(null, create);
        Assert.NotNull(add); Assert.NotSame(null, add);
        Assert.NotNull(dot); Assert.NotSame(null, dot);
        Assert.NotNull(cross); Assert.NotSame(null, cross);
        Assert.NotNull(magnitude); Assert.NotSame(null, magnitude);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var md5 = items.FirstOrDefault(i => i.Label == "Md5");
        var sha256 = items.FirstOrDefault(i => i.Label == "Sha256");
        var sha512 = items.FirstOrDefault(i => i.Label == "Sha512");
        var aesEncrypt = items.FirstOrDefault(i => i.Label == "AesEncrypt");
        var aesDecrypt = items.FirstOrDefault(i => i.Label == "AesDecrypt");

        Assert.NotNull(md5); Assert.NotSame(null, md5);
        Assert.NotNull(sha256); Assert.NotSame(null, sha256);
        Assert.NotNull(sha512); Assert.NotSame(null, sha512);
        Assert.NotNull(aesEncrypt); Assert.NotSame(null, aesEncrypt);
        Assert.NotNull(aesDecrypt); Assert.NotSame(null, aesDecrypt);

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
        Assert.NotNull(result); Assert.NotSame(null, result);

        var items = result.Items.ToList();
        var functions = items.Where(i => i.Kind == CompletionItemKind.Function).ToList();

        _output.WriteLine($"Total built-in functions: {functions.Count}");
        foreach (var func in functions.Take(20))
        {
            _output.WriteLine($"  - {func.Label}");
        }

        Assert.Equal(true, functions.Count > 0);
    }
}
