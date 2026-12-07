using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>
/// 安全成员访问运算符（?.）IL 代码生成助手类
/// </summary>
/// <remarks>
/// 语义：接收者只求值一次；接收者为 null 时结果为 null，成员名与实参不参与求值；
/// 否则执行与普通点访问相同的成员访问/方法调用。
/// 非可空值类型接收者不可能为 null，等价普通点访问。
/// 结果规则与类型推断共用 <see cref="SafeMemberAccessTypeRules"/>：
/// 值类型成员结果装箱为 object，引用类型保留精确类型；void 结果保持 void。
/// 判空只用 brfalse（CLR 引用身份），不触发语言层的相等重载。
/// </remarks>
public static class SafeMemberAccessILHelper
{
    private static int _tempCounter;

    /// <summary>
    /// 生成安全成员访问运算符（?.）的IL代码
    /// </summary>
    /// <returns>表达式的 CLR 类型，规则与类型推断共用 <see cref="SafeMemberAccessTypeRules"/></returns>
    public static Type GenerateSafeMemberAccess(
        LangExpression left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Type? rightType,
        Operation operation)
    {
        var effectiveLeft = NullishCoalescingTypeRules.ComputeEffectiveOperandType(left, local, leftType);

        // this / super 永远不为 null：直接走普通点访问，保留 DotOperatorILHelper 的
        // TypeBuilder 类内调用与 super 父类非虚调用专用路径（快照成临时 LangId 会丢失这两条路径）。
        if (local.InClassEnv is not null &&
            (left is ThisExpression or SuperExpression or LangId { IdName: "this" }))
        {
            var directType = DotOperatorILHelper.GenerateDotOperator(
                left, right, ilGenerator, local, leftType, rightType, operation);
            return NormalizeResult(ilGenerator, directType);
        }

        // 非可空值类型接收者不能为 null：等价普通点访问，只按共享规则转换结果类型
        if (effectiveLeft is { IsValueType: true } && Nullable.GetUnderlyingType(effectiveLeft) is null)
        {
            var directType = DotOperatorILHelper.GenerateDotOperator(
                left, right, ilGenerator, local, effectiveLeft, rightType, operation);
            return NormalizeResult(ilGenerator, directType);
        }

        // 把接收者存入临时槽：非空分支与判空读同一份值，接收者只求值一次。
        // 引用类型保留精确槽类型以便复用强类型访问路径；可空值/未知类型用 object。
        var tempType = effectiveLeft is { IsValueType: false } ? effectiveLeft : typeof(object);
        var tempName = $"__o8_safe_recv_{Interlocked.Increment(ref _tempCounter)}";
        var temp = local.GetOrCreateLocalVar(ilGenerator, tempName, tempType);

        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (effectiveLeft is { IsValueType: true })
            ilGenerator.Emit(OpCodes.Box, effectiveLeft); // Nullable<T>：无值装箱后是 null 引用
        ilGenerator.Emit(OpCodes.Stloc, temp);

        var isNullLabel = ilGenerator.DefineLabel();
        var endLabel = ilGenerator.DefineLabel();

        ilGenerator.Emit(OpCodes.Ldloc, temp);
        ilGenerator.Emit(OpCodes.Brfalse, isNullLabel);

        // 非空分支：用临时槽作为接收者复用普通点访问，实参只在这里发射
        var receiverId = new LangId(tempName, position: left.Position);
        var bodyType = DotOperatorILHelper.GenerateDotOperator(
            receiverId, right, ilGenerator, local, tempType, rightType, operation);
        var resultType = NormalizeResult(ilGenerator, bodyType);
        ilGenerator.Emit(OpCodes.Br, endLabel);

        // null 分支：结果为 null；void 没有可承载的值，只保留控制流
        ilGenerator.MarkLabel(isNullLabel);
        if (resultType != typeof(void))
            ilGenerator.Emit(OpCodes.Ldnull);

        ilGenerator.MarkLabel(endLabel);
        local.RemoveLocalVar(tempName);
        return resultType;
    }

    private static Type NormalizeResult(ILGenerator ilGenerator, Type memberType)
    {
        if (memberType == typeof(void)) return typeof(void);
        if (!memberType.IsValueType) return memberType;

        ilGenerator.Emit(OpCodes.Box, memberType);
        return typeof(object);
    }
}
