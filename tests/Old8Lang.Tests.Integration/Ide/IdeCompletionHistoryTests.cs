using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeCompletionHistoryTests
{
    [Fact]
    public void HistoryIsDisabledByDefaultAndOnlyPrefersRecordedKeys()
    {
        var history = new CompletionHistoryPreference();
        history.Record("user");
        Assert.False(history.Enabled);
        Assert.Equal(0, history.Count);
        Assert.Equal(0, history.PriorityFor("user"));

        history.SetEnabled(true);
        history.Record("user");
        Assert.True(history.PriorityFor("user") > 0);
        Assert.Equal(0, history.PriorityFor("other"));
        Assert.True(history.PriorityFor("user") <= 0.1001);
    }

    [Fact]
    public void HistoryIsBoundedAndClearRestoresZeroPriority()
    {
        var history = new CompletionHistoryPreference(capacity: 2);
        history.SetEnabled(true);
        history.Record("first");
        history.Record("second");
        history.Record("third");

        Assert.Equal(2, history.Count);
        Assert.Equal(0, history.PriorityFor("first"));
        Assert.True(history.PriorityFor("second") > 0);
        Assert.True(history.PriorityFor("third") > 0);

        history.Clear();
        Assert.Equal(0, history.Count);
        Assert.Equal(0, history.PriorityFor("third"));
    }

    [Fact]
    public void HistoryIsPerWorkspaceAndDisablingDropsPriorAcceptance()
    {
        var history = new CompletionHistoryPreference();
        history.SetEnabled(true);
        history.SetScope("/workspace/a");
        history.Record("sharedName");
        Assert.True(history.PriorityFor("sharedName") > 0);

        history.SetScope("/workspace/b");
        Assert.Equal(0, history.Count);
        Assert.Equal(0, history.PriorityFor("sharedName"));

        history.SetScope("/workspace/a");
        Assert.Equal(0, history.PriorityFor("sharedName"));

        history.Record("sharedName");
        history.SetEnabled(false);
        history.SetEnabled(true);
        Assert.Equal(0, history.Count);
        Assert.Equal(0, history.PriorityFor("sharedName"));
    }

    [Fact]
    public void HistoryKeySeparatesSameLabelWithDifferentDetail()
    {
        var first = CompletionHistoryPreference.BuildKey("load", "int load(string path)");
        var second = CompletionHistoryPreference.BuildKey("load", "string load(int id)");
        var history = new CompletionHistoryPreference();
        history.SetEnabled(true);
        history.Record(first);

        Assert.True(history.PriorityFor(first) > 0);
        Assert.NotEqual(first, second);
        Assert.Equal(0, history.PriorityFor(second));
    }
}
