using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>
/// 空值合并运算符（??）IL 代码生成助手类
/// </summary>
/// <remarks>
/// 语义：左侧只求值一次；仅当左侧为语言 null 时才求值右侧。
/// 非可空值类型不可能为 null，右侧不可达，直接返回左侧值；
/// 可空值类型（CLR 互操作得到的 Nullable&lt;T&gt;）先装箱再判空，
/// 装箱后的无值可空类型是 null 引用，与引用类型走同一判空路径。
/// 判空只用 ldnull + ceq，不触发语言层的相等重载。
/// void 没有可承载的值，操作数中出现 void 时直接报编译错误（不能 box void）。
/// </remarks>
public static class NullishCoalescingILHelper
{
    /// <summary>
    /// 生成空值合并运算符（??）的IL代码
    /// </summary>
    /// <returns>运算结果的 CLR 类型，规则与类型推断共用 <see cref="NullishCoalescingTypeRules"/></returns>
    public static Type GenerateNullishCoalescing(
        LangExpression left,
        LangExpression right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type leftType,
        Type? rightType)
    {
        var effectiveLeftType =
            NullishCoalescingTypeRules.ComputeEffectiveOperandType(left, local, leftType) ?? leftType;
        var effectiveRightType =
            NullishCoalescingTypeRules.ComputeEffectiveOperandType(right, local, rightType) ?? rightType;

        if (effectiveLeftType == typeof(void) || effectiveRightType == typeof(void))
        {
            throw new CompilerException("空值合并 '??' 的操作数不能是 void 表达式", left.Position);
        }

        // 非可空值类型不能为 null，右侧不可达
        if (effectiveLeftType.IsValueType && Nullable.GetUnderlyingType(effectiveLeftType) is null)
        {
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            return effectiveLeftType;
        }

        var resultType = NullishCoalescingTypeRules.ComputeResultType(effectiveLeftType, effectiveRightType) ?? effectiveLeftType;

        // 可空值类型先装箱：无值时装箱结果是 null 引用
        var boxLeft = effectiveLeftType.IsValueType;
        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (boxLeft)
            ilGenerator.Emit(OpCodes.Box, effectiveLeftType);

        ilGenerator.Emit(OpCodes.Dup);
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Ceq);

        var rightLabel = ilGenerator.DefineLabel();
        var endLabel = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Brtrue, rightLabel);
        ilGenerator.Emit(OpCodes.Br, endLabel);

        // 左侧为 null：丢弃左侧值，求值右侧并转换到结果类型
        ilGenerator.MarkLabel(rightLabel);
        ilGenerator.Emit(OpCodes.Pop);
        right.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        if (resultType == typeof(object))
        {
            if (effectiveRightType is { IsValueType: true })
                ilGenerator.Emit(OpCodes.Box, effectiveRightType);
        }
        else if (effectiveRightType is not null && effectiveRightType != resultType && !effectiveRightType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Castclass, resultType);
        }

        ilGenerator.MarkLabel(endLabel);
        return resultType;
    }
}
