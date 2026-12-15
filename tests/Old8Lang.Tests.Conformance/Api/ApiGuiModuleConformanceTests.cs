using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Gui 模块方法（API-MOD-310..316）公共行为契约：解释模式支持，IL/VM 明确拒绝。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiGuiModuleConformanceTests
{
    private static readonly string[] GuiIds =
    [
        "API-MOD-310", "API-MOD-311", "API-MOD-312", "API-MOD-313",
        "API-MOD-314", "API-MOD-315", "API-MOD-316"
    ];

    private static IReadOnlyDictionary<ExecutionMode, ModeExpectation> UnsupportedOverrides() =>
        new Dictionary<ExecutionMode, ModeExpectation>
        {
            [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                ExecutionStage.Compile,
                "Docs/MODE_SUPPORT.md#已知限制",
                errorCode: "MODE_UNSUPPORTED_ERROR",
                messageContains: ["IL 模式不支持 GUI 入口"],
                expectedLine: 1),
            [ExecutionMode.Vm] = ModeExpectation.ExpectUnsupported(
                ExecutionStage.Compile,
                "Docs/MODE_SUPPORT.md#已知限制",
                errorCode: "MODE_UNSUPPORTED_ERROR",
                messageContains: ["VM 模式不支持 GUI 入口"],
                expectedLine: 1)
        };

    private static string[] Dims(string dimension) =>
        [.. GuiIds.Select(id => $"{id}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI001-N1",
            ApiIds = GuiIds,
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import "Gui"
                name <- Gui.State("")
                binding <- name.Bind()
                binding.Set("小明")
                count <- Gui.State(0)
                func Increment() {
                    count.Set(count.Get() + 1)
                }
                func Body() {
                    return Gui.VStack([
                        Gui.Text("点击次数 " + count.Get().ToStr()).FontSize(24),
                        Gui.TextField("姓名", binding).Key("name"),
                        Gui.HStack([
                            Gui.Button("加一", Increment),
                            Gui.Button("清零", () -> { count.Set(0) })
                        ]).Spacing(8)
                    ]).Spacing(16).Padding(24)
                }
                Gui.Run("Counter", Body)
                PrintLine("name=" + name.Get())
                PrintLine("count=" + count.Get().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "name=小明\ncount=1\n"),
            ModeOverrides = UnsupportedOverrides()
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI002-N1",
            ApiIds = GuiIds,
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                import "Gui"
                text <- Gui.Text("").FontSize(0.5)
                state <- Gui.State(0)
                state.Set(0.5)
                binding <- Gui.State("").Bind()
                field <- Gui.TextField("", binding).Key("field")
                row <- Gui.HStack([text, field]).Spacing(0)
                button <- Gui.Button("", () -> { state.Set(1.5) })
                func Body() {
                    return Gui.VStack([]).Spacing(0).Padding(0).Key("empty")
                }
                Gui.Run("Boundary", Body)
                PrintLine("num=" + state.Get().ToStr() + "|text=" + text.Text + "|hint=" + field.Hint)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "num=0.5|text=|hint=\n"),
            ModeOverrides = UnsupportedOverrides()
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI003-N1",
            ApiIds = GuiIds,
            ScenarioIds = Dims("import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import "Gui" as G
                import { Text, State } from "Gui"
                s <- State(1)
                text <- G.Text("hi").FontSize(12)
                button <- G.Button("加一", () -> { s.Set(s.Get() + 1) })
                fieldState <- G.State("小明")
                field <- G.TextField("姓名", fieldState.Bind()).Key("name")
                stack <- G.VStack([text, button, field]).Spacing(4).Padding(2)
                row <- G.HStack([stack]).Spacing(0)
                func Body() {
                    return row
                }
                G.Run("Alias", Body)
                PrintLine("alias=" + text.Text + "|state=" + s.Get().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "alias=hi|state=2\n"),
            ModeOverrides = UnsupportedOverrides()
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI004-N1",
            ApiIds = GuiIds,
            ScenarioIds = Dims("invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import "Gui"
                n <- 0
                try { Gui.Text(123) } catch (e) { n <- n + 1 }
                try { Gui.Button("x", 1) } catch (e) { n <- n + 1 }
                try { Gui.VStack("bad") } catch (e) { n <- n + 1 }
                try { Gui.HStack("bad") } catch (e) { n <- n + 1 }
                try { Gui.State(true).Set(1) } catch (e) { n <- n + 1 }
                try { Gui.TextField("h", 1) } catch (e) { n <- n + 1 }
                try { Gui.Run(1, () -> {}) } catch (e) { n <- n + 1 }
                try { Gui.Text("a").Spacing(1) } catch (e) { n <- n + 1 }
                try { Gui.VStack([]).FontSize(1) } catch (e) { n <- n + 1 }
                try { Gui.VStack([1]) } catch (e) { n <- n + 1 }
                try { Gui.State(1).Bind() } catch (e) { n <- n + 1 }
                PrintLine("invalid=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "invalid=11\n"),
            ModeOverrides = UnsupportedOverrides()
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI005-N1",
            ApiIds = ["API-MOD-314", "API-MOD-316"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import "Gui"
                s <- Gui.State(0)
                func Body() {
                    s.Set(1)
                    return Gui.Text("x")
                }
                Gui.Run("BadWrite", Body)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["Gui.Set", "渲染期间"],
                expectedLine: 4),
            ModeOverrides = UnsupportedOverrides()
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI006-N1",
            ApiIds = ["API-MOD-311", "API-MOD-316"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import "Gui"

                func Explode() {
                    Gui.Text(123)
                }

                func Body() {
                    return Gui.Button("炸", Explode)
                }

                Gui.Run("Error", Body)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "RUNTIME_ERROR",
                messageContains: ["Gui.Text", "第 1 个参数"],
                expectedLine: 4),
            ModeOverrides = UnsupportedOverrides()
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void GuiModuleContract_PassesThreeModesWithExplicitUnsupported(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void GuiSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
