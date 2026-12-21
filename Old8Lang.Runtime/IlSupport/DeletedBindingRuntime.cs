using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// IL 侧「已删除」绑定的运行期支持：删除标记的读写与读取检查。
/// </summary>
/// <remarks>
/// 对象槽（闭包环境数组、共享捕获单元、持久化全局字段、状态机字段）用单例标记占位；
/// 类型化局部变量与形参改用伴随有效性标志位，删除时清空值并置位，读取时检查。
/// </remarks>
public static class DeletedBindingRuntime
{
    /// <summary>删除标记单例字段。</summary>
    public static readonly FieldInfo SentinelField =
        typeof(DeletedLangValue).GetField(nameof(DeletedLangValue.Instance))!;

    private static readonly MethodInfo EnsureMethod =
        typeof(DeletedBindingRuntime).GetMethod(nameof(EnsureNotDeleted))!;

    private static readonly MethodInfo ThrowMethod =
        typeof(DeletedBindingRuntime).GetMethod(nameof(ThrowDeleted))!;

    private static readonly MethodInfo MarkGlobalDeletedMethod =
        typeof(DeletedBindingRuntime).GetMethod(nameof(MarkGlobalDeleted))!;

    /// <summary>读取对象槽后调用：命删除标记时抛出语言错误，否则原样返回。</summary>
    public static object? EnsureNotDeleted(object? value, string name)
    {
        if (ReferenceEquals(value, DeletedLangValue.Instance))
        {
            throw new VariableDeletedError(new SourcePosition(0, 0), name);
        }

        return value;
    }

    /// <summary>
    /// 持久化模式下删除顶层变量：字段已持有删除标记时报错（重复删除），
    /// 否则返回删除标记供字段存储。null 同时表示「尚未赋值」与「值为 null」，
    /// 沿用持久化模式既有的宽松语义。
    /// </summary>
    public static object MarkGlobalDeleted(object? current, string name)
    {
        if (ReferenceEquals(current, DeletedLangValue.Instance))
        {
            throw new VariableDeletedError(new SourcePosition(0, 0), name);
        }

        return DeletedLangValue.Instance;
    }

    /// <summary>生成「检查重复删除并返回删除标记」的 IL：栈顶旧值 + 名称 → 删除标记。</summary>
    public static void EmitBeginDeleteGlobal(ILGenerator il, string name)
    {
        il.Emit(OpCodes.Ldstr, name);
        il.Emit(OpCodes.Call, MarkGlobalDeletedMethod);
    }

    /// <summary>有效性标志位为 false 时抛出语言错误。</summary>
    public static VariableDeletedError ThrowDeleted(string name) =>
        throw new VariableDeletedError(new SourcePosition(0, 0), name);

    public static void EmitLoadSentinel(ILGenerator il) => il.Emit(OpCodes.Ldsfld, SentinelField);

    /// <summary>栈顶（object）经删除检查后仍为 object。</summary>
    public static void EmitEnsureNotDeleted(ILGenerator il, string name)
    {
        il.Emit(OpCodes.Ldstr, name);
        il.Emit(OpCodes.Call, EnsureMethod);
    }

    /// <summary>
    /// 生成「若标志位为假则抛出删除错误」的 IL；调用点直接抛异常，
    /// 用 <c>Throw</c>（而非 <c>Ret</c>）保持任意返回类型的栈平衡。
    /// </summary>
    public static void EmitThrowDeleted(ILGenerator il, string name)
    {
        il.Emit(OpCodes.Ldstr, name);
        il.Emit(OpCodes.Call, ThrowMethod);
        il.Emit(OpCodes.Throw);
    }
}
