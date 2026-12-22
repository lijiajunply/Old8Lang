using Old8Lang.LanguageServer.Services;

namespace Old8Lang.Tests.LanguageServer.Services;

public sealed class CrossFileRefactorEngineTests
{
    [Fact]
    public void MoveFilesRefactorPlanner_RewritesImportsInCallerAndMovedFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "old8-mv-test");
        var mainPath = Path.Combine(root, "src", "main.old8");
        var helperPath = Path.Combine(root, "src", "helper.old8");
        var commonPath = Path.Combine(root, "src", "common.old8");
        var movedHelperPath = Path.Combine(root, "src", "utils", "helper.old8");

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [mainPath] = """
                import "./helper" as h
                h.run()
                """,
            [helperPath] = """
                import "./common" as c
                func run() { c.ok() }
                """,
            [commonPath] = "func ok() {}"
        };

        var plan = MoveFilesRefactorPlanner.Plan(
            root,
            [new RefactorFileMoveEntry(helperPath, movedHelperPath)],
            files);

        Assert.Empty(plan.BlockingReasons);
        Assert.Equal(2, plan.FileChanges.Count);

        var mainChange = Assert.Single(plan.FileChanges, f => f.RelativePath == "src/main.old8");
        var mainEdit = Assert.Single(mainChange.Edits);
        Assert.Equal("./helper", mainEdit.OriginalText);
        Assert.Equal("./utils/helper", mainEdit.NewText);
        Assert.Equal(RefactorCertainty.Proven, mainEdit.Certainty);

        var helperChange = Assert.Single(plan.FileChanges, f => f.RelativePath == "src/helper.old8");
        Assert.NotNull(helperChange.NewUri);
        var helperEdit = Assert.Single(helperChange.Edits);
        Assert.Equal("./common", helperEdit.OriginalText);
        Assert.Equal("../common", helperEdit.NewText);
    }

    [Fact]
    public void MoveFilesRefactorPlanner_BlocksReadOnlyPackagesDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "old8-pkg-test");
        var pkgFile = Path.Combine(root, "packages", "std", "math.old8");
        var dstFile = Path.Combine(root, "src", "math.old8");

        var plan = MoveFilesRefactorPlanner.Plan(
            root,
            [new RefactorFileMoveEntry(pkgFile, dstFile)],
            new Dictionary<string, string> { [pkgFile] = "func add(a, b) { return a + b }" });

        Assert.NotEmpty(plan.BlockingReasons);
        Assert.Empty(plan.FileChanges);
    }

    [Fact]
    public void SafeDeleteAndMoveSymbolPlanner_SeparatesProvenAndDynamicUncertain()
    {
        var root = Path.Combine(Path.GetTempPath(), "old8-sd-test");
        var libPath = Path.Combine(root, "lib.old8");
        var callerPath = Path.Combine(root, "caller.old8");
        var dynPath = Path.Combine(root, "dynamic.old8");

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [libPath] = """
                func legacyCalc(x) {
                    return x + 1
                }
                """,
            [callerPath] = """
                from "./lib" import legacyCalc
                legacyCalc(10)
                """,
            [dynPath] = """
                obj.legacyCalc(5)
                """
        };

        var plan = SafeDeleteAndMoveSymbolPlanner.PlanSafeDelete(root, libPath, "legacyCalc", files);
        Assert.Empty(plan.BlockingReasons);

        var dynChange = Assert.Single(plan.FileChanges, f => f.RelativePath == "dynamic.old8");
        var dynEdit = Assert.Single(dynChange.Edits);
        Assert.Equal(RefactorCertainty.DynamicUncertain, dynEdit.Certainty);
        Assert.False(dynEdit.DefaultSelected);

        var callerChange = Assert.Single(plan.FileChanges, f => f.RelativePath == "caller.old8");
        Assert.Contains(callerChange.Edits, e => e.Category == "import" && e.Certainty == RefactorCertainty.Proven);

        var targetPath = Path.Combine(root, "target.old8");
        var movePlan = SafeDeleteAndMoveSymbolPlanner.PlanMoveSymbol(root, libPath, targetPath, "legacyCalc", files);
        Assert.Equal(2, movePlan.FileChanges.Count);
        Assert.Contains(movePlan.FileChanges, f => f.IsCreate && f.RelativePath == "target.old8");
    }

    [Fact]
    public void ChangeSignatureV2Planner_ReordersAndAddsDefaultArgAndFlagsDynamicMember()
    {
        var root = Path.Combine(Path.GetTempPath(), "old8-cs-test");
        var declPath = Path.Combine(root, "math.old8");
        var callerPath = Path.Combine(root, "app.old8");

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [declPath] = "func formatPrice(amount:double, currency:string) { return currency }",
            [callerPath] = """
                formatPrice(99.5, "USD")
                dynObj.formatPrice(10.0, "EUR")
                """
        };

        var plan = ChangeSignatureV2Planner.Plan(
            root,
            declPath,
            "formatPrice",
            [
                new SignatureParameterSpec("currency", OriginalIndex: 1, TypeAnnotation: "string"),
                new SignatureParameterSpec("amount", OriginalIndex: 0, TypeAnnotation: "double"),
                new SignatureParameterSpec("precision", OriginalIndex: null, TypeAnnotation: "int", DefaultCallArgument: "2")
            ],
            files);

        var declChange = Assert.Single(plan.FileChanges, f => f.RelativePath == "math.old8");
        Assert.Equal("currency:string, amount:double, precision:int", Assert.Single(declChange.Edits).NewText);

        var appChange = Assert.Single(plan.FileChanges, f => f.RelativePath == "app.old8");
        Assert.Equal(2, appChange.Edits.Count);

        var staticCall = Assert.Single(appChange.Edits, e => e.Certainty == RefactorCertainty.Proven);
        Assert.Equal("\"USD\", 99.5, 2", staticCall.NewText);
        Assert.True(staticCall.DefaultSelected);

        var dynCall = Assert.Single(appChange.Edits, e => e.Certainty == RefactorCertainty.DynamicUncertain);
        Assert.Equal("\"EUR\", 10.0, 2", dynCall.NewText);
        Assert.False(dynCall.DefaultSelected);
    }
}
