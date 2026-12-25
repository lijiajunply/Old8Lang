using Old8Lang.GuiLib;

namespace Old8Lang.Tests.Libraries.Gui;

/// <summary>
/// 集合状态：按值保存、按内容比较、嵌套上限与空集合
/// </summary>
public class GuiCollectionStateTests
{
    [Fact]
    public void CollectionState_IsCopiedOnReadAndWrite_AndComparedByContent()
    {
        var source = new List<object?> { 1, new Dictionary<object, object?> { ["a"] = new object?[] { 2, null } } };
        var state = new GuiState(source);
        var session = new GuiSession(() => new TextGuiView("n=" + ((List<object?>)state.Get()).Count));
        session.Start();

        // 修改原列表或取出的副本（含嵌套部分）都不影响状态。
        source.Add(99);
        var taken = Assert.IsType<List<object?>>(state.Get());
        taken.Add(3);
        ((Dictionary<object, object?>)taken[1]!)["a"] = "changed";
        var current = Assert.IsType<List<object?>>(state.Get());
        Assert.Equal(2, current.Count);
        Assert.Equal([2, null], Assert.IsType<List<object?>>(((Dictionary<object, object?>)current[1]!)["a"]));
        Assert.Equal(1, session.RenderCount);

        // 内容相同（含 1 与 1.0）不刷新，内容不同才刷新。
        state.Set(new object?[] { 1.0, new Dictionary<object, object?> { ["a"] = new List<object?> { 2, null } } });
        Assert.Equal(1, session.RenderCount);
        state.Set(taken);
        Assert.Equal(2, session.RenderCount);
        Assert.Equal(3, ((List<object?>)state.Get()).Count);
    }

    [Fact]
    public void CollectionState_RejectsUnsupportedContentAndDeepNesting()
    {
        object? nested = 1;
        for (var i = 0; i < 32; i++)
        {
            nested = new List<object?> { nested };
        }

        Assert.IsType<List<object?>>(new GuiState(nested).Get());
        AssertError(() => { _ = new GuiState(new List<object?> { nested }); }, "Gui.State", "32 层");
        var cycle = new List<object?>();
        cycle.Add(cycle);
        AssertError(() => { _ = new GuiState(cycle); }, "Gui.State", "32 层");
        AssertError(() => { _ = new GuiState(new List<object?> { new object() }); }, "Gui.State", "第 1 个参数");
        AssertError(() => { _ = new GuiState(new List<object?> { double.NaN }); }, "Gui.State", "第 1 个参数");

        var state = new GuiState(new List<object?> { 1 });
        AssertError(() => state.Set("x"), "Gui.Set", "期望列表");
        AssertError(() => state.Set(new Dictionary<object, object?> { ["a"] = 1 }), "Gui.Set", "期望列表");
    }

    [Fact]
    public void EmptyListState_AcceptsDictionary_BecauseLanguageEmptyBracesAreList()
    {
        var state = new GuiState(new List<object?>());
        state.Set(new Dictionary<object, object?> { ["a"] = 1 });
        Assert.Equal(GuiValueKind.Dictionary, state.Kind);
        state.Set(new List<object?>());
        Assert.Empty(Assert.IsType<Dictionary<object, object?>>(state.Get()));
        AssertError(() => state.Set(new List<object?> { 1 }), "Gui.Set", "期望字典");
    }

    private static void AssertError(Action action, params string[] fragments)
    {
        var error = Assert.Throws<GuiException>(action);
        Assert.All(fragments, fragment => Assert.Contains(fragment, error.Message));
    }
}
