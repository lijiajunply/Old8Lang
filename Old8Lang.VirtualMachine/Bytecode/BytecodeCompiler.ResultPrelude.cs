using Old8Lang.Execution;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    /// <summary>当前编译单元的 Result 类声明是否为内建 ResultPrelude。</summary>
    public bool IsBuiltinResultDeclaration()
    {
        var metadata = GetClassMetadata("Result");
        if (metadata is not null)
        {
            return string.Equals(metadata.DeclarationPosition.FileName,
                Old8Lang.Execution.ResultPrelude.FileName, StringComparison.Ordinal);
        }

        if (GenericClasses.TryGetValue("Result", out var template))
        {
            return string.Equals(template.Position.FileName,
                Old8Lang.Execution.ResultPrelude.FileName, StringComparison.Ordinal);
        }

        if (_pendingClassSyntaxes.TryGetValue("Result", out var syntax))
        {
            return string.Equals(syntax.Position.FileName,
                Old8Lang.Execution.ResultPrelude.FileName, StringComparison.Ordinal);
        }

        return false;
    }
}
