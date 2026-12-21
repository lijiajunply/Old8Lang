using System.Net;
using System.Net.Sockets;
using System.Text;
using Old8Lang.NetLib;

namespace Old8Lang.Tests.Libraries.Net;

public class SocketClientTests
{
    [Theory]
    [InlineData("A中🙂z")]
    [InlineData("é")]
    public async Task ReceiveAsync_PreservesUtf8AcrossReads(string text)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new SocketClient("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        var accept = listener.AcceptTcpClientAsync();
        await client.ConnectAsync();
        using var peer = await accept;
        var bytes = Encoding.UTF8.GetBytes(text);
        await peer.GetStream().WriteAsync(bytes);
        var result = new StringBuilder();
        for (var i = 0; i < bytes.Length; i++)
            result.Append(await client.ReceiveAsync(1).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(text, result.ToString());
    }

    [Fact]
    public async Task ReceiveAsync_FlushesIncompleteCharacterAtEndOfStream()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new SocketClient("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        var accept = listener.AcceptTcpClientAsync();
        await client.ConnectAsync();
        using var peer = await accept;
        var stream = peer.GetStream();
        await stream.WriteAsync(new byte[] { 0xe4 });
        peer.Client.Shutdown(SocketShutdown.Send);
        Assert.Equal("", await client.ReceiveAsync(1).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(client.IsReadClosed);
        Assert.Equal("�", await client.ReceiveAsync(1).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(client.IsReadClosed);
        Assert.True(client.IsConnected);
        await client.SendAsync("ok");
        var response = new byte[2];
        await stream.ReadExactlyAsync(response).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("ok", Encoding.UTF8.GetString(response));
    }
}
