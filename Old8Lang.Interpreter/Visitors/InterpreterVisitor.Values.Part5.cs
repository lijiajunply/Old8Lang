using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.AsyncGeneration;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from InterpreterVisitor.Values.</summary>
public partial class InterpreterVisitor
{

    /// <summary>
    /// 访问 TestRunnerStaticMethodWrapper 节点
    /// </summary>
    public LangValueType VisitTestRunnerStaticMethodWrapper(TestRunnerStaticMethodWrapper node)
    {
        return node;
    }

    public LangValueType VisitAsyncFuncLangValue(AsyncFuncLangValue node)
    {
        // 迁移自 AsyncFuncLangValue.Run()
        if (node.IsAsyncGenerator)
        {
            var generatorClosure = new AsyncFuncLangValue(node.Id, node.Ids, node.BlockStatement, node.Position)
            {
                CapturedScope = manager.Clone()
            };

            return new AsyncGeneratorLangValue(generatorClosure, node.Position);
        }

        var closureFunc = new AsyncFuncLangValue(node.Id, node.Ids, node.BlockStatement, node.Position)
        {
            CapturedScope = manager.Clone()
        };
        return closureFunc;
    }

    /// <summary>
    /// 访问 NativeAnyLangValue 节点（无需 DLL 时返回自身，否则加载类型信息）
    /// </summary>
    public LangValueType VisitNativeAnyLangValue(NativeAnyLangValue node)
    {
        if (node.InstanceObj is not null && node.ClassType is not null)
        {
            manager.Clone();
            return node;
        }

        if (node._path is null || node._dllName is null)
        {
            throw new InvalidOperationError(node, "无法加载类型：缺少 DLL 路径或名称");
        }

        var assembly = Old8Lang.Execution.NativeAssemblyLoader.Load(node._path);
        node.ClassType = assembly.GetType(node.ClassName);
        if (node.ClassType is null && node._dllName is not null)
        {
            node.ClassType = assembly.GetType($"{node._dllName}.{node.ClassName}");
        }

        if (node.ClassType is null)
        {
            throw new InvalidOperationError(node, $"无法加载类型：在程序集中找不到类型 '{node.ClassName}' 或 '{node._dllName}.{node.ClassName}'");
        }

        var constructors = node.ClassType.GetConstructors();
        if (constructors is { Length: > 0 })
            node.Constructor = constructors[0];
        manager.Clone();
        return node;
    }

    public LangValueType VisitVMThreadLangValue(VMThreadLangValue node)
    {
        // VMThreadLangValue 是 VM 线程句柄，解释模式下按值返回自身
        return node;
    }
}
