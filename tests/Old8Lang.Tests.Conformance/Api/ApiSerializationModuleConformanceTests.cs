
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Serialization 模块方法（API-MOD-273..283）公共行为契约：MessagePack 与 DeepClone 可用语言值直接验证；
/// Protobuf 与传入目标类型的反序列化是宿主专用，语言侧统一给出可捕获的 ARGUMENT_ERROR。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiSerializationModuleConformanceTests
{
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-SER001-N1",
            ApiIds = ["API-MOD-273", "API-MOD-276", "API-MOD-277", "API-MOD-278"],
            ScenarioIds = Dims([273, 276, 277, 278], "normal"),
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import Serialization
                import File
                b <- Serialization.MsgPackSerialize("hi")
                PrintLine("bytes=" + b.Length.ToStr())
                PrintLine("json=" + Serialization.MsgPackToJson(42))
                c <- Serialization.DeepClone("hi")
                PrintLine("clone=" + c.ToStr())
                Serialization.MsgPackSerializeToFile("hi", "o8conf-ser.msgpack")
                PrintLine("size-ok=" + (File.GetFileSize("o8conf-ser.msgpack") > 0).ToStr())
                File.DeleteFile("o8conf-ser.msgpack")
                PrintLine("ser-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "bytes=3\njson=42\nclone=hi\nsize-ok=true\nser-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-SER002-N1",
            ApiIds = [
                "API-MOD-273", "API-MOD-276", "API-MOD-277", "API-MOD-278"
            ],
            ScenarioIds = [
                "API-MOD-273:import_alias_and_selective", "API-MOD-276:import_alias_and_selective",
                "API-MOD-277:import_alias_and_selective", "API-MOD-278:import_alias_and_selective"
            ],
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import Serialization as S
                import { MsgPackSerialize } from Serialization
                import File
                b <- MsgPackSerialize("hi")
                PrintLine("bytes=" + b.Length.ToStr())
                PrintLine("json=" + S.MsgPackToJson(42))
                c <- S.DeepClone("hi")
                PrintLine("clone=" + c.ToStr())
                S.MsgPackSerializeToFile("hi", "o8conf-ser-alias.msgpack")
                PrintLine("size-ok=" + (File.GetFileSize("o8conf-ser-alias.msgpack") > 0).ToStr())
                File.DeleteFile("o8conf-ser-alias.msgpack")
                PrintLine("ser-alias-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "bytes=3\n" + "json=42\n"
                        + "clone=hi\n" + "size-ok=true\n"
                        + "ser-alias-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-SER003-N1",
            ApiIds = [
                "API-MOD-273", "API-MOD-276", "API-MOD-277", "API-MOD-278"
            ],
            ScenarioIds = [
                "API-MOD-273:boundary", "API-MOD-276:boundary", "API-MOD-277:boundary", "API-MOD-278:boundary"
            ],
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import Serialization
                import File
                b <- Serialization.MsgPackSerialize("")
                PrintLine("bytes=" + b.Length.ToStr())
                PrintLine("json=" + Serialization.MsgPackToJson(""))
                c <- Serialization.DeepClone(0)
                PrintLine("clone=" + c.ToStr())
                e <- Serialization.DeepClone("")
                PrintLine("clonee=[" + e.ToStr() + "]")
                Serialization.MsgPackSerializeToFile("", "o8conf-ser-bnd.msgpack")
                PrintLine("size-ok=" + (File.GetFileSize("o8conf-ser-bnd.msgpack") > 0).ToStr())
                File.DeleteFile("o8conf-ser-bnd.msgpack")
                PrintLine("ser-bnd-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "bytes=1\n" + "json=\"\"\n"
                        + "clone=0\n" + "clonee=[]\n"
                        + "size-ok=true\n" + "ser-bnd-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-SER004-N1",
            ApiIds = [
                "API-MOD-273", "API-MOD-276", "API-MOD-277", "API-MOD-278"
            ],
            ScenarioIds = [
                "API-MOD-273:invalid_args_negative", "API-MOD-276:invalid_args_negative",
                "API-MOD-277:invalid_args_negative", "API-MOD-278:invalid_args_negative"
            ],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import Serialization
                n <- 0
                try { Serialization.MsgPackSerialize() } catch x { n <- n + 1 }
                try { Serialization.MsgPackToJson() } catch x { n <- n + 1 }
                try { Serialization.DeepClone() } catch x { n <- n + 1 }
                try { Serialization.MsgPackSerializeToFile() } catch x { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "arity=4\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-SER005-N1",
            ApiIds = [
                "API-MOD-274", "API-MOD-275", "API-MOD-279", "API-MOD-280",
                "API-MOD-281", "API-MOD-282", "API-MOD-283"
            ],
            ScenarioIds = [
                "API-MOD-274:invalid_args_negative", "API-MOD-275:invalid_args_negative",
                "API-MOD-279:invalid_args_negative", "API-MOD-280:invalid_args_negative",
                "API-MOD-281:invalid_args_negative", "API-MOD-282:invalid_args_negative",
                "API-MOD-283:invalid_args_negative"
            ],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import Serialization
                b <- Serialization.MsgPackSerialize("hi")
                n <- 0
                try { Serialization.MsgPackDeserialize(b, "System.String") } catch x { n <- n + 1 }
                try { Serialization.MsgPackDeserializeFromFile("o8conf-none.msgpack", "System.String") } catch x { n <- n + 1 }
                try { Serialization.ProtobufDeserialize(b, "System.String") } catch x { n <- n + 1 }
                try { Serialization.ProtobufDeserializeFromFile("o8conf-none.pb", "System.String") } catch x { n <- n + 1 }
                try { Serialization.ProtobufSerialize({"a": 1}) } catch x { n <- n + 1 }
                try { Serialization.ProtobufSerializeToFile({"a": 1}, "o8conf-none.pb") } catch x { n <- n + 1 }
                try { Serialization.ProtobufToJson({"a": 1}) } catch x { n <- n + 1 }
                PrintLine("hostonly=" + n.ToStr())
                PrintLine("ser-host-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "hostonly=7\nser-host-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-SER006-N1",
            ApiIds = ["API-MOD-274", "API-MOD-275"],
            ScenarioIds = Dims([274, 275], "normal"),
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import Serialization
                import File
                func show(name, value) {
                    back <- Serialization.MsgPackDeserialize(Serialization.MsgPackSerialize(value))
                    PrintLine(name + "=" + TypeOf(back) + "|" + Serialization.MsgPackToJson(back))
                }
                show("int", 42)
                show("double", 1.5)
                show("bool", true)
                show("string", "中文")
                show("null", null)
                show("list", {1, "a", null})
                show("array", [1, 2])
                show("tuple", (1, null))
                show("dict", {"a": {1, 2}, "z": null})
                data <- Serialization.MsgPackDeserialize(Serialization.MsgPackSerialize({"a": {"n": {1, 7}}, "z": null}))
                data["added"] <- 5
                PrintLine(data["a"]["n"][1] + data["added"])
                PrintLine(data["z"] == null)
                Serialization.MsgPackSerializeToFile({1: "one"}, "o8conf-ser-read.msgpack")
                fromFile <- Serialization.MsgPackDeserializeFromFile("o8conf-ser-read.msgpack")
                PrintLine(fromFile[1])
                File.DeleteFile("o8conf-ser-read.msgpack")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "int=Int|42\ndouble=Double|1.5\nbool=Bool|true\nstring=String|\"中文\"\nnull=Null|null\n" +
                        "list=List|[1,\"a\",null]\narray=List|[1,2]\ntuple=List|[1,null]\n" +
                        "dict=Dictionary|{\"a\":[1,2],\"z\":null}\n12\ntrue\none\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-SER007-N1",
            ApiIds = ["API-MOD-274", "API-MOD-275"],
            ScenarioIds = Dims([274, 275], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import Serialization as S
                import { MsgPackDeserialize } from Serialization
                import File
                PrintLine(MsgPackDeserialize(S.MsgPackSerialize("hi")))
                S.MsgPackSerializeToFile({3, 4}, "o8conf-ser-read-alias.msgpack")
                PrintLine(S.MsgPackDeserializeFromFile("o8conf-ser-read-alias.msgpack")[1])
                File.DeleteFile("o8conf-ser-read-alias.msgpack")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "hi\n4\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-SER008-N1",
            ApiIds = ["API-MOD-274", "API-MOD-275"],
            ScenarioIds = Dims([274, 275], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import Serialization
                import File
                func kind(value) {
                    return TypeOf(Serialization.MsgPackDeserialize(Serialization.MsgPackSerialize(value))).ToStr()
                }
                func errorOf(action) {
                    try {
                        action()
                        return "accepted"
                    } catch e {
                        return e.ErrorCode
                    }
                }
                PrintLine(kind(2147483647) + "," + kind(-2147483647 - 1) + "," + kind(1e18) + "," + kind(3.0))
                empty <- Serialization.MsgPackDeserialize(Serialization.MsgPackSerialize([]))
                PrintLine(empty.Length)
                PrintLine(errorOf(() -> { Serialization.MsgPackDeserialize([]) }))
                PrintLine(errorOf(() -> { Serialization.MsgPackDeserialize([146, 1]) }))
                PrintLine(errorOf(() -> { Serialization.MsgPackDeserialize([1, 2]) }))
                File.WriteAllBytes("o8conf-ser-bad.msgpack", [146, 1])
                PrintLine(errorOf(() -> { Serialization.MsgPackDeserializeFromFile("o8conf-ser-bad.msgpack") }))
                File.DeleteFile("o8conf-ser-bad.msgpack")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "Int,Int,Double,Double\n0\nARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-SER009-N1",
            ApiIds = ["API-MOD-276", "API-MOD-278"],
            ScenarioIds = Dims([276, 278], "normal"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Serialization
                class Base {
                    public Id:int <- 1
                    private secret <- "base"
                    protected inner <- 2
                }
                class User : Base {
                    public Name <- "bob"
                    private own <- 3
                    public Kids <- {}
                    public static Total:int <- 7
                }
                record Point(X:int, Y:int) { }
                user <- User()
                user.Kids <- {Point(1, 2), {"nested": [User()]}}
                PrintLine(Serialization.MsgPackToJson(user))
                PrintLine(Serialization.MsgPackToJson((Point(3, 4), null)))
                back <- Serialization.MsgPackDeserialize(Serialization.MsgPackSerialize(user))
                PrintLine(back["Kids"][0]["Y"])
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "{\"Id\":1,\"Name\":\"bob\",\"Kids\":[{\"X\":1,\"Y\":2},{\"nested\":[{\"Id\":1,\"Name\":\"bob\",\"Kids\":[]}]}]}\n" +
                        "[{\"X\":3,\"Y\":4},null]\n2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-SER010-N1",
            ApiIds = ["API-MOD-273", "API-MOD-276"],
            ScenarioIds = Dims([273, 276], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import Serialization
                class Node { public Next <- null }
                func CodeOf(action) {
                    try {
                        action()
                        return "accepted"
                    } catch e {
                        return e.ErrorCode
                    }
                }
                node <- Node()
                node.Next <- node
                PrintLine(CodeOf(() -> { Serialization.MsgPackSerialize(node) }))
                PrintLine(CodeOf(() -> { Serialization.MsgPackSerialize(CodeOf) }))
                PrintLine(CodeOf(() -> { Serialization.MsgPackSerialize({CodeOf}) }))
                PrintLine(CodeOf(() -> { Serialization.DeepClone(node) }))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "ARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\nARGUMENT_ERROR\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void SerializationModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void SerializationSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
