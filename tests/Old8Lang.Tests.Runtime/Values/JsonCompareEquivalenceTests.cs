using Old8Lang.GlobalFunctions.Implementations;

namespace Old8Lang.Tests.Runtime.Values;

public class JsonCompareEquivalenceTests
{
    [Theory]
    [InlineData("""{"q":"\""}""", """{"q":"\u0022"}""")]
    [InlineData("""{"q":"A"}""", """{"q":"\u0041"}""")]
    [InlineData("""{"q":"/"}""", """{"q":"\/"}""")]
    [InlineData("""{"q":"\n"}""", """{"q":"\u000A"}""")]
    [InlineData("""["a","b"]""", """["\u0061","b"]""")]
    public void CompareRuntime_TreatsEquivalentStringEscapesAsEqual(string json1, string json2)
    {
        Assert.Equal(true, JsonCompareFunction.CompareRuntime(json1, json2));
    }

    [Theory]
    [InlineData("""{"q":"A"}""", """{"q":"a"}""")]
    [InlineData("""{"q":"\u00E9"}""", """{"q":"e"}""")]
    [InlineData("""["a"]""", """["\u0062"]""")]
    public void CompareRuntime_KeepsDecodedStringsDistinct(string json1, string json2)
    {
        Assert.Equal(false, JsonCompareFunction.CompareRuntime(json1, json2));
    }

    [Fact]
    public void CompareRuntime_EquivalentEscapesNestedInObjectsAndArrays()
    {
        const string left = """{"outer":{"text":"say \"hi\"","items":["line\nbreak","tab\there"]}}""";
        const string right = """{"outer":{"text":"say \u0022hi\u0022","items":["line\u000Abreak","tab\u0009here"]}}""";

        Assert.Equal(true, JsonCompareFunction.CompareRuntime(left, right));
    }
}
