using Old8Lang.Compiler;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Dsl;
using Old8Lang.Tests.Shared.Dsl;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Tests.Runtime.Dsl;

/// <summary>
/// DSL 插件目录、统一分发服务、结果包装与 IL 宿主上下文桥接的单元契约。
/// </summary>
public class DslRuntimeTests
{
    private static DslPluginRequest CreateRequest(
        string dslId = "echo",
        string body = "body",
        SourcePosition? bodyPosition = null) =>
        new(
            dslId,
            body,
            "main.old8",
            bodyPosition ?? new SourcePosition(1, 0, "main.old8", dslId),
            "");

    [Fact]
    public void Directory_RegisterThenFind_ReturnsFactory()
    {
        var directory = new DslPluginDirectory("host-a");
        var factory = new EchoDslPluginFactory();

        directory.Register(factory);

        Assert.Same(factory, directory.FindFactory("echo"));
        Assert.Null(directory.FindFactory("stats"));
        Assert.Equal("host-a", directory.OwnerKey);
        Assert.False(directory.IsFrozen);
    }

    [Fact]
    public void Directory_Empty_HasNoFactories()
    {
        Assert.True(DslPluginDirectory.Empty.IsFrozen);
        Assert.Null(DslPluginDirectory.Empty.FindFactory("echo"));
        Assert.Empty(DslPluginDirectory.Empty.Descriptors);
    }

    [Fact]
    public void Directory_DuplicateDslId_Throws()
    {
        var directory = new DslPluginDirectory();
        directory.Register(new EchoDslPluginFactory());

        var exception = Assert.Throws<InvalidOperationException>(
            () => directory.Register(new AliasEchoPluginFactory("test.echo.b")));

        Assert.Contains("DSL id 'echo'", exception.Message);
    }

    [Fact]
    public void Directory_DuplicatePluginId_Throws()
    {
        var directory = new DslPluginDirectory();
        directory.Register(new EchoDslPluginFactory());

        var exception = Assert.Throws<InvalidOperationException>(
            () => directory.Register(new AliasEchoPluginFactory("test.echo", "echo2")));

        Assert.Contains("已注册", exception.Message);
    }

    [Fact]
    public void Directory_ContractMajorMismatch_Throws()
    {
        var directory = new DslPluginDirectory();

        var exception = Assert.Throws<InvalidOperationException>(
            () => directory.Register(new AliasEchoPluginFactory(
                "test.future",
                "future",
                DslPluginDescriptor.CurrentContractMajorVersion + 1)));

        Assert.Contains("契约主版本", exception.Message);
    }

    [Fact]
    public void Directory_Frozen_RejectsRegistration()
    {
        var directory = new DslPluginDirectory("host-a");
        directory.Register(new EchoDslPluginFactory());

        var frozen = directory.Freeze();

        Assert.True(frozen.IsFrozen);
        Assert.Equal("host-a", frozen.OwnerKey);
        Assert.Same(directory.FindFactory("echo"), frozen.FindFactory("echo"));
        Assert.Throws<InvalidOperationException>(
            () => frozen.Register(new StatsDslPluginFactory()));
    }

    [Fact]
    public void Directory_TwoHostsSameDslId_AreIsolated()
    {
        var first = new DslPluginDirectory("host-a");
        first.Register(new EchoDslPluginFactory());
        var second = new DslPluginDirectory("host-b");
        second.Register(new AliasEchoPluginFactory("test.echo", "echo"));

        var firstValue = DslRuntime.Execute(first, CreateRequest(body: "a"));
        var secondValue = DslRuntime.Execute(second, CreateRequest(body: "b"));

        Assert.Equal("a", firstValue.Payload);
        Assert.Equal("b", secondValue.Payload);
        Assert.Equal("host-a", firstValue.OwnerKey);
        Assert.Equal("host-b", secondValue.OwnerKey);

        // 一个宿主的包装不能在另一个宿主中解包。
        Assert.Throws<InvalidOperationException>(() => firstValue.Unwrap("test.echo", second.OwnerKey));
    }

