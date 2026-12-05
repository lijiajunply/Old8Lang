using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter;

[Collection("Sequential")]
public class CollectionAcceptanceGapTests
{
    [Theory]
    [InlineData("{\"a\":7}", "Assert.Equal(7, restored[\"a\"])")]
    [InlineData("{\"values\":[1,\"two\",3.5],\"pair\":{\"a\":7}}", "Assert.Equal(7, restored[\"pair\"][\"a\"]); Assert.Equal(3.5, restored[\"values\"][2])")]
    [InlineData("{\"n\":null,\"b\":true,\"s\":\"quoted \\\"text\\\"\"}", "Assert.Equal(null, restored[\"n\"]); Assert.Equal(true, restored[\"b\"])")]
    public void JsonObject_RoundTripAndIndex(string json, string assertions)
    {
        var interpreter = new LangInterpreter();
        string literal = System.Text.Json.JsonSerializer.Serialize(json);
        interpreter.Build($"source <- {literal}; restored <- JsonDeserialize(source); encoded <- JsonSerialize(restored); {assertions}").Run(interpreter.Manager);
        var encoded = (Old8Lang.AST.Expression.Value.StringLangValue)interpreter.Manager.GetValue(new Old8Lang.AST.Expression.LangId("encoded"))!;
        using var expected = System.Text.Json.JsonDocument.Parse(json);
        using var actual = System.Text.Json.JsonDocument.Parse(encoded.Value);
        Assert.True(System.Text.Json.JsonElement.DeepEquals(expected.RootElement, actual.RootElement));
    }
}
