using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 导入和原生绑定
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitImportStatement(ImportStatement node)
    {
        MarkPosition(node);
        // 导入语句 - 生成模块加载和符号导入指令

        // 1. 生成LoadModule指令加载模块
        string moduleName = node.GetImportString();
        if (compiler.StandardLibraries.GetLibraryInfo(moduleName)?.InterpreterOnly == true)
        {
            throw new ModeUnsupportedError(node, "VM", $"GUI 入口（模块 '{moduleName}'）");
        }

        Emit(OpCode.LoadModule, moduleName);

        if (compiler.StandardLibraries.IsStandardLibrary(moduleName) && !node.GetFromClause())
        {
            Emit(OpCode.GetModuleSymbol, new object[] { moduleName, ModuleRegistry.ModuleObjectSymbol });
            var standardAlias = node.GetModuleAlias() ?? moduleName;
            Emit(OpCode.StoreGlobal, standardAlias);
            _compiler.RegisterImportedName(standardAlias);
            return null;
        }

        var moduleBlock = TryLoadModuleForTypeAliases(moduleName);

        // 2. 根据导入类型生成相应的导入指令
        if (node.GetFromClause())
        {
            // import { item1, item2 } from "module"
            var importSpecifiers = node.GetImportSpecifiers();
            if (importSpecifiers is { Count: > 0 })
            {
                var importedAliasNames = new HashSet<string>(StringComparer.Ordinal);
                if (moduleBlock is not null)
                {
                    var aliasMap = importSpecifiers
                        .Where(item => item.Alias != item.Name)
                        .ToDictionary(item => item.Name, item => item.Alias);
                    importedAliasNames = TypeAliasRuntime.ImportModuleAliases(moduleBlock,
                        [.. importSpecifiers.Select(item => item.Name)], aliasMap);
                }

                foreach (var specifier in importSpecifiers)
                {
                    if (importedAliasNames.Contains(specifier.Name))
                        continue;

                    if (specifier.Alias != specifier.Name)
                    {
                        // import { item as alias } from "module"
                        Emit(OpCode.ImportSymbolAs, new object[] { moduleName, specifier.Name, specifier.Alias });
                    }
                    else
                    {
                        // import { item } from "module"
                        Emit(OpCode.ImportSymbol, new object[] { moduleName, specifier.Name });
                    }

                    _compiler.RegisterImportedName(specifier.Alias);
                }
            }
            else if (importSpecifiers is { Count: 0 })
            {
                if (moduleBlock is not null)
                    TypeAliasRuntime.ImportAllModuleAliases(moduleBlock, allowShadow: false);
                // import * from "module"（导入名已在预处理阶段登记）
                Emit(OpCode.ImportAll, moduleName);
            }
        }
        else
        {
            // import "module" 或 import "module" as alias
            if (node.GetModuleAlias() is null && moduleBlock is not null)
                TypeAliasRuntime.ImportAllModuleAliases(moduleBlock, allowShadow: false);
            if (node.GetModuleAlias() != null)
            {
                // 模块别名：把模块符号视图存到全局变量，成员访问/调用走导出符号解析。
                // 文件模块与标准库共用同一入口（注册表对缺失的模块对象给出符号视图）。
                Emit(OpCode.GetModuleSymbol, new object[] { moduleName, ModuleRegistry.ModuleObjectSymbol });
                Emit(OpCode.StoreGlobal, node.GetModuleAlias()!);
                _compiler.RegisterImportedName(node.GetModuleAlias()!);
            }
            else
            {
                // 简单导入：导入所有导出符号（导入名已在预处理阶段登记）
                Emit(OpCode.ImportAll, moduleName);
            }
        }

        return null;
    }


    private BlockStatement? TryLoadModuleForTypeAliases(string moduleName)
    {
        if (compiler.StandardLibraries.IsStandardLibrary(moduleName))
            return null;
        try
        {
            var resolver = new ModuleResolver(compiler.StandardLibraries);
            var result = resolver.ResolveModule(moduleName, compiler.ImportResolutionFileName);
            if (!result.IsSuccess || string.IsNullOrEmpty(result.ResolvedPath) ||
                !File.Exists(result.ResolvedPath))
                return null;
            var source = File.ReadAllText(result.ResolvedPath);
            var host = Old8Lang.AST.Visitor.RuntimeVisitors.CreateInterpreterHost(compiler.StandardLibraries);
            return host.BuildModule(source, result.ResolvedPath, compiler.CreateModulePreprocessorSymbols());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or Old8Lang.Error.Old8Exception)
        {
            return null;
        }
    }

    public Instruction? VisitNativeStatement(NativeStatement node)
    {
        MarkPosition(node);
        // ImportNative 指令：导入原生资源
        // 操作数格式: [dllNameIndex, classNameIndex, mode, p1, p2]
        // mode: 0=Single, 1=All, 2=Class

        int dllNameIndex = _compiler.ConstantPool.AddConstant(node.DllName);
        int classNameIndex = _compiler.ConstantPool.AddConstant(node.ClassName);

        if (node.ImportAll)
        {
            // Mode 1: All Methods
            Emit(OpCode.ImportNative, new[] { dllNameIndex, classNameIndex, 1, 0, 0 });
        }
        else if (node.MethodList is { Count: > 0 })
        {
            // Method List -> Multiple Single Method Imports
            foreach (var methodName in node.MethodList)
            {
                int methodNameIndex = _compiler.ConstantPool.AddConstant(methodName);
                int aliasIndex = _compiler.ConstantPool.AddConstant(""); // No alias for list import
                Emit(OpCode.ImportNative, new[] { dllNameIndex, classNameIndex, 0, methodNameIndex, aliasIndex });
                _compiler.RegisterImportedName(methodName);
            }
        }
        else if (!string.IsNullOrEmpty(node.MethodName))
        {
            // Mode 0: Single Method
            int methodNameIndex = _compiler.ConstantPool.AddConstant(node.MethodName);
            int aliasIndex = _compiler.ConstantPool.AddConstant(node.NativeName ?? "");
            Emit(OpCode.ImportNative, new[] { dllNameIndex, classNameIndex, 0, methodNameIndex, aliasIndex });
            _compiler.RegisterImportedName(
                string.IsNullOrEmpty(node.NativeName) ? node.MethodName : node.NativeName);
        }
        else
        {
            // Mode 2: Class Import
            string alias = node.Name ?? node.ClassAlias ?? "";
            int aliasIndex = _compiler.ConstantPool.AddConstant(alias);
            Emit(OpCode.ImportNative, new[] { dllNameIndex, classNameIndex, 2, aliasIndex, 0 });
            _compiler.RegisterImportedName(alias);
        }

        return null;
    }

}