    [Fact]
    public void Execute_MissingPlugin_ReportsBodyPosition()
    {
        var exception = Assert.Throws<DslError>(
            () => DslRuntime.Execute(
                DslPluginDirectory.Empty,
                CreateRequest("missing", bodyPosition: new SourcePosition(7, 2, "main.old8", "missing"))));

        Assert.Equal(DslError.PluginNotFound, exception.ErrorCode);
        Assert.Contains("未找到 DSL 'missing'", exception.Message);
        Assert.Equal(7, exception.Position.Line);
        Assert.Equal(2, exception.Position.Column);
        Assert.Equal("main.old8", exception.Position.FileName);
    }

    [Fact]
    public void Execute_WrapsPayloadWithPluginAndHostIdentity()
    {
        var directory = new DslPluginDirectory("host-a");
        directory.Register(new EchoDslPluginFactory());

        var value = DslRuntime.Execute(directory, CreateRequest(body: "hello"));

        Assert.Equal("test.echo", value.PluginId);
        Assert.Equal("host-a", value.OwnerKey);
        Assert.Equal("echo", value.DslId);
        Assert.Equal("hello", value.Payload);
        Assert.Same(value, value.GetValue());
        Assert.Equal("object", value.TypeToString());
    }

    [Fact]
    public void Execute_CreatesExecutionInstancePerEvaluation()
    {
        var factory = new EchoDslPluginFactory();
        var directory = new DslPluginDirectory();
        directory.Register(factory);

        DslRuntime.Execute(directory, CreateRequest());
        DslRuntime.Execute(directory, CreateRequest());
        DslRuntime.Execute(directory, CreateRequest());

        Assert.Equal(3, factory.ExecutionCount);
    }

    [Fact]
    public void Execute_PluginException_MapsBodyLineAndColumnToHostSource()
    {
        var directory = new DslPluginDirectory();
        directory.Register(new DiagnosticsDslPluginFactory());

        var exception = Assert.Throws<DslError>(
            () => DslRuntime.Execute(
                directory,
                CreateRequest("diag", "throw:plugin", new SourcePosition(10, 0, "main.old8", "diag"))));

        // 正文第 2 行映射为源文件第 11 行；非首行使用正文列号。
        Assert.Equal("TEST_DSL_SYNTAX", exception.ErrorCode);
        Assert.Equal(11, exception.Position.Line);
        Assert.Equal(3, exception.Position.Column);
        Assert.Equal("main.old8", exception.Position.FileName);
        Assert.IsType<DslPluginException>(exception.InnerException);
    }

