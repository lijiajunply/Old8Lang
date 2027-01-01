using Old8Lang.Bytecode.VM.Diagnostics;
using Old8Lang.Compiler.Diagnostics;
using Old8Lang.Semantic;

namespace Old8Lang.Hosting;

/// <summary>
/// 性能提示规则的组合根：按显式目标选择后端纯规则，宿主与 CLI 只依赖这里，不直接引用后端规则类型。
/// 规则只读取静态结果，不执行脚本、不加载插件、不写缓存。
/// </summary>
public static class PerformanceDiagnosticsComposition
{
    public static IReadOnlyList<IPerformanceHintRule> CreateRules(PerformanceDiagnosticTarget target) => target switch
    {
        PerformanceDiagnosticTarget.Il => [new IlPerformanceHintRule()],
        PerformanceDiagnosticTarget.Vm => [new VmPerformanceHintRule()],
        _ => []
    };

    public static PerformanceDiagnosticReport Collect(
        PerformanceDiagnosticTarget target,
        IReadOnlyList<StaticSemanticResult> files,
        bool enabled = true) =>
        PerformanceDiagnosticsCollector.Collect(new PerformanceDiagnosticRequest(
            target,
            files,
            Enabled: enabled,
            Rules: enabled ? CreateRules(target) : null));
}
