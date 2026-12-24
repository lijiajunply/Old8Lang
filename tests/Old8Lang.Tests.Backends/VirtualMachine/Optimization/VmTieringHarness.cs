using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.VM;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>一次执行的可观察结果，用于跨策略比较。</summary>
internal sealed record VmOutcome(string Output, string Result, string Error);

/// <summary>编译策略测试共用的编译、执行与观察入口。</summary>
internal static class VmTieringHarness
{
    public static VmJitPolicy Adaptive(int entries, int backEdges = 0) =>
        VmJitPolicy.Adaptive with { EntryThreshold = entries, BackEdgeThreshold = backEdges };

    public static BytecodeFile Compile(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        return new BytecodeCompiler(interpreter.Manager.StandardLibraries)
        {
            Interpreter = interpreter,
            EnableOptimization = true
        }.Compile(ast);
    }

    public static BytecodeFile RoundTrip(BytecodeFile file)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            file.WriteTo(writer);
        }

        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        return BytecodeFile.ReadFrom(reader);
    }

    public static FunctionMetadata Function(this BytecodeFile file, string name) =>
        file.Functions.Single(function => function.Name == name);

    /// <summary>创建虚拟机并执行顶层代码。</summary>
    public static VM Start(BytecodeFile file, VmJitPolicy policy)
    {
        var vm = VM.Create(file, policy);
        vm.Output = TextWriter.Null;
        vm.Execute();
        return vm;
    }

    public static object? Call(this VM vm, BytecodeFile file, string name, params object?[] arguments) =>
        vm.CallFunctionObject(file.Function(name), arguments);

    public static VmOutcome Observe(BytecodeFile file, VmJitPolicy policy)
    {
        var output = new StringWriter();
        var vm = VM.Create(file, policy);
        vm.Output = output;
        var error = "";
        try
        {
            vm.Execute();
        }
        catch (Old8Exception failure)
        {
            error = $"{failure.GetType().Name}|{failure.ErrorCode}|{failure.Position}|{failure.OriginalMessage}";
        }

        return new VmOutcome(output.ToString(), $"{vm.GetGlobalVariable("result")}", error);
    }
}
