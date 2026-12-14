using System.Text;
using Old8Lang.Bytecode;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.Modules.Official;
using Old8Lang.Tests.Shared.Dsl;

namespace Old8Lang.Tests.Backends.Dsl;

/// <summary>
/// IL 与 VM 后端的 DSL 执行时机与字节码重载契约。
/// </summary>
[Collection("Sequential")]
public class DslBackendExecutionTests
{
    private const string Source = "piece <- dsl echo \"\"\"\nbody\n\"\"\"\n";

    private static Old8Host CreateHost(EchoDslPluginFactory factory)
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        builder.RegisterDsl(factory);
        return builder.Build();
    }

    [Fact]
    public void Il_CompileDoesNotExecuteDsl_ExecutionCreatesOneInstance()
    {
        var factory = new EchoDslPluginFactory();
        var host = CreateHost(factory);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(Source, "dsl_il.old8");

        var compiled = Old8Lang.Compiler.Compiler.Compile(ast, "dsl_il.old8", interpreter);
        Assert.Equal(0, factory.ExecutionCount);

        compiled();
        Assert.Equal(1, factory.ExecutionCount);
    }

    [Fact]
    public void Vm_CompileDoesNotExecuteDsl_SerializedBytecodeStillExecutes()
    {
        var factory = new EchoDslPluginFactory();
        var host = CreateHost(factory);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(Source, "dsl_vm.old8");
        var compiler = host.CreateBytecodeCompiler();
        compiler.SourceFilePath = "dsl_vm.old8";
        compiler.Interpreter = interpreter;

        var bytecode = compiler.Compile(ast);
        Assert.Equal(0, factory.ExecutionCount);

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            bytecode.WriteTo(writer);
        }

        stream.Position = 0;
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
        var reloaded = BytecodeFile.ReadFrom(reader);

        var vm = host.CreateVirtualMachine(reloaded);
        vm.Execute();

        Assert.Equal(1, factory.ExecutionCount);
    }

    [Fact]
    public void Vm_LoopExecutesPluginOncePerIteration()
    {
        var factory = new EchoDslPluginFactory();
        var host = CreateHost(factory);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(
            "for i <- 1, i <= 3, i++ {\n" +
            "    piece <- dsl echo \"\"\"\n" +
            "x\n" +
            "\"\"\"\n" +
            "}\n",
            "dsl_vm_loop.old8");
        var compiler = host.CreateBytecodeCompiler();
        compiler.SourceFilePath = "dsl_vm_loop.old8";
        compiler.Interpreter = interpreter;

        var vm = host.CreateVirtualMachine(compiler.Compile(ast));
        vm.Execute();

        Assert.Equal(3, factory.ExecutionCount);
    }
}
