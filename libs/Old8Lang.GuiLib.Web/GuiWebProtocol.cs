using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Old8Lang.GuiLib.Web;

/// <summary>
/// GuiWebProtocol v1：服务端与浏览器之间统一的消息模型与 JSON 编解码（源生成，无反射）。
/// </summary>
public static class GuiWebProtocol
{
    /// <summary>协议版本。</summary>
    public const int Version = 1;

    /// <summary>入站单帧大小硬上限（字节）。</summary>
    public const int MaxInboundFrameBytes = 1024 * 1024;

    /// <summary>序列化出站消息。</summary>
    public static string SerializeOutbound(GuiOutboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return JsonSerializer.Serialize(message, GuiWebJsonContext.Default.GuiOutboundMessage);
    }

    /// <summary>把出站消息写入 UTF-8 字节缓冲。</summary>
    public static byte[] SerializeOutboundToUtf8(GuiOutboundMessage message) =>
        JsonSerializer.SerializeToUtf8Bytes(message, GuiWebJsonContext.Default.GuiOutboundMessage);

    /// <summary>
    /// 严格解析入站消息：大小受限、JSON 结构必须有效、type/windowId 必填。
    /// </summary>
    public static bool TryDeserializeInbound(ReadOnlySpan<byte> utf8, out GuiInboundMessage? message)
    {
        message = null;
        if (utf8.Length is <= 0 or > MaxInboundFrameBytes)
        {
            return false;
        }

        try
        {
            message = JsonSerializer.Deserialize(utf8, GuiWebJsonContext.Default.GuiInboundMessage);
        }
        catch (JsonException)
        {
            return false;
        }

        if (message?.Type is not ("click" or "change" or "windowClosed") ||
            string.IsNullOrWhiteSpace(message.WindowId) ||
            (message.Type is "click" or "change" && string.IsNullOrWhiteSpace(message.NodeId)))
        {
            message = null;
            return false;
        }

        return true;
    }

    /// <summary>严格解析入站消息（文本形式，供测试与 Worker 复用）。</summary>
    public static bool TryDeserializeInbound(string json, out GuiInboundMessage? message) =>
        TryDeserializeInbound(Encoding.UTF8.GetBytes(json), out message);

    /// <summary>构造 mount 帧。</summary>
    public static GuiOutboundMessage Mount(string windowId, string title, GuiWebNode root) => new()
    {
        Type = "mount",
        WindowId = windowId,
        Title = title,
        Root = root
    };

    /// <summary>构造 update 帧。</summary>
    public static GuiOutboundMessage Update(string windowId, GuiWebNode root) => new()
    {
        Type = "update",
        WindowId = windowId,
        Root = root
    };

    /// <summary>构造 busy 帧。</summary>
    public static GuiOutboundMessage Busy(string windowId, string nodeId, bool busy) => new()
    {
        Type = "busy",
        WindowId = windowId,
        NodeId = nodeId,
        Busy = busy
    };

    /// <summary>构造 close 帧。</summary>
    public static GuiOutboundMessage Close(string windowId) => new()
    {
        Type = "close",
        WindowId = windowId
    };

    /// <summary>构造 error 帧。</summary>
    public static GuiOutboundMessage Error(string windowId, string message) => new()
    {
        Type = "error",
        WindowId = windowId,
        Message = message
    };
}

/// <summary>Host → Browser 协议帧。</summary>
public sealed class GuiOutboundMessage
{
    public string Type { get; set; } = string.Empty;
    public string? WindowId { get; set; }
    public string? Title { get; set; }
    public GuiWebNode? Root { get; set; }
    public string? NodeId { get; set; }
    public bool? Busy { get; set; }
    public string? Message { get; set; }
}

/// <summary>协议节点（10 类控件统一描述；互斥字段按 kind 忽略未使用项）。</summary>
public sealed class GuiWebNode
{
    public string NodeId { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;

    // Text
    public string? Text { get; set; }
    public double? FontSize { get; set; }

    // Button
    public string? Label { get; set; }
    public bool? Busy { get; set; }

    // Stack
    public double? Spacing { get; set; }
    public List<GuiWebNode>? Children { get; set; }

    // Padding
    public double? Padding { get; set; }
    public GuiWebNode? Child { get; set; }

    // TextField
    public string? Value { get; set; }
    public string? Placeholder { get; set; }

    // Checkbox
    public bool? Checked { get; set; }

    // Select
    public List<string>? Options { get; set; }

    // Slider
    public double? Min { get; set; }
    public double? Max { get; set; }
    public double? NumberValue { get; set; }

    // Table
    public List<string>? Columns { get; set; }
    public List<List<string>>? Rows { get; set; }
}

/// <summary>Browser → Host 协议帧。</summary>
public sealed class GuiInboundMessage
{
    public string? Type { get; set; }
    public string? WindowId { get; set; }
    public string? NodeId { get; set; }
    public JsonElement Value { get; set; }
}

/// <summary>协议 JSON 源生成上下文。</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GuiOutboundMessage))]
[JsonSerializable(typeof(GuiInboundMessage))]
public partial class GuiWebJsonContext : JsonSerializerContext;
