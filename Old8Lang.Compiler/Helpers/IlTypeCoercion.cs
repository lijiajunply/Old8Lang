using System.Reflection.Emit;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Helpers;

/// <summary>
/// 在 IL 栈上把值从一种静态类型转换为另一种类型。
/// </summary>
/// <remarks>
/// 用于三元表达式、match 分支等「多条路径汇合到同一类型」的位置：
/// 每条分支先按自己的类型求值，再统一转换成汇合类型，
/// 否则不同分支在栈上留下不同类型，会生成无法验证的 IL。
/// </remarks>
internal static class IlTypeCoercion
{
    /// <summary>
    /// 发射从 <paramref name="from"/> 到 <paramref name="to"/> 的转换指令。
    /// </summary>
    public static void Emit(ILGenerator ilGenerator, Type from, Type to)
    {
        if (from == to || to == typeof(void) || from == typeof(void))
            return;

        // 无正常出口分支不留下值，也没有可转换的来源/目标类型。
        if (NoNormalExitType.Is(from) || NoNormalExitType.Is(to))
            return;

        if (to == typeof(object))
        {
            // 引用类型天然可赋给 object，值类型需要装箱。
            if (from.IsValueType)
                ilGenerator.Emit(OpCodes.Box, from);
            return;
        }

        if (to.IsValueType)
        {
            if (from.IsValueType)
            {
                EmitNumericConversion(ilGenerator, from, to);
                return;
            }

            // 分支值以引用类型（例如 object）承载，汇合类型是值类型时还原。
            ilGenerator.Emit(OpCodes.Unbox_Any, to);
            return;
        }

        // 引用类型之间的向上转型不需要指令；从 object 或不可直接赋值的类型向下转型要显式铸铁，
        // 否则分支里按窄化后的引用类型读取时，栈上仍是 object 静态类型，生成不可验证的 IL。
        if (!from.IsAssignableFrom(to) || from == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, to);
        }
    }

    /// <summary>
    /// 发射值类型之间的数值转换。
    /// </summary>
    private static void EmitNumericConversion(ILGenerator ilGenerator, Type from, Type to)
    {
        if (!IsNumeric(from) || !IsNumeric(to))
            return;

        if (to == typeof(double))
            ilGenerator.Emit(OpCodes.Conv_R8);
        else if (to == typeof(float))
            ilGenerator.Emit(OpCodes.Conv_R4);
        else if (to == typeof(long))
            ilGenerator.Emit(OpCodes.Conv_I8);
        else if (to == typeof(int))
            ilGenerator.Emit(OpCodes.Conv_I4);
        else if (to == typeof(char))
            ilGenerator.Emit(OpCodes.Conv_U2);
        else if (to == typeof(short))
            ilGenerator.Emit(OpCodes.Conv_I2);
        else if (to == typeof(byte))
            ilGenerator.Emit(OpCodes.Conv_U1);
        else if (to == typeof(sbyte))
            ilGenerator.Emit(OpCodes.Conv_I1);
        else if (to == typeof(uint))
            ilGenerator.Emit(OpCodes.Conv_U4);
        else if (to == typeof(ulong))
            ilGenerator.Emit(OpCodes.Conv_U8);
    }

    private static bool IsNumeric(Type type)
    {
        return type == typeof(int) || type == typeof(double) || type == typeof(float) ||
               type == typeof(long) || type == typeof(short) || type == typeof(byte) ||
               type == typeof(sbyte) || type == typeof(uint) || type == typeof(ulong) ||
               type == typeof(ushort) || type == typeof(char) || type == typeof(decimal);
    }
}
