namespace Old8Lang.TypeSystem;

/// <summary>
/// 「无正常出口」类型标记：表达式在每条可达路径上都会抛出（如三分支全为 throw 的 match）。
/// </summary>
/// <remarks>
/// 与 <c>void</c>、<c>null</c>、<c>object</c> 都不同：标记只参与类型合并的存在性判断，
/// 不代表任何可存储的值；IL/VM 的合并点不会为该路径准备占位值。
/// 语言层不可见：注解、typeof、成员访问都不会遇到这个类型。
/// </remarks>
public static class NoNormalExitType
{
    private sealed class Marker
    {
        private Marker()
        {
        }

        public static readonly Marker Instance = new();
    }

    /// <summary>标记类型：仅用于类型合并与返回路径判断，永远不产生实例。</summary>
    public static Type Value => typeof(Marker);

    /// <summary>判断某个类型是否为「无正常出口」标记。</summary>
    public static bool Is(Type? type) => type == typeof(Marker);
}