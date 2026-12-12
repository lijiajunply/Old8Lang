using System.Reflection.Emit;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;
using LangObject = Old8Lang.Runtime.LangObject;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>
/// 数值二元运算助手类
/// 处理数值运算中的类型转换和IL代码生成
/// </summary>
internal static class NumericBinaryOpHelper
{
    private static bool TryEmitDynamicObjectBinary(
        LangExpression? left,
        LangExpression? right,
        ILGenerator il,
        LocalManager local,
        Type? leftType,
        Type? rightType,
        string methodName)
    {
        if (leftType != typeof(object) && rightType != typeof(object))
        {
            return false;
        }

        left?.Accept(RuntimeVisitors.CreateCompiler(il, local));
        if (leftType is { IsValueType: true })
        {
            il.Emit(OpCodes.Box, leftType);
        }

        right?.Accept(RuntimeVisitors.CreateCompiler(il, local));
        if (rightType is { IsValueType: true })
        {
            il.Emit(OpCodes.Box, rightType);
        }

        var helper = typeof(InstanceMethods.Core.IlDynamicArithmetic)
            .GetMethod(methodName, [typeof(object), typeof(object)])!;
        il.Emit(OpCodes.Call, helper);
        return true;
    }

    /// <summary>
    /// 可以直接用 CLR 指令参与二元算术的静态类型（未知类型按数值处理，保持旧行为）。
    /// </summary>
    internal static bool IsRawNumericOperandType(Type? type) => type is null || type == typeof(object) ||
        type == typeof(int) || type == typeof(double) || type == typeof(char) ||
        type == typeof(long) || type == typeof(float) || type == typeof(decimal) ||
        type == typeof(short) || type == typeof(byte) || type == typeof(sbyte) ||
        type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort);

    /// <summary>
    /// 静态类型不是数值（bool / string / 数组 / 列表 / 字典等）时必须交给语言层运算。
    /// </summary>
    /// <remarks>
    /// 直接发 <c>add</c> / <c>sub</c> 等指令会把引用当整数位模式计算，
    /// <c>true + 1</c>、<c>[1, 2] + 1</c>、<c>"a" - 1</c>、<c>{"a":1} + {"b":2}</c>
    /// 会静默得到垃圾整数。语言层运算按解释器/VM 的同一套规则抛
    /// INVALID_OPERATION_ERROR（可被 try/catch 捕获的 Old8Exception）。
    /// </remarks>
    private static bool RequiresLanguageLevelBinary(Type? leftType, Type? rightType) =>
        (leftType is not null && !IsRawNumericOperandType(leftType)) ||
        (rightType is not null && !IsRawNumericOperandType(rightType));

    /// <summary>
    /// 生成运行期按语言值语义分派的二元算术调用（结果静态类型为 <see cref="object"/>）。
    /// </summary>
    private static void EmitLanguageLevelBinary(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Type? rightType,
        string helperName)
    {
        left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (leftType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, leftType);
        }

        right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (rightType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, rightType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(InstanceMethods.Core.IlDynamicArithmetic)
                .GetMethod(helperName, [typeof(object), typeof(object)])!);
    }

    private static bool TryEmitLanguageBinary(LangExpression? left, LangExpression? right,
        ILGenerator il, LocalManager local, Type? leftType, Type? rightType, string method)
    {
        if (!(leftType != null && typeof(LangValueType).IsAssignableFrom(leftType)) &&
            !(rightType != null && typeof(LangValueType).IsAssignableFrom(rightType)))
            return false;

        void EmitWrapped(LangExpression? expression, Type? type)
        {
            expression!.Accept(RuntimeVisitors.CreateCompiler(il, local));
            if (type != null && typeof(LangValueType).IsAssignableFrom(type)) return;
            if (type is { IsValueType: true }) il.Emit(OpCodes.Box, type);
            il.Emit(OpCodes.Call, typeof(InstanceMethods.Core.IlValueBridge)
                .GetMethod(nameof(InstanceMethods.Core.IlValueBridge.Wrap))!);
        }
        EmitWrapped(left, leftType);
        EmitWrapped(right, rightType);
        il.Emit(OpCodes.Callvirt, typeof(LangValueType).GetMethod(method, [typeof(LangValueType)])!);
        return true;
    }

    /// <summary>
    /// 加载左右操作数并进行类型转换
    /// </summary>
    /// <param name="left">左操作数</param>
    /// <param name="right">右操作数</param>
    /// <param name="ilGenerator">IL生成器</param>
    /// <param name="local">局部变量管理器</param>
    /// <param name="leftType">左操作数类型（可能被修改）</param>
    /// <param name="rightType">右操作数类型（可能被修改）</param>
    /// <param name="allowObjectUnboxing">是否允许object类型自动拆箱为int</param>
    public static void LoadAndConvertOperands(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        ref Type? leftType,
        ref Type? rightType,
        bool allowObjectUnboxing = true)
    {
        // 加载左操作数
        left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 如果左操作数是object类型且允许拆箱，拆箱为int
        if (allowObjectUnboxing && leftType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            leftType = typeof(int);
        }

        // 加载右操作数
        right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 如果右操作数是object类型且允许拆箱，拆箱为int
        if (allowObjectUnboxing && rightType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            rightType = typeof(int);
        }
    }

    /// <summary>
    /// 处理double类型的转换
    /// 如果任一操作数是double，确保两个操作数都转换为double
    /// </summary>
    /// <param name="ilGenerator">IL生成器</param>
    /// <param name="leftType">左操作数类型</param>
    /// <param name="rightType">右操作数类型</param>
    /// <returns>如果进行了转换返回true</returns>
    public static bool ConvertToDoubleIfNeeded(
        ILGenerator ilGenerator,
        Type? leftType,
        Type? rightType)
    {
        if (leftType == typeof(double) || rightType == typeof(double))
        {
            // 确保两个操作数都是double类型
            // 注意：栈上顺序是 [left, right]，需要先转换right，再转换left

            // 如果右操作数是int，转换为double
            if (rightType == typeof(int))
            {
                ilGenerator.Emit(OpCodes.Conv_R8);
            }

            // 如果左操作数是int，需要交换顺序后转换
            if (leftType == typeof(int))
            {
                // 由于栈是后进先出，现在栈顶是right
                // 我们需要转换left，所以需要保存right，转换left，再恢复right
                var rightTemp = ilGenerator.DeclareLocal(typeof(double));
                ilGenerator.Emit(OpCodes.Stloc, rightTemp);  // 保存right
                ilGenerator.Emit(OpCodes.Conv_R8);            // 转换left
                ilGenerator.Emit(OpCodes.Ldloc, rightTemp);   // 恢复right
            }

            return true;
        }

        return false;
    }

    private static Type EmitLangObjectBinaryOp(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type leftType,
        Type? rightType,
        string methodName)
    {
        left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        if (rightType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, rightType);
        }

        var opMethod = typeof(LangObject).GetMethod(methodName, [typeof(object)])!;
        ilGenerator.Emit(OpCodes.Callvirt, opMethod);

        var resolvedReturnType = TypeInferenceVisitor.ResolveOperatorReturnType(leftType, methodName, local);
        if (resolvedReturnType != typeof(object))
        {
            ilGenerator.Emit(resolvedReturnType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, resolvedReturnType);
        }

        return resolvedReturnType;
    }

    /// <summary>
    /// 生成加法运算IL代码
    /// </summary>
    public static Type GenerateAddition(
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
            return EmitLangObjectBinaryOp(left, right, ilGenerator, local, leftType, rightType, "_add");
        }

        if (TryEmitLanguageBinary(left, right, ilGenerator, local, leftType, rightType, nameof(LangValueType.Plus)))
            return typeof(LangValueType);

        // 检查是否是 AnyLangValue（解释器模式）运算符重载
        if (leftType == typeof(AnyLangValue) || leftType?.IsSubclassOf(typeof(AnyLangValue)) == true)
        {
            // 生成调用 Plus 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (rightType != null && !typeof(LangValueType).IsAssignableFrom(rightType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, rightType);
            }

            // 调用 Plus 方法: AnyLangValue.Plus(LangValueType)
            var plusMethod = typeof(LangValueType).GetMethod("Plus", [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, plusMethod);
            return typeof(LangValueType);
        }

        if (TryEmitDynamicObjectBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Add)))
            return typeof(object);

        if (RequiresLanguageLevelBinary(leftType, rightType))
        {
            EmitLanguageLevelBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Add));
            return typeof(object);
        }

        LoadAndConvertOperands(left, right, ilGenerator, local, ref leftType, ref rightType);

        if (ConvertToDoubleIfNeeded(ilGenerator, leftType, rightType))
        {
            ilGenerator.Emit(OpCodes.Add);
            return typeof(double);
        }

        // 整数加法
        ilGenerator.Emit(OpCodes.Add);
        return typeof(int);
    }

    /// <summary>
    /// 生成减法运算IL代码
    /// </summary>
    public static Type GenerateSubtraction(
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
            return EmitLangObjectBinaryOp(left, right, ilGenerator, local, leftType, rightType, "_sub");
        }

        if (TryEmitLanguageBinary(left, right, ilGenerator, local, leftType, rightType, nameof(LangValueType.Minus)))
            return typeof(LangValueType);

        // 检查是否是 AnyLangValue（解释器模式）运算符重载
        if (leftType == typeof(AnyLangValue) || leftType?.IsSubclassOf(typeof(AnyLangValue)) == true)
        {
            // 生成调用 Minus 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (rightType != null && !typeof(LangValueType).IsAssignableFrom(rightType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, rightType);
            }

            // 调用 Minus 方法: AnyLangValue.Minus(LangValueType)
            var minusMethod = typeof(LangValueType).GetMethod("Minus", [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, minusMethod);
            return typeof(LangValueType);
        }

        if (TryEmitDynamicObjectBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Subtract)))
            return typeof(object);

        if (RequiresLanguageLevelBinary(leftType, rightType))
        {
            EmitLanguageLevelBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Subtract));
            return typeof(object);
        }

        LoadAndConvertOperands(left, right, ilGenerator, local, ref leftType, ref rightType);

        if (ConvertToDoubleIfNeeded(ilGenerator, leftType, rightType))
        {
            ilGenerator.Emit(OpCodes.Sub);
            return typeof(double);
        }

        ilGenerator.Emit(OpCodes.Sub);
        return typeof(int);
    }

    /// <summary>
    /// 生成乘法运算IL代码
    /// 处理特殊情况：两个object类型的乘法需要使用Convert.ToInt32
    /// </summary>
    public static Type GenerateMultiplication(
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
            return EmitLangObjectBinaryOp(left, right, ilGenerator, local, leftType, rightType, "_mul");
        }

        if (TryEmitLanguageBinary(left, right, ilGenerator, local, leftType, rightType, nameof(LangValueType.Times)))
            return typeof(LangValueType);

        // 非数值类型不能做乘法：以前直接发 mul，会在运行时对引用做整数乘法，
        // 得到无意义的结果（"hello" * 2 -> 1560537200）。与 VM 一致改为运行期错误。
        // object 视为「运行期再判断」：未注解的参数/变量走旧的拆箱路径，
        // 只有静态已知的引用类型（string/集合/数组等）才直接报错。
        static bool IsNumericType(Type? type) => type is null || type == typeof(object) ||
            type == typeof(int) || type == typeof(double) || type == typeof(char) ||
            type == typeof(long) || type == typeof(float) || type == typeof(decimal) ||
            type == typeof(short) || type == typeof(byte) || type == typeof(sbyte) ||
            type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort);

        static string DisplayName(Type? type) => type switch
        {
            null => "null",
            _ when type == typeof(string) => "String",
            _ when type.IsArray => "Array",
            _ when type.Name.StartsWith("List") => "Array",
            _ => type.Name
        };

        // 字符串重复（"ab" * 3）是解释器支持的语义，先生成重复 helper。
        if (leftType == typeof(string) && rightType is not null &&
            (rightType == typeof(int) || rightType == typeof(object)))
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (rightType == typeof(object))
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(InstanceMethods.Core.IlValueBridge).GetMethod(
                    nameof(InstanceMethods.Core.IlValueBridge.RepeatString))!);
            return typeof(string);
        }

        if ((leftType is not null && !IsNumericType(leftType)) ||
            (rightType is not null && !IsNumericType(rightType)))
        {
            ilGenerator.Emit(OpCodes.Ldstr,
                $"无法对类型 {DisplayName(leftType)} 和 {DisplayName(rightType)} 执行乘法");
            ilGenerator.Emit(OpCodes.Call,
                typeof(InstanceMethods.Core.IlTypeErrors).GetMethod(
                    nameof(InstanceMethods.Core.IlTypeErrors.ThrowInvalidOperation))!);
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            return typeof(int);
        }

        if (TryEmitDynamicObjectBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Multiply)))
            return typeof(object);

        // 加载操作数，并把 object（未注解的函数参数）按 int 拆箱
        LoadAndConvertOperands(left, right, ilGenerator, local, ref leftType, ref rightType);

        // 处理不同类型的乘法
        if (leftType == typeof(double) || rightType == typeof(double))
        {
            // 确保两个操作数都是double类型
            if (leftType == typeof(int))
            {
                // 栈顶是right，需要交换
                var rightTemp = ilGenerator.DeclareLocal(typeof(double));
                ilGenerator.Emit(OpCodes.Stloc, rightTemp);
                ilGenerator.Emit(OpCodes.Conv_R8);
                ilGenerator.Emit(OpCodes.Ldloc, rightTemp);
            }

            if (rightType == typeof(int))
            {
                ilGenerator.Emit(OpCodes.Conv_R8);
            }

            ilGenerator.Emit(OpCodes.Mul);
            return typeof(double);
        }

        // 整数 × 整数：与解释器 / VM 的数值模型一致——乘积超出 int 范围时提升为 double，
        // 而不是发裸 mul 让 CLR 按 32 位 unchecked 回绕。
        // 结果运行期可能是 int 也可能是 double，静态类型只能统一为 object，
        // 交给 IlDynamicArithmetic.Multiply 按语言值语义返回（object 槽位的后续算术、
        // 比较与输出都已有动态路径处理）。
        if (leftType == typeof(int) && rightType == typeof(int))
        {
            // 操作数已经求值并压栈，先存入临时槽再装箱调用，避免重复求值左/右表达式。
            var leftTemp = ilGenerator.DeclareLocal(typeof(int));
            var rightTemp = ilGenerator.DeclareLocal(typeof(int));
            ilGenerator.Emit(OpCodes.Stloc, rightTemp);
            ilGenerator.Emit(OpCodes.Stloc, leftTemp);
            ilGenerator.Emit(OpCodes.Ldloc, leftTemp);
            ilGenerator.Emit(OpCodes.Box, typeof(int));
            ilGenerator.Emit(OpCodes.Ldloc, rightTemp);
            ilGenerator.Emit(OpCodes.Box, typeof(int));
            ilGenerator.Emit(OpCodes.Call,
                typeof(InstanceMethods.Core.IlDynamicArithmetic).GetMethod(
                    nameof(InstanceMethods.Core.IlDynamicArithmetic.Multiply),
                    [typeof(object), typeof(object)])!);
            return typeof(object);
        }

        ilGenerator.Emit(OpCodes.Mul);
        return typeof(int);
    }

    /// <summary>
    /// 生成除法运算IL代码
    /// </summary>
    public static Type GenerateDivision(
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
            return EmitLangObjectBinaryOp(left, right, ilGenerator, local, leftType, rightType, "_div");
        }

        if (TryEmitLanguageBinary(left, right, ilGenerator, local, leftType, rightType, nameof(LangValueType.Divide)))
            return typeof(LangValueType);

        // 检查是否是 AnyLangValue（解释器模式）运算符重载
        if (leftType == typeof(AnyLangValue) || leftType?.IsSubclassOf(typeof(AnyLangValue)) == true)
        {
            // 生成调用 Divide 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (rightType != null && !typeof(LangValueType).IsAssignableFrom(rightType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, rightType);
            }

            // 调用 Divide 方法: AnyLangValue.Divide(LangValueType)
            var divideMethod = typeof(LangValueType).GetMethod("Divide", [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, divideMethod);
            return typeof(LangValueType);
        }

        if (TryEmitDynamicObjectBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Divide)))
            return typeof(object);

        if (RequiresLanguageLevelBinary(leftType, rightType))
        {
            EmitLanguageLevelBinary(left, right, ilGenerator, local, leftType, rightType,
                nameof(InstanceMethods.Core.IlDynamicArithmetic.Divide));
            return typeof(object);
        }

        // 加载操作数，并把 object（未注解的函数参数）按 int 拆箱
        LoadAndConvertOperands(left, right, ilGenerator, local, ref leftType, ref rightType);

        if (ConvertToDoubleIfNeeded(ilGenerator, leftType, rightType))
        {
            ilGenerator.Emit(OpCodes.Div);
            return typeof(double);
        }

        ilGenerator.Emit(OpCodes.Div);
        return typeof(int);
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

        // 检查是否是 AnyLangValue（解释器模式）运算符重载
        if (leftType == typeof(AnyLangValue) || leftType?.IsSubclassOf(typeof(AnyLangValue)) == true)
        {
            // 生成调用 Mod 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (rightType != null && !typeof(LangValueType).IsAssignableFrom(rightType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, rightType);
            }

            // 调用 Mod 方法: AnyLangValue.Mod(LangValueType)
            var modMethod = typeof(LangValueType).GetMethod("Mod", [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, modMethod);
            return typeof(LangValueType);
        }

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

        // 检查是否是 AnyLangValue（解释器模式）运算符重载
        if (leftType == typeof(AnyLangValue) || leftType?.IsSubclassOf(typeof(AnyLangValue)) == true)
        {
            // 生成调用 Power 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (rightType != null && !typeof(LangValueType).IsAssignableFrom(rightType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, rightType);
            }

            // 调用 Power 方法: AnyLangValue.Power(LangValueType)
            var powerMethod = typeof(LangValueType).GetMethod("Power", [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, powerMethod);
            return typeof(LangValueType);
        }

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
