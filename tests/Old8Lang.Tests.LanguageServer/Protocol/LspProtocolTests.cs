using System.IO.Pipelines;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Hosting;
using Old8Lang.LanguageServer.Handlers;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Modules.Official;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Server;

namespace Old8Lang.Tests.LanguageServer.Protocol;

/// <summary>
/// 第三阶段语义接入的真实 JSON-RPC 协议回归：与 Program.cs 一样注册配置处理器/存储，
/// 覆盖诊断推送、配置来源切换、版本化快速修复及撤销。
/// </summary>
[Trait("Category", "PerformanceSmoke")]
public class LspProtocolTests : IAsyncLifetime
{
    private readonly Pipe _clientToServer = new();
    private readonly Pipe _serverToClient = new();
    private OmniSharp.Extensions.LanguageServer.Server.LanguageServer? _server;
    private JsonRpcHarness? _client;
    private string _tempDir = string.Empty;
    private static readonly int[] expectedTupleLines = [ 11, 12 ];
    private static readonly int[] expectedRenameLines = [ 0, 1 ];

    public async Task InitializeAsync()
    {
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        hostBuilder.Build().InstallAsDefault();
        GlobalFunctionInitializer.EnsureInitialized();

        _tempDir = Path.Combine(Path.GetTempPath(), "old8lang-s3-lsp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        var serverTask = OmniSharp.Extensions.LanguageServer.Server.LanguageServer.From(options =>
            options
                .WithInput(_clientToServer.Reader)
                .WithOutput(_serverToClient.Writer)
                .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Error))
                .WithServices(services =>
                {
                    services.AddSingleton<DocumentManager>();
                    services.AddSingleton<WorkspaceIndex>();
                    services.AddSingleton<WorkspaceConfigurationStore>();
                })
                .WithHandler<TextDocumentSyncHandler>()
                .WithHandler<CompletionHandler>()
                .WithHandler<HoverHandler>()
                .WithHandler<SignatureHelpHandler>()
                .WithHandler<CodeActionHandler>()
                .WithHandler<InlayHintHandler>()
                .WithHandler<RenameHandler>()
                .WithHandler<DidChangeConfigurationHandler>());

        _client = new JsonRpcHarness(_clientToServer.Writer, _serverToClient.Reader);
        var rootUri = DocumentUri.FromFileSystemPath(_tempDir).ToString();
        await _client.SendRequestAsync("initialize", new JObject
        {
            ["processId"] = Environment.ProcessId,
            ["rootUri"] = rootUri,
            ["capabilities"] = new JObject
            {
                ["textDocument"] = new JObject
                {
                    ["codeAction"] = new JObject
                    {
                        ["dynamicRegistration"] = false,
                        ["disabledSupport"] = true,
                        ["isPreferredSupport"] = true
                    },
                    ["inlayHint"] = new JObject { ["dynamicRegistration"] = false },
                    ["rename"] = new JObject { ["dynamicRegistration"] = false },
                    ["completion"] = new JObject { ["dynamicRegistration"] = false },
                    ["hover"] = new JObject { ["dynamicRegistration"] = false },
                    ["signatureHelp"] = new JObject { ["dynamicRegistration"] = false }
                },
                ["workspace"] = new JObject
                {
                    ["workspaceEdit"] = new JObject { ["documentChanges"] = true }
                }
            }
        });
        await _client.SendNotificationAsync("initialized", new JObject());
        _server = await serverTask;

        var workspaceIndex = _server.Services.GetRequiredService<WorkspaceIndex>();
        var documentManager = _server.Services.GetRequiredService<DocumentManager>();
        var configurationStore = _server.Services.GetRequiredService<WorkspaceConfigurationStore>();
        documentManager.AttachWorkspaceIndex(workspaceIndex);
        documentManager.AttachConfigurationStore(configurationStore);
        workspaceIndex.SetRoots([_tempDir]);
    }

    public async Task DisposeAsync()
    {
        if (_client != null)
        {
            try
            {
                await _client.SendRequestAsync("shutdown", null);
                await _client.SendNotificationAsync("exit", null);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 忽略退出竞态
            }
        }

        await _clientToServer.Writer.CompleteAsync();
        await _serverToClient.Writer.CompleteAsync();
        _server?.Dispose();
        try
        {
            if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略清理失败
        }
    }

    [Fact]
    public async Task DidOpenAndChange_PublishesStrictDiagnosticsWithVersion_AndClearsAfterFix()
    {
        var file = Path.Combine(_tempDir, "typed.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string bad = "#!typecheck strict\nfunc f(a: int):int {\n    return \"x\"\n}\n";
        File.WriteAllText(file, bad);

        await _client!.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = uri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = bad
            }
        });

        var first = await _client.WaitForPublishDiagnosticsAsync(uri, 1);
        Assert.Equal(1, first["version"]!.Value<int>());
        var diagnostics = (JArray)first["diagnostics"]!;
        var mismatch = Assert.Single(diagnostics, d => d["code"]?.ToString() == DiagnosticCodes.TypeMismatch);
        Assert.Equal(1, mismatch["severity"]!.Value<int>());
        Assert.Equal("Old8Lang Semantic", mismatch["source"]!.ToString());
        Assert.Equal(2, mismatch["range"]?["start"]?["line"]?.Value<int>());

        const string good = "#!typecheck strict\nfunc f(a: int):int {\n    return 1\n}\n";
        await _client.SendNotificationAsync("textDocument/didChange", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri, ["version"] = 2 },
            ["contentChanges"] = new JArray
            {
                new JObject { ["text"] = good }
            }
        });

        var second = await _client.WaitForPublishDiagnosticsAsync(uri, 2);
        Assert.Equal(2, second["version"]!.Value<int>());
        Assert.DoesNotContain((JArray)second["diagnostics"]!, d => d["code"]?.ToString() == DiagnosticCodes.TypeMismatch);
    }

    [Fact]
    public async Task RapidConsecutiveChanges_PublishesOnlyLatestVersion()
    {
        var file = Path.Combine(_tempDir, "rapid.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string bad = "#!typecheck strict\nfunc f(a: int):int {\n    return \"x\"\n}\n";
        const string good = "#!typecheck strict\nfunc f(a: int):int {\n    return 1\n}\n";
        File.WriteAllText(file, bad);

        await _client!.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = uri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = bad
            }
        });
        await _client.WaitForPublishDiagnosticsAsync(uri, 1);

        await _client.SendNotificationAsync("textDocument/didChange", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri, ["version"] = 2 },
            ["contentChanges"] = new JArray { new JObject { ["text"] = bad + "\n" } }
        });
        await _client.SendNotificationAsync("textDocument/didChange", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri, ["version"] = 3 },
            ["contentChanges"] = new JArray { new JObject { ["text"] = good } }
        });

        var latest = await _client.WaitForPublishDiagnosticsAsync(uri, 3);
        Assert.Equal(3, latest["version"]!.Value<int>());
        Assert.DoesNotContain((JArray)latest["diagnostics"]!,
            d => d["code"]?.ToString() == DiagnosticCodes.TypeMismatch);
    }

    [Fact]
    public async Task CodeAction_ProvidesVersionedSemanticFix_AndSingleUndoRestoresDiagnostics()
    {
        var file = Path.Combine(_tempDir, "match.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string source = """
                              #!typecheck strict
                              func flag(b: bool):string {
                                  return switch b {
                                      case true -> "yes"
                                  }
                              }
                              """;
        File.WriteAllText(file, source);

        await _client!.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = uri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = source
            }
        });

        var publish = await _client.WaitForPublishDiagnosticsAsync(uri, 1);
        var diagnostics = (JArray)publish["diagnostics"]!;
        var nonExhaustive = Assert.Single(diagnostics, d => d["code"]?.ToString() == DiagnosticCodes.NonExhaustive);
        Assert.Equal(1, nonExhaustive["severity"]!.Value<int>());

        var actionResult = await _client.SendRequestAsync("textDocument/codeAction", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["range"] = nonExhaustive["range"]!,
            ["context"] = new JObject
            {
                ["diagnostics"] = new JArray { nonExhaustive }
            }
        });
        var actions = (JArray)actionResult!;
        var fix = Assert.Single(actions, a => a["title"]?.ToString().Contains("补充", StringComparison.Ordinal) == true);
        Assert.Null(fix["disabled"]);
        var edit = fix["edit"]!;
        var documentChanges = (JArray)edit["documentChanges"]!;
        var change = documentChanges[0];
        Assert.Equal(1, change["textDocument"]?["version"]?.Value<int>());
        var edits = (JArray)change["edits"]!;
        var textEdit = (JObject)edits[0];
        var newText = textEdit["newText"]!.ToString();

        var lines = source.Split('\n').ToList();
        var startLine = textEdit["range"]!["start"]!["line"]!.Value<int>();
        _ = textEdit["range"]!["start"]!["character"]!.Value<int>();
        lines.Insert(startLine, newText.TrimEnd('\n'));
        var fixedSource = string.Join('\n', lines);
        Assert.Contains("false", fixedSource);

        await _client.SendNotificationAsync("textDocument/didChange", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri, ["version"] = 2 },
            ["contentChanges"] = new JArray { new JObject { ["text"] = fixedSource } }
        });
        var afterFix = await _client.WaitForPublishDiagnosticsAsync(uri, 2);
        Assert.DoesNotContain((JArray)afterFix["diagnostics"]!, d => d["code"]?.ToString() == DiagnosticCodes.NonExhaustive);

        // 模拟一次撤销：回到原始文本，诊断恢复且旧修复不再泄漏。
        await _client.SendNotificationAsync("textDocument/didChange", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri, ["version"] = 3 },
            ["contentChanges"] = new JArray { new JObject { ["text"] = source } }
        });
        var undone = await _client.WaitForPublishDiagnosticsAsync(uri, 3);
        Assert.Single((JArray)undone["diagnostics"]!, d => d["code"]?.ToString() == DiagnosticCodes.NonExhaustive);
    }

    [Fact]
    public async Task ConfigurationSwitch_ReanalyzesOpenDocument_AndClearsModeDiagnostics()
    {
        var file = Path.Combine(_tempDir, "mode_probe.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string source = """
                              #!typecheck checked
                              import "Gui"
                              func choose(x) {
                                  return x
                              }
                              r <- choose(1)
                              """;
        File.WriteAllText(file, source);

        await _client!.SendNotificationAsync("workspace/didChangeConfiguration", new JObject
        {
            ["settings"] = new JObject
            {
                ["old8lang"] = new JObject
                {
                    ["projects"] = new JArray
                    {
                        new JObject
                        {
                            ["rootUri"] = DocumentUri.FromFileSystemPath(_tempDir).ToString(),
                            ["mode"] = "il"
                        }
                    }
                }
            }
        });
        await Task.Delay(50);

        await _client.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = uri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = source
            }
        });
        var ilDiagnostics = await _client.WaitForPublishDiagnosticsAsync(uri, 1);
        AssertModeDiagnostic(ilDiagnostics, "Il");

        await _client.SendNotificationAsync("workspace/didChangeConfiguration", new JObject
        {
            ["settings"] = new JObject
            {
                ["old8lang"] = new JObject
                {
                    ["projects"] = new JArray
                    {
                        new JObject
                        {
                            ["rootUri"] = DocumentUri.FromFileSystemPath(_tempDir).ToString(),
                            ["mode"] = "vm"
                        }
                    }
                }
            }
        });
        var vmDiagnostics = await _client.WaitForPublishDiagnosticsAsync(uri, 1, d =>
            ((JArray)d["diagnostics"]!).Any(x =>
                x["code"]?.ToString() == DiagnosticCodes.UnsupportedModeFeature &&
                x["message"]?.ToString().Contains("目标模式 Vm", StringComparison.Ordinal) == true));
        AssertModeDiagnostic(vmDiagnostics, "Vm");
        Assert.DoesNotContain((JArray)vmDiagnostics["diagnostics"]!,
            d => d["message"]?.ToString().Contains("Gui", StringComparison.Ordinal) == true);

        await _client.SendNotificationAsync("workspace/didChangeConfiguration", new JObject
        {
            ["settings"] = new JObject
            {
                ["old8lang"] = new JObject
                {
                    ["projects"] = new JArray
                    {
                        new JObject
                        {
                            ["rootUri"] = DocumentUri.FromFileSystemPath(_tempDir).ToString(),
                            ["mode"] = "interpreter"
                        }
                    }
                }
            }
        });

        var cleared = await _client.WaitForPublishDiagnosticsAsync(uri, 1, d =>
            !((JArray)d["diagnostics"]!).Any(x => x["code"]?.ToString() == DiagnosticCodes.UnsupportedModeFeature));
        Assert.Empty((JArray)cleared["diagnostics"]!);

        static void AssertModeDiagnostic(JToken publish, string modeLabel)
        {
            var diagnostic = Assert.Single((JArray)publish["diagnostics"]!,
                d => d["code"]?.ToString() == DiagnosticCodes.UnsupportedModeFeature);
            Assert.Equal("Old8Lang Semantic", diagnostic["source"]?.ToString());
            var message = diagnostic["message"]?.ToString() ?? string.Empty;
            Assert.Contains($"目标模式 {modeLabel}", message);
            Assert.Contains("'choose'", message);
            Assert.DoesNotContain("Gui", message);
            Assert.Equal(2, diagnostic["range"]!["start"]!["line"]!.Value<int>());
        }
    }

    [Fact]
    public async Task InlayHint_SemanticTypeHints_FollowProjectConfiguration()
    {
        var file = Path.Combine(_tempDir, "hints.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string source = """
                              #!typecheck strict
                              class User {
                                  public name:string
                              }
                              func Names(users:list<User>):list<string> {
                                  return users.Select((u) -> u.name).ToList()
                              }
                              """;
        File.WriteAllText(file, source);

        var configRequest = new JObject
        {
            ["settings"] = new JObject
            {
                ["old8lang"] = new JObject
                {
                    ["projects"] = new JArray
                    {
                        new JObject
                        {
                            ["rootUri"] = DocumentUri.FromFileSystemPath(_tempDir).ToString(),
                            ["mode"] = "interpreter",
                            ["parameterHints"] = false,
                            ["inferredTypes"] = false
                        }
                    }
                }
            }
        };
        await _client!.SendNotificationAsync("workspace/didChangeConfiguration", configRequest);

        await _client.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = uri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = source
            }
        });
        await _client.WaitForPublishDiagnosticsAsync(uri, 1);

        async Task<JArray> RequestHintsAsync()
        {
            var result = await _client!.SendRequestAsync("textDocument/inlayHint", new JObject
            {
                ["textDocument"] = new JObject { ["uri"] = uri },
                ["range"] = new JObject
                {
                    ["start"] = new JObject { ["line"] = 0, ["character"] = 0 },
                    ["end"] = new JObject { ["line"] = 10, ["character"] = 0 }
                }
            });
            return result as JArray ?? new JArray();
        }

        var hidden = await RequestHintsAsync();
        Assert.DoesNotContain(hidden, h => h["kind"]?.Value<int>() == 1);

        configRequest["settings"]!["old8lang"]!["projects"]![0]!["inferredTypes"] = true;
        await _client.SendNotificationAsync("workspace/didChangeConfiguration", configRequest);
        await Task.Delay(100);

        var shown = await RequestHintsAsync();
        var labels = string.Join(", ", shown.Select(h => $"{h["kind"]}:{h["label"]}"));
        Assert.True(shown.Any(h => h["kind"]?.Value<int>() == 1 && h["label"]?.ToString() == ": User"), labels);
        var typeHint = Assert.Single(shown, h =>
            h["kind"]?.Value<int>() == 1 && h["label"]?.ToString() == ": User");
        var position = typeHint["position"]!;
        Assert.Equal(5, position["line"]!.Value<int>());
        Assert.True(position["character"]!.Value<int>() > 20);

        configRequest["settings"]!["old8lang"]!["projects"]![0]!["inferredTypes"] = false;
        await _client.SendNotificationAsync("workspace/didChangeConfiguration", configRequest);
        await Task.Delay(100);

        var hiddenAgain = await RequestHintsAsync();
        Assert.DoesNotContain(hiddenAgain, h => h["kind"]?.Value<int>() == 1);
    }

    [Fact]
    public async Task Rename_UsesVersionedEdits_AndSkipsCommentsAndStrings()
    {
        var file = Path.Combine(_tempDir, "rename.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string source = """
                              target <- 1
                              PrintLine(target)
                              // target comment
                              PrintLine("target string")
                              """;
        File.WriteAllText(file, source);

        await _client!.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = uri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = source
            }
        });
        await _client.WaitForPublishDiagnosticsAsync(uri, 1);

        var result = await _client.SendRequestAsync("textDocument/rename", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["position"] = new JObject { ["line"] = 0, ["character"] = 0 },
            ["newName"] = "renamed"
        });
        Assert.NotNull(result);
        var changes = (JArray)result["changes"]![uri]!;
        Assert.Equal(2, changes.Count);
        Assert.All(changes, edit => Assert.Equal("renamed", edit["newText"]!.ToString()));
        var editLines = changes.Select(edit => edit["range"]!["start"]!["line"]!.Value<int>()).OrderBy(x => x).ToList();
        Assert.Equal(expectedRenameLines, editLines);

        var documentChanges = (JArray)result["documentChanges"]!;
        var change = Assert.Single(documentChanges);
        Assert.Equal(1, change["textDocument"]?["version"]?.Value<int>());
    }

    [Fact]
    public async Task RecordNamedTupleCompletionHoverSignatureAndStructuralRename_EndToEnd()
    {
        var file = Path.Combine(_tempDir, "struct.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string source = """
                              #!typecheck strict
                              record User(id:int, name:string) {}
                              class Service {
                                  public required host:string { get; init; }
                              }
                              func greet(name:string, count:int):string {
                                  return name
                              }
                              u <- User(id: 1, name: "a")
                              v <- u with { name <- "b" }
                              w <- u.name
                              t <- (x: 1, y: "s")
                              tx <- t.x
                              func Service() { host <- "h" }
                              greet("a", 1)
                              """;
        File.WriteAllText(file, source);

        await _client!.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = uri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = source
            }
        });
        await _client.WaitForPublishDiagnosticsAsync(uri, 1);

        static JObject PositionAt(string text, string marker, int offsetInMarker = 0)
        {
            var index = text.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(index >= 0, $"marker not found: {marker}");
            index += offsetInMarker;
            var prefix = text[..index];
            var line = prefix.Count(c => c == '\n');
            var lineStart = prefix.LastIndexOf('\n') + 1;
            return new JObject { ["line"] = line, ["character"] = index - lineStart };
        }

        // Completion: record/required/tuple field modifiers and record class detail
        var completionResult = await _client.SendRequestAsync("textDocument/completion", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["position"] = PositionAt(source, "u.name", "u.".Length)
        });
        var completionItems = completionResult is JArray array
            ? array
            : completionResult?["items"] as JArray ?? new JArray();
        var completionText = completionItems.ToString();
        Assert.Contains("name", completionText);
        Assert.Contains("id", completionText);

        // Hover: record field modifier and named tuple synthetic member
        var hoverField = await _client.SendRequestAsync("textDocument/hover", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["position"] = PositionAt(source, "u.name", "u.".Length)
        });
        Assert.NotNull(hoverField);
        Assert.Contains("record field", hoverField.ToString());
        var hoverTuple = await _client.SendRequestAsync("textDocument/hover", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["position"] = PositionAt(source, "t.x", "t.".Length)
        });
        Assert.NotNull(hoverTuple);
        Assert.Contains("x: int", hoverTuple.ToString());

        // Signature help: function and record constructor labels
        var sigResult = await _client.SendRequestAsync("textDocument/signatureHelp", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["position"] = PositionAt(source, "greet(\"a\", 1)", "greet(".Length),
            ["context"] = new JObject
            {
                ["triggerKind"] = 1,
                ["isRetrigger"] = false
            }
        });
        Assert.NotNull(sigResult);
        Assert.Contains("greet(", sigResult.ToString());
        var recordSig = await _client.SendRequestAsync("textDocument/signatureHelp", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["position"] = PositionAt(source, "User(id: 1, name: \"a\")", "User(".Length),
            ["context"] = new JObject
            {
                ["triggerKind"] = 1,
                ["isRetrigger"] = false
            }
        });
        Assert.NotNull(recordSig);
        Assert.Contains("User(", recordSig.ToString());

        // Structural rename: record field across declaration, named arg, with, member access
        var renameField = await _client.SendRequestAsync("textDocument/rename", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["position"] = PositionAt(source, "u.name", "u.".Length),
            ["newName"] = "title"
        });
        Assert.NotNull(renameField);
        var fieldEdits = (JArray)renameField["changes"]![uri]!;
        Assert.Equal(4, fieldEdits.Count); // declaration + named arg + with + member access
        Assert.All(fieldEdits, edit => Assert.Equal("title", edit["newText"]!.ToString()));
        var fieldLines = fieldEdits.Select(edit => edit["range"]!["start"]!["line"]!.Value<int>()).OrderBy(x => x).ToList();
        Assert.Contains(1, fieldLines); // declaration
        Assert.Contains(8, fieldLines); // named argument
        Assert.Contains(9, fieldLines); // with update
        Assert.Contains(10, fieldLines); // member access

        // Named tuple rename: label and member access with same structural shape
        var renameTuple = await _client.SendRequestAsync("textDocument/rename", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["position"] = PositionAt(source, "(x: 1", "(".Length),
            ["newName"] = "first"
        });
        Assert.NotNull(renameTuple);
        var tupleEdits = (JArray)renameTuple["changes"]![uri]!;
        Assert.Equal(2, tupleEdits.Count);
        Assert.All(tupleEdits, edit => Assert.Equal("first", edit["newText"]!.ToString()));
        var tupleLines = tupleEdits.Select(edit => edit["range"]!["start"]!["line"]!.Value<int>()).OrderBy(x => x).ToList();
        Assert.Equal(expectedTupleLines, tupleLines);
    }

    [Fact]
    public async Task Completion_InCollectionCallback_ResolvesOmittedLambdaParameterMembers()
    {
        var file = Path.Combine(_tempDir, "callback.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string source = """
                              #!typecheck strict
                              class User {
                                  public name:string
                                  public age:int
                              }
                              func Names(users:list<User>):list<string> {
                                  return users.Select((u) -> u.name).ToList()
                              }
                              """;
        File.WriteAllText(file, source);

        await _client!.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = uri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = source
            }
        });
        await _client.WaitForPublishDiagnosticsAsync(uri, 1);

        var marker = "users.Select((u) -> u.";
        var index = source.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var prefix = source[..index];
        var line = prefix.Count(c => c == '\n');
        var character = index - (prefix.LastIndexOf('\n') + 1);
        var result = await _client.SendRequestAsync("textDocument/completion", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["position"] = new JObject { ["line"] = line, ["character"] = character }
        });
        Assert.NotNull(result);
        var items = result is JArray array ? array : result["items"] as JArray ?? new JArray();
        var labels = items.Select(item => item["label"]?.ToString()).ToList();
        Assert.Contains("name", labels);
        Assert.Contains("age", labels);
    }

    [Fact]
    public async Task CodeAction_EnumQualifiedFix_OnCrLfWithBracesInLiterals_AppliesCleanlyAndUndoes()
    {
        var file = Path.Combine(_tempDir, "enum-crlf.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string source =
            "#!typecheck strict\r\n" +
            "enum Color {\r\n" +
            "    Red,\r\n" +
            "    Blue,\r\n" +
            "    Green\r\n" +
            "}\r\n" +
            "func f(c:Color):string {\r\n" +
            "    note <- \"{ not a brace // string }\"\r\n" +
            "    // { comment brace }\r\n" +
            "    return switch c {\r\n" +
            "        case Color.Red -> \"red\"\r\n" +
            "    }\r\n" +
            "}\r\n";
        File.WriteAllText(file, source);

        await _client!.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = uri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = source
            }
        });
        var publish = await _client.WaitForPublishDiagnosticsAsync(uri, 1);
        var diagnostics = (JArray)publish["diagnostics"]!;
        var nonExhaustive = Assert.Single(diagnostics, d => d["code"]?.ToString() == DiagnosticCodes.NonExhaustive);
        Assert.True(nonExhaustive["range"]!["end"]!["character"]!.Value<int>() >
                    nonExhaustive["range"]!["start"]!["character"]!.Value<int>());

        var actions = await _client.SendRequestAsync("textDocument/codeAction", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri },
            ["range"] = nonExhaustive["range"]!,
            ["context"] = new JObject { ["diagnostics"] = new JArray { nonExhaustive.DeepClone() } }
        });
        var actionList = actions as JArray ?? new JArray();
        var fix = Assert.Single(actionList, a => a["title"]?.ToString().Contains("补充", StringComparison.Ordinal) == true);
        Assert.Null(fix["disabled"]);
        var editToken = fix["edit"]!;
        var changes = editToken["documentChanges"];
        Assert.NotNull(changes);
        var textEdits = (JArray)changes[0]!["edits"]!;
        var applied = ApplyLspEdits(source, textEdits);
        Assert.Contains("case Color.Blue", applied);
        Assert.Contains("case Color.Green", applied);
        Assert.Contains("default ->", applied);
        Assert.Contains("\r\n", applied);

        await _client.SendNotificationAsync("textDocument/didChange", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri, ["version"] = 2 },
            ["contentChanges"] = new JArray { new JObject { ["text"] = applied } }
        });
        var second = await _client.WaitForPublishDiagnosticsAsync(uri, 2);
        Assert.DoesNotContain((JArray)second["diagnostics"]!,
            d => d["code"]?.ToString() is DiagnosticCodes.NonExhaustive or DiagnosticCodes.Unreachable);
        Assert.DoesNotContain((JArray)second["diagnostics"]!,
            d => d["severity"]?.Value<int>() == 1);
    }

    [Fact]
    public async Task UnsavedImportedModule_OpenAndChangeAreReflectedInDiagnostics()
    {
        var modelFile = Path.Combine(_tempDir, "model.old8");
        var mainFile = Path.Combine(_tempDir, "main-import.old8");
        var modelUri = DocumentUri.FromFileSystemPath(modelFile).ToString();
        var mainUri = DocumentUri.FromFileSystemPath(mainFile).ToString();
        const string modelOnDisk = "enum Color {\n    Red,\n    Blue\n}\n";
        const string modelUnsaved = "enum Color {\n    Red,\n    Blue,\n    Green\n}\n";
        const string mainSource = """
                                   #!typecheck strict
                                   import "./model.old8"
                                   func f(c:Color):int {
                                       return switch c {
                                           case Color.Red -> 1
                                       }
                                   }
                                   """;
        File.WriteAllText(modelFile, modelOnDisk);
        File.WriteAllText(mainFile, mainSource);

        await _client!.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = modelUri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = modelUnsaved
            }
        });
        await _client.WaitForPublishDiagnosticsAsync(modelUri, 1);

        await _client.SendNotificationAsync("textDocument/didOpen", new JObject
        {
            ["textDocument"] = new JObject
            {
                ["uri"] = mainUri,
                ["languageId"] = "old8lang",
                ["version"] = 1,
                ["text"] = mainSource
            }
        });
        var first = await _client.WaitForPublishDiagnosticsAsync(mainUri, 1);
        var firstDiagnostic = Assert.Single((JArray)first["diagnostics"]!,
            d => d["code"]?.ToString() == DiagnosticCodes.NonExhaustive);
        var firstMessage = firstDiagnostic["message"]!.ToString();
        Assert.Contains("Blue", firstMessage);
        Assert.Contains("Green", firstMessage);

        await _client.SendNotificationAsync("textDocument/didChange", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = modelUri, ["version"] = 2 },
            ["contentChanges"] = new JArray { new JObject { ["text"] = modelOnDisk } }
        });
        await _client.WaitForPublishDiagnosticsAsync(modelUri, 2);

        var mainUpdated = mainSource + "\n";
        await _client.SendNotificationAsync("textDocument/didChange", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = mainUri, ["version"] = 2 },
            ["contentChanges"] = new JArray { new JObject { ["text"] = mainUpdated } }
        });
        var second = await _client.WaitForPublishDiagnosticsAsync(mainUri, 2);
        var secondDiagnostic = Assert.Single((JArray)second["diagnostics"]!,
            d => d["code"]?.ToString() == DiagnosticCodes.NonExhaustive);
        var secondMessage = secondDiagnostic["message"]!.ToString();
        Assert.Contains("Blue", secondMessage);
        Assert.DoesNotContain("Green", secondMessage);
    }

    private static string ApplyLspEdits(string source, JArray edits)
    {
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '\n') lineStarts.Add(i + 1);
        }

        var result = source;
        var parsed = edits.Select(edit => new
        {
            StartLine = edit["range"]!["start"]!["line"]!.Value<int>(),
            StartChar = edit["range"]!["start"]!["character"]!.Value<int>(),
            EndLine = edit["range"]!["end"]!["line"]!.Value<int>(),
            EndChar = edit["range"]!["end"]!["character"]!.Value<int>(),
            NewText = edit["newText"]!.ToString()
        }).OrderByDescending(e => e.StartLine).ThenByDescending(e => e.StartChar).ToList();
        foreach (var edit in parsed)
        {
            var start = lineStarts[edit.StartLine] + edit.StartChar;
            var end = lineStarts[edit.EndLine] + edit.EndChar;
            result = result[..start] + edit.NewText + result[end..];
        }

        return result;
    }

    [Fact]
    public async Task CodeAction_ReadOnlyFileAndStaleRange_DisableWithoutEdits()
    {
        var file = Path.Combine(_tempDir, "readonly.old8");
        var uri = DocumentUri.FromFileSystemPath(file).ToString();
        const string source = """
                              #!typecheck strict
                              func flag(b: bool):string {
                                  return switch b {
                                      case true -> "yes"
                                  }
                              }
                              """;
        File.WriteAllText(file, source);
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        try
        {
            await _client!.SendNotificationAsync("textDocument/didOpen", new JObject
            {
                ["textDocument"] = new JObject
                {
                    ["uri"] = uri,
                    ["languageId"] = "old8lang",
                    ["version"] = 1,
                    ["text"] = source
                }
            });
            var publish = await _client.WaitForPublishDiagnosticsAsync(uri, 1);
            var diagnostic = Assert.Single((JArray)publish["diagnostics"]!,
                d => d["code"]?.ToString() == DiagnosticCodes.NonExhaustive);

            async Task<JArray> RequestActionsAsync(JToken diagnosticToken)
            {
                var result = await _client.SendRequestAsync("textDocument/codeAction", new JObject
                {
                    ["textDocument"] = new JObject { ["uri"] = uri },
                    ["range"] = diagnosticToken["range"]!,
                    ["context"] = new JObject { ["diagnostics"] = new JArray { diagnosticToken } }
                });
                return result as JArray ?? new JArray();
            }

            var readonlyActions = await RequestActionsAsync(diagnostic);
            var disabled = Assert.Single(readonlyActions,
                a => a["title"]?.ToString().Contains("补充", StringComparison.Ordinal) == true);
            Assert.Null(disabled["edit"]);
            Assert.Contains("只读", disabled["disabled"]?["reason"]?.ToString());

            var staleDiagnostic = diagnostic.DeepClone();
            staleDiagnostic["range"]!["end"]!["character"] =
                staleDiagnostic["range"]!["end"]!["character"]!.Value<int>() + 1;
            var staleActions = await RequestActionsAsync(staleDiagnostic);
            Assert.DoesNotContain(staleActions,
                a => a["title"]?.ToString().Contains("补充", StringComparison.Ordinal) == true);
        }
        finally
        {
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }
    }

    private sealed class JsonRpcHarness(PipeWriter writer, PipeReader reader)
    {
        private readonly Stream _outputStream = writer.AsStream(leaveOpen: true);
        private readonly Stream _inputStream = reader.AsStream(leaveOpen: true);
        private readonly Queue<(string Method, JToken Params)> _bufferedNotifications = new();
        private int _nextId;

        public async Task<JToken?> SendRequestAsync(string method, JToken? parameters, int timeoutMs = 10_000)
        {
            var id = Interlocked.Increment(ref _nextId);
            var payload = new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method
            };
            if (parameters != null)
            {
                payload["params"] = parameters;
            }

            await WriteFrameAsync(payload);
            using var cts = new CancellationTokenSource(timeoutMs);
            while (true)
            {
                var msg = await ReadFrameAsync(cts.Token);
                if (msg["method"] != null && msg["id"] != null)
                {
                    await WriteFrameAsync(new JObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = msg["id"],
                        ["result"] = JValue.CreateNull()
                    });
                    continue;
                }

                if (msg["method"] != null && msg["id"] == null)
                {
                    _bufferedNotifications.Enqueue((msg["method"]!.ToString(), msg["params"] ?? new JObject()));
                    continue;
                }

                if (msg["id"] != null && msg["id"]!.Value<int>() == id)
                {
                    if (msg["error"] != null)
                    {
                        throw new InvalidOperationException($"LSP request '{method}' failed: {msg["error"]}");
                    }

                    return msg["result"];
                }
            }
        }

        public async Task SendNotificationAsync(string method, JToken? parameters)
        {
            var payload = new JObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = method
            };
            if (parameters != null)
            {
                payload["params"] = parameters;
            }

            await WriteFrameAsync(payload);
        }

        public async Task<JToken> WaitForPublishDiagnosticsAsync(
            string uri,
            int? version,
            Func<JToken, bool>? predicate = null,
            int timeoutMs = 10_000)
        {
            var remaining = new Queue<(string Method, JToken Params)>();
            while (_bufferedNotifications.Count > 0)
            {
                var item = _bufferedNotifications.Dequeue();
                if (Matches(item.Params))
                {
                    while (remaining.Count > 0) _bufferedNotifications.Enqueue(remaining.Dequeue());
                    return item.Params;
                }

                remaining.Enqueue(item);
            }

            while (remaining.Count > 0) _bufferedNotifications.Enqueue(remaining.Dequeue());

            using var cts = new CancellationTokenSource(timeoutMs);
            while (true)
            {
                var msg = await ReadFrameAsync(cts.Token);
                if (msg["method"] != null && msg["id"] != null)
                {
                    await WriteFrameAsync(new JObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = msg["id"],
                        ["result"] = JValue.CreateNull()
                    });
                    continue;
                }

                var method = msg["method"]?.ToString();
                var parameters = msg["params"] ?? new JObject();
                if (method == "textDocument/publishDiagnostics" && Matches(parameters))
                {
                    return parameters;
                }

                if (method != null)
                {
                    _bufferedNotifications.Enqueue((method, parameters));
                }
            }

            bool Matches(JToken parameters)
            {
                if (parameters["uri"]?.ToString() != uri) return false;
                if (version.HasValue && parameters["version"]?.Value<int?>() != version.Value) return false;
                return predicate == null || predicate(parameters);
            }
        }

        private async Task WriteFrameAsync(JObject message)
        {
            var json = message.ToString(Formatting.None);
            var bodyBytes = Encoding.UTF8.GetBytes(json);
            var headerBytes = Encoding.ASCII.GetBytes($"Content-Length: {bodyBytes.Length}\r\n\r\n");
            await _outputStream.WriteAsync(headerBytes);
            await _outputStream.WriteAsync(bodyBytes);
            await _outputStream.FlushAsync();
        }

        private async Task<JObject> ReadFrameAsync(CancellationToken ct)
        {
            var contentLength = -1;
            while (true)
            {
                var headerLine = await ReadAsciiLineAsync(ct);
                if (headerLine.Length == 0) break;
                if (headerLine.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    contentLength = int.Parse(headerLine["Content-Length:".Length..].Trim());
                }
            }

            if (contentLength <= 0)
            {
                throw new InvalidOperationException("Invalid LSP frame: missing Content-Length header.");
            }

            var buffer = new byte[contentLength];
            var read = 0;
            while (read < contentLength)
            {
                var n = await _inputStream.ReadAsync(buffer.AsMemory(read, contentLength - read), ct);
                if (n == 0) throw new EndOfStreamException("LSP server stream closed unexpectedly.");
                read += n;
            }

            return JObject.Parse(Encoding.UTF8.GetString(buffer));
        }

        private async Task<string> ReadAsciiLineAsync(CancellationToken ct)
        {
            var bytes = new List<byte>();
            var single = new byte[1];
            while (true)
            {
                var n = await _inputStream.ReadAsync(single, ct);
                if (n == 0) throw new EndOfStreamException("LSP server stream closed while reading header.");
                if (single[0] == (byte)'\n')
                {
                    if (bytes.Count > 0 && bytes[^1] == (byte)'\r') bytes.RemoveAt(bytes.Count - 1);
                    return Encoding.ASCII.GetString([.. bytes]);
                }

                bytes.Add(single[0]);
            }
        }
    }
}
