using System.Text;
using System.Text.Json;
using Old8Lang.GuiLib;
using Old8Lang.GuiLib.Web;

namespace Old8Lang.Tests.Libraries.Gui;

public class GuiWebProtocolTests
{
    [Fact]
    public void OutboundFrames_SerializeWithOnlyRelevantFields()
    {
        var mount = GuiWebProtocol.Mount("w1", "标题", new GuiWebNode { NodeId = "n1", Kind = "text", Text = "你好" });
        var json = GuiWebProtocol.SerializeOutbound(mount);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal("mount", root.GetProperty("type").GetString());
        Assert.Equal("w1", root.GetProperty("windowId").GetString());
        Assert.Equal("标题", root.GetProperty("title").GetString());
        Assert.Equal("text", root.GetProperty("root").GetProperty("kind").GetString());
        Assert.Equal("你好", root.GetProperty("root").GetProperty("text").GetString());
        Assert.False(root.TryGetProperty("nodeId", out _));
        Assert.False(root.TryGetProperty("message", out _));

        var busy = GuiWebProtocol.SerializeOutbound(GuiWebProtocol.Busy("w1", "n2", true));
        using var busyDoc = JsonDocument.Parse(busy);
        Assert.Equal("busy", busyDoc.RootElement.GetProperty("type").GetString());
        Assert.Equal("n2", busyDoc.RootElement.GetProperty("nodeId").GetString());
        Assert.True(busyDoc.RootElement.GetProperty("busy").GetBoolean());

        var close = GuiWebProtocol.SerializeOutbound(GuiWebProtocol.Close("w1"));
        Assert.Contains("\"type\":\"close\"", close);
        var error = GuiWebProtocol.SerializeOutbound(GuiWebProtocol.Error("w1", "boom"));
        Assert.Contains("\"message\":\"boom\"", error);
    }

    [Theory]
    [InlineData("{\"type\":\"click\",\"windowId\":\"w1\",\"nodeId\":\"n1\"}")]
    [InlineData("{\"type\":\"change\",\"windowId\":\"w1\",\"nodeId\":\"n2\",\"value\":\"hi\"}")]
    [InlineData("{\"type\":\"change\",\"windowId\":\"w1\",\"nodeId\":\"n2\",\"value\":true}")]
    [InlineData("{\"type\":\"change\",\"windowId\":\"w1\",\"nodeId\":\"n2\",\"value\":1.5}")]
    [InlineData("{\"type\":\"windowClosed\",\"windowId\":\"w1\"}")]
    public void InboundFrames_ParseValidMessages(string json)
    {
        Assert.True(GuiWebProtocol.TryDeserializeInbound(Encoding.UTF8.GetBytes(json), out var message));
        Assert.NotNull(message);
        Assert.False(string.IsNullOrEmpty(message!.WindowId));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"type\":\"bogus\",\"windowId\":\"w1\"}")]
    [InlineData("{\"type\":\"click\",\"nodeId\":\"n1\"}")]
    [InlineData("{\"type\":\"click\",\"windowId\":\"w1\"}")]
    [InlineData("{\"type\":\"change\",\"windowId\":\"w1\"}")]
    public void InboundFrames_RejectMalformedMessages(string json)
    {
        Assert.False(GuiWebProtocol.TryDeserializeInbound(Encoding.UTF8.GetBytes(json), out var message));
        Assert.Null(message);
    }

    [Fact]
    public void InboundFrames_RejectOversizePayload()
    {
        var huge = new string('a', GuiWebProtocol.MaxInboundFrameBytes + 1);
        Assert.False(GuiWebProtocol.TryDeserializeInbound(Encoding.UTF8.GetBytes(huge), out _));
    }

    [Fact]
    public void AllTenControls_ProjectToProtocolNodeKinds()
    {
        var text = new GuiState("名字");
        var check = new GuiState(true);
        var pick = new GuiState("b");
        var slide = new GuiState(0.5);
        var frames = new List<GuiOutboundMessage>();
        var body = new StackGuiView(GuiStackOrientation.Vertical,
        [
            new TextGuiView("标题").FontSize(20),
            new ButtonGuiView("点我", () => { }),
            new StackGuiView(GuiStackOrientation.Horizontal, [new TextGuiView("横")]),
            new PaddingGuiView(new TextGuiView("内边距"), 12),
            new TextFieldGuiView("提示", text.Bind()),
            new CheckboxGuiView("勾选", check.Bind()),
            new SelectGuiView(["a", "b"], pick.Bind()),
            new SliderGuiView(0, 1, slide.Bind()),
            new ScrollGuiView(new TextGuiView("滚动")),
            new TableGuiView(["列1", "列2"], [["x", "y"]])
        ]);
        var session = new GuiSession(() => body);
        var host = new WebRenderHost("w1", session, frames.Add) { Title = "T" };
        session.AttachHost(host);
        session.Start();

        var mount = Assert.Single(frames);
        var root = mount.Root!;
        Assert.Equal("vstack", root.Kind);
        var children = root.Children!;
        Assert.Equal(["text", "button", "hstack", "padding", "textField", "checkbox", "select", "slider", "scroll", "table"],
            [.. children.Select(child => child.Kind)]);
        Assert.Equal(20, children[0].FontSize);
        Assert.Equal("提示", children[4].Placeholder);
        Assert.Equal("名字", children[4].Value);
        Assert.True(children[5].Checked);
        Assert.Equal(["a", "b"], children[6].Options);
        Assert.Equal("b", children[6].Value);
        Assert.Equal(0.5, children[7].NumberValue);
        Assert.Equal("text", children[8].Child!.Kind);
        Assert.Equal(["列1", "列2"], children[9].Columns);
        Assert.Single(children[9].Rows!);
    }
}
