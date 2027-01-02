using Old8Lang.AST.Statement;

namespace Old8Lang.ExternProviders;

/// <summary>
/// Extern 提供者工厂兼容入口：委托给进程默认的 <see cref="ExternProviderRegistry"/>。
/// </summary>
public static class ExternProviderFactory
{
    /// <summary>
    /// 创建对应的 Extern 提供者
    /// </summary>
    /// <param name="externType">Extern 类型</param>
    /// <returns>对应的语言提供者实例</returns>
    /// <exception cref="NotSupportedException">不支持的 Extern 类型</exception>
    public static IExternProvider CreateProvider(ExternType externType)
    {
        if (ExternProviderRegistry.Default.TryCreateProvider(externType, out var provider) && provider is not null)
        {
            return provider;
        }

        throw new NotSupportedException($"不支持的 Extern 类型: {externType}");
    }

    /// <summary>
    /// 注册新的 Extern 提供者
    /// </summary>
    /// <param name="externType">Extern 类型</param>
    /// <param name="factory">提供者工厂函数</param>
    public static void RegisterProvider(ExternType externType, Func<IExternProvider> factory)
    {
        ExternProviderRegistry.Default.RegisterProvider(externType, factory);
    }

    /// <summary>
    /// 检查是否支持指定的 Extern 类型
    /// </summary>
    /// <param name="externType">Extern 类型</param>
    /// <returns>是否支持</returns>
    public static bool IsSupported(ExternType externType)
    {
        return ExternProviderRegistry.Default.SupportedProviderTypes.Contains(externType);
    }

    /// <summary>
    /// 获取所有已注册的 Extern 类型
    /// </summary>
    /// <returns>已注册的类型列表</returns>
    public static IEnumerable<ExternType> GetSupportedTypes()
    {
        return ExternProviderRegistry.Default.SupportedProviderTypes;
    }
}
