using Old8Lang.Runtime;

namespace Old8Lang.Tests.Shared.IO;

/// <summary>
/// 测试用异步上下文输出替换：替代进程级 TestOutput.SetOut/SetError，支持并行测试隔离。
/// </summary>
public static class TestOutput
{
    public static TextWriter Out => ExecutionOutput.Out;
    public static TextWriter Error => ExecutionOutput.Error;

    public static void SetOut(TextWriter writer) => ExecutionOutput.SetOut(writer == TestOutput.Out ? null : writer);
    public static void SetError(TextWriter writer) => ExecutionOutput.SetError(writer == TestOutput.Error ? null : writer);
}
