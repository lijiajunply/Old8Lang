using System.Text;
using Newtonsoft.Json.Linq;
using Old8Lang.LanguageServer;

namespace Old8Lang.Tests.LanguageServer.Services.Dsl;

/// <summary>真实服务器与真实 LSP 帧；用输出闸门确定 EOF 必定早于完整回复。</summary>
[Collection("Sequential")]
public sealed class LanguageServerHalfCloseTests
{
    [Fact]
    public async Task InitializeHalfClose_WithBlockedStdout_PreservesCompleteResponse()
    {
        const string json = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":null,"capabilities":{}}}""";
        var body = Encoding.UTF8.GetBytes(json);
        using var input = new EofInput([.. Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"), .. body]);
        using var output = new GatedOutput();
        var time = new ManualGraceTime();
        // 即使传输实现采用同步写，测试线程仍能打开闸门。
        var running = Task.Run(() => Program.RunServerAsync(input, output, time));
        try
        {
            await input.Eof.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await output.Writing.Task.WaitAsync(TimeSpan.FromSeconds(15));
            // 等到协调器确实处理了 EOF，不能只观察底层 Read 的竞态通知。
            var deadline = await time.Scheduled.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal((false, false), (running.IsCompleted, output.Response.Task.IsCompleted));

            output.Open();
            var response = JObject.Parse(await output.Response.Task.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Equal(1, (int)response["id"]!);
            Assert.IsType<JObject>(response["result"]!["capabilities"]);
            Assert.Null(response["error"]);
            deadline.Fire();
            await running.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True(input.Disposed);
        }
        finally
        {
            output.Open();
            if (time.Scheduled.Task.IsCompletedSuccessfully)
            {
                (await time.Scheduled.Task).Fire();
            }
            await running.WaitAsync(TimeSpan.FromSeconds(15));
        }
    }

    private sealed class ManualGraceTime : TimeProvider
    {
        public TaskCompletionSource<ManualTimer> Scheduled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state);
            Scheduled.TrySetResult(timer);
            return timer;
        }
    }

    private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
    {
        private int _disposed;

        public void Fire()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                callback(state);
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => Volatile.Read(ref _disposed) == 0;
        public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class EofInput(byte[] bytes) : MemoryStream(bytes)
    {
        public TaskCompletionSource Eof { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Disposed { get; private set; }

        public override int Read(byte[] buffer, int offset, int count) => Observe(base.Read(buffer, offset, count), count);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // 使用 base.Read 避免 MemoryStream.ReadAsync 回调我们的 Read 而重复观察。
            return ValueTask.FromResult(Observe(base.Read(buffer.Span), buffer.Length));
        }

        private int Observe(int read, int requested)
        {
            if (read == 0 && requested > 0)
            {
                Eof.TrySetResult();
            }

            return read;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = disposing || Disposed;
            base.Dispose(disposing);
        }
    }

    private sealed class GatedOutput : MemoryStream
    {
        // 同步写与异步写各等自己的闸门，由 Open 一起打开；同步路径不阻塞等待 Task。
        private readonly ManualResetEventSlim _syncGate = new();
        private readonly TaskCompletionSource _asyncGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Writing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Open()
        {
            _syncGate.Set();
            _asyncGate.TrySetResult();
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Writing.TrySetResult();
            await _asyncGate.Task.WaitAsync(cancellationToken);
            Append(buffer.Span);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Writing.TrySetResult();
            _syncGate.Wait();
            Append(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Writing.TrySetResult();
            _syncGate.Wait();
            Append(buffer);
        }

        private void Append(ReadOnlySpan<byte> buffer)
        {
            var bytes = buffer.ToArray();
            base.Write(bytes, 0, bytes.Length);
            ObserveResponse();
        }

        private void ObserveResponse()
        {
            var bytes = ToArray();
            var text = Encoding.UTF8.GetString(bytes);
            var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0)
            {
                return;
            }

            var lengthHeader = text[..end].Split("\r\n")
                .Single(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            var length = int.Parse(lengthHeader["Content-Length:".Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
            var bodyOffset = Encoding.UTF8.GetByteCount(text[..(end + 4)]);
            if (bytes.Length >= bodyOffset + length)
            {
                Response.TrySetResult(Encoding.UTF8.GetString(bytes, bodyOffset, length));
            }
        }
    }
}
