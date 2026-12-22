namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译代码的线程辅助（避免动态程序集直接引用 System.Threading.Thread 程序集）。</summary>
public static class IlThreadIntrinsics
{
    public static void Sleep(int millisecondsTimeout) => Thread.Sleep(millisecondsTimeout);
}
