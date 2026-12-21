using System.Text;
using System.Text.Json;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Ide.Core;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>
/// IDE 编辑与项目运行增强（P0–P5）的本地能力验收：文档分类、环境文件语义、
/// JSON 局部编辑、诊断、补全上下文、片段展开、断点行跟踪、脱敏与原子写入。
/// 这些能力全部位于 <c>Old8Lang.Ide.Core</c>，不依赖任何执行后端。
/// </summary>
public class IdeEnhancementTests
{
    [Fact]
    public void DocumentClassifier_RoutesOnlyOld8SourceToLsp()
    {
        Assert.Equal(true, DocumentClassifier.IsOld8Source("/tmp/demo.old8"));
        Assert.Equal(true, DocumentClassifier.IsOld8Source("/tmp/DEMO.OLD8"));
        Assert.Equal(false, DocumentClassifier.IsOld8Source("/tmp/demo.ol"));
        Assert.Equal(false, DocumentClassifier.IsOld8Source("/tmp/demo.json"));

        Assert.Equal(IdeDocumentKind.Old8Source, DocumentClassifier.Classify("/tmp/demo.old8"));
        Assert.Equal(IdeDocumentKind.Other, DocumentClassifier.Classify("/tmp/notes.txt"));

        Assert.Equal(true, LspClient.IsSyncableDocument("/tmp/demo.old8"));
        Assert.Equal(false, LspClient.IsSyncableDocument("/tmp/demo.ol"));
        Assert.Equal(false, LspClient.IsSyncableDocument("/tmp/o8package.json"));
        Assert.Equal(false, LspClient.IsSyncableDocument("/tmp/.env"));
    }

    [Fact]
    public void JsonCompletionProvider_FollowsObjectHierarchyAndFiltersExistingFields()
    {
        var root = "{\n  \"projectName\": \"demo\",\n  ";
        var rootCandidates = JsonCompletionProvider.GetCandidates(root, root.Length, isProjectConfig: true);
        Assert.Contains(rootCandidates, c => c.Label == "scripts" && c.IsProperty);
        Assert.DoesNotContain(rootCandidates, c => c.Label == "projectName");
        Assert.DoesNotContain(rootCandidates, c => c.Label == "runtime");

        var nested = "{\n  \"old8lang\": {\n    ";
        var nestedCandidates = JsonCompletionProvider.GetCandidates(nested, nested.Length, isProjectConfig: true);
        Assert.Contains(nestedCandidates, c => c.Label == "runtime" && c.IsProperty);
        Assert.Contains(nestedCandidates, c => c.Label == "environments" && c.IsProperty);

        var env = "{\n  \"old8lang\": {\n    \"environments\": {\n      \"prod\": {\n        ";
        var envCandidates = JsonCompletionProvider.GetCandidates(env, env.Length, isProjectConfig: true);
        Assert.Contains(envCandidates, c => c.Label == "env" && c.IsProperty);
        Assert.Contains(envCandidates, c => c.Label == "logLevel" && c.IsProperty);

        var plainJson = JsonCompletionProvider.GetCandidates("{\n  ", 4, isProjectConfig: false);
        Assert.DoesNotContain(plainJson, c => c.IsProperty);

        var runtimeValue = "{\"old8lang\": {\"runtime\": ";
        var valueCandidates = JsonCompletionProvider.GetCandidates(runtimeValue, runtimeValue.Length, isProjectConfig: true);
        Assert.Contains(valueCandidates, c => c.InsertText == "\"interpreter\"");
        Assert.Contains(valueCandidates, c => c.InsertText == "\"vm\"");
        Assert.Single(valueCandidates, c => c.InsertText == "true");
        Assert.Single(valueCandidates, c => c.InsertText == "{}");

        const string quoted = "{\"old8lang\": {\"runtime\": \"i\"}}";
        var openingQuote = quoted.IndexOf("\"i\"", StringComparison.Ordinal);
        var stringValueCandidates =
            JsonCompletionProvider.GetStringValueCandidates(quoted, openingQuote, isProjectConfig: true);
        Assert.Contains(stringValueCandidates, c => c.InsertText == "\"interpreter\"");
        Assert.All(stringValueCandidates, c => Assert.StartsWith("\"", c.InsertText));
        Assert.DoesNotContain(stringValueCandidates, c => c.InsertText is "true" or "null");
    }

