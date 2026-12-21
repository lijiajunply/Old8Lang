using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 同步生成器管线 filter 的跨模式回归：filter 与 transform 必须逐级组合，
/// 不能退化成只枚举 source 或丢掉任一阶段的过滤/投影。
/// </summary>
public class GeneratorPipelineFilterCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            bytecode.WriteTo(writer);
        ms.Position = 0;
        using var reader = new BinaryReader(ms);
        var reloaded = BytecodeFile.ReadFrom(reader);
        new VM(reloaded).Execute();
    }

    [Fact]
    public void SyncGeneratorPipeline_FilterAndTransformComposeAcrossAllThreeModes()
    {
        const string code = """
            func sourceGenerator() {
                for i in [1~10] {
                    yield i
                }
            }

            func filterGenerator(source) {
                for value in source {
                    if value % 2 == 0 {
                        yield value
                    }
                }
            }

            func transformGenerator(source) {
                for value in source {
                    yield value * value
                }
            }

            filteredSum <- 0
            for value in filterGenerator(sourceGenerator()) {
                filteredSum <- filteredSum + value
            }
            Assert.Equal(30, filteredSum)

            transformedSum <- 0
            for value in transformGenerator(sourceGenerator()) {
                transformedSum <- transformedSum + value
            }
            Assert.Equal(385, transformedSum)

            pipelineSum <- 0
            for value in transformGenerator(filterGenerator(sourceGenerator())) {
                pipelineSum <- pipelineSum + value
            }
            Assert.Equal(220, pipelineSum)
            """;

        RunAllThreeModes(code);
    }
}
