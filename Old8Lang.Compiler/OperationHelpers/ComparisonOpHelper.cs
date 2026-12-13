using System.Reflection.Emit;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using LangObject = Old8Lang.Runtime.LangObject;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>
/// 比较运算助手类
/// 处理比较运算中的类型转换和IL代码生成
/// </summary>
internal static class ComparisonOpHelper
{
    /// <summary>
    /// 静态类型不同的两个操作数是否需要走语言层比较（<see cref="IlDynamicComparison"/>）。
    /// </summary>
    /// <remarks>
    /// 原先这类组合直接落到 <c>clt</c>/<c>cgt</c>：`"hello" &lt; 5` 把字符串引用与整数按位比较，
    /// 静默得到 false；解释器/VM 都抛 INVALID_OPERATION_ERROR。这里把这部分组合交给
    /// 运行期按语言值语义分派。以下组合保持原路径：
    /// <list type="bullet">
    /// <item>同一静态类型（数值、字符串、字符）；</item>
    /// <item>两侧都是数值（按 double 提升）；</item>
    /// <item>任意一侧是 <see cref="char"/>：字符比较的解释器/VM 语义本就不一致，不在本次范围内；</item>
    /// <item>任意一侧是 <see cref="object"/>：已有 object 分支处理。</item>
    /// </list>
    /// </remarks>
    private static bool RequiresLanguageOrdering(Type? leftType, Type? rightType)
    {
        if (leftType is null || rightType is null) return false;
        if (leftType == typeof(object) || rightType == typeof(object)) return false;
        if (leftType == typeof(char) || rightType == typeof(char)) return false;
        if (leftType == rightType) return false;
        if (IsNumericType(leftType) && IsNumericType(rightType)) return false;
        if (typeof(LangValueType).IsAssignableFrom(leftType) ||
            typeof(LangValueType).IsAssignableFrom(rightType)) return false;
        return true;
    }

    /// <summary>
    /// 类型不匹配时发射语言层比较；返回是否已发射。
    /// </summary>
    private static bool TryEmitLanguageOrdering(
        string op,
        LangExpression? left,
        LangExpression? right,
        Type? leftType,
        Type? rightType,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        if (!RequiresLanguageOrdering(leftType, rightType)) return false;
        EmitDynamicComparison(op, left, right, leftType, rightType, ilGenerator, local);
        return true;
    }

    /// <summary>
    /// 比较前把数值操作数提升到 double。
    /// </summary>
    /// <remarks>
    /// <c>clt</c> / <c>cgt</c> 要求两个操作数是同一类型。若一侧是 double、另一侧是 int，
    /// 直接比较会按位解释 int（例如 -500.0 &lt; 0 被判成 false），静默得到错误结果。
    /// 这里复用算术运算的 double 提升逻辑。
    /// </remarks>
    private static void EmitNumericPromotion(ILGenerator ilGenerator, Type? leftType, Type? rightType)
    {
        if (leftType is null || rightType is null ||
            leftType == typeof(object) || rightType == typeof(object))
        {
            return;
        }

        NumericBinaryOpHelper.ConvertToDoubleIfNeeded(ilGenerator, leftType, rightType);
    }

    /// <summary>
    /// 处理 object 与数值/字符的比较：集合索引和动态调用会返回 object，
    /// 但其运行期值仍可能是任意 CLR 数值类型或字符。
    /// </summary>
    /// <remarks>
    /// 字符也算在内：字符串 for-in 的循环元素是 <c>object</c> 槽位里的装箱 char，
    /// 直接发 <c>clt</c>/<c>cgt</c> 会把引用与字符按位比较（恒为 true/false）。
    /// 纳入本判定后走 <see cref="EmitDynamicComparison"/>，由 CharLangValue 比较码点，
    /// 与解释器、VM 一致。字符与其它类型的比较语义不在本判定范围内。
    /// </remarks>
    /// <param name="leftType">左操作数类型</param>
    /// <param name="rightType">右操作数类型</param>
    /// <returns>如果是 object 与数值/字符的混合比较返回 true</returns>
    internal static bool IsObjectVsNumericComparison(Type? leftType, Type? rightType)
    {
        return (leftType == typeof(object) && IsNumericOrCharType(rightType)) ||
               (IsNumericOrCharType(leftType) && rightType == typeof(object));
    }