    [Fact]
    public void JsonCompletion_AutoClosedPropertyQuoteIsConsumedOnAccept()
    {
        // 编辑器在对象内自动补出 ""，光标停在中间；再输入 m 后接受 main 属性。
        const string template = "{\n  \"\"\n}";
        var openingQuote = template.IndexOf('"');
        var typed = template.Insert(openingQuote + 1, "m");
        var caret = openingQuote + 2;

        var candidate = JsonCompletionProvider.GetCandidates(typed, openingQuote, isProjectConfig: true)
            .Single(c => c.IsProperty && c.Label == "main");
        var insertText = candidate.InsertText.TrimStart('"');

        var removal = JsonCompletionProvider.GetTrailingStringRemovalLength(typed, caret);
        Assert.Equal(1, removal);

        var start = openingQuote + 1;
        var updated = typed[..start] + insertText + typed[(caret + removal)..];
        Assert.Equal("{\n  \"main\": \n}", updated);
        Assert.DoesNotContain("\"\"", updated);

        // 光标后若还有残留字符，同样要一并吞掉。
        var residual = "{\n  \"main\"\n}";
        var residualCaret = residual.IndexOf('m') + 1;
        Assert.Equal(4, JsonCompletionProvider.GetTrailingStringRemovalLength(residual, residualCaret));
    }

