using Old8Lang.Tests.Shared.Dsl;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Dsl;

/// <summary>
/// IL 与 VM 后端的 DSL 执行时机与字节码重载契约。
/// </summary>
public class DslBackendExecutionTests
{
    private const string Source = "piece <- dsl echo \"\"\"\nbody\n\"\"\"\n";

    [Fact]
    public void Il_CompileDoesNotExecuteDsl_ExecutionCreatesOneInstance()
    {
        var factory = new EchoDslPluginFactory();
        var (afterCompile, afterExecute) = MigratedHostInspection.RunDslIlProbe(Source, factory);
        Assert.Equal(0, afterCompile);
        Assert.Equal(1, afterExecute);
    }

    [Fact]
    public void Vm_CompileDoesNotExecuteDsl_SerializedBytecodeStillExecutes()
    {
        var factory = new EchoDslPluginFactory();
        var (afterCompile, afterExecute) = MigratedHostInspection.RunDslVmRoundTripProbe(Source, factory);
        Assert.Equal(0, afterCompile);
        Assert.Equal(1, afterExecute);
    }

    [Fact]
    public void Vm_LoopExecutesPluginOncePerIteration()
    {
        var factory = new EchoDslPluginFactory();
        var source = "for i <- 1, i <= 3, i++ {\n" +
                     "    piece <- dsl echo \"\"\"\n" +
                     "x\n" +
                     "\"\"\"\n" +
                     "}\n";
        var (afterCompile, afterExecute) = MigratedHostInspection.RunDslVmLoopProbe(source, factory);
        Assert.Equal(0, afterCompile);
        Assert.Equal(3, afterExecute);
    }
}
