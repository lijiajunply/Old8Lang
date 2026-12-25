
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Gui 模块方法（API-MOD-310..316、338..342）公共行为契约：解释、IL、VM 及 VM 字节码往返全模式一致支持。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiGuiModuleConformanceTests
{
    private static readonly string[] GuiIds =
    [
        "API-MOD-310", "API-MOD-311", "API-MOD-312", "API-MOD-313",
        "API-MOD-314", "API-MOD-315", "API-MOD-316"
    ];

    private static readonly string[] ControlIds =
    [
        "API-MOD-338", "API-MOD-339", "API-MOD-340", "API-MOD-341", "API-MOD-342"
    ];

    private static string[] Dims(string dimension) =>
        [.. GuiIds.Select(id => $"{id}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI001-N1",
            ApiIds = GuiIds,
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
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
            CommonExpectation = ModeExpectation.Success(stdout: "name=小明\ncount=1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI002-N1",
            ApiIds = GuiIds,
            ScenarioKind = ScenarioKind.Boundary,
            IncludeVmRoundTrip = true,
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
            CommonExpectation = ModeExpectation.Success(stdout: "num=0.5|text=|hint=\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI003-N1",
            ApiIds = GuiIds,
            ScenarioIds = Dims("import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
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
            CommonExpectation = ModeExpectation.Success(stdout: "alias=hi|state=2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI004-N1",
            ApiIds = GuiIds,
            ScenarioIds = Dims("invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            IncludeVmRoundTrip = true,
            SourceCode = """
                import "Gui"
                n <- 0
                try { Gui.Text(123) } catch e { n <- n + 1 }
                try { Gui.Button("x", 1) } catch e { n <- n + 1 }
                try { Gui.VStack("bad") } catch e { n <- n + 1 }
                try { Gui.HStack("bad") } catch e { n <- n + 1 }
                try { Gui.State(true).Set(1) } catch e { n <- n + 1 }
                try { Gui.TextField("h", 1) } catch e { n <- n + 1 }
                try { Gui.Run(1, () -> {}) } catch e { n <- n + 1 }
                try { Gui.Text("a").Spacing(1) } catch e { n <- n + 1 }
                try { Gui.VStack([]).FontSize(1) } catch e { n <- n + 1 }
                try { Gui.VStack([1]) } catch e { n <- n + 1 }
                try { Gui.State([1]).Bind() } catch e { n <- n + 1 }
                PrintLine("invalid=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "invalid=11\n")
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
                expectedLine: 4)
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
                expectedLine: 4)
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI007-N1",
            ApiIds = [.. ControlIds, "API-MOD-314"],
            ScenarioIds = [.. ControlIds.Select(id => $"{id}:normal"), "API-MOD-314:normal"],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            SourceCode = """
                import "Gui"
                class TodoItem {
                    public Title <- "写测试"
                    public Done:bool <- true
                    private note <- "hidden"
                }
                items <- Gui.State(["买菜"])
                active <- Gui.State(false)
                city <- Gui.State("上海")
                volume <- Gui.State(20)
                frames <- 0
                func Body() {
                    frames <- frames + 1
                    return Gui.VStack([
                        Gui.Button("改", () -> {
                            items.Set([...items.Get(), "写信"])
                            active.Bind().Set(not active.Get())
                            city.Set("北京")
                            volume.Set(volume.Get() + 0.5)
                        }),
                        Gui.Scroll(Gui.VStack([Gui.Text(x) for x in items.Get()])),
                        Gui.Checkbox("开关", active.Bind()).Key("active"),
                        Gui.Select(["北京", "上海"], city.Bind()),
                        Gui.Slider(0, 100, volume.Bind()).Padding(4)
                    ])
                }
                Gui.Run("Controls", Body)
                PrintLine("frames=" + frames.ToStr() + "|items=" + items.Get().Length.ToStr() + items.Get()[1])
                PrintLine(active.Get().ToStr() + city.Get() + volume.Get().ToStr())
                taken <- items.Get()
                taken.Add("不影响状态")
                PrintLine(items.Get().Length)
                table <- Gui.Table(["Title", "Done", "None"], {TodoItem(), {"Title": "x", "Done": null, "Extra": 1}})
                PrintLine(table.Rows.Length.ToStr() + "|" + table.Rows[0][0] + "|" + table.Rows[0][1] + "|" + table.Rows[1][1] + "|" + table.Rows[1][2])
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "frames=2|items=2写信\ntrue北京20.5\n2\n2|写测试|true||\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI008-N1",
            ApiIds = [.. ControlIds],
            ScenarioIds = [.. ControlIds.Select(id => $"{id}:import_alias_and_selective")],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            SourceCode = """
                import "Gui" as G
                import { Checkbox, State } from "Gui"
                active <- State(true)
                box <- Checkbox("x", active.Bind())
                view <- G.Scroll(G.VStack([
                    box,
                    G.Select(["a"], G.State("a").Bind()),
                    G.Slider(0, 1, G.State(0.5).Bind()),
                    G.Table(["a"], [])
                ]))
                PrintLine(box.Label + view.Child.Children.Length.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "x4\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI009-N1",
            ApiIds = [.. ControlIds, "API-MOD-314"],
            ScenarioIds = [.. ControlIds.Select(id => $"{id}:boundary"), "API-MOD-314:boundary"],
            ScenarioKind = ScenarioKind.Boundary,
            IncludeVmRoundTrip = true,
            SourceCode = """
                import "Gui"
                settings <- Gui.State({})
                settings.Set({"size": 1, "tags": {"a", null}})
                copy <- settings.Get()
                copy["size"] <- 2
                PrintLine(settings.Get()["size"].ToStr() + settings.Get()["tags"].Length.ToStr())
                settings.Set({})
                PrintLine(settings.Get().Count())
                PrintLine(Gui.Select([], Gui.State("").Bind()).Options.Length)
                PrintLine(Gui.Table(["a", "b"], [{"a": 1.5}, {"b": {1, "x"}}]).Rows[1][1])
                PrintLine(Gui.Slider(-1.5, 0, Gui.State(99).Bind()).Min)
                Gui.Checkbox("", Gui.State(false).Bind())
                Gui.Scroll(Gui.Text(""))
                PrintLine("done")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "12\n0\n0\n[1, \"x\"]\n-1.5\ndone\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI010-N1",
            ApiIds = [.. ControlIds],
            ScenarioIds = [.. ControlIds.Select(id => $"{id}:invalid_args_negative")],
            ScenarioKind = ScenarioKind.Error,
            IncludeVmRoundTrip = true,
            SourceCode = """
                import "Gui"
                n <- 0
                text <- Gui.State("").Bind()
                flag <- Gui.State(false).Bind()
                number <- Gui.State(1).Bind()
                try { Gui.Checkbox(1, flag) } catch e { n <- n + 1 }
                try { Gui.Checkbox("a", text) } catch e { n <- n + 1 }
                try { Gui.Checkbox("a", false) } catch e { n <- n + 1 }
                try { Gui.Select("ab", text) } catch e { n <- n + 1 }
                try { Gui.Select(["a", 1], text) } catch e { n <- n + 1 }
                try { Gui.Select(["a", "a"], text) } catch e { n <- n + 1 }
                try { Gui.Select(["a"], number) } catch e { n <- n + 1 }
                try { Gui.Slider(1, 1, number) } catch e { n <- n + 1 }
                try { Gui.Slider("a", 1, number) } catch e { n <- n + 1 }
                try { Gui.Slider(0, 1, text) } catch e { n <- n + 1 }
                try { Gui.Scroll("x") } catch e { n <- n + 1 }
                try { Gui.Table([], []) } catch e { n <- n + 1 }
                try { Gui.Table(["a"], [1]) } catch e { n <- n + 1 }
                try { Gui.Table(["a"], "x") } catch e { n <- n + 1 }
                try { Gui.State([() -> { return 1 }]) } catch e { n <- n + 1 }
                try { Gui.State([1]).Set("x") } catch e { n <- n + 1 }
                try { flag.Set(1) } catch e { n <- n + 1 }
                PrintLine("invalid=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "invalid=17\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI011-N1",
            ApiIds = ["API-MOD-343", "API-MOD-311"],
            ScenarioIds = ["API-MOD-343:normal", "API-MOD-343:boundary", "API-MOD-311:normal"],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            SourceCode = """
                import "Gui"
                status <- Gui.State("空闲")
                window <- null
                async func Load() {
                    await Task.Delay(1)
                    status.Set("完成")
                    PrintLine(status.Get())
                    window <- Gui.OpenWindow("", () -> { return Gui.Text("子 " + status.Get()) })
                    PrintLine(window.IsOpen)
                    window.Close()
                    window.Close()
                }
                func Body() {
                    return Gui.VStack([Gui.Text(status.Get()), Gui.Button("加载", Load)])
                }
                Gui.Run("main", Body)
                PrintLine(window.IsOpen)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "完成\ntrue\nfalse\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI012-N1",
            ApiIds = ["API-MOD-343"],
            ScenarioIds = ["API-MOD-343:import_alias_and_selective"],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            SourceCode = """
                import "Gui" as G
                import { OpenWindow } from "Gui"
                func Child() { return G.Text("子") }
                func Open() {
                    first <- OpenWindow("a", Child)
                    second <- G.OpenWindow("b", Child)
                    first.Close()
                    PrintLine(first.IsOpen.ToStr() + second.IsOpen.ToStr())
                }
                func Body() { return G.Button("打开", Open) }
                G.Run("main", Body)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "falsetrue\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-GUI013-N1",
            ApiIds = ["API-MOD-343", "API-MOD-316"],
            ScenarioIds = ["API-MOD-343:invalid_args_negative", "API-MOD-316:invalid_args_negative"],
            ScenarioKind = ScenarioKind.Error,
            IncludeVmRoundTrip = true,
            SourceCode = """
                import "Gui"
                n <- 0
                func View() { return Gui.Text("x") }
                async func Later() { return Gui.Text("x") }
                try { Gui.OpenWindow("a", View) } catch e { n <- n + 1 }
                try { Gui.Run("a", Later) } catch e { n <- n + 1 }
                func Check() {
                    try { Gui.OpenWindow(1, View) } catch e { n <- n + 1 }
                    try { Gui.OpenWindow("a", "x") } catch e { n <- n + 1 }
                    try { Gui.OpenWindow("a", (x) -> { return x }) } catch e { n <- n + 1 }
                    try { Gui.OpenWindow("a", Later) } catch e { n <- n + 1 }
                }
                func Body() { return Gui.Button("检查", Check) }
                Gui.Run("main", Body)
                PrintLine("invalid=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "invalid=6\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void GuiModuleContract_PassesAllModesIncludingVmRoundTrip(string caseId, ConformanceCase caseDef)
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
