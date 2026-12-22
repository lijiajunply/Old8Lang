using System.Reflection;
using System.Text;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.VM;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Verification;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.Modules.Official;
using Old8Lang.Tests.Shared.Dsl;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// Migrated 历史用例专用的宿主内省探针：仅供持久化 DLL、字节码/IL 反汇编、
/// 宿主全局观察与性能分配冒烟等无法用纯语言契约表达的断言复用；
/// 普通语言执行一律走 <see cref="MigratedConformanceBridge"/>。
/// </summary>
public static class MigratedHostInspection
{
    public static BytecodeFile CompileBytecode(string code, string fileName = "migrated.old8")
    {
        var interpreter = new LangInterpreter();
        var compiler = new BytecodeCompiler { Interpreter = interpreter };
        return compiler.Compile(interpreter.Build(code, fileName));
    }

    public static VariateManager RunInterpreterWithManager(string code, string fileName = "migrated.old8")
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code, fileName).Run(interpreter.Manager);
        return interpreter.Manager;
    }

    public static VariateManager CompileAndRunIlWithManager(
        string code,
        string fileName = "migrated.old8",
        string? assemblyName = null,
        IlDebugMap? debugMap = null)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, fileName);
        var compiled = debugMap is null
            ? Old8Lang.Compiler.Compiler.Compile(ast, assemblyName ?? fileName, interpreter)
            : Old8Lang.Compiler.Compiler.Compile(ast, assemblyName ?? fileName, interpreter, debugMap);
        compiled();
        return interpreter.Manager;
    }

    public static Action CompileIlOnly(string code, string fileName = "migrated.old8",
        IlDebugMap? debugMap = null)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, fileName);
        return debugMap is null
            ? Old8Lang.Compiler.Compiler.Compile(ast, fileName, interpreter)
            : Old8Lang.Compiler.Compiler.Compile(ast, fileName, interpreter, debugMap);
    }

    public static DllCompilationResult CompilePersistedDll(string code, DllCompilationOptions options) =>
        PersistedIlCompiler.CompileToDll(code, options, new LangInterpreter());

    public static VirtualMachine CreateVm(string code, string fileName = "migrated.old8") =>
        new(CompileBytecode(code, fileName));

    public static BytecodeFile ExecuteVmAndGetBytecode(string code, string fileName = "migrated.old8")
    {
        var bytecode = CompileBytecode(code, fileName);
        new VirtualMachine(bytecode).Execute();
        return bytecode;
    }

    public static VirtualMachine CreateVmRoundTrip(string code, string fileName = "migrated.old8")
    {
        var bytecode = CompileBytecode(code, fileName);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            bytecode.WriteTo(writer);
        }

        stream.Position = 0;
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
        return new VirtualMachine(BytecodeFile.ReadFrom(reader));
    }

    public static (Action Execute, Func<int> Result) BuildPerformanceProbe(bool vm, string code)
    {
        if (vm)
        {
            var engine = CreateVm(code, "round2_smoke.old8");
            return (() => engine.Execute(), () => Convert.ToInt32(engine.GetGlobalVariable("result")));
        }

        var interpreter = new LangInterpreter();
        var execute = Old8Lang.Compiler.Compiler.Compile(
            interpreter.Build(code, "round2_smoke.old8"), "round2_smoke.old8", interpreter);
        return (execute, () => Assert.IsType<IntLangValue>(
            interpreter.Manager.GetValue(new LangId("result"))).Value);
    }

    public static string DisassembleIl(MethodInfo method) => IlDisassembler.Disassemble(method);

    public static (string Status, int ByteLength, int InstructionCount) DisassembleIlDebugEntry(IlDebugMap debugMap)
    {
        Assert.NotNull(debugMap.Method);
        var disassembly = IlDisassembler.DisassembleStructured(debugMap.Method!, debugMap, isEntryMethod: true);
        return (disassembly.IlReadStatus, disassembly.IlByteLength, disassembly.Instructions.Count());
    }

    public static IReadOnlyList<(string Name, string Status)> DisassembleIlDebugMethods(IlDebugMap debugMap) =>
        [.. debugMap.CompiledMethods.Select(method =>
        {
            var disassembly = IlDisassembler.DisassembleStructured(method, debugMap);
            return (disassembly.Name, disassembly.IlReadStatus);
        })];

    public static (int AfterCompile, int AfterExecute) RunDslIlProbe(string source, EchoDslPluginFactory factory)
    {
        var host = CreateDslHost(factory);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(source, "dsl_il.old8");
        var compiled = Old8Lang.Compiler.Compiler.Compile(ast, "dsl_il.old8", interpreter);
        var afterCompile = factory.ExecutionCount;
        compiled();
        return (afterCompile, factory.ExecutionCount);
    }

    public static (int AfterCompile, int AfterExecute) RunDslVmRoundTripProbe(
        string source, EchoDslPluginFactory factory)
    {
        var host = CreateDslHost(factory);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(source, "dsl_vm.old8");
        var compiler = host.CreateBytecodeCompiler();
        compiler.SourceFilePath = "dsl_vm.old8";
        compiler.Interpreter = interpreter;
        var bytecode = compiler.Compile(ast);
        var afterCompile = factory.ExecutionCount;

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
        return (afterCompile, factory.ExecutionCount);
    }

    public static (int AfterCompile, int AfterExecute) RunDslVmLoopProbe(
        string source, EchoDslPluginFactory factory)
    {
        var host = CreateDslHost(factory);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(source, "dsl_vm_loop.old8");
        var compiler = host.CreateBytecodeCompiler();
        compiler.SourceFilePath = "dsl_vm_loop.old8";
        compiler.Interpreter = interpreter;
        var bytecode = compiler.Compile(ast);
        var afterCompile = factory.ExecutionCount;
        var vm = host.CreateVirtualMachine(bytecode);
        vm.Execute();
        return (afterCompile, factory.ExecutionCount);
    }

    private static Old8Host CreateDslHost(EchoDslPluginFactory factory)
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        builder.RegisterDsl(factory);
        return builder.Build();
    }
}
