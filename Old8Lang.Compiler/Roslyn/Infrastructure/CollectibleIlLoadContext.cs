using System.Reflection;
using System.Runtime.Loader;

namespace Old8Lang.Compiler.Roslyn.Infrastructure;

/// <summary>
/// 可回收的 Roslyn 内存程序集加载上下文。
/// </summary>
public sealed class CollectibleIlLoadContext : AssemblyLoadContext
{
    public CollectibleIlLoadContext(string name) : base(name, isCollectible: true)
    {
    }

    public Assembly LoadAssembly(byte[] peBytes, byte[]? pdbBytes = null)
    {
        using var peStream = new MemoryStream(peBytes, writable: false);
        if (pdbBytes is { Length: > 0 })
        {
            using var pdbStream = new MemoryStream(pdbBytes, writable: false);
            return LoadFromStream(peStream, pdbStream);
        }

        return LoadFromStream(peStream);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // 运行时与 BCL 交给默认上下文解析，保证类型身份一致。
        return null;
    }
}
