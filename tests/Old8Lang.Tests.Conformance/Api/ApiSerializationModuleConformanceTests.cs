using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Serialization 模块方法（API-MOD-273..283）公共行为契约：MessagePack 与 DeepClone 可用语言值直接验证；
/// Protobuf 与反序列化入口是宿主专用，语言侧统一给出可捕获的 ARGUMENT_ERROR。
/// </summary>
[Collection("Sequential")]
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
                try { Serialization.MsgPackSerialize() } catch (x) { n <- n + 1 }
                try { Serialization.MsgPackToJson() } catch (x) { n <- n + 1 }
                try { Serialization.DeepClone() } catch (x) { n <- n + 1 }
                try { Serialization.MsgPackSerializeToFile() } catch (x) { n <- n + 1 }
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
                try { Serialization.MsgPackDeserialize(b, "System.String") } catch (x) { n <- n + 1 }
                try { Serialization.MsgPackDeserializeFromFile("o8conf-none.msgpack", "System.String") } catch (x) { n <- n + 1 }
                try { Serialization.ProtobufDeserialize(b, "System.String") } catch (x) { n <- n + 1 }
                try { Serialization.ProtobufDeserializeFromFile("o8conf-none.pb", "System.String") } catch (x) { n <- n + 1 }
                try { Serialization.ProtobufSerialize({"a": 1}) } catch (x) { n <- n + 1 }
                try { Serialization.ProtobufSerializeToFile({"a": 1}, "o8conf-none.pb") } catch (x) { n <- n + 1 }
                try { Serialization.ProtobufToJson({"a": 1}) } catch (x) { n <- n + 1 }
                PrintLine("hostonly=" + n.ToStr())
                PrintLine("ser-host-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "hostonly=7\nser-host-done\n")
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
