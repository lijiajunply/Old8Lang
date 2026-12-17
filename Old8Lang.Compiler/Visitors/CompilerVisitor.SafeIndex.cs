using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// 安全索引（?[）IL 代码生成：接收者只求值一次，null 时跳过索引并返回 null，
/// 非 null 时复用普通索引路径并保证值类型结果装箱为 object。
/// </summary>
public partial class CompilerVisitor
{
    private static int _safeIndexTempCounter;

    private void EmitSafeListItem(LangListItem node)
    {
        var declaredType = node.ListId.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (declaredType.IsValueType)
        {
            var valueResultType = EmitLangListItemCore(new LangListItem(node.ListId, node.Key, node.Position));
            if (valueResultType.IsValueType)
                ilGenerator.Emit(OpCodes.Box, valueResultType);
            return;
        }

        var tempName = $"__o8_safe_index_{Interlocked.Increment(ref _safeIndexTempCounter)}";
        var temp = local.GetOrCreateLocalVar(ilGenerator, tempName, declaredType);
        node.ListId.Accept(this);
        ilGenerator.Emit(OpCodes.Stloc, temp);

        var nullLabel = ilGenerator.DefineLabel();
        var endLabel = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, temp);
        ilGenerator.Emit(OpCodes.Brfalse, nullLabel);

        var receiverId = new LangId(tempName, position: node.ListId.Position);
        var bodyType = EmitLangListItemCore(new LangListItem(receiverId, node.Key, node.Position));
        if (bodyType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, bodyType);
        ilGenerator.Emit(OpCodes.Br, endLabel);

        ilGenerator.MarkLabel(nullLabel);
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.MarkLabel(endLabel);
        local.RemoveLocalVar(tempName);
    }

    private void EmitSafeNestedIndex(NestedIndexAccess node)
    {
        var declaredType = node.BaseExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (declaredType.IsValueType)
        {
            var valueResultType = EmitNestedIndexCore(new NestedIndexAccess(node.BaseExpression, node.NestedIndex, node.Position));
            if (valueResultType.IsValueType)
                ilGenerator.Emit(OpCodes.Box, valueResultType);
            return;
        }

        var tempName = $"__o8_safe_index_{Interlocked.Increment(ref _safeIndexTempCounter)}";
        var temp = local.GetOrCreateLocalVar(ilGenerator, tempName, declaredType);
        node.BaseExpression.Accept(this);
        ilGenerator.Emit(OpCodes.Stloc, temp);

        var nullLabel = ilGenerator.DefineLabel();
        var endLabel = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, temp);
        ilGenerator.Emit(OpCodes.Brfalse, nullLabel);

        var baseId = new LangId(tempName, position: node.BaseExpression.Position);
        var bodyType = EmitNestedIndexCore(new NestedIndexAccess(baseId, node.NestedIndex, node.Position));
        if (bodyType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, bodyType);
        ilGenerator.Emit(OpCodes.Br, endLabel);

        ilGenerator.MarkLabel(nullLabel);
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.MarkLabel(endLabel);
        local.RemoveLocalVar(tempName);
    }
}
