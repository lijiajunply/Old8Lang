using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jint;
using Microsoft.Data.Sqlite;
using Old8Lang.DatabaseLib;
using Old8Lang.Modules.Official;
using Old8Lang.NetLib;
using SysEnvironment = System.Environment;

namespace Old8Lang.Tests.Conformance.Environment;

/// <summary>
/// 环境档契约：只在 tests/Tools/run_tests.py --profile environment --environment ... 下运行，
/// 对显式请求的每个服务做真实连接/交互，缺计划或缺依赖必须失败而不是静默通过。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "EnvironmentRequired")]
[Trait("Service", "plan")]
public class EnvironmentContractTests
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(90);
    private static readonly string[] configurationCandidates = [ "Release", "Debug" ];

    [Fact]
    public void Plan_MatchesRunIdAndRequestedEndpoints()
    {
        using var plan = LoadPlan();
        Assert.Equal(SysEnvironment.GetEnvironmentVariable("O8_TEST_RUN_ID"), plan.RootElement.GetProperty("runId").GetString());

        var requested = RequestedServices(plan);
        Assert.NotEmpty(requested);

        using var contracts = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "environment-contracts.json")));
        var known = contracts.RootElement.GetProperty("services").EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var endpoints = plan.RootElement.GetProperty("endpoints").EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

        Assert.All(requested, service => Assert.Contains(service, known));
        Assert.Equal(requested.OrderBy(s => s, StringComparer.Ordinal), endpoints.OrderBy(s => s, StringComparer.Ordinal));

        var platform = plan.RootElement.GetProperty("platform").GetString();
        var contractsServices = contracts.RootElement.GetProperty("services");
        foreach (var service in requested)
        {
            var platforms = contractsServices.GetProperty(service).GetProperty("platforms")
                .EnumerateArray().Select(element => element.GetString()).ToArray();
            Assert.Contains(platform, platforms);
        }
    }

    [Fact]
    public async Task Loopback_RealTcpHttpAndWebSocketHandshake()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "loopback")) return;

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var server = Task.Run(async () =>
        {
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            using (var client = await listener.AcceptTcpClientAsync(timeout.Token))
            await using (var stream = client.GetStream())
            {
                var buffer = new byte[16];
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                var read = await stream.ReadAsync(buffer, timeout.Token);
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                await stream.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
            }

            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            using (var client = await listener.AcceptTcpClientAsync(timeout.Token))
            await using (var stream = client.GetStream())
            {
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                await ReadHeadersAsync(stream, timeout.Token);
                var response = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                await stream.WriteAsync(response, timeout.Token);
            }

            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            using (var client = await listener.AcceptTcpClientAsync(timeout.Token))
            await using (var stream = client.GetStream())
            {
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                var headers = await ReadHeadersAsync(stream, timeout.Token);
                var keyLine = headers.Split("\r\n")
                    .Single(line => line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase));
                var key = keyLine[(keyLine.IndexOf(':') + 1)..].Trim();
                var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(
                    key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                var response = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                    $"Sec-WebSocket-Accept: {accept}\r\n\r\n");
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                await stream.WriteAsync(response, timeout.Token);
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                await Task.Delay(500, timeout.Token);
            }
        }, timeout.Token);

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            var stream = tcp.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes("ping"), timeout.Token);
            var buffer = new byte[4];
            await stream.ReadExactlyAsync(buffer, timeout.Token);
            Assert.Equal("ping", Encoding.ASCII.GetString(buffer));
        }

        using (var http = new HttpClient())
        {
            http.Timeout = TimeSpan.FromSeconds(10);
            Assert.Equal("ok", await http.GetStringAsync($"http://127.0.0.1:{port}/", timeout.Token));
        }

        using (var websocket = new ClientWebSocket())
        {
            await websocket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), timeout.Token);
            Assert.Equal(WebSocketState.Open, websocket.State);
        }

        await server;
        listener.Stop();
    }

    [Fact]
    public void Sqlite_RealFileCreateInsertSelect()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "sqlite")) return;

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE t(v INTEGER NOT NULL); INSERT INTO t VALUES (42); SELECT v FROM t;";
        Assert.Equal(42L, Convert.ToInt64(command.ExecuteScalar()));
    }

    [Fact]
    public void Jint_RealManagedScriptExecution()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "jint")) return;

        var engine = new Engine();
        Assert.Equal(42d, engine.Evaluate("const n = 6; n * 7").AsNumber());

        // 语言侧 JavaScript extern 走同一 Jint 托管执行环境。
        var directory = Directory.CreateTempSubdirectory("o8env-js-");
        try
        {
            var module = Path.Combine(directory.FullName, "utils.js");
            File.WriteAllText(module, "function twice(x) { return x * 2; }");
            var script = Path.Combine(directory.FullName, "probe.old8");
            File.WriteAllText(script,
                $"extern \"js:{module.Replace("\\", "\\\\")}\" {{ func twice(x:double):double }}\nPrintLine(twice(2.0))\n");
            var outcome = RunProcess(
                "dotnet",
                [FindAppAssembly(), "-f", script],
                input: null,
                directory.FullName,
                ProcessTimeout);
            Assert.Equal(0, outcome.ExitCode);
            Assert.Contains("4", outcome.StdOut);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Python_InterpreterExternModuleExecution()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "python")) return;

        var directory = Directory.CreateTempSubdirectory("o8env-python-");
        try
        {
            var script = Path.Combine(directory.FullName, "probe.old8");
            File.WriteAllText(script,
                "extern \"pymodule:math\" func sqrt(x: double):double\nr <- sqrt(9.0)\nPrintLine(r)\n");
            var outcome = RunProcess(
                "dotnet",
                [FindAppAssembly(), "-f", script],
                input: null,
                directory.FullName,
                ProcessTimeout);
            Assert.Equal(0, outcome.ExitCode);
            Assert.Contains("3", outcome.StdOut);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Mqtt_RealBrokerConnectDisconnect()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "mqtt")) return;

        await using var client = new MqttClientWrapper("127.0.0.1", EndpointPort(plan, "mqtt"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await client.ConnectAsync(timeoutSeconds: 15, ct: timeout.Token);
        await client.DisconnectAsync(timeout.Token);
    }

    [Fact]
    public void MySql_RealSelect()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "mysql")) return;

        using var connection = new MySqlConnectionWrapper(
            $"Server=127.0.0.1;Port={EndpointPort(plan, "mysql")};Database=o8test;User ID=root;" +
            "SslMode=Disabled;AllowPublicKeyRetrieval=True;Connection Timeout=15");
        connection.Open();
        var rows = connection.Query("SELECT 1 AS v").ToList();
        Assert.Single(rows);
    }

    [Fact]
    public void Postgres_RealSelect()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "postgres")) return;

        using var connection = new PostgresConnectionWrapper(
            $"Host=127.0.0.1;Port={EndpointPort(plan, "postgres")};Database=o8test;Username=postgres;" +
            "SSL Mode=Disable;Timeout=15");
        connection.Open();
        var rows = connection.Query("SELECT 1 AS v").ToList();
        Assert.Single(rows);
    }

    [Fact]
    public void MySql_OrmInsert_FillsGeneratedKey()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "mysql")) return;

        using var connection = new MySqlConnectionWrapper(
            $"Server=127.0.0.1;Port={EndpointPort(plan, "mysql")};Database=o8test;User ID=root;" +
            "SslMode=Disabled;AllowPublicKeyRetrieval=True;Connection Timeout=15");
        VerifyOrmInsert(connection, "Id INT AUTO_INCREMENT PRIMARY KEY, Name VARCHAR(50)");
        VerifyTable(connection, "CREATE TABLE `order` (`Id` INT AUTO_INCREMENT PRIMARY KEY, `full name` VARCHAR(50), " +
                                "`Count` INT, `Score` DOUBLE, `Active` BOOLEAN)", "DROP TABLE IF EXISTS `order`");
    }

    [Fact]
    public void Postgres_OrmInsert_FillsGeneratedKey()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "postgres")) return;

        using var connection = new PostgresConnectionWrapper(
            $"Host=127.0.0.1;Port={EndpointPort(plan, "postgres")};Database=o8test;Username=postgres;" +
            "SSL Mode=Disable;Timeout=15");
        VerifyOrmInsert(connection, "Id SERIAL PRIMARY KEY, Name VARCHAR(50)");
        VerifyTable(connection, "CREATE TABLE \"order\" (\"Id\" SERIAL PRIMARY KEY, \"full name\" VARCHAR(50), " +
                                "\"Count\" INT, \"Score\" DOUBLE PRECISION, \"Active\" BOOLEAN)", "DROP TABLE IF EXISTS \"order\"");
    }

    [Table("o8_orm_people")]
    private sealed class OrmPerson
    {
        [Key] public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    /// <summary>
    /// Database.Table 在真实数据库上的增删改查、空值写入、保留字表名与事务回滚
    /// </summary>
    private static void VerifyTable(object connection, string create, string drop)
    {
        DatabaseLibBinding.ExecuteNonQuery(connection, drop);
        DatabaseLibBinding.ExecuteNonQuery(connection, create);
        try
        {
            var table = DatabaseTableModule.Table(connection, "order");
            const string name = "中'; DROP TABLE x; --";
            Assert.Equal(1, table.Insert(new Dictionary<string, object?>
                { ["full name"] = name, ["Count"] = 3, ["Score"] = 1.5, ["Active"] = true }));
            Assert.Equal(2, table.Insert(new Dictionary<string, object?>
                { ["full name"] = "bob", ["Count"] = null, ["Score"] = null, ["Active"] = null }));
            Assert.Equal(10, table.Insert(new Dictionary<string, object?> { ["Id"] = 10, ["Count"] = 4 }));

            var row = Assert.IsType<Dictionary<object, object?>>(table.Find(1));
            Assert.Equal((name, 3, 1.5, true), (row["full name"], row["Count"], row["Score"], Convert.ToBoolean(row["Active"])));
            Assert.Equal(1, table.Update(new Dictionary<string, object?> { ["Id"] = 1, ["Count"] = null, ["Score"] = 2.5 }));
            Assert.Equal(2, table.Where(new Dictionary<string, object?> { ["Count"] = null }).Count);
            Assert.Equal(2, table.Where(new Dictionary<string, object?> { ["Id"] = new List<object?> { 1, 10, 99 } }).Count);
            Assert.Single(table.Where("Score > @min".Replace("Score", connection is PostgresConnectionWrapper ? "\"Score\"" : "Score"),
                new Dictionary<string, object?> { ["min"] = 2 }));

            var rollback = DatabaseLibBinding.BeginTransaction(connection);
            table.Insert(new Dictionary<string, object?> { ["full name"] = "rolled back" });
            Assert.Equal(4, table.All().Count);
            DatabaseLibBinding.RollbackTransaction(rollback);
            Assert.Equal(3, table.All().Count);

            var commit = DatabaseLibBinding.BeginTransaction(connection);
            Assert.Equal(1, table.Delete(10));
            DatabaseLibBinding.CommitTransaction(commit);
            Assert.Null(table.Find(10));
        }
        finally
        {
            DatabaseLibBinding.ExecuteNonQuery(connection, drop);
        }
    }

    private static void VerifyOrmInsert(object connection, string columns)
    {
        DatabaseLibBinding.OpenConnection(connection);
        DatabaseLibBinding.ExecuteNonQuery(connection, "DROP TABLE IF EXISTS o8_orm_people");
        DatabaseLibBinding.ExecuteNonQuery(connection, $"CREATE TABLE o8_orm_people ({columns})");
        try
        {
            var orm = DatabaseLibBinding.CreateOrm(connection);
            var first = new OrmPerson { Name = "alice" };
            var second = new OrmPerson { Name = "bob" };

            Assert.Equal(1, DatabaseLibBinding.Insert(orm, first));
            Assert.Equal(1, DatabaseLibBinding.Insert(orm, second));

            Assert.Equal(1, first.Id);
            Assert.Equal(2, second.Id);
            var stored = Assert.IsType<OrmPerson>(DatabaseLibBinding.QueryById(orm, typeof(OrmPerson), second.Id));
            Assert.Equal("bob", stored.Name);
        }
        finally
        {
            DatabaseLibBinding.ExecuteNonQuery(connection, "DROP TABLE IF EXISTS o8_orm_people");
        }
    }

    [Fact]
    public void Native_RealCompileAndLoad()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "native")) return;
        if (OperatingSystem.IsWindows()) Assert.Fail("native 探针当前只在 Unix 系平台执行（prepare 已拒绝 Windows）。");

        var directory = Directory.CreateTempSubdirectory("o8env-native-");
        try
        {
            var source = Path.Combine(directory.FullName, "probe.c");
            File.WriteAllText(source, "int o8test_add(int a, int b) { return a + b; }\n");
            var library = Path.Combine(directory.FullName,
                OperatingSystem.IsMacOS() ? "libo8probe.dylib" : "libo8probe.so");
            string[] compilerArguments = OperatingSystem.IsMacOS()
                ? ["-dynamiclib", "-o", library, source]
                : ["-shared", "-fPIC", "-o", library, source];

            var compile = RunProcess("cc", compilerArguments, input: null, directory.FullName, ProcessTimeout);
            Assert.Equal(0, compile.ExitCode);

            var handle = NativeLibrary.Load(library);
            try
            {
                var function = Marshal.GetDelegateForFunctionPointer<AddDelegate>(
                    NativeLibrary.GetExport(handle, "o8test_add"));
                Assert.Equal(42, function(20, 22));
            }
            finally
            {
                NativeLibrary.Free(handle);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Console_RealPseudoTerminalInteraction()
    {
        using var plan = LoadPlan();
        if (!IsRequested(plan, "console")) return;
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
            Assert.Fail("console 探针只在 Unix 伪终端环境执行（prepare 已拒绝 Windows）。");

        var directory = Directory.CreateTempSubdirectory("o8env-console-");
        try
        {
            var script = Path.Combine(directory.FullName, "probe.old8");
            File.WriteAllText(script, "s <- Input(\"\")\nPrintLine(\"got:\" + s)\n");
            var app = FindAppAssembly();

            var startInfo = new ProcessStartInfo
            {
                FileName = "script",
                WorkingDirectory = directory.FullName,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (OperatingSystem.IsMacOS())
            {
                startInfo.ArgumentList.Add("-q");
                startInfo.ArgumentList.Add("/dev/null");
                startInfo.ArgumentList.Add("dotnet");
                startInfo.ArgumentList.Add(app);
                startInfo.ArgumentList.Add("-f");
                startInfo.ArgumentList.Add(script);
            }
            else
            {
                startInfo.ArgumentList.Add("-q");
                startInfo.ArgumentList.Add("-e");
                startInfo.ArgumentList.Add("-c");
                startInfo.ArgumentList.Add($"dotnet \"{app}\" -f \"{script}\"");
                startInfo.ArgumentList.Add("/dev/null");
            }

            using var process = Process.Start(startInfo) ?? throw new Xunit.Sdk.XunitException("无法启动 script。");
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            process.StandardInput.WriteLine("hello-tty");
            process.StandardInput.Flush();
            Thread.Sleep(1500);
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException caughtException) { Trace.TraceWarning("{0}", caughtException); }

            if (!process.WaitForExit((int)ProcessTimeout.TotalMilliseconds))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail($"console 探针超时：{stdout}\n{stderr}");
            }
            process.WaitForExit();

            Assert.Contains("got:hello-tty", stdout.ToString());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private delegate int AddDelegate(int left, int right);

    private static JsonDocument LoadPlan()
    {
        var configured = SysEnvironment.GetEnvironmentVariable("O8_ENVIRONMENT_PLAN");
        Assert.NotNull(configured);
        var path = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(ResourceLocator.RepositoryRoot, configured);
        Assert.True(File.Exists(path));
        return JsonDocument.Parse(File.ReadAllText(path));
    }

    private static HashSet<string> RequestedServices(JsonDocument plan) =>
        plan.RootElement.GetProperty("requested").EnumerateArray()
            .Select(element => element.GetString() ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

    private static bool IsRequested(JsonDocument plan, string service) =>
        RequestedServices(plan).Contains(service);

    private static int EndpointPort(JsonDocument plan, string service) =>
        plan.RootElement.GetProperty("endpoints").GetProperty(service).GetProperty("port").GetInt32();

    private static string FindAppAssembly()
    {
        var candidates = configurationCandidates.Select(configuration => Path.Combine(
                ResourceLocator.RepositoryRoot, "apps", "Old8Lang.App", "bin", configuration, "net10.0", "Old8Lang.App.dll"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();
        Assert.True(candidates.Length > 0);
        return candidates[0];
    }

    private static async Task<string> ReadHeadersAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new List<byte>(512);
        var single = new byte[1];
        while (buffer.Count < 8192)
        {
            var read = await stream.ReadAsync(single, cancellationToken);
            if (read == 0) break;
            buffer.Add(single[0]);
            if (buffer.Count >= 4 &&
                buffer[^4] == (byte)'\r' && buffer[^3] == (byte)'\n' &&
                buffer[^2] == (byte)'\r' && buffer[^1] == (byte)'\n')
                break;
        }
        return Encoding.ASCII.GetString([.. buffer]);
    }

    private static ProcessOutcome RunProcess(
        string fileName,
        IReadOnlyList<string> arguments,
        string? input,
        string workingDirectory,
        TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = input is not null,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo) ?? throw new Xunit.Sdk.XunitException($"无法启动 {fileName}。");
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (input is not null)
        {
            process.StandardInput.Write(input);
            process.StandardInput.Close();
        }

        if (!process.WaitForExit((int)timeout.TotalMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            throw new Xunit.Sdk.XunitException($"进程 {fileName} 超时：{stdout}\n{stderr}");
        }
        process.WaitForExit();
        return new ProcessOutcome(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private sealed record ProcessOutcome(int ExitCode, string StdOut, string StdErr);
}