    /// <summary>
    /// 比较运算中按数值口径处理的 CLR 类型（字符按码点参与）。
    /// </summary>
    private static bool IsNumericOrCharType(Type? type) => IsNumericType(type) || type == typeof(char);

    /// <summary>
    /// 相等比较是否必须走 <c>object.Equals</c>：任一侧的静态类型是 <see cref="object"/>。
    /// </summary>
    /// <remarks>
    /// 静态类型为 object 的值在运行期可能是装箱值类型、字符串或任意引用。
    /// 直接用 <c>ceq</c> 只会比较引用，`"success" == result`（result 是 object 槽位）
    /// 这类比较会得到 false。object.Equals 才能按值比较，也与解释器的语义一致。
    /// </remarks>
    internal static bool HasObjectOperand(Type? leftType, Type? rightType)
    {
        return leftType == typeof(object) || rightType == typeof(object);
    }

    /// <summary>
    /// 静态类型是否是 CLR 值元组（<c>System.ValueTuple</c> 系列）。
    /// IL 模式把语言元组编译成 ValueTuple，相等性必须按内容比较而不是 <c>ceq</c>。
    /// </summary>
    internal static bool IsValueTupleType(Type? type) =>
        type?.FullName?.StartsWith("System.ValueTuple", StringComparison.Ordinal) == true;

