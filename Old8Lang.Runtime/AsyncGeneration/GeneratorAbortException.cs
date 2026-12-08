namespace Old8Lang.AsyncGeneration;

/// <summary>
/// 生成器被中止（Dispose）时用于展开 finally 的内部哨兵异常。
/// 它不是 Old8Exception，因此不会被用户代码的 catch 捕获。
/// </summary>
public sealed class GeneratorAbortException : Exception
{
}
