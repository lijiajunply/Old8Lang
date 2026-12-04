using System.Net.Sockets;
using System.Text;

namespace Old8Lang.NetLib;

/// <summary>
/// Socket客户端类，用于TCP Socket通信
/// </summary>
public class SocketClient : IDisposable
{
    private readonly TcpClient _client;
    private NetworkStream? _stream;
    private readonly string _host;
    private readonly int _port;
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();

    /// <summary>
    /// 本地套接字是否处于连接状态。远端关闭发送方向不会清除此状态。
    /// </summary>
    public bool IsConnected { get; private set; }

    /// <summary>
    /// 是否已读到远端发送方向的 EOF；此时本地发送方向仍可用。
    /// </summary>
    public bool IsReadClosed { get; private set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    public SocketClient(string host, int port)
    {
        _host = host;
        _port = port;
        _client = new TcpClient();
    }

    /// <summary>
    /// 连接到服务器
    /// </summary>
    public async Task ConnectAsync()
    {
        await _client.ConnectAsync(_host, _port);
        _stream = _client.GetStream();
        IsConnected = true;
        IsReadClosed = false;
    }

    /// <summary>
    /// 发送数据
    /// </summary>
    public async Task SendAsync(string data)
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("Socket client is not connected");
        }

        byte[] buffer = System.Text.Encoding.UTF8.GetBytes(data);
        await _stream?.WriteAsync(buffer, 0, buffer.Length)!;
    }

    /// <summary>
    /// 接收数据。UTF-8 字符跨读取边界时，未完成的字节保留到下一次调用；
    /// 因此空字符串也可能表示本次读取尚未组成完整字符。
    /// </summary>
    public async Task<string> ReceiveAsync(int bufferSize = 1024)
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("Socket client is not connected");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferSize);
        byte[] buffer = new byte[bufferSize];
        int bytesRead = await _stream?.ReadAsync(buffer, 0, buffer.Length)!;
        if (bytesRead == 0) IsReadClosed = true;
        char[] chars = new char[Encoding.UTF8.GetMaxCharCount(bytesRead)];
        int charCount = _decoder.GetChars(buffer, 0, bytesRead, chars, 0, flush: bytesRead == 0);
        return new string(chars, 0, charCount);
    }

    /// <summary>
    /// 断开连接
    /// </summary>
    public void Disconnect()
    {
        if (IsConnected)
        {
            _stream?.Close();
            _client.Close();
            IsConnected = false;
        }
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public void Dispose()
    {
        Disconnect();
        _client.Dispose();
    }
}
