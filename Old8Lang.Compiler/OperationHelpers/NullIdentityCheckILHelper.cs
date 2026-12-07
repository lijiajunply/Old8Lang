using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>
/// 内部 null 身份判定 <c>isnull</c> 的 IL 生成：仅供异步 await 降级器构造条件分支使用。
/// 判定只用 ldnull + ceq（引用身份），不经过相等运算与用户重载。
/// </summary>
public static class NullIdentityCheckILHelper
{
    public static Type GenerateNullIdentityCheck(
        LangExpression? operand,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? operandType)
    {
        if (operand is null)
        {
            throw new CompilerException("空值判定缺少操作数", default);
        }

        var effectiveType = NullishCoalescingTypeRules.ComputeEffectiveOperandType(operand, local, operandType)
                            ?? operandType;
        operand.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // void 结果没有可承载的值：调用不压栈，不能 Pop；void 也不是语言 null
        if (effectiveType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            return typeof(bool);
        }

        // 非可空值类型不可能为语言 null
        if (effectiveType is { IsValueType: true } && Nullable.GetUnderlyingType(effectiveType) is null)
        {
            ilGenerator.Emit(OpCodes.Pop);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            return typeof(bool);
        }

        // 可空值类型先装箱：无值装箱结果是 null 引用
        if (effectiveType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, effectiveType);
        }

        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Ceq);
        return typeof(bool);
    }
}
