using System.Collections;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;

// ReSharper disable once CheckNamespace

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 函数调用
/// </summary>
public partial class VirtualMachine
{
    /// <summary>
    /// 把结构模式中的 union 类型名解析到当前 VM 可见的声明身份。
    /// 支持选择性导入别名、模块别名限定路径和泛型声明外壳/特化。
    /// </summary>
    private UnionPatternResolution? ResolveVmUnionPatternType(string typeName)
    {
        var segments = typeName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return null;

        // 未限定的模式名优先在正在执行的函数所属字节码文件里解析：
        // 不同模块可以声明同名 union，函数体里的 `Box` 必须绑定到本模块的声明。
        if (segments.Length == 1 &&
            CallStack.TryPeek(out var currentFrame) &&
            currentFrame.DefiningFile is { } definingFile &&
            TryFindUnionClassInFile(definingFile, segments[0], out var localUnion))
        {
            return ToUnionPatternResolution(localUnion);
        }

        object? current = null;
        var found = TryGetGlobalValue(segments[0], out current);
        if (segments.Length > 1)
        {
            if (!found)
                return null;
            for (var i = 1; i < segments.Length && current is not null; i++)
            {
                current = current is VmModuleValue moduleValue &&
                          moduleValue.TryGetSymbol(segments[i], out var symbol)
                    ? symbol
                    : null;
            }
        }
        else if (!found && _classByName.TryGetValue(segments[0], out var classMetadata))
        {
            current = classMetadata;
        }

        if (current is ClassMetadata metadata)
            return ToUnionPatternResolution(metadata);

        // 泛型 union 可能只生成了特化类元数据（无静态外壳），按稳定声明名回查。
        var name = segments[^1];
        if (_classByName.TryGetValue(name, out var direct) && direct.IsUnion)
            return ToUnionPatternResolution(direct);
        foreach (var candidate in _classByName.Values)
        {
            if (candidate.IsUnion && string.Equals(candidate.UnionDeclarationName ?? candidate.Name,
                    name, StringComparison.Ordinal))
                return ToUnionPatternResolution(candidate);
        }
        foreach (var candidate in _bytecodeFile.Classes)
        {
            if (candidate.IsUnion && string.Equals(candidate.UnionDeclarationName ?? candidate.Name,
                    name, StringComparison.Ordinal))
                return ToUnionPatternResolution(candidate);
        }
        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module is null)
                continue;
            foreach (var candidate in module.BytecodeFile.Classes)
            {
                if (candidate.IsUnion && string.Equals(candidate.UnionDeclarationName ?? candidate.Name,
                        name, StringComparison.Ordinal))
                    return ToUnionPatternResolution(candidate);
            }
        }

        return null;
    }

    private static bool TryFindUnionClassInFile(BytecodeFile file, string typeName,
        out ClassMetadata metadata)
    {
        ClassMetadata? byDeclaration = null;
        foreach (var candidate in file.Classes)
        {
            if (!candidate.IsUnion)
                continue;
            if (string.Equals(candidate.Name, typeName, StringComparison.Ordinal))
            {
                metadata = candidate;
                return true;
            }
            if (byDeclaration is null &&
                string.Equals(candidate.UnionDeclarationName ?? candidate.Name, typeName,
                    StringComparison.Ordinal))
            {
                byDeclaration = candidate;
            }
        }

        if (byDeclaration is not null)
        {
            metadata = byDeclaration;
            return true;
        }

        metadata = null!;
        return false;
    }

    private static UnionPatternResolution ToUnionPatternResolution(ClassMetadata metadata) =>
        new(metadata.UnionIdentity, metadata.UnionDeclarationName ?? metadata.Name,
            metadata.UnionTypeArguments);
}

