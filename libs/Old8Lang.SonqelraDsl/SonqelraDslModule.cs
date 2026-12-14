using Old8Lang.Runtime.Dsl;

namespace Old8Lang.SonqelraDsl;

/// <summary>
/// 随 Sonqelra 插件装配的 Old8Lang 模块：查询摘要与显式执行导出计划。
/// </summary>
/// <remarks>
/// 方法只接受本插件产生的 <see cref="DslValue"/>；其他插件或宿主的结果按身份校验拒绝。
/// 生成乐谱不写文件，只有 <see cref="Export"/> 或 <see cref="ExportTo"/> 才执行导出。
/// </remarks>
public static class SonqelraDslModule
{
    /// <summary>
    /// 返回编译结果摘要：每个乐谱一行标题与轨道数，接着每个导出计划一行。
    /// </summary>
    /// <param name="value">Sonqelra 插件返回的结果。</param>
    public static string Summary(DslValue value) =>
        SonqelraBridge.Instance.Describe(Unwrap(value));

    /// <summary>
    /// 以包含原文块的源文件目录为基准执行导出计划，返回计划条数。
    /// </summary>
    /// <param name="value">Sonqelra 插件返回的结果。</param>
    public static int Export(DslValue value)
    {
        var compilation = Unwrap(value);
        return SonqelraBridge.Instance.ExecuteExports(compilation, compilation.SourceDirectory);
    }

    /// <summary>
    /// 以显式目录为基准执行导出计划，返回计划条数。
    /// </summary>
    /// <param name="value">Sonqelra 插件返回的结果。</param>
    /// <param name="baseDirectory">导出路径的基准目录。</param>
    public static int ExportTo(DslValue value, string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        return SonqelraBridge.Instance.ExecuteExports(Unwrap(value), Path.GetFullPath(baseDirectory));
    }

    /// <summary>
    /// 返回导出计划条数，不写文件。
    /// </summary>
    /// <param name="value">Sonqelra 插件返回的结果。</param>
    public static int ExportCount(DslValue value) =>
        SonqelraBridge.Instance.CountExports(Unwrap(value));

    private static SonqelraCompilation Unwrap(DslValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Unwrap(SonqelraDslPlugin.PluginId, value.OwnerKey) as SonqelraCompilation
               ?? throw new InvalidOperationException(
                   $"Sonqelra 模块收到的负载不是 Sonqelra 编译结果（插件 '{value.PluginId}'）。");
    }
}
