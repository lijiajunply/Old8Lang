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

/// <summary>
/// 类型检查和转换 IL 代码生成助手类
/// </summary>
/// <remarks>
/// 该类负责生成类型检查（is、is not）和类型转换（as）运算符的IL代码。
///
/// 支持的运算符：
/// - AS (as): 安全类型转换，失败时返回默认值
/// - IS (is): 类型检查，检查值是否为指定类型
/// - IS NOT (is not): 否定类型检查，检查值是否不是指定类型
/// </remarks>
public static class TypeCheckILHelper
{
    private static readonly MethodInfo UnwrapMethod =
        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Unwrap), [typeof(LangValueType)])!;

    /// <summary>
    /// 类型名称到 .NET 类型的映射
    /// </summary>
    internal static readonly Dictionary<string, Type?> TypeNameMap = new()
    {
        { "int", typeof(int) },
        { "double", typeof(double) },
        { "string", typeof(string) },
        { "bool", typeof(bool) },
        { "char", typeof(char) },
        { "list", typeof(List<object>) },
        { "array", typeof(object[]) },
        { "dictionary", typeof(Dictionary<object, object>) },
        { "null", null } // null 类型特殊处理
    };

    /// <summary>
    /// 根据类型名称获取对应的 .NET 类型
    /// </summary>
    /// <param name="typeName">类型名称（Old8Lang类型名）</param>
    /// <returns>.NET 类型，如果是 null 或未识别的自定义类型则返回 null</returns>
    internal static Type? GetTargetType(string typeName)
    {
        return TypeNameMap.GetValueOrDefault(typeName);
    }

    /// <summary>
    /// 生成类型转换运算符（as）的IL代码
    /// </summary>
    /// <param name="left">左操作数表达式（要转换的值）</param>
    /// <param name="right">右操作数表达式（目标类型标识符）</param>
    /// <param name="ilGenerator">IL指令生成器</param>
    /// <param name="local">局部变量管理器</param>
    /// <param name="leftType">左操作数的类型</param>
    /// <param name="operation">操作表达式（用于错误报告）</param>
    /// <returns>转换后的类型</returns>
    /// <remarks>
    /// as 运算符执行安全类型转换：
    /// - 如果右侧是 LangId，提取类型名称并转换为 .NET 类型
    /// - 使用 TypeConversion.GenerateTypeConversionIl 生成实际的转换IL代码
    /// - 如果转换失败，通常返回默认值（由 TypeConversion 处理）
    ///
    /// IL代码结构：
    /// <code>
    /// [加载左侧值]
    /// [调用 TypeConversion.GenerateTypeConversionIl 生成转换指令]
    /// </code>
    /// </remarks>
    public static Type GenerateAsOperator(
        LangExpression left,
        LangExpression right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Operation operation)
    {
        // 处理类型转换操作：left as right
        // 右侧应该是一个类型标识符，如 int, double, string 等
        // `left as Container<int>`：运行时不保留实现处的泛型实参，
        // 按接口名 Container 判定（与 `implements Container` 的语义兼容）。
        if (right is GenericInstanceExpression { BaseExpression: LangId genericBaseId } &&
            IsInterfaceTypeName(local, genericBaseId.IdName))
        {
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            EmitInterfaceCast(ilGenerator, leftType, genericBaseId.IdName);
            return typeof(object);
        }

        // 非接口的泛型实参目标（如 `x as Box<int>`）：运行期不保留实参信息，安全转换失败，
        // 与解释器一致返回 null（此前 IL 直接把原值当作结果返回）。
        if (right is GenericInstanceExpression)
        {
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Pop);
            ilGenerator.Emit(OpCodes.Ldnull);
            return typeof(object);
        }

        if (right is LangId rightLangId)
        {
            var typeName = rightLangId.IdName;
            // 加载左侧值
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 优先检查是否为当前作用域中定义的用户自定义类
            var builtinTargetType = GetTargetType(typeName);

            // 泛型接口不会生成 CLR 类型（只登记在 GenericClasses），ClassVar 里查不到；
            // 只要名字与已声明接口匹配，就按类元数据登记做安全转换。
            if (builtinTargetType is null && IsInterfaceTypeName(local, typeName))
            {
                EmitInterfaceCast(ilGenerator, leftType, typeName);
                return typeof(object);
            }

            if (builtinTargetType is null &&
                local.ClassVar.TryGetValue(typeName, out var customClassType))
            {
                // 枚举的 as 是安全转换：来源不是同枚举时返回 null（object），不能对 null 做拆箱。
                if (customClassType.IsEnum && leftType != customClassType)
                {
                    ilGenerator.Emit(OpCodes.Pop);
                    ilGenerator.Emit(OpCodes.Ldnull);
                    return typeof(object);
                }

                // 接口在 IL 里没有进入类的 CLR 继承关系，castclass 必然失败；
                // 按类元数据登记判断，实现则原样返回实例、否则返回 null（与解释器一致）。
                if (leftType is { IsValueType: true })
                {
                    ilGenerator.Emit(OpCodes.Box, leftType);
                }

                ilGenerator.Emit(OpCodes.Ldtoken, customClassType);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlConversionHelper).GetMethod(nameof(IlConversionHelper.ConvertToClass))!);

                if (customClassType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, customClassType);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Castclass, customClassType);
                }

                return customClassType;
            }

            // 根据类型名称生成转换指令
            var targetType = builtinTargetType ?? typeof(object);

            // 静态类型为 object：运行期可能是字符串/数字，走解释器 Converse 语义，
            // 不能直接 unbox.any（`"1" as int` 会 InvalidCastException）。
            if (leftType == typeof(object) || leftType == typeof(string) ||
                leftType == typeof(LangValueType))
            {
                if (leftType == typeof(LangValueType))
                {
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Unwrap))!);
                }

                ilGenerator.Emit(OpCodes.Ldstr, typeName);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlConversionHelper).GetMethod(nameof(IlConversionHelper.ConvertTo))!);

                if (targetType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, targetType);
                }
                else if (targetType != typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Castclass, targetType);
                }

                return targetType;
            }

            // 确保leftType不为null
            leftType ??= typeof(object);

            // 特殊处理：List<T> as array 应该返回 T[] 而不是 object[]
            if (typeName == "array" &&
                leftType.IsGenericType &&
                leftType.GetGenericTypeDefinition() == typeof(List<>))
            {
                // 获取List的元素类型
                var elementType = leftType.GetGenericArguments()[0];
                var arrayType = elementType.MakeArrayType();

                // 统一处理类型转换
                TypeConversion.GenerateTypeConversionIl(ilGenerator, leftType, targetType, operation);

                // 返回实际的数组类型
                return arrayType;
            }

            // 统一处理类型转换
            TypeConversion.GenerateTypeConversionIl(ilGenerator, leftType, targetType, operation);

            return targetType;
        }

        // 非LangId类型，返回object类型
        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        return typeof(object);
    }

    /// <summary>
    /// 生成类型检查运算符（is）的IL代码
    /// </summary>
    /// <param name="left">左操作数表达式（要检查的值）</param>
    /// <param name="right">右操作数表达式（目标类型标识符）</param>
    /// <param name="ilGenerator">IL指令生成器</param>
    /// <param name="local">局部变量管理器</param>
    /// <param name="leftType">左操作数的类型</param>
    /// <returns>检查结果的类型（bool）</returns>
    /// <remarks>
    /// is 运算符检查值是否为指定类型：
    /// - 对于 null 类型：检查值是否为 null
    /// - 对于值类型：使用 isinst 指令检查是否是装箱后的该类型
    /// - 对于引用类型：直接使用 isinst 指令
    ///
    /// IL代码结构（引用类型）：
    /// <code>
    /// [加载左侧值]
    /// isinst targetType    // 尝试转换为目标类型，失败返回 null
    /// ldnull
    /// cgt.un               // 比较是否不为 null (即转换成功)
    /// </code>
    ///
    /// IL代码结构（值类型）：
    /// <code>
    /// [加载左侧值]
    /// isinst object        // 检查是否为 object
    /// dup
    /// brfalse isValueTypeLabel
    /// pop
    /// [重新加载左侧值]
    /// isinst targetType
    /// ldnull
    /// cgt.un
    /// br endLabel
    /// isValueTypeLabel:
    /// pop
    /// ldc.i4.0             // false
    /// endLabel:
    /// </code>
    /// </remarks>
    public static Type GenerateIsOperator(
        LangExpression left,
        LangExpression right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType)
    {
        // 处理类型检查操作：left is right
        // 右侧应该是一个类型标识符，如 int, double, string 等
        if (IsNullLiteralOperand(right))
        {
            // null 字面量不是 LangId，按语言 null 身份判定；值类型装箱后恒不为 null。
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (leftType == typeof(LangValueType))
            {
                // 语言层包装持有 NullLangValue 时引用不为 null，必须取出底层原生值再判定。
                ilGenerator.Emit(OpCodes.Call, UnwrapMethod);
            }
            else if (leftType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, leftType);
            }

            ilGenerator.Emit(OpCodes.Ldnull);
            ilGenerator.Emit(OpCodes.Ceq);
            return typeof(bool);
        }

        // `left is Container<int>`：运行时不保留实现处的泛型实参，
        // 按接口名 Container 判定（与 `implements Container` 的语义兼容）。
        if (right is GenericInstanceExpression { BaseExpression: LangId genericBaseId } &&
            IsInterfaceTypeName(local, genericBaseId.IdName))
        {
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            GenerateInterfaceCheck(ilGenerator, leftType, genericBaseId.IdName, isNegated: false);
            return typeof(bool);
        }

        if (right is LangId rightLangId)
        {
            var typeName = rightLangId.IdName;
            var targetType = GetTargetType(typeName) ?? local.ClassVar.GetValueOrDefault(typeName);

            // 加载左侧值
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            if (targetType is null && typeName == "null")
            {
                // 检查是否为 null
                ilGenerator.Emit(OpCodes.Ldnull);
                ilGenerator.Emit(OpCodes.Ceq);
            }
            else if (targetType is null && IsInterfaceTypeName(local, typeName))
            {
                // 泛型接口只登记在 GenericClasses、没有 CLR 类型，同样按类元数据登记判断。
                GenerateInterfaceCheck(ilGenerator, leftType, typeName, isNegated: false);
            }
            else if (targetType is { IsInterface: true })
            {
                // 接口不在 CLR 继承链上：按类元数据登记判断（见 IlInterfaceRegistry）。
                GenerateInterfaceCheck(ilGenerator, leftType, typeName, isNegated: false);
            }
            else if (targetType is not null)
            {
                GenerateTypeCheck(left, ilGenerator, local, leftType, targetType, isNegated: false);
            }
            else
            {
                // 对于自定义类型，暂不支持，返回 false
                ilGenerator.Emit(OpCodes.Pop); // 弹出左侧值
                ilGenerator.Emit(OpCodes.Ldc_I4_0); // false
            }

            return typeof(bool);
        }

        // 非LangId类型，返回false
        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        return typeof(bool);
    }

    /// <summary>
    /// 生成否定类型检查运算符（is not）的IL代码
    /// </summary>
    /// <param name="left">左操作数表达式（要检查的值）</param>
    /// <param name="right">右操作数表达式（目标类型标识符）</param>
    /// <param name="ilGenerator">IL指令生成器</param>
    /// <param name="local">局部变量管理器</param>
    /// <param name="leftType">左操作数的类型</param>
    /// <returns>检查结果的类型（bool）</returns>
    /// <remarks>
    /// is not 运算符检查值是否不是指定类型：
    /// - 对于 null 类型：检查值是否不为 null
    /// - 对于其他类型：执行 is 检查后取反
    ///
    /// IL代码结构（在 is 检查的基础上）：
    /// <code>
    /// [is 运算符的IL代码]
    /// ldc.i4.1             // 加载 true
    /// xor                  // 异或取反
    /// </code>
    /// </remarks>
    public static Type GenerateIsNotOperator(
        LangExpression left,
        LangExpression right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType)
    {
        // 处理否定类型检查操作：left is not right
        // 右侧应该是一个类型标识符，如 int, double, string 等
        if (IsNullLiteralOperand(right))
        {
            // null 字面量不是 LangId：先做 null 身份判定，再取反。
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (leftType == typeof(LangValueType))
            {
                ilGenerator.Emit(OpCodes.Call, UnwrapMethod);
            }
            else if (leftType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, leftType);
            }

            ilGenerator.Emit(OpCodes.Ldnull);
            ilGenerator.Emit(OpCodes.Ceq);
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Xor);
            return typeof(bool);
        }

        // `left is not Container<int>`：同 is，按接口名判定后取反。
        if (right is GenericInstanceExpression { BaseExpression: LangId genericBaseId } &&
            IsInterfaceTypeName(local, genericBaseId.IdName))
        {
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            GenerateInterfaceCheck(ilGenerator, leftType, genericBaseId.IdName, isNegated: true);
            return typeof(bool);
        }

        if (right is LangId rightLangId)
        {
            var typeName = rightLangId.IdName;
            var targetType = GetTargetType(typeName) ?? local.ClassVar.GetValueOrDefault(typeName);

            // 加载左侧值
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            if (targetType is null && typeName == "null")
            {
                // 检查是否不为 null
                ilGenerator.Emit(OpCodes.Ldnull);
                ilGenerator.Emit(OpCodes.Ceq);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
                ilGenerator.Emit(OpCodes.Xor); // 取反
            }
            else if (targetType is null && IsInterfaceTypeName(local, typeName))
            {
                // 泛型接口只登记在 GenericClasses、没有 CLR 类型，同样按类元数据登记判断。
                GenerateInterfaceCheck(ilGenerator, leftType, typeName, isNegated: true);
            }
            else if (targetType is { IsInterface: true })
            {
                GenerateInterfaceCheck(ilGenerator, leftType, typeName, isNegated: true);
            }
            else if (targetType is not null)
            {
                GenerateTypeCheck(left, ilGenerator, local, leftType, targetType, isNegated: true);
            }
            else
            {
                // 对于自定义类型，暂不支持，返回 true (不是该类型)
                ilGenerator.Emit(OpCodes.Pop); // 弹出左侧值
                ilGenerator.Emit(OpCodes.Ldc_I4_1); // true
            }

            return typeof(bool);
        }

        // 非LangId类型，返回true
        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        return typeof(bool);
    }

    /// <summary>
    /// 生成接口类型检查的 IL：栈上的值已就绪，查询运行期登记的接口列表。
    /// </summary>
    /// <remarks>
    /// IL 模式生成的类没有实现 .NET 接口类型，<c>isinst</c> 恒为 false，
    /// 因此改用 <see cref="IlInterfaceRegistry.IsInstanceOf"/> 按类元数据判定。
    /// </remarks>
    internal static void GenerateInterfaceCheck(
        ILGenerator ilGenerator,
        Type? leftType,
        string typeName,
        bool isNegated)
    {
        if (leftType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, leftType);
        }

        ilGenerator.Emit(OpCodes.Ldstr, typeName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlInterfaceRegistry).GetMethod(nameof(IlInterfaceRegistry.IsInstanceOf))!);

        if (isNegated)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Xor); // 取反
        }
    }

    /// <summary>
    /// 名称是否指向当前编译上下文中声明的接口。
    /// </summary>
    /// <remarks>
    /// 非泛型接口生成了 CLR 类型并登记在 <see cref="LocalManager.ClassVar"/>；
    /// 泛型接口不生成类型，只登记在 <see cref="LocalManager.GenericClasses"/>，
    /// 两条来源都要查，否则 <c>x is Container</c>（接口带类型参数）在 IL 恒为 false。
    /// </remarks>
    private static bool IsInterfaceTypeName(LocalManager local, string typeName)
    {
        if (local.ClassVar.TryGetValue(typeName, out var knownType) && knownType.IsInterface)
        {
            return true;
        }

        return local.GenericClasses.TryGetValue(typeName, out var template) && template.IsInterface;
    }

    /// <summary>生成 <c>as</c> 的接口安全转换：实现则原实例，否则 null（栈上已加载左值）。</summary>
    private static void EmitInterfaceCast(ILGenerator ilGenerator, Type? leftType, string typeName)
    {
        if (leftType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, leftType);
        }

        ilGenerator.Emit(OpCodes.Ldstr, typeName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlInterfaceRegistry).GetMethod(nameof(IlInterfaceRegistry.CastTo))!);
    }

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
        return right is NullLangValue || right is ILiteralSyntax { Kind: LiteralKind.Null };
    }
}