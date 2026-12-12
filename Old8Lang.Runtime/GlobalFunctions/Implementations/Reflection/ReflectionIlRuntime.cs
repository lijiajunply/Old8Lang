using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;

namespace Old8Lang.GlobalFunctions.Implementations.Reflection;

/// <summary>
/// 反射全局函数的 IL 侧支持。
/// </summary>
/// <remarks>
/// 解释器与 VM 对「基元接收者」「非字符串类型名」都抛语言级错误，但 IL 侧原先直接把实参压栈后
/// <c>call</c> 到 <c>object</c>/<c>string</c> 形参，基元值（int32/double/bool 等）与形参类型不匹配，
/// 生成无效 IL（IL001，CLR 创建委托时才发现）。这里的入口先把值类型装箱再走运行期检查，
/// 让 IL 模式的错误码与解释器对齐。
/// </remarks>
public static class ReflectionIlRuntime
{
    private static readonly MethodInfo EnsureReceiverMethod =
        typeof(ReflectionIlRuntime).GetMethod(nameof(EnsureClassInstanceReceiver))!;

    private static readonly MethodInfo GetTypeInfoCheckedMethod =
        typeof(ReflectionIlRuntime).GetMethod(nameof(GetTypeInfoChecked))!;

    /// <summary>
    /// 接收者必须是类实例；基元值（IL 侧为装箱后的 CLR 值类型）与解释器一致报无效操作。
    /// </summary>
    public static object? EnsureClassInstanceReceiver(object? obj)
    {
        if (obj is not null && obj.GetType().IsValueType)
        {
            throw new InvalidOperationError(new SourcePosition(0, 0), "对象不是类实例");
        }

        return obj;
    }

    /// <summary>
    /// 类型名必须是字符串；其余实参与解释器一致报无效操作。
    /// </summary>
    public static DictionaryLangValue GetTypeInfoChecked(object? value)
    {
        if (value is not string typeName)
        {
            throw new InvalidOperationError(new SourcePosition(0, 0), "类型名必须是字符串");
        }

        return ReflectionHelper.GetTypeInfo(typeName);
    }

    /// <summary>
    /// 把实参编译为 <c>object</c> 形参：值类型显式装箱，引用类型原样入栈。
    /// </summary>
    internal static void EmitObjectArgument(LangExpression expression, ILGenerator ilGenerator, LocalManager local)
    {
        expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var type = expression.Accept(new TypeInferenceVisitor(local));
        if (type is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, type);
        }
    }

    /// <summary>
    /// 栈顶 <c>object</c> 接收者经类实例检查，不合格时抛语言错误。
    /// </summary>
    internal static void EmitEnsureClassInstanceReceiver(ILGenerator ilGenerator)
    {
        ilGenerator.Emit(OpCodes.Call, EnsureReceiverMethod);
    }

    /// <summary>
    /// 栈顶 <c>object</c> 实参经字符串检查后返回类型信息。
    /// </summary>
    internal static void EmitGetTypeInfoChecked(ILGenerator ilGenerator)
    {
        ilGenerator.Emit(OpCodes.Call, GetTypeInfoCheckedMethod);
    }
}
