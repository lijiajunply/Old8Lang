using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Old8Lang.GuiLib;
using Old8Lang.GuiLib.Avalonia;

namespace Old8Lang.Tests.Libraries.Gui;

/// <summary>
/// 无窗口环境下的真实 Avalonia 控件：双向同步、复用、滚动区域与表格虚拟化
/// </summary>
public class AvaloniaControlTests
{
    private static readonly HeadlessUnitTestSession Headless = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    public static class HeadlessApp
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<GuiAvaloniaApplication>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }

    [Fact]
    public async Task ValueControls_SyncBothWays_WithoutLoops()
    {
        await Run(() =>
        {
            var on = new GuiState(false);
            var city = new GuiState("上海");
            var volume = new GuiState(20);
            using var app = new Fixture(() => new StackGuiView(GuiStackOrientation.Vertical,
            [
                new ScrollGuiView(new StackGuiView(GuiStackOrientation.Vertical,
                [
                    new CheckboxGuiView("记住我", on.Bind()),
                    new SelectGuiView(["北京", "上海"], city.Bind()),
                    new SliderGuiView(0, 100, volume.Bind())
                ]))
            ]));
            var box = app.Find<CheckBox>();
            var select = app.Find<ComboBox>();
            var slider = app.Find<Slider>();
            Assert.Equal((false, "上海", 20d), (box.IsChecked, select.SelectedItem, slider.Value));

            // 用户操作写回状态，每次只刷新一次。
            box.IsChecked = true;
            select.SelectedItem = "北京";
            slider.Value = 33.5;
            Assert.Equal((true, "北京", 33.5), (on.Get(), city.Get(), volume.Get()));
            Assert.Equal(4, app.Session.RenderCount);

            // 程序写入更新控件；Body 没有读取这些状态，仍须刷新，且控件事件不会再次写回。
            on.Set(false);
            city.Set("上海");
            volume.Set(50);
            Assert.Equal((false, "上海", 50d), (box.IsChecked, select.SelectedItem, slider.Value));
            Assert.Equal(7, app.Session.RenderCount);
            Assert.Same(slider, app.Find<Slider>());
            Assert.Null(app.Session.Error);
        });
    }

    [Fact]
    public async Task OutOfRangeValues_AffectDisplayOnly()
    {
        await Run(() =>
        {
            var volume = new GuiState(500);
            var city = new GuiState("未知");
            var options = new GuiState(new List<object?> { "a", "b" });
            using var app = new Fixture(() => new StackGuiView(GuiStackOrientation.Vertical,
            [
                new SliderGuiView(0, 10, volume.Bind()),
                new SelectGuiView([.. ((List<object?>)options.Get()).Cast<string>()], city.Bind())
            ]));

            Assert.Equal((10d, 500), (app.Find<Slider>().Value, volume.Get()));
            Assert.Null(app.Find<ComboBox>().SelectedItem);
            Assert.Equal("未知", city.Get());

            app.Find<ComboBox>().SelectedItem = "b";
            options.Set(new List<object?> { "c" });
            Assert.Null(app.Find<ComboBox>().SelectedItem);
            Assert.Equal("b", city.Get());

            options.Set(new List<object?> { "c", "b" });
            Assert.Equal("b", app.Find<ComboBox>().SelectedItem);
        });
    }

    [Fact]
    public async Task DisposedControls_NoLongerWriteState()
    {
        await Run(() =>
        {
            var visible = new GuiState(true);
            var on = new GuiState(false);
            using var app = new Fixture(() => (bool)visible.Get()
                ? new PaddingGuiView(new CheckboxGuiView("x", on.Bind()), 4)
                : new TextGuiView("隐藏"));
            var removed = app.Find<CheckBox>();

            visible.Set(false);
            removed.IsChecked = true;

            Assert.False((bool)on.Get());
            Assert.Equal("隐藏", app.Find<TextBlock>().Text);
        });
    }

    [Fact]
    public async Task FocusedTextField_KeepsFocusAndDefersExternalWrite()
    {
        await Run(() =>
        {
            var name = new GuiState("甲");
            var items = new GuiState(new List<object?>());
            using var app = new Fixture(() => new StackGuiView(GuiStackOrientation.Vertical,
            [
                new ScrollGuiView(new StackGuiView(GuiStackOrientation.Vertical,
                    [.. ((List<object?>)items.Get()).Select(item => new TextGuiView((string)item!))])),
                new TextFieldGuiView("姓名", name.Bind()).Key("name"),
                new ButtonGuiView("其他", () => { })
            ]));
            var box = app.Find<TextBox>();
            box.Focus();
            app.Window.KeyTextInput("乙");
            Assert.Contains("乙", (string)name.Get());

            items.Set(new List<object?> { "一", "二" });
            Assert.True(box.IsFocused);
            Assert.Same(box, app.Find<TextBox>());

            var typed = box.Text;
            name.Set("外部");
            Assert.Equal(typed, box.Text);
            app.Find<Button>(button => button.Content as string == "其他").Focus();
            Assert.Equal("外部", box.Text);
            Assert.Equal("外部", name.Get());
        });
    }

    [Fact]
    public async Task Table_InStack_OnlyRealizesVisibleRows_AndKeepsScrollPosition()
    {
        await Run(() =>
        {
            var tick = new GuiState(0);
            var rows = Enumerable.Range(0, 10_000).Select(i => (IReadOnlyList<string>)[$"{i}", $"名称 {i}"]).ToArray();
            using var app = new Fixture(() => new StackGuiView(GuiStackOrientation.Vertical,
            [
                new TextGuiView($"tick {tick.Get()}"),
                new TableGuiView(["编号", "名称"], [.. rows])
            ]));
            var list = app.Find<ListBox>();
            Assert.InRange(app.All<ListBoxItem>().Count, 1, 60);
            Assert.Equal(["编号", "名称"], app.All<TextBlock>().Where(b => b.FontWeight == FontWeight.SemiBold).Select(b => b.Text));

            list.ScrollIntoView(5_000);
            app.Layout();
            var viewer = app.Find<ScrollViewer>(item => item.TemplatedParent == list);
            var offset = viewer.Offset.Y;
            Assert.True(offset > 0);
            Assert.Contains("名称 5000", app.All<TextBlock>().Select(block => block.Text));

            tick.Set(1);
            app.Layout();
            Assert.Equal(offset, viewer.Offset.Y);
            Assert.InRange(app.All<ListBoxItem>().Count, 1, 60);
        });
    }

    [Fact]
    public async Task Scroll_FillsWindowAsRoot_AndIsBoundedInsideStack()
    {
        await Run(() =>
        {
            ScrollGuiView Tall() => new(new StackGuiView(GuiStackOrientation.Vertical,
                [.. Enumerable.Range(0, 200).Select(i => new TextGuiView($"行 {i}"))]));

            using (var root = new Fixture(Tall))
            {
                var viewer = root.Find<ScrollViewer>();
                Assert.Equal(root.Window.ClientSize.Height, viewer.Bounds.Height);
                Assert.True(viewer.Extent.Height > viewer.Viewport.Height);
            }

            using var stacked = new Fixture(() => new StackGuiView(GuiStackOrientation.Vertical,
                [Tall(), new ButtonGuiView("底部", () => { })]));
            var bounded = stacked.Find<ScrollViewer>();
            Assert.Equal(320, bounded.Bounds.Height);
            Assert.True(bounded.Extent.Height > bounded.Viewport.Height);
            Assert.True(stacked.Find<Button>(button => button.Content as string == "底部").Bounds.Top >= 320);
        });
    }

    [Fact]
    public Task DesktopWindows_CloseOnlyThemselves_AndRefreshFromBackgroundThread()
    {
        return Run(() =>
        {
            var desktop = new AvaloniaGuiDesktop();
            var state = new GuiState("旧");
            GuiSession Open(string title)
            {
                var session = new GuiSession(() => new TextGuiView($"{title} {state.Get()}"), post: desktop.Post);
                desktop.OpenWindow(title, session);
                return session;
            }

            var first = Open("甲");
            var second = Open("乙");
            var thread = new Thread(() => state.Set("新"));
            thread.Start();
            thread.Join();
            Assert.Equal("新", state.Get());
            Assert.Equal(1, second.RenderCount);

            first.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, first.RenderCount);
            Assert.Equal(2, second.RenderCount);
            Assert.False(second.IsClosed);
            second.Close();
            Dispatcher.UIThread.RunJobs();
        });
    }

    private static Task Run(Action test) => Headless.Dispatch(test, CancellationToken.None);

    private sealed class Fixture : IDisposable
    {
        public Fixture(Func<GuiView> body)
        {
            Session = new GuiSession(body);
            Window = new Window { Width = 560, Height = 600 };
            Session.AttachHost(new AvaloniaRenderHost(Window, Session));
            Session.Start();
            Window.Show();
            Layout();
        }

        public GuiSession Session { get; }

        public Window Window { get; }

        public void Layout()
        {
            Dispatcher.UIThread.RunJobs();
            Window.UpdateLayout();
        }

        public IReadOnlyList<T> All<T>() where T : Visual
        {
            Layout();
            return [.. Window.GetVisualDescendants().OfType<T>()];
        }

        public T Find<T>(Func<T, bool>? predicate = null) where T : Visual => All<T>().First(predicate ?? (_ => true));

        public void Dispose()
        {
            Session.Close();
            Window.Close();
        }
    }
}