    /// <summary>
    /// 在 object 与数值混合比较时，按「发射一个操作数、立即装箱一个」的顺序压栈。
    /// </summary>
    /// <remarks>
    /// 不能先把两个操作数都压栈再统一 <c>box</c>：<c>box</c> 只作用于栈顶，
    /// 数值在左侧时会把引用类型的右操作数当成装箱目标，左侧整数保持未装箱。
    /// 随后 <c>callvirt IComparable.CompareTo(object)</c> 会把未装箱整数当作
    /// <c>this</c> 引用传入，生成的是无效 IL，运行期直接使进程崩溃而不是抛托管异常。
    /// 另外这里的装箱顺序必须与 <c>Box</c> 的目标类型严格对应，
    /// 因此按操作数位置逐个发射。
    /// </remarks>
    internal static void EmitBoxedOperands(
        LangExpression? left,
        LangExpression? right,
        Type? leftType,
        Type? rightType,
        ILGenerator ilGenerator,
        LocalManager local)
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
    }

    internal static bool IsNumericType(Type? type) => type == typeof(int) || type == typeof(double) ||
                                                     type == typeof(float) || type == typeof(long) ||
                                                     type == typeof(short) || type == typeof(byte);

    /// <summary>
    /// 将基本类型转换为 LangValueType
    /// </summary>
    internal static void ConvertToLangValueType(ILGenerator ilGenerator, Type type)
    {
        if (typeof(LangValueType).IsAssignableFrom(type)) return;

        // 统一走运行期包装：IntLangValue/DoubleLangValue 等构造函数都带可选的
        // SourcePosition 参数，按单参数 GetConstructor 找不到；IlValueBridge.Wrap
        // 覆盖全部基础类型、集合、元组与原生对象。
        if (type.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, type);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Wrap))!);
    }

    /// <summary>
    /// 生成大于比较 IL 代码
    /// </summary>
    public static Type GenerateGreaterThan(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        // 获取操作数类型
        var gtLeftType = left?.Accept(new TypeInferenceVisitor(local));
        var gtRightType = right?.Accept(new TypeInferenceVisitor(local));
        RejectBooleanOrderingOperands(left, right, gtLeftType, gtRightType);
        RejectDistinctEnumOrdering(left, right, gtLeftType, gtRightType);
        if ((gtLeftType == typeof(object) && gtRightType == typeof(object)) ||
            IsObjectVsNumericComparison(gtLeftType, gtRightType))
        {
            EmitDynamicComparison(">", left, right, gtLeftType, gtRightType, ilGenerator, local);
            return typeof(bool);
        }


        // 检查是否是 LangObject（IL 模式的自定义类）运算符重载
        if (gtLeftType != null && typeof(LangObject).IsAssignableFrom(gtLeftType))
        {
            // 生成调用 _gt 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数是值类型，需要装箱
            if (gtRightType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, gtRightType);
            }

            // 调用 _gt 方法: LangObject._gt(object)
            var gtMethod = typeof(LangObject).GetMethod("_gt")!;
            ilGenerator.Emit(OpCodes.Callvirt, gtMethod);
            return typeof(bool);
        }

        // 语言值（LangValueType / AnyLangValue）走语言层比较方法
        if (gtLeftType is not null && typeof(LangValueType).IsAssignableFrom(gtLeftType))
        {
            // 生成调用 Greater 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (gtRightType != null && !typeof(LangValueType).IsAssignableFrom(gtRightType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, gtRightType);
            }

            // 调用 Greater 方法: AnyLangValue.Greater(LangValueType)
            var greaterMethod = typeof(LangValueType).GetMethod("Greater", [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, greaterMethod);
            return typeof(bool);
        }

        if (TryEmitLanguageOrdering(">", left, right, gtLeftType, gtRightType, ilGenerator, local))
        {
            return typeof(bool);
        }

        // 处理 ForIn 循环中变量的特殊情况（object vs int）
        if (IsObjectVsNumericComparison(gtLeftType, gtRightType))
        {
            // 按位置装箱：数值在左侧时必须先装箱左操作数
            EmitBoxedOperands(left, right, gtLeftType, gtRightType, ilGenerator, local);

            // 使用 IComparable.CompareTo 方法进行比较
            var compareToMethod = typeof(IComparable).GetMethod("CompareTo", [typeof(object)])!;
            ilGenerator.Emit(OpCodes.Callvirt, compareToMethod);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Cgt);
        }
        else
        {
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            EmitNumericPromotion(ilGenerator, gtLeftType, gtRightType);
            ilGenerator.Emit(OpCodes.Cgt);
        }

        return typeof(bool);
    }

    /// <summary>
    /// 生成小于比较 IL 代码
    /// </summary>
    public static Type GenerateLessThan(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        // 获取操作数类型
        var ltLeftType = left?.Accept(new TypeInferenceVisitor(local));
        var ltRightType = right?.Accept(new TypeInferenceVisitor(local));
        RejectBooleanOrderingOperands(left, right, ltLeftType, ltRightType);
        RejectDistinctEnumOrdering(left, right, ltLeftType, ltRightType);
        if ((ltLeftType == typeof(object) && ltRightType == typeof(object)) ||
            IsObjectVsNumericComparison(ltLeftType, ltRightType))
        {
            EmitDynamicComparison("<", left, right, ltLeftType, ltRightType, ilGenerator, local);
            return typeof(bool);
        }


        // 检查是否是 LangObject（IL 模式的自定义类）运算符重载
        if (ltLeftType != null && typeof(LangObject).IsAssignableFrom(ltLeftType))
        {
            // 生成调用 _lt 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数是值类型，需要装箱
            if (ltRightType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, ltRightType);
            }

            // 调用 _lt 方法: LangObject._lt(object)
            var ltMethod = typeof(LangObject).GetMethod("_lt")!;
            ilGenerator.Emit(OpCodes.Callvirt, ltMethod);
            return typeof(bool);
        }

        // 语言值（LangValueType / AnyLangValue）走语言层比较方法
        if (ltLeftType is not null && typeof(LangValueType).IsAssignableFrom(ltLeftType))
        {
            // 生成调用 Less 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (ltRightType != null && !typeof(LangValueType).IsAssignableFrom(ltRightType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, ltRightType);
            }

            // 调用 Less 方法: AnyLangValue.Less(LangValueType)
            var lessMethod = typeof(LangValueType).GetMethod("Less", [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, lessMethod);
            return typeof(bool);
        }

        if (TryEmitLanguageOrdering("<", left, right, ltLeftType, ltRightType, ilGenerator, local))
        {
            return typeof(bool);
        }

        // 处理 ForIn 循环中变量的特殊情况（object vs int）
        if (IsObjectVsNumericComparison(ltLeftType, ltRightType))
        {
            // 按位置装箱：数值在左侧时必须先装箱左操作数
            EmitBoxedOperands(left, right, ltLeftType, ltRightType, ilGenerator, local);

            // 使用 IComparable.CompareTo 方法进行比较
            var compareToMethod = typeof(IComparable).GetMethod("CompareTo", [typeof(object)])!;
            ilGenerator.Emit(OpCodes.Callvirt, compareToMethod);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Clt);
        }
        else
        {
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            EmitNumericPromotion(ilGenerator, ltLeftType, ltRightType);
            ilGenerator.Emit(OpCodes.Clt);
        }

        return typeof(bool);
    }

    /// <summary>
    /// 生成等于比较 IL 代码
    /// </summary>
    public static Type GenerateEquals(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        // 获取操作数类型
        var leftOpType = left?.Accept(new TypeInferenceVisitor(local));
        var rightOpType = right?.Accept(new TypeInferenceVisitor(local));

        // 不同枚举类型之间恒不相等（与解释器/VM 的 EnumLangValue.Equal 一致）
        if (AreDistinctEnums(leftOpType, rightOpType))
        {
            EmitDiscardedOperands(left, right, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            return typeof(bool);
        }

        // 检查是否是 LangObject（IL 模式的自定义类）运算符重载
        if (leftOpType != null && typeof(LangObject).IsAssignableFrom(leftOpType))
        {
            // 通过 SafeEquals 保证 left/right 为 null 时与解释器/VM 语义一致
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            if (rightOpType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, rightOpType);
            }

            var safeEqualsMethod = typeof(LangObject).GetMethod(nameof(LangObject.SafeEquals))!;
            ilGenerator.Emit(OpCodes.Call, safeEqualsMethod);
            return typeof(bool);
        }

        // 语言值（LangValueType / AnyLangValue）走语言层比较方法
        if (leftOpType is not null && typeof(LangValueType).IsAssignableFrom(leftOpType))
        {
            // 生成调用 Equals 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (rightOpType != null && !typeof(LangValueType).IsAssignableFrom(rightOpType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, rightOpType);
            }

            // 调用语言层比较方法。必须用 Equal 而不是 Equals：
            // GetMethod("Equals", [LangValueType]) 会按可赋值规则绑定到
            // object.Equals(object)，而 StringLangValue 等只重写了 Equal，
            // 结果变成引用比较（"a".Repeat(1) == "a" 恒为 false）。
            var equalsMethod = typeof(LangValueType).GetMethod(
                nameof(LangValueType.Equal), [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, equalsMethod);
            return typeof(bool);
        }

        // 数组 / 列表 / 字典按集合深度值相等（与解释器一致）；
        // object.Equals 与 ceq 在这里只会比较引用，内容相同也返回 false。
        if (Old8Lang.Runtime.LangCollectionEquality.IsCollectionType(leftOpType) ||
            Old8Lang.Runtime.LangCollectionEquality.IsCollectionType(rightOpType))
        {
            // DeepEquals 接收 object，值类型操作数（元组等）必须逐个装箱
            EmitBoxedOperands(left, right, leftOpType, rightOpType, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Runtime.LangCollectionEquality).GetMethod(
                    nameof(Old8Lang.Runtime.LangCollectionEquality.DeepEquals))!);
            return typeof(bool);
        }

        // 元组：CLR 的 ceq 对值类型元组会按位/未定义结果比较，
        // 会把 (1, 2) == (1, 3) 判成 true。改走语言层逐元素递归比较（与解释器一致）。
        if (IsValueTupleType(leftOpType) || IsValueTupleType(rightOpType))
        {
            EmitBoxedOperands(left, right, leftOpType, rightOpType, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.ValuesEqual))!);
            return typeof(bool);
        }

        // 如果都是字符串，使用字符串比较
        if (leftOpType == typeof(string) && rightOpType == typeof(string))
        {
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var equalsMethod = typeof(string).GetMethod("Equals", [typeof(string), typeof(string)])!;
            ilGenerator.Emit(OpCodes.Call, equalsMethod);
        }
        // 任一侧静态类型为 object：运行期按值比较（动态值可能是集合）
        else if (HasObjectOperand(leftOpType, rightOpType))
        {
            // 按位置装箱：值类型操作数必须各自装箱
            EmitBoxedOperands(left, right, leftOpType, rightOpType, ilGenerator, local);

            // 运行期动态值可能是集合，按集合深度相等；
            // 非集合值由 DeepEquals 内部退回动态相等（装箱枚举按 int32 比较）。
            var equalsMethod = typeof(Old8Lang.Runtime.LangCollectionEquality).GetMethod(
                nameof(Old8Lang.Runtime.LangCollectionEquality.DeepEquals))!;
            ilGenerator.Emit(OpCodes.Call, equalsMethod);
        }
        else
        {
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            EmitNumericPromotion(ilGenerator, leftOpType, rightOpType);
            // 其他类型使用 Ceq 指令
            ilGenerator.Emit(OpCodes.Ceq);
        }

        return typeof(bool);
    }

    /// <summary>
    /// 生成不等于比较 IL 代码
    /// </summary>
    public static Type GenerateNotEquals(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        var leftOpType = left?.Accept(new TypeInferenceVisitor(local));
        var rightOpType = right?.Accept(new TypeInferenceVisitor(local));

        // 不同枚举类型之间恒不相等（!= 恒为 true），与解释器/VM 一致
        if (AreDistinctEnums(leftOpType, rightOpType))
        {
            EmitDiscardedOperands(left, right, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            return typeof(bool);
        }

        if (leftOpType != null && typeof(LangObject).IsAssignableFrom(leftOpType))
        {
            // != 自动通过 !SafeEquals(left, right) 实现，与解释器/VM 语义一致
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (rightOpType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, rightOpType);
            }

            var safeEqualsMethod = typeof(LangObject).GetMethod(nameof(LangObject.SafeEquals))!;
            ilGenerator.Emit(OpCodes.Call, safeEqualsMethod);
        }
        else if (leftOpType is not null && typeof(LangValueType).IsAssignableFrom(leftOpType))
        {
            // 语言值走 Equal；否则 Ceq 只比较引用。
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (rightOpType != null && !typeof(LangValueType).IsAssignableFrom(rightOpType))
            {
                ConvertToLangValueType(ilGenerator, rightOpType);
            }

            var equalMethod = typeof(LangValueType).GetMethod(
                nameof(LangValueType.Equal), [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, equalMethod);
        }
        // 元组：与 == 同一套语言层逐元素比较，再取反。
        else if (IsValueTupleType(leftOpType) || IsValueTupleType(rightOpType))
        {
            EmitBoxedOperands(left, right, leftOpType, rightOpType, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.ValuesEqual))!);
        }
        // 数组 / 列表 / 字典按集合深度值相等（与解释器一致），末尾统一取反
        else if (Old8Lang.Runtime.LangCollectionEquality.IsCollectionType(leftOpType) ||
            Old8Lang.Runtime.LangCollectionEquality.IsCollectionType(rightOpType))
        {
            // DeepEquals 接收 object，值类型操作数（元组等）必须逐个装箱
            EmitBoxedOperands(left, right, leftOpType, rightOpType, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Runtime.LangCollectionEquality).GetMethod(
                    nameof(Old8Lang.Runtime.LangCollectionEquality.DeepEquals))!);
        }
        // 字符串按值比较，否则 Ceq 只比较引用
        else if (leftOpType == typeof(string) && rightOpType == typeof(string))
        {
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var equalsMethod = typeof(string).GetMethod("Equals", [typeof(string), typeof(string)])!;
            ilGenerator.Emit(OpCodes.Call, equalsMethod);
        }
        // 任一侧静态类型为 object：运行期按值比较；动态值可能是集合，
        // 非集合值由 DeepEquals 内部退回动态相等（装箱枚举按 int32 比较）。
        else if (HasObjectOperand(leftOpType, rightOpType))
        {
            EmitBoxedOperands(left, right, leftOpType, rightOpType, ilGenerator, local);
            var equalsMethod = typeof(Old8Lang.Runtime.LangCollectionEquality).GetMethod(
                nameof(Old8Lang.Runtime.LangCollectionEquality.DeepEquals))!;
            ilGenerator.Emit(OpCodes.Call, equalsMethod);
        }
        else
        {
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            EmitNumericPromotion(ilGenerator, leftOpType, rightOpType);
            ilGenerator.Emit(OpCodes.Ceq);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        ilGenerator.Emit(OpCodes.Xor);
        return typeof(bool);
    }

    /// <summary>
    /// 生成小于等于比较 IL 代码
    /// 实现方式：!(left > right)
    /// </summary>
    public static Type GenerateLessThanEquals(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        // 获取操作数类型
        var leftType = left?.Accept(new TypeInferenceVisitor(local));
        var rightType = right?.Accept(new TypeInferenceVisitor(local));

        RejectBooleanOrderingOperands(left, right, leftType, rightType);
        RejectDistinctEnumOrdering(left, right, leftType, rightType);
        if ((leftType == typeof(object) && rightType == typeof(object)) ||
            IsObjectVsNumericComparison(leftType, rightType))
        {
            EmitDynamicComparison("<=", left, right, leftType, rightType, ilGenerator, local);
            return typeof(bool);
        }


        // 检查是否是 LangObject（IL 模式的自定义类）运算符重载
        if (leftType != null && typeof(LangObject).IsAssignableFrom(leftType))
        {
            // 生成调用 _le 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数是值类型，需要装箱
            if (rightType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, rightType);
            }

            // 调用 _le 方法: LangObject._le(object)
            var leMethod = typeof(LangObject).GetMethod("_le")!;
            ilGenerator.Emit(OpCodes.Callvirt, leMethod);
            return typeof(bool);
        }

        // 语言值（LangValueType / AnyLangValue）走语言层比较方法
        if (leftType is not null && typeof(LangValueType).IsAssignableFrom(leftType))
        {
            // 生成调用 LessEqual 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (rightType != null && !typeof(LangValueType).IsAssignableFrom(rightType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, rightType);
            }

            // 调用 LessEqual 方法: AnyLangValue.LessEqual(LangValueType)
            var lessEqualMethod = typeof(LangValueType).GetMethod("LessEqual", [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, lessEqualMethod);
            return typeof(bool);
        }

        // object 与 int 混用（如未注解的函数参数）：装箱后按 IComparable 比较
        if (IsObjectVsNumericComparison(leftType, rightType))
        {
            // 按位置装箱：数值在左侧时必须先装箱左操作数
            EmitBoxedOperands(left, right, leftType, rightType, ilGenerator, local);
            var compareToMethod = typeof(IComparable).GetMethod("CompareTo", [typeof(object)])!;
            ilGenerator.Emit(OpCodes.Callvirt, compareToMethod);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Cgt);
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Xor);
            return typeof(bool);
        }

        if (TryEmitLanguageOrdering("<=", left, right, leftType, rightType, ilGenerator, local))
        {
            return typeof(bool);
        }

        left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        EmitNumericPromotion(ilGenerator, leftType, rightType);
        ilGenerator.Emit(OpCodes.Cgt);
        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        ilGenerator.Emit(OpCodes.Xor);
        return typeof(bool);
    }

    /// <summary>
    /// 生成大于等于比较 IL 代码
    /// 实现方式：!(left &lt; right)
    /// </summary>
    public static Type GenerateGreaterThanEquals(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        // 获取操作数类型
        var leftType = left?.Accept(new TypeInferenceVisitor(local));
        var rightType = right?.Accept(new TypeInferenceVisitor(local));

        RejectBooleanOrderingOperands(left, right, leftType, rightType);
        RejectDistinctEnumOrdering(left, right, leftType, rightType);
        if ((leftType == typeof(object) && rightType == typeof(object)) ||
            IsObjectVsNumericComparison(leftType, rightType))
        {
            EmitDynamicComparison(">=", left, right, leftType, rightType, ilGenerator, local);
            return typeof(bool);
        }


        // 检查是否是 LangObject（IL 模式的自定义类）运算符重载
        if (leftType != null && typeof(LangObject).IsAssignableFrom(leftType))
        {
            // 生成调用 _ge 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数是值类型，需要装箱
            if (rightType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, rightType);
            }

            // 调用 _ge 方法: LangObject._ge(object)
            var geMethod = typeof(LangObject).GetMethod("_ge")!;
            ilGenerator.Emit(OpCodes.Callvirt, geMethod);
            return typeof(bool);
        }

        // 语言值（LangValueType / AnyLangValue）走语言层比较方法
        if (leftType is not null && typeof(LangValueType).IsAssignableFrom(leftType))
        {
            // 生成调用 GreaterEqual 方法的 IL 代码
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 如果右操作数不是 LangValueType，需要装箱
            if (rightType != null && !typeof(LangValueType).IsAssignableFrom(rightType))
            {
                // 将基本类型转换为 LangValueType
                ConvertToLangValueType(ilGenerator, rightType);
            }

            // 调用 GreaterEqual 方法: AnyLangValue.GreaterEqual(LangValueType)
            var greaterEqualMethod = typeof(LangValueType).GetMethod("GreaterEqual", [typeof(LangValueType)])!;
            ilGenerator.Emit(OpCodes.Callvirt, greaterEqualMethod);
            return typeof(bool);
        }

        // object 与 int 混用（如未注解的函数参数）：装箱后按 IComparable 比较
        if (IsObjectVsNumericComparison(leftType, rightType))
        {
            // 按位置装箱：数值在左侧时必须先装箱左操作数
            EmitBoxedOperands(left, right, leftType, rightType, ilGenerator, local);
            var compareToMethod = typeof(IComparable).GetMethod("CompareTo", [typeof(object)])!;
            ilGenerator.Emit(OpCodes.Callvirt, compareToMethod);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Clt);
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Xor);
            return typeof(bool);
        }

        if (TryEmitLanguageOrdering(">=", left, right, leftType, rightType, ilGenerator, local))
        {
            return typeof(bool);
        }

        left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        EmitNumericPromotion(ilGenerator, leftType, rightType);
        ilGenerator.Emit(OpCodes.Clt);
        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        ilGenerator.Emit(OpCodes.Xor);
        return typeof(bool);
    }

    /// <summary>
    /// 两个操作数是否属于不同的枚举类型。
    /// </summary>
    /// <remarks>
    /// IL 里枚举按 int32 承载，直接 ceq 会把 <c>First.A == Second.B</c>（值都为 1）判成 true。
    /// 解释器与虚拟机对跨枚举相等恒为 false、大小比较抛 INVALID_OPERATION_ERROR。
    /// </remarks>
    private static bool AreDistinctEnums(Type? leftType, Type? rightType) =>
        leftType is { IsEnum: true } && rightType is { IsEnum: true } && leftType != rightType;

    /// <summary>
    /// 求值并丢弃两个操作数（保留副作用），再压入比较结果用的常量。
    /// </summary>
    private static void EmitDiscardedOperands(
        LangExpression? left, LangExpression? right, ILGenerator ilGenerator, LocalManager local)
    {
        left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        ilGenerator.Emit(OpCodes.Pop);
        right?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        ilGenerator.Emit(OpCodes.Pop);
    }

    /// <summary>
    /// 跨枚举类型的大小比较直接报错，与解释器/虚拟机的 INVALID_OPERATION_ERROR 一致。
    /// </summary>
    private static void RejectDistinctEnumOrdering(
        LangExpression? left, LangExpression? right, Type? leftType, Type? rightType)
    {
        if (!AreDistinctEnums(leftType, rightType))
        {
            return;
        }

        throw new InvalidOperationError(
            left ?? right ?? throw new InvalidOperationException("跨枚举比较缺少操作数位置"),
            $"不能比较不同枚举类型 '{leftType!.Name}' 和 '{rightType!.Name}'");
    }

    /// <summary>
    /// 大小比较（&lt; / &gt; / &lt;= / &gt;=）拒绝布尔操作数。
    /// </summary>
    /// <remarks>
    /// 解释器与虚拟机的 BoolLangValue 没有重写大小比较，`true &gt; false` 会报
    /// INVALID_OPERATION_ERROR；IL 之前把 bool 当 int32 用 Clt/Cgt 比较，`a &lt; b &lt; c`
    /// 甚至静默得到 true。这里在编译期直接报错，避免静默错误结果。
    /// </remarks>
    private static void RejectBooleanOrderingOperands(
        LangExpression? left, LangExpression? right, Type? leftType, Type? rightType)
    {
        if (leftType is null && rightType is null) return;
        if (leftType == typeof(bool) || rightType == typeof(bool) ||
            leftType == typeof(BoolLangValue) || rightType == typeof(BoolLangValue))
        {
            throw new InvalidOperationError(left ?? right!, "布尔值不支持大小比较");
        }
    }

    /// <summary>
    /// 发射两个静态类型为 object 的操作数的大小比较（运行期分派）。
    /// </summary>
    private static void EmitDynamicComparison(
        string op,
        LangExpression? left,
        LangExpression? right,
        Type? leftType,
        Type? rightType,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        ilGenerator.Emit(OpCodes.Ldstr, op);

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
            typeof(IlDynamicComparison).GetMethod(nameof(IlDynamicComparison.Evaluate))!);
    }
}
