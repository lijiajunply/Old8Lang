using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;

namespace Old8Lang.AST.Statement;

/// <summary>
/// ForStatement 的编译期辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class ForStatementRuntimeExtensions
{

    internal static void EndLoopVariableShadow(
        LocalManager local,
        ILGenerator ilGenerator,
        (string Name, LocalBuilder? PreviousLocal, bool HadPreviousLocal, Type? PreviousType, bool HadPreviousType, LocalBuilder? SavedFlag)? shadow)
    {
        if (shadow is not { } info)
        {
            return;
        }

        if (info.HadPreviousLocal && info.PreviousLocal is not null)
        {
            local.LocalVar[info.Name] = info.PreviousLocal;
        }
        else
        {
            local.LocalVar.Remove(info.Name);
        }

        if (info.HadPreviousType && info.PreviousType is not null)
        {
            local.LocalVarTypes[info.Name] = info.PreviousType;
        }
        else
        {
            local.LocalVarTypes.Remove(info.Name);
        }

        // 恢复外层绑定的删除有效性：循环变量的绑定状态不能泄漏到循环外。
        if (info.SavedFlag is not null)
        {
            var flag = local.GetOrCreateDeletionValidityFlag(ilGenerator, info.Name);
            ilGenerator.Emit(OpCodes.Ldloc, info.SavedFlag);
            ilGenerator.Emit(OpCodes.Stloc, flag);
        }
    }

    /// <summary>
    /// 为 C 风格循环变量建立独立局部作用域。
    /// </summary>
    /// <remarks>
    /// 初始化表达式在创建循环变量之前求值（解释器语义），因此读取同名外层局部或全局变量时应当看到
    /// 外层值，而不是尚未初始化的循环变量。完成后由 <see cref="EndLoopVariableShadow"/> 恢复外层绑定。
    /// </remarks>
    internal static (string Name, LocalBuilder? PreviousLocal, bool HadPreviousLocal, Type? PreviousType, bool HadPreviousType, LocalBuilder? SavedFlag)? BeginLoopVariableShadow(
        this ForStatement node,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        var name = node.Init.Id?.IdName;
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        // `_` 循环变量是弃元：只求值初始化表达式，不建立或遮蔽任何绑定。
        if (name == "_")
        {
            node.Init.Value.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var discardType = node.Init.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(void);
            if (discardType != typeof(void))
            {
                ilGenerator.Emit(OpCodes.Pop);
            }

            return null;
        }

        Type? type = null;
        if (!string.IsNullOrEmpty(node.Init.Id!.AssumptionType))
        {
            type = node.Init.Id.Accept(new TypeInferenceVisitor(local));
        }

        if (type is null || type == typeof(void))
        {
            type = node.Init.Value.Accept(new TypeInferenceVisitor(local));
        }

        if (type is null || type == typeof(void))
        {
            type = typeof(object);
        }

        // 先按未遮蔽的状态求值 `for i <- ...` 的右侧。
        node.Init.Value.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 异步状态机里普通 IL 局部变量不会跨 await 保留：循环变量必须提升为字段，
        // 否则挂起恢复后 MoveNext 会读到未初始化/上一轮的槽位。
        if (local.AsyncStateMachineGenerator is not null)
        {
            local.DefineVariable(ilGenerator, name, type);
            local.StoreVariable(ilGenerator, name, node.Position);
            return null;
        }

        var loopLocal = ilGenerator.DeclareLocal(type);
        ilGenerator.Emit(OpCodes.Stloc, loopLocal);

        // 遮蔽同名可删除绑定时保存外层有效性标志，循环结束后由 EndLoopVariableShadow 恢复。
        LocalBuilder? savedFlag = null;
        if (local.MayBeDeleted(name))
        {
            var flag = local.GetOrCreateDeletionValidityFlag(ilGenerator, name);
            savedFlag = ilGenerator.DeclareLocal(typeof(bool));
            ilGenerator.Emit(OpCodes.Ldloc, flag);
            ilGenerator.Emit(OpCodes.Stloc, savedFlag);
        }

        local.EmitMarkDeletionFlagValid(ilGenerator, name);

        var hadPreviousLocal = local.LocalVar.TryGetValue(name, out var previousLocal);
        var hadPreviousType = local.LocalVarTypes.TryGetValue(name, out var previousType);
        local.LocalVar[name] = loopLocal;
        local.LocalVarTypes[name] = type;
        return (name, previousLocal, hadPreviousLocal, previousType, hadPreviousType, savedFlag);
    }
    extension(ForStatement node)
    {
        /// <summary>
        /// 检测是否为简单的计数循环（可以优化）
        /// </summary>
        internal bool IsSimpleCountingLoop()
        {
            // 简单启发式：检查是否是二元比较表达式
            return node.Condition is Operation;
        }
    }
}
