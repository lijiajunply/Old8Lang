using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Runtime;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression.Value;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>Partial implementation split from TypeCheckILHelper.</summary>
public static partial class TypeCheckILHelper
{

    /// <summary>
    /// 生成类型检查的核心IL代码
    /// </summary>
    /// <param name="left">左操作数表达式</param>
    /// <param name="ilGenerator">IL指令生成器</param>
    /// <param name="local">局部变量管理器</param>
    /// <param name="leftType">左操作数的类型</param>
    /// <param name="targetType">目标类型</param>
    /// <param name="isNegated">是否取反（is not 运算符）</param>
    /// <remarks>
    /// 该方法生成实际的类型检查IL代码，处理值类型和引用类型的不同情况。
    /// </remarks>
    internal static void GenerateTypeCheck(
        LangExpression left,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Type targetType,
        bool isNegated)
    {
        // LangValueType 是语言层包装：is 判定要看底层原生值（DoubleLangValue 不是 CLR double）。
        var unwrapLangValue = leftType == typeof(LangValueType);
        if (unwrapLangValue)
        {
            ilGenerator.Emit(OpCodes.Call, UnwrapMethod);
            leftType = typeof(object);
        }

        // 确保左侧值是 object 类型以便进行类型检查
        if (leftType is not null && leftType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, leftType);
        }

        if (targetType.IsValueType)
        {
            // 对于值类型，检查是否是装箱后的该类型
            GenerateValueTypeCheck(left, ilGenerator, local, leftType, targetType, isNegated, unwrapLangValue);
        }
        else
        {
            // 对于引用类型，使用 isinst 指令
            GenerateReferenceTypeCheck(ilGenerator, targetType, isNegated);
        }
    }

    /// <summary>
    /// 生成值类型检查的IL代码
    /// </summary>
    internal static void GenerateValueTypeCheck(
        LangExpression left,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Type targetType,
        bool isNegated,
        bool unwrapLangValue = false)
    {
        ilGenerator.Emit(OpCodes.Isinst, typeof(object));
        ilGenerator.Emit(OpCodes.Dup);
        var isValueTypeLabel = ilGenerator.DefineLabel();
        var endLabel = ilGenerator.DefineLabel();

        ilGenerator.Emit(OpCodes.Brfalse, isValueTypeLabel); // 如果是 null，跳转

        // 不是 null，检查具体类型
        ilGenerator.Emit(OpCodes.Pop); // 弹出栈顶
        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (unwrapLangValue)
        {
            ilGenerator.Emit(OpCodes.Call, UnwrapMethod);
        }
        else if (leftType is not null && leftType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, leftType);
        }

        ilGenerator.Emit(OpCodes.Isinst, targetType);
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Cgt_Un); // 不等于 null 则为 true

        if (isNegated)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Xor); // 取反
        }

        ilGenerator.Emit(OpCodes.Br, endLabel);

        ilGenerator.MarkLabel(isValueTypeLabel);
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(isNegated ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0); // 根据是否取反返回 true/false

        ilGenerator.MarkLabel(endLabel);
    }

    /// <summary>
    /// 生成引用类型检查的IL代码
    /// </summary>
    internal static void GenerateReferenceTypeCheck(
        ILGenerator ilGenerator,
        Type targetType,
        bool isNegated)
    {
        // 对于引用类型，使用 isinst 指令
        ilGenerator.Emit(OpCodes.Isinst, targetType);
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Cgt_Un); // 不等于 null 则为 true

        if (isNegated)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Xor); // 取反
        }
    }

    /// <summary>
    /// 判断 <c>is</c> / <c>is not</c> 的右操作数是否是 null 字面量。
    /// </summary>
    /// <remarks>
    /// 解析器把 null 表示成 <see cref="NullLangValue"/> 或字符串/标量字面量节点，两者都不是 LangId；
    /// 旧逻辑会落入「未知类型」回退，导致 <c>x is null</c> 恒为 false。
    /// </remarks>
    internal static bool IsNullLiteralOperand(LangExpression? right)
    {
        return right is NullLangValue or ILiteralSyntax { Kind: LiteralKind.Null };
    }
}
