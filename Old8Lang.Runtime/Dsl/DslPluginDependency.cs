namespace Old8Lang.Runtime.Dsl;

/// <summary>
/// 持久化产物（IL DLL / VM 字节码）记录的 DSL 插件包依赖。
/// </summary>
/// <param name="PackageId">包标识。</param>
/// <param name="Version">项目 References 中的版本或版本范围。</param>
/// <param name="EntryAssembly">入口程序集文件名。</param>
/// <param name="EntryType">实现 <see cref="IDslPluginFactory"/> 的完整类型名。</param>
public sealed record DslPluginDependency(
    string PackageId,
    string Version,
    string EntryAssembly,
    string EntryType);
