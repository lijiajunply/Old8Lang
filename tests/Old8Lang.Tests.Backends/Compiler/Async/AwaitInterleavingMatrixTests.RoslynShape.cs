using System.Reflection;

namespace Old8Lang.Tests.Backends.Compiler.Async;

public sealed partial class AwaitInterleavingMatrixTests
{
    private void AssertRoslynStateMachineShape(Type type)
    {
        Assert.NotNull(type.GetField("<>1__state"));
        Assert.NotNull(type.GetField("<>t__builder"));
        var awaiterFields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(f => f.Name.StartsWith("<>u__", StringComparison.Ordinal))
            .Select(f => f.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Contains("<>u__1", awaiterFields);
        Assert.Contains("<>u__2", awaiterFields);
        Assert.Contains("<>u__1", _moveNextIl, StringComparison.Ordinal);
        Assert.Contains("<>u__2", _moveNextIl, StringComparison.Ordinal);
        Assert.Contains("<>1__state", _moveNextIl, StringComparison.Ordinal);
        Assert.Contains(".SetResult", _moveNextIl, StringComparison.Ordinal);
        Assert.Contains(".SetException", _moveNextIl, StringComparison.Ordinal);
        Assert.True(_moveNextIl.Length > 0);
    }

    private void WriteMoveNextIl()
    {
        _output.WriteLine(_moveNextIl);
        var ilOut = Environment.GetEnvironmentVariable("O8_AWAIT_IL_OUT");
        if (string.IsNullOrWhiteSpace(ilOut)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(ilOut)!);
        File.WriteAllText(ilOut, _moveNextIl);
    }
}
