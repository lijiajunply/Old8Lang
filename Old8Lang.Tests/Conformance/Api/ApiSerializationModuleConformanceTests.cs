using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Serialization 模块方法（API-MOD-273..283）公共行为契约：MessagePack 与 DeepClone 可用语言值直接验证；
/// Protobuf 需要 protoc 生成的 IMessage 类型，反序列化需要 .NET Type 实参，单列未执行。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiSerializationModuleConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-SER001-N1",
            ApiIds = ["API-MOD-273", "API-MOD-276", "API-MOD-277", "API-MOD-278"],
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

    /// <summary>
    /// Protobuf 入口要求实现 IMessage 的 protoc 生成类型；反序列化入口要求 .NET Type 实参，
    /// 均无法由 Old8Lang 直接构造，单列未执行项。
    /// </summary>
    [Fact]
    public void ProtobufAndTypeParameterEntries_AreDeclaredUnexecuted()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-MOD-274"] = "MsgPackDeserialize(data, targetType: Type)：Type 实参无法由语言构造。",
            ["API-MOD-275"] = "MsgPackDeserializeFromFile(path, targetType: Type)：Type 实参无法由语言构造。",
            ["API-MOD-279"] = "ProtobufDeserialize(data, targetType: Type)：Type 实参无法由语言构造。",
            ["API-MOD-280"] = "ProtobufDeserializeFromFile(path, targetType: Type)：Type 实参无法由语言构造。",
            ["API-MOD-281"] = "ProtobufSerialize：要求实现 IMessage 的 protoc 生成类型，语言值触发宿主异常。",
            ["API-MOD-282"] = "ProtobufSerializeToFile：要求实现 IMessage 的 protoc 生成类型。",
            ["API-MOD-283"] = "ProtobufToJson：要求实现 IMessage 的 protoc 生成类型。"
        };
        Assert.Equal(7, declared.Count);
        Assert.DoesNotContain(Cases, c => c.ApiIds.Any(declared.ContainsKey));
    }

    [Fact]
    public void SerializationSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