    [Fact]
    public void Execute_ClrException_WrapsAsExecutionFailed()
    {
        var directory = new DslPluginDirectory();
        directory.Register(new DiagnosticsDslPluginFactory());

        var exception = Assert.Throws<DslError>(
            () => DslRuntime.Execute(directory, CreateRequest("diag", "throw:clr")));

        Assert.Equal(DslError.ExecutionFailed, exception.ErrorCode);
        Assert.Contains("测试插件内部错误", exception.Message);
        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    [Fact]
    public void Execute_NullResult_ReportsInvalidResult()
    {
        var directory = new DslPluginDirectory();
        directory.Register(new DiagnosticsDslPluginFactory());

        var exception = Assert.Throws<DslError>(
            () => DslRuntime.Execute(directory, CreateRequest("diag", "return:null")));

        Assert.Equal(DslError.InvalidResult, exception.ErrorCode);
        Assert.Contains("插件返回了空结果", exception.Message);
    }

    [Fact]
    public void Execute_NullExecution_ReportsInvalidResult()
    {
        var directory = new DslPluginDirectory();
        directory.Register(new NullExecutionPluginFactory());

        var exception = Assert.Throws<DslError>(
            () => DslRuntime.Execute(directory, CreateRequest("null")));

        Assert.Equal(DslError.InvalidResult, exception.ErrorCode);
        Assert.Contains("空的执行实例", exception.Message);
    }

    [Fact]
    public void DslValue_Unwrap_RejectsForeignPluginOrOwner()
    {
        var value = new DslValue("test.echo", "host-a", "echo", "payload");

        Assert.Equal("payload", value.Unwrap("test.echo", "host-a"));
        Assert.True(value.BelongsTo("test.echo", "host-a"));

        var foreignPlugin = Assert.Throws<InvalidOperationException>(
            () => value.Unwrap("test.stats", "host-a"));
        Assert.Contains("不能由插件 'test.stats'", foreignPlugin.Message);

        var foreignOwner = Assert.Throws<InvalidOperationException>(
            () => value.Unwrap("test.echo", "host-b"));
        Assert.Contains("宿主 'host-b'", foreignOwner.Message);
    }

    [Fact]
    public void Bridge_ExecuteForCurrentHost_WithoutContext_ReportsHostContextMissing()
    {
        var previous = RuntimeGlobalWriter.InstallContext(null);
        try
        {
            var exception = Assert.Throws<DslError>(
                () => DslRuntimeBridge.ExecuteForCurrentHost(
                    "echo",
                    "body",
                    "main.old8",
                    bodyLine: 3,
                    bodyColumn: 0));

            Assert.Equal(DslError.HostContextMissing, exception.ErrorCode);
            Assert.Contains("缺少宿主上下文", exception.Message);
            Assert.Equal(3, exception.Position.Line);
            Assert.Equal("main.old8", exception.Position.FileName);
        }
        finally
        {
            RuntimeGlobalWriter.InstallContext(previous);
        }
    }

    [Fact]
    public void Bridge_ExecuteForCurrentHost_UsesInstalledManagerDirectory()
    {
        var directory = new DslPluginDirectory("host-a");
        directory.Register(new EchoDslPluginFactory());
        var manager = new VariateManager { DslPlugins = directory, Path = "main.old8" };
        var previous = RuntimeGlobalWriter.InstallContext(manager);
        try
        {
            var value = DslRuntimeBridge.ExecuteForCurrentHost("echo", "body", "", 2, 0);

            Assert.Equal("test.echo", value.PluginId);
            Assert.Equal("host-a", value.OwnerKey);
            Assert.Equal("body", value.Payload);
        }
        finally
        {
            RuntimeGlobalWriter.InstallContext(previous);
        }
    }

    [Fact]
    public void ResolveSourceDirectory_UsesContainingFileDirectory()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"o8-dsl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var sourceFile = Path.Combine(tempRoot, "main.old8");
            File.WriteAllText(sourceFile, "");

            Assert.Equal(
                Path.GetFullPath(tempRoot),
                DslRuntimeBridge.ResolveSourceDirectory(sourceFile));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ResolveSourceDirectory_WithoutFile_FallsBackToCurrentDirectory()
    {
        Assert.Equal(
            Environment.CurrentDirectory,
            DslRuntimeBridge.ResolveSourceDirectory(""));
    }

    private sealed class AliasEchoPluginFactory(
        string pluginId,
        string dslId = "echo",
        int contractMajorVersion = DslPluginDescriptor.CurrentContractMajorVersion)
        : IDslPluginFactory
    {
        public DslPluginDescriptor Descriptor { get; } =
            new(pluginId, "1.0.0", contractMajorVersion, [dslId]);

        public IDslPluginExecution CreateExecution() => new EchoDslPluginFactory().CreateExecution();
    }

    private sealed class NullExecutionPluginFactory : IDslPluginFactory
    {
        public DslPluginDescriptor Descriptor { get; } =
            new("test.null", "1.0.0", DslPluginDescriptor.CurrentContractMajorVersion, ["null"]);

        public IDslPluginExecution CreateExecution() => null!;
    }
}
