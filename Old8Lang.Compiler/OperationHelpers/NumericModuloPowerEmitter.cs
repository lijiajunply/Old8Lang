using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime.IlSupport;
using LangObject = Old8Lang.Runtime.LangObject;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>
/// 取模与幂运算 IL 发射器：处理语言级运算分派、零除数保护与 int/double 幂结果契约。
/// </summary>
internal static class NumericModuloPowerEmitter
{
    internal static void EmitIntegralZeroDivisorGuard(ILGenerator ilGenerator, Type? rightType)
    {
        if (rightType is not null &&
            rightType != typeof(int) && rightType != typeof(long) && rightType != typeof(short) &&
            rightType != typeof(byte) && rightType != typeof(sbyte) && rightType != typeof(uint) &&
            rightType != typeof(ulong) && rightType != typeof(ushort) && rightType != typeof(char))
            return;

        var nonZero = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Dup);
        ilGenerator.Emit(OpCodes.Brtrue, nonZero);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlExecutionLocationTracker).GetMethod(
                nameof(IlExecutionLocationTracker.ThrowZeroDivision))!);
        ilGenerator.MarkLabel(nonZero);
    }

    /// <summary>
    /// 生成取模运算IL代码
    /// </summary>
    public static Type GenerateModulo(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Type? rightType)
    {
        // 检查是否是 LangObject（IL 模式的自定义类）运算符重载
        if (leftType != null && typeof(LangObject).IsAssignableFrom(leftType))
        {
            return NumericBinaryOpHelper.EmitLangObjectBinaryOp(left, right, ilGenerator, local, leftType, rightType, "_mod");
        }

        if (NumericBinaryOpHelper.TryEmitLanguageBinary(left, right, ilGenerator, local, leftType, rightType, nameof(LangValueType.Mod)))
            return typeof(LangValueType);

        if (NumericBinaryOpHelper.TryEmitAnyLangValueBinary(left, right, ilGenerator, local, leftType, rightType, "Mod")
            is { } anyLangValueReturn)
            return anyLangValueReturn;

        if (NumericBinaryOpHelper.TryEmitDynamicObjectBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Modulo)))
            return typeof(object);

        if (NumericBinaryOpHelper.RequiresLanguageLevelBinary(leftType, rightType))
        {
            NumericBinaryOpHelper.EmitLanguageLevelBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Modulo));
            return typeof(object);
        }

        // 加载操作数，并把 object（未注解的函数参数）按 int 拆箱
        NumericBinaryOpHelper.LoadAndConvertOperands(left, right, ilGenerator, local, ref leftType, ref rightType);

        if (NumericBinaryOpHelper.ConvertToDoubleIfNeeded(ilGenerator, leftType, rightType))
        {
            ilGenerator.Emit(OpCodes.Rem);
            return typeof(double);
        }

        EmitIntegralZeroDivisorGuard(ilGenerator, rightType);
        ilGenerator.Emit(OpCodes.Rem);
        return typeof(int);
    }

    /// <summary>
    /// 生成幂运算IL代码
    /// </summary>
    public static Type GeneratePower(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Type? rightType)
    {
        // 检查是否是 LangObject（IL 模式的自定义类）运算符重载
        if (leftType != null && typeof(LangObject).IsAssignableFrom(leftType))
        {
            return NumericBinaryOpHelper.EmitLangObjectBinaryOp(left, right, ilGenerator, local, leftType, rightType, "_pow");
        }

        if (NumericBinaryOpHelper.TryEmitLanguageBinary(left, right, ilGenerator, local, leftType, rightType, nameof(LangValueType.Power)))
            return typeof(LangValueType);

        if (NumericBinaryOpHelper.TryEmitAnyLangValueBinary(left, right, ilGenerator, local, leftType, rightType, "Power")
            is { } anyLangValueReturn)
            return anyLangValueReturn;

        if (NumericBinaryOpHelper.TryEmitDynamicObjectBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Power)))
            return typeof(object);

        // 解释器契约：int ^ int 的结果能表示为整数时是 Int，否则是 Double（例如 2 ^ -1 = 0.5）。
        // 负常量指数必须走语言级 Power，由 Runtime 按同一契约判定，
        // 避免 Conv_I4 把 0.5 截断成 Int 0。
        if (leftType == typeof(int) && rightType == typeof(int) &&
            IntegerPowerContract.IsNegativeConstantInt(right))
        {
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Box, typeof(int));
            ilGenerator.Emit(OpCodes.Call, typeof(InstanceMethods.Core.IlValueBridge)
                .GetMethod(nameof(InstanceMethods.Core.IlValueBridge.Wrap))!);

            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Box, typeof(int));
            ilGenerator.Emit(OpCodes.Call, typeof(InstanceMethods.Core.IlValueBridge)
                .GetMethod(nameof(InstanceMethods.Core.IlValueBridge.Wrap))!);

            ilGenerator.Emit(OpCodes.Callvirt, typeof(LangValueType).GetMethod(nameof(LangValueType.Power), [typeof(LangValueType)])!);
            return typeof(LangValueType);
        }

        if (NumericBinaryOpHelper.RequiresLanguageLevelBinary(leftType, rightType))
        {
            NumericBinaryOpHelper.EmitLanguageLevelBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Power));
            return typeof(object);
        }

        left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 确保两个操作数都是double类型，因为Math.Pow需要double参数
        if (leftType == typeof(int))
        {
            // 栈顶是right，需要交换
            var rightTemp = ilGenerator.DeclareLocal(rightType!);
            ilGenerator.Emit(OpCodes.Stloc, rightTemp);
            ilGenerator.Emit(OpCodes.Conv_R8);
            ilGenerator.Emit(OpCodes.Ldloc, rightTemp);
        }

        if (rightType == typeof(int))
        {
            ilGenerator.Emit(OpCodes.Conv_R8);
        }

        // 调用Math.Pow方法
        var powMethod = typeof(Math).GetMethod("Pow", [typeof(double), typeof(double)])!;
        ilGenerator.Emit(OpCodes.Call, powMethod);

        // 如果两个操作数都是int类型，返回int类型
        if (leftType == typeof(int) && rightType == typeof(int))
        {
            ilGenerator.Emit(OpCodes.Conv_I4);
            return typeof(int);
        }

        // 否则返回double类型
        return typeof(double);
    }
}
