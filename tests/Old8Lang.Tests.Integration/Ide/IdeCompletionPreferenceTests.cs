using System.Reflection;
using System.Runtime.CompilerServices;
using AvaloniaEdit.CodeCompletion;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeCompletionPreferenceTests
{
    [Fact]
    public void CompletionControlPrefersExactMatchOverCaseInsensitiveAndPrefixMatches()
    {
        var method = typeof(CompletionList).GetMethod(
            "GetMatchQuality",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        var list = RuntimeHelpers.GetUninitializedObject(typeof(CompletionList));
        int Quality(string text, string query) =>
            (int)method.Invoke(list, [text, query])!;

        Assert.Equal(8, Quality("value", "value"));
        Assert.Equal(7, Quality("Value", "value"));
        Assert.True(Quality("Value", "value") > Quality("valueOther", "value"));
        Assert.True(Quality("value", "value") > Quality("valueOther", "value"));
        Assert.True(Quality("valueOther", "value") > 0);
    }
}
