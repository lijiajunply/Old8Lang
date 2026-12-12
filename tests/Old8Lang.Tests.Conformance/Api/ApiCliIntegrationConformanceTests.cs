using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// CLI 集成入口（API-CLI-001..004）按既定分层单列为专项集成契约：
/// 命令行参数、字节码构建、调试/性能工具与项目包管理不属于三模式语言调用，
/// 由 Docs/CLI_GUIDE.md 与现有 CLI 集成测试负责，纳入清单但不要求三模式执行。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiCliIntegrationConformanceTests
{
    private static readonly Dictionary<string, string> SpecializedEntries = new()
    {
        ["API-CLI-001"] = "执行模式参数（-f / -il / -c / -vm / -s / -D / -d / --log-level）：进程级 CLI 行为，见 Docs/CLI_GUIDE.md。",
        ["API-CLI-002"] = "字节码与持久化构建（-compile / -execute / build-dll）：进程级 CLI 行为，见 Docs/CLI_GUIDE.md。",
        ["API-CLI-003"] = "调试/性能/反汇编（--dap / --perf / --profile / --disasm）：进程级 CLI 行为，见 Docs/DEVELOPER_TOOLS.md。",
        ["API-CLI-004"] = "项目与包管理（init / run / install / pack / publish / sign / cert / env）：进程级 CLI 行为，见 Docs/CLI_GUIDE.md。"
    };

    [Fact]
    public void CliEntries_AreDeclaredSpecializedIntegration()
    {
        Assert.Equal(4, SpecializedEntries.Count);
        Assert.All(SpecializedEntries.Keys, id => Assert.True(CatalogRegistry.Default.HasApi(id), $"清单缺少 {id}"));
    }
}
