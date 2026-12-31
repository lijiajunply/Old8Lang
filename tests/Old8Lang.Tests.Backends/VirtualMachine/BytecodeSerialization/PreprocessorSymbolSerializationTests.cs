using Old8Lang.Bytecode;
using Old8Lang.Hosting;
using Old8Lang.LangParser;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Backends.VirtualMachine.BytecodeSerialization;

public class PreprocessorSymbolSerializationTests
{
    [Fact]
    public void PredefinedSymbols_SurviveBytecodeRoundTrip()
    {
        var original = new BytecodeFile { PreprocessorSymbols = ["FEATURE_A", "FEATURE_B"] };
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            original.WriteTo(writer);

        var bytes = stream.ToArray();
        Assert.Equal(7, bytes[6]);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var loaded = BytecodeFile.ReadFrom(reader);

        Assert.Equal(original.PreprocessorSymbols, loaded.PreprocessorSymbols);
    }

    [Fact]
    public void RoundTrippedProgram_PassesSymbolsToRuntimeModuleLoader()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"old8-preprocessor-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "flags.old8"), """
                #if FEATURE_A
                value <- 42
                #else
                value <- 7
                #endif
                """);
            var builder = new Old8HostBuilder();
            OfficialModules.RegisterAll(builder);
            var host = builder.Build();
            var interpreter = host.CreateInterpreter();
            var ast = interpreter.Build("import { value } from \"./flags.old8\"\nresult <- value",
                Path.Combine(directory, "main.old8"), new PreprocessorSymbols(["FEATURE_A"]));
            var compiler = host.CreateBytecodeCompiler();
            compiler.Interpreter = interpreter;
            var bytecode = compiler.Compile(ast);
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
                bytecode.WriteTo(writer);
            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            var vm = host.CreateVirtualMachine(BytecodeFile.ReadFrom(reader), directory);

            vm.Execute();

            Assert.Equal(42, vm.GetGlobalVariable("result"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
