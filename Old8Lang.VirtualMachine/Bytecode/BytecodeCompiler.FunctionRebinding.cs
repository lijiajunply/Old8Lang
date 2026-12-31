using Old8Lang.Bytecode.Core;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    /// <summary>函数声明自身发出的 StoreGlobal 指令（引用相等），不计入重绑定写入。</summary>
    private readonly HashSet<Instruction> _functionDeclarationStores =
        new(ReferenceEqualityComparer.Instance);

    internal void RegisterFunctionDeclarationStore(Instruction instruction) =>
        _functionDeclarationStores.Add(instruction);

    /// <summary>
    /// 标记在声明后被重新赋值的具名函数：运行期绑定可能指向其他函数/闭包/不可调用值，
    /// JIT 直调与静态索引缓存必须改走动态全局绑定。
    /// 只扫描实际编译出的 StoreGlobal 指令（跳过声明自身的 StoreGlobal），
    /// 形参、局部变量与类字段赋值编译为 StoreLocal/SetField，不会误标。
    /// </summary>
    private void MarkReboundFunctions()
    {
        var declaredNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var function in _bytecodeFile.Functions)
        {
            if (function.Name != "<main>") declaredNames.Add(function.Name);
        }

        if (declaredNames.Count == 0) return;

        var stores = new Dictionary<string, List<(Instruction Instruction, bool Nested)>>(StringComparer.Ordinal);
        foreach (var function in _bytecodeFile.Functions)
        {
            var nested = !string.IsNullOrEmpty(function.Name) &&
                         !string.Equals(function.Name, "<main>", StringComparison.Ordinal);
            foreach (var instruction in function.Instructions)
            {
                if (instruction.OpCode != OpCode.StoreGlobal ||
                    instruction.Operand is not string name ||
                    !declaredNames.Contains(name) ||
                    _functionDeclarationStores.Contains(instruction))
                {
                    continue;
                }

                if (!stores.TryGetValue(name, out var writes))
                {
                    writes = [];
                    stores[name] = writes;
                }

                writes.Add((instruction, nested));
            }
        }

        if (stores.Count == 0) return;
        foreach (var function in _bytecodeFile.Functions)
        {
            if (!stores.TryGetValue(function.Name, out var writes)) continue;
            var declaration = function.DeclarationPosition;
            var nestedRebound = writes.Any(static item => item.Nested);
            var topLevelAfterDeclaration = writes.Any(item =>
                !item.Nested &&
                IsStoreAfterDeclaration(item.Instruction, declaration.Line, declaration.Column));
            if (!nestedRebound && !topLevelAfterDeclaration) continue;
            function.IsNameRebound = true;
            if (nestedRebound) function.IsNestedRebound = true;
        }
    }

    private static bool IsStoreAfterDeclaration(Instruction instruction, int declarationLine, int declarationColumn)
    {
        var line = instruction.LineNumber ?? 0;
        if (declarationLine <= 0 || line <= 0) return false;
        if (line != declarationLine) return line > declarationLine;
        return (instruction.ColumnNumber ?? 0) > declarationColumn;
    }
}
