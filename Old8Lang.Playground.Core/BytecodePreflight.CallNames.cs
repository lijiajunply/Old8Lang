using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Playground.Core;

internal sealed partial class BytecodePreflight
{
    private static string? GetCallNativeName(object? operand) => operand switch
    {
        object?[] { Length: 2 } operands when operands[1] is string name => name,
        object?[] { Length: 4 } operands when operands[2] is string name => name,
        _ => null,
    };

    private void CheckCall(Instruction instruction, FunctionMetadata function, int index)
    {
        var (name, targetIndex) = ParseCall(instruction.Operand);
        if (name is null) return;
        CheckDirectCallName(instruction, function, index, name, targetIndex is int target && IsBoundUserFunction(target, name));
    }

    // Call 操作数：[argCount, funcName] 或 [argCount, funcName, funcIndex]；
    // 有命名参数时：[positionalCount, namedCount, funcName, namedArgNames, funcIndex]。
    private static (string? Name, int? FunctionIndex) ParseCall(object? operand)
    {
        if (operand is not object?[] operands) return (null, null);
        var name = operands.Length switch
        {
            2 or 3 when operands[1] is string unboundName => unboundName,
            4 or 5 when operands[2] is string namedName => namedName,
            _ => null,
        };
        var targetIndex = operands.Length switch
        {
            3 when operands[2] is int index => index,
            5 when operands[4] is int index => index,
            _ => (int?)null,
        };
        return (name, targetIndex);
    }

    // 只有真实 VM 索引快路径会直接调用的普通用户函数才可豁免受限同名调用。
    // 装饰器函数与需要闭包环境的函数必须按名重新绑定，不能凭索引豁免。
    private bool IsBoundUserFunction(int index, string name) =>
        (uint)index < (uint)_bytecode.Functions.Count &&
        _bytecode.Functions[index] is { IsAsync: false, IsDecorated: false, IsNameRebound: false, NeedsClosureEnvironment: false } target &&
        string.Equals(target.Name, name, StringComparison.Ordinal);

    private static IEnumerable<string> Names(object? operand) => operand switch
    {
        string name => [name],
        object?[] operands => operands.OfType<string>(),
        _ => [],
    };


    private static bool IsThreadStaticName(string name) =>
        name.Equals("Thread", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Thread.", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(":Thread", StringComparison.OrdinalIgnoreCase) ||
        name.Contains(":Thread.", StringComparison.OrdinalIgnoreCase);

    private void Report(Instruction instruction, FunctionMetadata function, string message, FunctionMetadata? target = null)
    {
        var position = target is { DeclarationPosition.Line: > 0 } ? target.DeclarationPosition : function.DeclarationPosition;
        var hasOwnPosition = instruction.LineNumber is > 0;
        _diagnostics.Add(new PlaygroundDiagnostic(
            PlaygroundSeverity.Error,
            PlaygroundErrorCodes.Unsupported,
            message,
            hasOwnPosition ? instruction.LineNumber!.Value : position.Line,
            hasOwnPosition ? instruction.ColumnNumber ?? 0 : position.Column));
    }
}