    [Fact]
    public void ProjectConfigValidator_AllowsExplicitNullForOptionalFields()
    {
        const string optionalNulls = """
        {
          "projectName": "demo",
          "version": "1.0.0",
          "description": null,
          "author": null,
          "license": null,
          "projectUrl": null,
          "main": null,
          "framework": null,
          "registry": null,
          "old8lang": {
            "version": null,
            "runtime": null,
            "environments": {
              "dev": {
                "runtime": null,
                "logLevel": null,
                "dependencies": null,
                "scripts": null
              }
            }
          }
        }
        """;
        Assert.Equal(true, ProjectConfigValidator.TryValidate(optionalNulls, out var error));

        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"projectName\": null}", out error));
        Assert.Contains("projectName", error);
        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"version\": null}", out error));
        Assert.Contains("version", error);
        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"tags\": null}", out error));
        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"scripts\": null}", out error));
        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"references\": null}", out error));
        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"old8lang\": null}", out error));
        Assert.Equal(false, ProjectConfigValidator.TryValidate(
            "{\"old8lang\": {\"environments\": {\"dev\": {\"env\": null}}}}", out error));
        Assert.Equal(false, ProjectConfigValidator.TryValidate(
            "{\"old8lang\": {\"environments\": {\"dev\": {\"debug\": null}}}}", out error));
    }

    [Fact]
    public void DocumentClassifier_ProjectManifestOnlyWhenAtWorkspaceRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "old8ide", Guid.NewGuid().ToString("N"));
        var manifest = Path.Combine(root, DocumentClassifier.ProjectConfigFileName);
        var nested = Path.Combine(root, "sub", DocumentClassifier.ProjectConfigFileName);

        Assert.Equal(IdeDocumentKind.ProjectConfig, DocumentClassifier.Classify(manifest, root));
        Assert.Equal(IdeDocumentKind.Json, DocumentClassifier.Classify(nested, root));
        Assert.Equal(IdeDocumentKind.Json, DocumentClassifier.Classify(manifest, workspaceRoot: null));
    }

    [Fact]
    public void DocumentClassifier_EnvScopesFollowAutoLoadRange()
    {
        var root = Path.Combine(Path.GetTempPath(), "old8ide", Guid.NewGuid().ToString("N"));

        Assert.Equal(true, DocumentClassifier.IsEnvFileName(".env"));
        Assert.Equal(true, DocumentClassifier.IsEnvFileName(".env.local"));
        Assert.Equal(true, DocumentClassifier.IsEnvFileName("prod.env"));
        Assert.Equal(true, DocumentClassifier.IsEnvFileName(".old8env"));
        Assert.Equal(true, DocumentClassifier.IsEnvFileName(".old8env.prod"));
        Assert.Equal(false, DocumentClassifier.IsEnvFileName(".environment"));

        Assert.Equal(true, DocumentClassifier.IsOld8EnvFileName(".old8env"));
        Assert.Equal(true, DocumentClassifier.IsOld8EnvFileName(".old8env.dev"));
        Assert.Equal(false, DocumentClassifier.IsOld8EnvFileName(".env"));

        Assert.Equal(EnvFileScope.ProjectCommon,
            DocumentClassifier.ClassifyEnvFile(Path.Combine(root, ".old8env"), root));
        Assert.Equal(EnvFileScope.ProjectEnvironment,
            DocumentClassifier.ClassifyEnvFile(Path.Combine(root, ".old8env.prod"), root));
        Assert.Equal("prod",
            DocumentClassifier.GetEnvScopeEnvironmentName(Path.Combine(root, ".old8env.prod")));
        Assert.Equal(EnvFileScope.GenericNotAutoLoaded,
            DocumentClassifier.ClassifyEnvFile(Path.Combine(root, ".env"), root));
        Assert.Equal(EnvFileScope.GenericNotAutoLoaded,
            DocumentClassifier.ClassifyEnvFile(Path.Combine(root, "sub", ".old8env"), root));
    }

    [Fact]
    public void EnvDocument_Old8EnvKeepsHashInsideValue()
    {
        var old8 = EnvDocument.Parse("KEY=value#not-comment\n", isOld8EnvFormat: true);
        var entry = Assert.Single(old8.Entries);
        Assert.Equal("value#not-comment", entry.Value);
        Assert.Null(entry.Comment);

        var generic = EnvDocument.Parse("KEY=value #comment\n", isOld8EnvFormat: false);
        var genericEntry = Assert.Single(generic.Entries);
        Assert.Equal("value", genericEntry.Value);
        Assert.Equal("#comment", genericEntry.Comment);
    }

    [Fact]
    public void EnvDocument_ReplacePreservesQuotesCommentsAndLineEndings()
    {
        var text = "A=1 # note\r\nB=\"x\"\r\n";
        var document = EnvDocument.Parse(text, isOld8EnvFormat: false);

        var updated = EnvDocument.ReplaceValue(text, document.Entries[0], "42");
        Assert.Equal("A=42 # note\r\nB=\"x\"\r\n", updated);

        var keyUpdated = EnvDocument.ReplaceKey(text, document.Entries[1], "C");
        Assert.Equal("A=1 # note\r\nC=\"x\"\r\n", keyUpdated);

        var appended = document.AppendEntry("B=\"x\"\r\n", "NEW", "v1");
        Assert.Equal("B=\"x\"\r\nNEW=v1\r\n", appended);

        var removed = EnvDocument.RemoveEntry(text, document.Entries[0]);
        Assert.Equal("B=\"x\"\r\n", removed);
    }

    [Fact]
    public void EnvDocument_DuplicateKeysReportAllLines()
    {
        var document = EnvDocument.Parse("A=1\nB=2\nA=3\n", isOld8EnvFormat: true);

        Assert.Equal(true, document.HasDuplicates);
        Assert.Equal([1, 3], document.GetDuplicateLines("A"));
        Assert.Empty(document.GetDuplicateLines("B"));
        Assert.Contains(document.Diagnostics, d => d.Severity == 2 && d.Key == "A");
    }

    [Fact]
    public void JsonDiagnosticsAnalyzer_FlagsLocalErrorsWithSource()
    {
        var invalid = JsonDiagnosticsAnalyzer.Analyze("{\"a\": }", isProjectConfig: false);
        Assert.NotEmpty(invalid);
        Assert.All(invalid, d => Assert.Equal("json-local", d.Source));
        Assert.Contains(invalid, d => d.Severity == 1);

        var duplicate = JsonDiagnosticsAnalyzer.Analyze("{\"a\":1,\"a\":2}", isProjectConfig: true);
        Assert.Contains(duplicate, d => d.Severity == 2 && d.Message.Contains("重复的键"));

        var clean = JsonDiagnosticsAnalyzer.Analyze("{\"a\":1,\"b\":[1,2]}", isProjectConfig: true);
        Assert.Empty(clean);
    }

    [Fact]
    public void JsonSourceIndex_ReportsDuplicateKeyOffset()
    {
        var index = JsonSourceIndex.Parse("{\n  \"a\": 1,\n  \"a\": 2\n}");
        Assert.Equal(true, index.IsValid);
        var duplicate = Assert.Single(index.DuplicateKeys);
        Assert.Equal("a", duplicate.Key);
        Assert.Equal(2, JsonSourceIndex.LineFromOffset("{\n  \"a\": 1,\n  \"a\": 2\n}", duplicate.SecondKeyStart));
    }

    [Fact]
    public void ProjectScriptIndex_OnlyTopLevelAndEnvironmentScripts()
    {
        const string json = """
            {
              "scripts": {
                "dev": "run dev"
              },
              "old8lang": {
                "scripts": {
                  "nested": "nope"
                },
                "environments": {
                  "prod": {
                    "scripts": {
                      "deploy": "run deploy"
                    }
                  }
                }
              }
            }
            """;

        var entries = ProjectScriptIndex.Parse(json);
        Assert.Equal(2, entries.Count);

        var dev = Assert.Single(entries, e => e.Name == "dev");
        Assert.Equal(false, dev.IsEnvironmentScript);
        Assert.Equal(3, dev.KeyLine);
        Assert.Equal("run dev", dev.Command);

        var deploy = Assert.Single(entries, e => e.Name == "deploy");
        Assert.Equal(true, deploy.IsEnvironmentScript);
        Assert.Equal("prod", deploy.EnvironmentName);
        Assert.Equal(12, deploy.KeyLine);

        Assert.DoesNotContain(entries, e => e.Name == "nested");
        Assert.Empty(ProjectScriptIndex.Parse("{ not json"));
    }

    [Fact]
    public void ProjectScriptEntry_MaskedCommandHidesSecrets()
    {
        var entry = new ProjectScriptEntry(
            "deploy", "tool --token=abc123 --verbose", false, null, 1, 1, 1, 1);
        Assert.Equal("tool --token=*** --verbose", entry.MaskedCommand);
    }

    [Fact]
    public void ProjectScriptIndex_DetectsExplicitEnvFileArguments()
    {
        Assert.Equal(true, ProjectScriptIndex.CommandDeclaresEnvFile("old8 run main.old8 --env .old8env.dev"));
        Assert.Equal(true, ProjectScriptIndex.CommandDeclaresEnvFile("old8 run main.old8 --env=.old8env.dev"));
        Assert.Equal(false, ProjectScriptIndex.CommandDeclaresEnvFile("old8 run main.old8 --verbose"));
        Assert.Equal(false, ProjectScriptIndex.CommandDeclaresEnvFile("echo --environment"));
    }

    [Fact]
    public void ProjectJsonTextEditor_PreservesLayoutAndUnknownFields()
    {
        var original = "{\r\n    \"customField\": {\r\n        \"keep\": true\r\n    },\r\n" +
                       "    \"description\": \"中文描述\",\r\n" +
                       "    \"note\": \"say \\\"hi\\\"\",\r\n" +
                       "    \"scripts\": {\r\n        \"dev\": \"run old\"\r\n    }\r\n}\r\n";
        Assert.Equal(true, ProjectJsonTextEditor.TryCreate(original, out var editor, out var error));

        Assert.Equal(true, editor.TrySetString(["scripts", "dev"], "run new", out var updated, out error));
        Assert.Contains("\"customField\"", updated);
        Assert.Contains("\"keep\": true", updated);
        Assert.Contains("中文描述", updated);
        Assert.Contains("\"note\": \"say \\\"hi\\\"\"", updated);
        Assert.Contains("run new", updated);
        Assert.DoesNotContain("run old", updated);
        Assert.Contains("\r\n", updated);
        Assert.DoesNotContain("\n\n", updated.Replace("\r\n", "\n"));

        var index = JsonSourceIndex.Parse(updated);
        Assert.Equal(true, index.IsValid);
        Assert.Equal("run new", index.FindBySegments("scripts", "dev")?.StringValue);
        Assert.Equal("中文描述", index.FindBySegments("description")?.StringValue);
        Assert.Equal("say \"hi\"", index.FindBySegments("note")?.StringValue);
        Assert.Equal(true, index.FindBySegments("customField", "keep")?.Kind == System.Text.Json.JsonValueKind.True);
    }

    [Fact]
    public void Old8EditContext_SuppressesCompletionInsideCommentsAndStrings()
    {
        var prefix = Old8EditContext.GetIdentifierPrefix("let fu", 6);
        Assert.Equal("fu", prefix.Text);
        Assert.Equal(4, prefix.StartOffset);

        Assert.Equal(true, Old8EditContext.IsInCommentOrString("a // x", 5));
        Assert.Equal(true, Old8EditContext.IsInCommentOrString("a = \"str\"", 7));
        Assert.Equal(false, Old8EditContext.IsInCommentOrString("a = \"str\"", 9));
        Assert.Equal(false, Old8EditContext.IsInCommentOrString("let value = 1", 6));

        Assert.Equal(true, Old8EditContext.IsAfterMemberAccessDot("a.", 2));
        Assert.Equal(false, Old8EditContext.IsAfterMemberAccessDot("a.b", 3));
        Assert.Equal(true, Old8EditContext.IsDecimalPoint("3.", 2));
        Assert.Equal(false, Old8EditContext.IsDecimalPoint("a.", 2));
    }

    [Fact]
    public void SnippetExpander_RemovesPlaceholdersAndPositionsCaret()
    {
        var result = SnippetExpander.Expand("Func ${1:name}($2) {\n\t$0\n}");
        Assert.Equal("Func name() {\n\t\n}", result.Text);
        Assert.Equal(15, result.CaretOffset);

        var placeholderOnly = SnippetExpander.Expand("let ${1:x} = $2");
        Assert.Equal("let x = ", placeholderOnly.Text);
        Assert.Equal(4, placeholderOnly.CaretOffset);

        var escaped = SnippetExpander.Expand("price \\$1");
        Assert.Equal("price $1", escaped.Text);
    }

    [Fact]
    public void SensitiveValueMasker_MasksCommandsJsonAndEnvValues()
    {
        Assert.Equal("deploy --token=***", SensitiveValueMasker.MaskCommand("deploy --token=abc123"));
        Assert.Equal("TOKEN=*** cmd", SensitiveValueMasker.MaskCommand("TOKEN=xyz cmd"));
        Assert.Equal("echo hi", SensitiveValueMasker.MaskCommand("echo hi"));

        const string json = """
            {
              "name": "demo",
              "old8lang": {
                "environments": {
                  "prod": {
                    "env": { "API_KEY": "s1", "URL": "http://host" }
                  }
                }
              }
            }
            """;
        var maskedJson = SensitiveValueMasker.MaskJsonEnvironmentValues(json);
        Assert.DoesNotContain("s1", maskedJson);
        Assert.DoesNotContain("http://host", maskedJson);
        Assert.Contains("\"demo\"", maskedJson);
        Assert.Contains(SensitiveValueMasker.Mask, maskedJson);

        var maskedEnv = SensitiveValueMasker.MaskEnvFileValues("A=1\nB=\"two\"\n# keep\n", isOld8EnvFormat: false);
        Assert.Equal("A=***\nB=\"***\"\n# keep\n", maskedEnv);
    }

    [Fact]
    public void BreakpointLineTracker_AdjustsLinesAroundEdits()
    {
        Assert.Equal(6, BreakpointLineTracker.Adjust(5, 1, 1, 1, 0, insertionAtLineStart: false));
        Assert.Equal(7, BreakpointLineTracker.Adjust(5, 5, 5, 2, 0, insertionAtLineStart: true));
        Assert.Equal(4, BreakpointLineTracker.Adjust(5, 3, 3, 0, 1, insertionAtLineStart: false));
        Assert.Equal(5, BreakpointLineTracker.Adjust(5, 5, 5, 0, 1, insertionAtLineStart: false));
        Assert.Equal(2, BreakpointLineTracker.Adjust(2, 5, 5, 3, 0, insertionAtLineStart: true));
    }

    [Fact]
    public void BreakpointLineTracker_MultiLineDeletionCoversRemovedSpan()
    {
        Assert.Equal(8, BreakpointLineTracker.ComputeChangedEndLine(5, 5, 3));
        Assert.Equal(7, BreakpointLineTracker.ComputeChangedEndLine(5, 7, 1));
        Assert.Equal(5, BreakpointLineTracker.ComputeChangedEndLine(5, 5, 0));

        var changedEnd = BreakpointLineTracker.ComputeChangedEndLine(5, 5, 3);
        Assert.Equal(6, BreakpointLineTracker.Adjust(9, 5, changedEnd, 0, 3, insertionAtLineStart: false));
        Assert.Equal(5, BreakpointLineTracker.Adjust(6, 5, changedEnd, 0, 3, insertionAtLineStart: false));
    }

    [Fact]
    public void AtomicFile_RoundTripsAndPreservesBomAndMode()
    {
        var directory = Path.Combine(Path.GetTempPath(), "old8ide", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "config.json");

        try
        {
            var bom = Encoding.UTF8.GetPreamble();
            File.WriteAllBytes(path, [.. bom, .. Encoding.UTF8.GetBytes("{\"a\":1}\n")]);

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            AtomicFile.Save(path, "{\"a\":2}\n");

            var bytes = File.ReadAllBytes(path);
            Assert.Equal(bom, bytes[..bom.Length]);
            Assert.Equal("{\"a\":2}\n", Encoding.UTF8.GetString(bytes[bom.Length..]));

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(path));
            }

            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ProjectJsonTextEditor_AddsAndRemovesPropertiesAndArrayItems()
    {
        const string threeProps = "{\n  \"a\": 1,\n  \"b\": 2,\n  \"c\": 3\n}";
        Assert.Equal(true, ProjectJsonTextEditor.TryCreate(threeProps, out var editor, out var error));

        Assert.Equal(true, editor.TryAddProperty([], "scripts", "{}", out var withScripts, out error));
        var added = JsonSourceIndex.Parse(withScripts);
        Assert.Equal(true, added.IsValid);
        Assert.Equal(JsonValueKind.Object, added.FindBySegments("scripts")?.Kind);
        Assert.Equal(JsonValueKind.Number, added.FindBySegments("a")?.Kind);

        // 键名中的引号与反斜杠必须转义，旧实现会写入空键。
        Assert.Equal(true, ProjectJsonTextEditor.TryCreate(withScripts, out var escapingEditor, out error));
        Assert.Equal(true, escapingEditor.TryAddProperty([], "a\"b\\c", "1", out var escapedKey, out error));
        var escapedIndex = JsonSourceIndex.Parse(escapedKey);
        Assert.Equal(true, escapedIndex.IsValid);
        Assert.Equal(JsonValueKind.Number, escapedIndex.FindBySegments("a\"b\\c")?.Kind);

        // 删除中间项：前一项的逗号保留，后续项仍可解析。
        Assert.Equal(true, editor.TryRemoveProperty([], "b", out var removedMiddle, out error));
        Assert.Equal("{\n  \"a\": 1,\n  \"c\": 3\n}", removedMiddle);
        Assert.Equal(true, JsonSourceIndex.Parse(removedMiddle).IsValid);

        // 删除末尾项：前一项的逗号要一并移除，不留下尾随逗号。
        Assert.Equal(true, ProjectJsonTextEditor.TryCreate(removedMiddle, out var tailEditor, out error));
        Assert.Equal(true, tailEditor.TryRemoveProperty([], "c", out var removedLast, out error));
        Assert.Equal("{\n  \"a\": 1\n}", removedLast);
        Assert.Equal(true, JsonSourceIndex.Parse(removedLast).IsValid);

        const string arrayJson = "{\n  \"tags\": [\n    \"a\",\n    \"b\",\n    \"c\"\n  ]\n}";
        Assert.Equal(true, ProjectJsonTextEditor.TryCreate(arrayJson, out var arrayEditor, out error));
        Assert.Equal(true, arrayEditor.TryAddArrayItem("tags", "\"d\"", out var addedItem, out error));
        var addedItemIndex = JsonSourceIndex.Parse(addedItem);
        Assert.Equal(true, addedItemIndex.IsValid);
        Assert.Equal(4, addedItemIndex.FindBySegments("tags")?.Children.Count);

        Assert.Equal(true, arrayEditor.TryRemoveArrayItem("tags", 0, out var removedHead, out error));
        var removedHeadTags = JsonSourceIndex.Parse(removedHead).FindBySegments("tags");
        Assert.Equal(true, JsonSourceIndex.Parse(removedHead).IsValid);
        Assert.Equal(2, removedHeadTags?.Children.Count);
        Assert.Equal("b", removedHeadTags?.Children[0].StringValue);

        Assert.Equal(true, arrayEditor.TryRemoveArrayItem("tags", 2, out var removedTail, out error));
        var removedTailIndex = JsonSourceIndex.Parse(removedTail);
        Assert.Equal(true, removedTailIndex.IsValid);
        Assert.Equal(2, removedTailIndex.FindBySegments("tags")?.Children.Count);
        Assert.Equal("b", removedTailIndex.FindBySegments("tags")?.Children[1].StringValue);
    }

    [Fact]
    public void ProjectConfigValidator_RejectsBrokenStructuresOnSave()
    {
        Assert.Equal(true, ProjectConfigValidator.TryValidate("{\"projectName\":\"demo\",\"unknown\":1}", out var error));
        Assert.Null(error);

        Assert.Equal(false, ProjectConfigValidator.TryValidate("{", out error));
        Assert.Contains("JSON 无效", error);

        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\n  \"a\": 1,\n  \"a\": 2\n}", out error));
        Assert.Contains("重复的键", error);

        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"main\": 42}", out error));
        Assert.Contains("main", error);

        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"references\": {}}", out error));
        Assert.Contains("references", error);

        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"references\": [{\"packageId\": 1}]}", out error));
        Assert.Contains("packageId", error);

        Assert.Equal(false, ProjectConfigValidator.TryValidate("{\"old8lang\": {\"environments\": {\"prod\": []}}}", out error));
        Assert.Contains("prod", error);

        Assert.Equal(false, ProjectConfigValidator.TryValidate("[]", out error));
        Assert.Contains("JSON 对象", error);
    }

    [Fact]
    public void EnvDocument_QuotedValueAfterWhitespaceIsParsedAndReplacedInPlace()
    {
        const string text = "KEY = \"va l\"\nESC=\"a\\\\b\\\"c\"\n";
        var document = EnvDocument.Parse(text, isOld8EnvFormat: true);

        var key = document.Entries[0];
        Assert.Equal("KEY", key.Key);
        Assert.Equal("va l", key.Value);

        var replaced = EnvDocument.ReplaceValue(text, key, "new");
        Assert.Equal("KEY = \"new\"\nESC=\"a\\\\b\\\"c\"\n", replaced);

        var escaped = document.Entries[1];
        Assert.Equal("a\\b\"c", escaped.Value);
        Assert.Equal(text, EnvDocument.ReplaceValue(text, escaped, escaped.Value));
    }

    [Fact]
    public void Old8EditContext_DistinguishesDecimalFromIdentifierMemberAccess()
    {
        Assert.Equal(true, Old8EditContext.IsDecimalPoint("3.14", 2));
        Assert.Equal(true, Old8EditContext.IsDecimalPoint("1_000.", 6));
        Assert.Equal(false, Old8EditContext.IsDecimalPoint("user1.", 6));
        Assert.Equal(false, Old8EditContext.IsDecimalPoint("foo_1.", 6));
        Assert.Equal(false, Old8EditContext.IsDecimalPoint("a.", 2));
    }

    [Fact]
    public void DocumentTabViewModel_DetectsExternalOverwriteByContentHash()
    {
        var (directory, path) = CreateTempDocument("demo.old8", "v1");
        try
        {
            var tab = new DocumentTabViewModel(path, "v1", workspaceRoot: directory);
            Assert.Equal(false, tab.CheckExternalModification());

            // 时间戳回退、同秒覆盖都要靠内容哈希检出。
            File.WriteAllText(path, "v2");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-10));
            Assert.Equal(true, tab.CheckExternalModification());

            tab.MarkDiskContent("v2");
            Assert.Equal(false, tab.HasExternalConflict);
            Assert.Equal(false, tab.IsDirty);
            Assert.Equal(false, tab.CheckExternalModification());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LspClient_NonOld8DocumentsAreIsolatedFromRequests()
    {
        await using var client = new LspClient(new ToolPathsResolver());
        var json = Path.Combine(Path.GetTempPath(), "o8package.json");
        var range = new LspRange(new LspPosition(0, 0), new LspPosition(0, 0));

        Assert.Null(await client.RequestAstAsync(json, documentVersion: 1));
        Assert.Empty(await client.RequestCompletionAsync(json, 0, 0));
        Assert.Null(await client.RequestHoverAsync(json, 0, 0));
        Assert.Null(await client.RequestSignatureHelpAsync(json, 0, 0));
        Assert.Empty(await client.RequestDefinitionAsync(json, 0, 0));
        Assert.Empty(await client.RequestReferencesAsync(json, 0, 0));
        Assert.Null(await client.RequestRenameAsync(json, 0, 0, "x"));
        Assert.Empty(await client.RequestDocumentSymbolsAsync(json));
        Assert.Empty(await client.RequestFormattingAsync(json));
        Assert.Empty(await client.RequestCodeActionsAsync(json, range, []));
        Assert.Empty(await client.RequestFoldingRangesAsync(json));
        Assert.Empty(await client.RequestDocumentHighlightsAsync(json, 0, 0));
        Assert.Empty(await client.RequestDocumentLinksAsync(json));
        Assert.Empty(await client.RequestCodeLensAsync(json));
        Assert.Empty(await client.RequestInlayHintsAsync(json, range));
        Assert.Empty(await client.RequestInlineValuesAsync(json, range, range));
        Assert.Empty(await client.RequestSelectionRangesAsync(json, 0, 0));
        Assert.Empty(await client.RequestCallHierarchyAsync(json, 0, 0));
        Assert.Empty(await client.RequestTypeHierarchyAsync(json, 0, 0));
        var hierarchyItem = new LspHierarchyItem("x", 12, "file:///tmp/o8package.json", range, range, default);
        Assert.Empty(await client.RequestIncomingCallsAsync(hierarchyItem));
        Assert.Empty(await client.RequestOutgoingCallsAsync(hierarchyItem));
        Assert.Equal(false, await client.UpdateDebugSnapshotAsync(json, 0, 0, null, clear: true));

        await client.DidOpenAsync(json, "{}", 1);
        await client.DidChangeAsync(json, "{}", 2);
        await client.DidSaveAsync(json);
        await client.DidCloseAsync(json);
        await client.FlushDocumentSyncAsync();
    }

    [Fact]
    public void ProjectFormViewModel_AddScriptAndDependencyRespectExistingShape()
    {
        const string original = "{\n  \"projectName\": \"demo\"\n}\n";
        var (directory, path) = CreateTempDocument("o8package.json", original);
        try
        {
            var tab = new DocumentTabViewModel(path, original, workspaceRoot: directory);
            Assert.Equal(true, tab.IsProjectConfig);
            var form = new ProjectFormViewModel(tab);

            form.NewScriptName = "dev";
            form.NewScriptCommand = "old8 run dev";
            form.AddScriptCommand.Execute(null);

            var afterScript = JsonSourceIndex.Parse(tab.Document.Text);
            Assert.Equal(true, afterScript.IsValid);
            Assert.Equal("old8 run dev", afterScript.FindBySegments("scripts", "dev")?.StringValue);
            Assert.Equal("", form.NewScriptName);

            form.NewPackageId = "demo.pkg";
            form.NewPackageVersion = "1.0.0";
            form.AddDependencyCommand.Execute(null);
            var afterDependency = JsonSourceIndex.Parse(tab.Document.Text);
            Assert.Equal(JsonValueKind.Array, afterDependency.FindBySegments("references")?.Kind);
            Assert.Equal("demo.pkg",
                afterDependency.FindBySegments("references")?.Children[0].Children
                    .FirstOrDefault(c => c.Key == "packageId")?.StringValue);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ProjectFormViewModel_RejectsDependencyWhenReferencesIsNotArray()
    {
        const string original = "{\n  \"references\": {}\n}\n";
        var (directory, path) = CreateTempDocument("o8package.json", original);
        try
        {
            var tab = new DocumentTabViewModel(path, original, workspaceRoot: directory);
            var form = new ProjectFormViewModel(tab);

            form.NewPackageId = "demo.pkg";
            form.AddDependencyCommand.Execute(null);

            Assert.Equal(original, tab.Document.Text);
            Assert.Contains("不是数组", form.StatusMessage);
            Assert.Equal("demo.pkg", form.NewPackageId);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ProjectFormViewModel_EnvironmentFieldsRequireSelectionAndValuesCanBeMasked()
    {
        const string original = """
            {
              "old8lang": {
                "environments": {
                  "prod": { "runtime": "interpreter", "env": { "API_KEY": "s1" } }
                }
              }
            }
            """;
        var (directory, path) = CreateTempDocument("o8package.json", original + "\n");
        try
        {
            var tab = new DocumentTabViewModel(path, original + "\n", workspaceRoot: directory);
            var form = new ProjectFormViewModel(tab);

            Assert.Equal(true, form.HasSelectedEnvironment);
            Assert.Equal("prod", form.SelectedEnvironment);

            form.EnvRuntime = "vm";
            Assert.Equal("vm",
                JsonSourceIndex.Parse(tab.Document.Text)
                    .FindBySegments("old8lang", "environments", "prod", "runtime")?.StringValue);

            var variable = Assert.Single(form.EnvironmentVariables);
            variable.ToggleRevealCommand.Execute(null);
            Assert.Equal(true, variable.IsRevealed);
            form.MaskAllRevealed();
            Assert.Equal(false, variable.IsRevealed);

            form.SelectedEnvironment = null;
            Assert.Equal(false, form.HasSelectedEnvironment);
            var before = tab.Document.Text;
            form.EnvRuntime = "il";
            form.EnvLogLevel = "debug";
            form.EnvDebug = true;
            Assert.Equal(before, tab.Document.Text);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void EnvFormViewModel_MaskAllRevealedClearsRevealedRows()
    {
        const string content = "A=1\nB=2\n";
        var (directory, path) = CreateTempDocument(".old8env", content);
        try
        {
            var tab = new DocumentTabViewModel(path, content, workspaceRoot: directory);
            Assert.Equal(true, tab.IsEnvFile);
            var form = new EnvFormViewModel(tab, directory);
            tab.EnvForm = form;

            var row = form.Rows[0];
            row.ToggleRevealCommand.Execute(null);
            Assert.Equal(true, row.IsRevealed);

            form.MaskAllRevealed();
            Assert.Equal(false, row.IsRevealed);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void WorkspaceService_FileAndDirectoryCrud_ValidatesAndPersists()
    {
        var root = Path.Combine(Path.GetTempPath(), "old8ide-crud", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var ws = new WorkspaceService();
            ws.OpenFolderOrProject(root);

            // 创建目录与嵌套文件
            var dirPath = ws.CreateDirectory(root, "src/utils");
            Assert.Equal(true, Directory.Exists(dirPath));

            var filePath = ws.CreateFile(dirPath, "helper.old8", "PrintLine(\"hi\")\n");
            Assert.Equal(true, File.Exists(filePath));
            Assert.Equal("PrintLine(\"hi\")\n", File.ReadAllText(filePath));

            // 重命名文件与目录
            var renamedFile = ws.RenamePath(filePath, "math.old8");
            Assert.Equal(false, File.Exists(filePath));
            Assert.Equal(true, File.Exists(renamedFile));

            var renamedDir = ws.RenamePath(dirPath, "common");
            Assert.Equal(false, Directory.Exists(dirPath));
            Assert.Equal(true, File.Exists(Path.Combine(renamedDir, "math.old8")));

            // 禁止路径逃逸、重名覆盖与删除/重命名工作区根
            Assert.Throws<ArgumentException>(() => ws.CreateFile(root, "../escape.old8"));
            Assert.Throws<IOException>(() => ws.CreateFile(renamedDir, "math.old8"));
            Assert.Throws<InvalidOperationException>(() => ws.RenamePath(root, "other"));
            Assert.Throws<InvalidOperationException>(() => ws.DeletePath(root));

            // 删除目录
            ws.DeletePath(renamedDir);
            Assert.Equal(false, Directory.Exists(renamedDir));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static (string Directory, string Path) CreateTempDocument(string fileName, string content)
    {
        var directory = Path.Combine(Path.GetTempPath(), "old8ide", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        File.WriteAllText(path, content);
        return (directory, path);
    }
}
