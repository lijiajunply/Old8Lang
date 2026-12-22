
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 同步生成器管线 filter 的跨模式回归：filter 与 transform 必须逐级组合，
/// 不能退化成只枚举 source 或丢掉任一阶段的过滤/投影。
/// </summary>
public class GeneratorPipelineFilterCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        MigratedConformanceBridge.VerifyAllModes(code);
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
