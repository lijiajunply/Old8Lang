using Old8Lang.Bytecode;

namespace Old8Lang.Playground.Core;

/// <summary>
/// 校验 .o8c 记录的模块依赖必须在 Playground 开放模块白名单内。
/// </summary>
internal static class BytecodeDependencyPreflight
{
    public static IReadOnlyList<PlaygroundDiagnostic> Scan(BytecodeFile bytecode)
    {
        List<PlaygroundDiagnostic> diagnostics = [];
        foreach (var dependency in bytecode.Dependencies)
        {
            if (dependency.ImportedSymbols is { } imported)
            {
                foreach (var symbol in imported)
                {
                    if (string.IsNullOrWhiteSpace(symbol.OriginalName))
                    {
                        diagnostics.Add(new PlaygroundDiagnostic(PlaygroundSeverity.Error,
                            PlaygroundErrorCodes.InvalidBytecode, "字节码含无效的导入符号", 0, 0));
                    }
                }
            }

            if (ImportPreflight.Explain(dependency.ModuleName) is { } message)
            {
                diagnostics.Add(new PlaygroundDiagnostic(PlaygroundSeverity.Error,
                    PlaygroundErrorCodes.Unsupported, message, 0, 0));
            }
        }

        return diagnostics;
    }
}
