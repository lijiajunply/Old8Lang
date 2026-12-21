using System.Reflection.Emit;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;
using LangObject = Old8Lang.Runtime.LangObject;

using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>Partial implementation split from NumericBinaryOpHelper.</summary>
internal static partial class NumericBinaryOpHelper
{

    private static void EmitIntegralZeroDivisorGuard(ILGenerator ilGenerator, Type? rightType)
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
            typeof(Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker).GetMethod(
                nameof(Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.ThrowZeroDivision))!);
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
            return EmitLangObjectBinaryOp(left, right, ilGenerator, local, leftType, rightType, "_mod");
        }

        if (TryEmitLanguageBinary(left, right, ilGenerator, local, leftType, rightType, nameof(LangValueType.Mod)))
            return typeof(LangValueType);

        if (TryEmitAnyLangValueBinary(left, right, ilGenerator, local, leftType, rightType, "Mod")
            is { } anyLangValueReturn)
            return anyLangValueReturn;

        if (TryEmitDynamicObjectBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Modulo)))
            return typeof(object);

        if (RequiresLanguageLevelBinary(leftType, rightType))
        {
            EmitLanguageLevelBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Modulo));
            return typeof(object);
        }

        // 加载操作数，并把 object（未注解的函数参数）按 int 拆箱
        LoadAndConvertOperands(left, right, ilGenerator, local, ref leftType, ref rightType);

        if (ConvertToDoubleIfNeeded(ilGenerator, leftType, rightType))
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
            return EmitLangObjectBinaryOp(left, right, ilGenerator, local, leftType, rightType, "_pow");
        }

        if (TryEmitLanguageBinary(left, right, ilGenerator, local, leftType, rightType, nameof(LangValueType.Power)))
            return typeof(LangValueType);

        if (TryEmitAnyLangValueBinary(left, right, ilGenerator, local, leftType, rightType, "Power")
            is { } anyLangValueReturn)
            return anyLangValueReturn;

        if (TryEmitDynamicObjectBinary(left, right, ilGenerator, local, leftType, rightType,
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

        if (RequiresLanguageLevelBinary(leftType, rightType))
        {
            EmitLanguageLevelBinary(left, right, ilGenerator, local, leftType, rightType,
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

    /// <summary>
    /// 将基本类型转换为 LangValueType
    /// </summary>
    internal static void ConvertToLangValueType(ILGenerator ilGenerator, Type type)
    {
        if (type == typeof(int))
        {
            // new IntLangValue(value)
            var ctor = typeof(IntLangValue).GetConstructor([typeof(int)])!;
            ilGenerator.Emit(OpCodes.Newobj, ctor);
        }
        else if (type == typeof(double))
        {
            // new DoubleLangValue(value)
            var ctor = typeof(DoubleLangValue).GetConstructor([typeof(double)])!;
            ilGenerator.Emit(OpCodes.Newobj, ctor);
        }
        else if (type == typeof(string))
        {
            // new StringLangValue(value)
            var ctor = typeof(StringLangValue).GetConstructor([typeof(string)])!;
            ilGenerator.Emit(OpCodes.Newobj, ctor);
        }
        else if (type == typeof(bool))
        {
            // new BoolLangValue(value)
            var ctor = typeof(BoolLangValue).GetConstructor([typeof(bool)])!;
            ilGenerator.Emit(OpCodes.Newobj, ctor);
        }
        else if (type == typeof(char))
        {
            // new CharLangValue(value)
            var ctor = typeof(CharLangValue).GetConstructor([typeof(char)])!;
            ilGenerator.Emit(OpCodes.Newobj, ctor);
        }
        // 如果已经是 LangValueType，不需要转换
    }
}
