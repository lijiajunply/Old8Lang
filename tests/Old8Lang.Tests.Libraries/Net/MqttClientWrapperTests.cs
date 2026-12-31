using Moq;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Packets;
using Old8Lang.NetLib;

namespace Old8Lang.Tests.Libraries.Net;

public class MqttClientWrapperTests
{
    private static readonly int[] expectedConnectedCalls = [ 1 ];
    private static readonly int[] expectedAfterGateCalls = [ 1, 2, 3 ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConnectionEvents_AwaitEveryHandlerInRegistrationOrder(bool connected)
    {
        var mqtt = new Mock<IMqttClient>();
        Func<MqttClientConnectedEventArgs, Task>? onConnected = null;
        Func<MqttClientDisconnectedEventArgs, Task>? onDisconnected = null;
        mqtt.SetupAdd(x => x.ConnectedAsync += It.IsAny<Func<MqttClientConnectedEventArgs, Task>>())
            .Callback<Func<MqttClientConnectedEventArgs, Task>>(handler => onConnected += handler);
        mqtt.SetupAdd(x => x.DisconnectedAsync += It.IsAny<Func<MqttClientDisconnectedEventArgs, Task>>())
            .Callback<Func<MqttClientDisconnectedEventArgs, Task>>(handler => onDisconnected += handler);
        using var client = new MqttClientWrapper("localhost", 1883, mqtt.Object);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<int>();
        async Task First() { calls.Add(1); await gate.Task; calls.Add(2); }
        Task Second() { calls.Add(3); return Task.CompletedTask; }
        if (connected) { client.ConnectedAsync += First; client.ConnectedAsync += Second; }
        else { client.DisconnectedAsync += First; client.DisconnectedAsync += Second; }
        var dispatch = connected ? onConnected!(null!) : onDisconnected!(null!);
        Assert.False(dispatch.IsCompleted);
        Assert.Equal(expectedConnectedCalls, calls);
        gate.SetResult();
        await dispatch;
        Assert.Equal(expectedAfterGateCalls, calls);
    }

    private static readonly string[] expectedTopicCalls = [ "topic" ];
    private static readonly string[] expectedMessageCalls = [ "topic", "value", "topicvalue" ];

    [Fact]
    public async Task MessageEvent_AwaitsHandlersAndPassesTopicAndPayload()
    {
        var mqtt = new Mock<IMqttClient>();
        Func<MqttApplicationMessageReceivedEventArgs, Task>? onMessage = null;
        mqtt.SetupAdd(x => x.ApplicationMessageReceivedAsync += It.IsAny<Func<MqttApplicationMessageReceivedEventArgs, Task>>())
            .Callback<Func<MqttApplicationMessageReceivedEventArgs, Task>>(handler => onMessage += handler);
        using var client = new MqttClientWrapper("localhost", 1883, mqtt.Object);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<string>();
        client.MessageReceivedAsync += async (topic, payload) => { calls.Add(topic); await gate.Task; calls.Add(payload); };
        client.MessageReceivedAsync += (topic, payload) => { calls.Add(topic + payload); return Task.CompletedTask; };
        var message = new MqttApplicationMessageBuilder().WithTopic("topic").WithPayload("value").Build();
        var args = new MqttApplicationMessageReceivedEventArgs("client", message, new MqttPublishPacket(), (_, _) => Task.CompletedTask);
        var dispatch = onMessage!(args);
        Assert.False(dispatch.IsCompleted);
        Assert.Equal(expectedTopicCalls, calls);
        gate.SetResult();
        await dispatch;
        Assert.Equal(expectedMessageCalls, calls);
    }

    [Fact]
    public async Task HandlerFailure_IsPropagatedAndStopsLaterHandlers()
    {
        var mqtt = new Mock<IMqttClient>();
        Func<MqttClientConnectedEventArgs, Task>? onConnected = null;
        mqtt.SetupAdd(x => x.ConnectedAsync += It.IsAny<Func<MqttClientConnectedEventArgs, Task>>())
            .Callback<Func<MqttClientConnectedEventArgs, Task>>(handler => onConnected += handler);
        using var client = new MqttClientWrapper("localhost", 1883, mqtt.Object);
        var called = false;
        client.ConnectedAsync += () => Task.FromException(new InvalidOperationException("failure"));
        client.ConnectedAsync += () => { called = true; return Task.CompletedTask; };
        await Assert.ThrowsAsync<InvalidOperationException>(() => onConnected!(null!));
        Assert.False(called);
    }

    [Fact]
    public async Task Disconnect_PropagatesCancellationAndDisposeReleasesClientOnFailure()
    {
        var mqtt = new Mock<IMqttClient>();
        mqtt.SetupGet(x => x.IsConnected).Returns(true);
        mqtt.Setup(x => x.DisconnectAsync(It.IsAny<MqttClientDisconnectOptions>(), It.IsAny<CancellationToken>()))
            .Returns<MqttClientDisconnectOptions, CancellationToken>((_, ct) => Task.FromCanceled(ct));
        var client = new MqttClientWrapper("localhost", 1883, mqtt.Object);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DisconnectAsync(cancellation.Token));
        mqtt.Setup(x => x.DisconnectAsync(It.IsAny<MqttClientDisconnectOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("disconnect failed"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.DisposeAsync().AsTask());
        mqtt.Verify(x => x.Dispose(), Times.Once);
    }
}
