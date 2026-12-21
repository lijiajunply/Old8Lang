using Old8Lang.InstanceMethods.Core;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime;
using System.Reflection;
using Old8Lang.Semantic;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// CompilerVisitor - 把表达式求值结果写入 IL 变量/字段/捕获槽。
/// 迁移自各节点上的 SetValueToIl 实现。
/// </summary>
public partial class CompilerVisitor
{
    /// <summary>
    /// 将表达式求值结果写入指定变量、参数、字段或闭包捕获槽。
    /// </summary>
    internal void EmitSetValueToIl(LangExpression expression, string idName, string? annotation = null)
    {
        switch (expression)
        {
            case AsyncGeneratorLangValue:
                throw new NotSupportedException("异步生成器不支持赋值操作");
            case GeneratorLangValue:
            case AsyncStreamLangValue:
                return;
            case ThreadLangValue:
            {
                var threadLocal = ilGenerator.DeclareLocal(typeof(ThreadLangValue));
                local.AddLocalVar(idName, threadLocal);
                ilGenerator.Emit(OpCodes.Stloc, threadLocal);
                return;
            }
            case VMThreadLangValue:
            {
                var vmThreadLocal = ilGenerator.DeclareLocal(typeof(VMThreadLangValue));
                local.AddLocalVar(idName, vmThreadLocal);
                ilGenerator.Emit(OpCodes.Stloc, vmThreadLocal);
                return;
            }
            case FuncLangValue func:
                RecordFunctionBindingAnnotation(idName, annotation);
                EmitFuncSetValueToIl(func, idName);
                return;
            case AsyncFuncLangValue asyncFunc:
                RecordFunctionBindingAnnotation(idName, annotation);
                EmitAsyncFuncSetValueToIl(asyncFunc, idName);
                return;
            case LambdaExpression lambda:
            {
                RecordFunctionBindingAnnotation(idName, annotation);
                var created = LambdaExpressionRuntimeFactory.Create(lambda);
                if (created is AsyncFuncLangValue asyncLambda)
                {
                    EmitAsyncFuncSetValueToIl(asyncLambda, idName);
                }
                else
                {
                    EmitFuncSetValueToIl((FuncLangValue)created, idName);
                }
                return;
            }
            case Operation operation:
                EmitOperationSetValueToIl(operation, idName, annotation);
                ForgetDelegateSignature(idName);
                return;
            default:
                EmitDefaultSetValueToIl(expression, idName, annotation);
                ForgetDelegateSignature(idName);
                return;
        }
    }

    private void RecordFunctionBindingAnnotation(string idName, string? annotation)
    {
        var declaredAnnotation = DeletionAnalysis.IsConstAnnotation(annotation)
            ? annotation!["const".Length..].Trim()
            : annotation;
        if (string.IsNullOrEmpty(declaredAnnotation))
        {
            return;
        }

        local.LocalVarAnnotations[idName] = declaredAnnotation;
        local.EmitMarkAnnotationActive(ilGenerator, idName);
    }

    private void ForgetDelegateSignature(string idName)
    {
        // RHS 先按原绑定求值；任意函数值/非 lambda 赋值之后不能沿用旧签名。
        local.LocalDelegateTypes.Remove(idName);
        local.LocalDelegateReturnTypes.Remove(idName);
    }

    /// <summary>
    /// 共享闭包环境的槽位类型在创建闭包时固定；后续赋入不同类型时，
    /// 把槽位拓宽到能同时承载旧值与新值的类型，并同步类型推断用的局部槽位。
    /// </summary>
    /// <remarks>
    /// 必须在 RHS 的 IL 发射完成之后再调用：提前改掉 <see cref="LocalManager.LocalVarTypes"/>
    /// 会让 RHS 内部的再次类型推断看到尚未写入的新类型。
    /// </remarks>
    private Type WidenSharedCapturedSlot(string idName, SharedCapturedLocal sharedCaptured, Type valueType)
    {
        if (sharedCaptured.Type == valueType)
        {
            return sharedCaptured.Type;
        }

        Type slotType;
        try
        {
            slotType = TypeUnifier.FindCommonType(sharedCaptured.Type, valueType);
        }
        catch (NotSupportedException)
        {
            // 尚未完成的类（TypeBuilder）不支持 IsAssignableFrom，按动态类型承载。
            slotType = typeof(object);
        }

        if (slotType is System.Reflection.Emit.TypeBuilder && local.IsInDynamicMethod)
        {
            slotType = typeof(object);
        }

        UpdateSharedCapturedSlotType(idName, sharedCaptured, slotType);
        return slotType;
    }

    private void UpdateSharedCapturedSlotType(string idName, SharedCapturedLocal sharedCaptured, Type slotType)
    {
        local.SharedCapturedLocals[idName] = sharedCaptured with { Type = slotType };
        local.LocalVarTypes[idName] = slotType;

        var sharedLocalVar = local.GetLocalVar(idName);
        if (sharedLocalVar is not null && sharedLocalVar.LocalType != slotType)
        {
            // 真实值保存在共享环境数组里，旧槽位不再承载状态；
            // 换一个新类型的槽位只是为了让后续类型推断与再次捕获读到的类型一致。
            local.RemoveLocalVar(idName);
            local.AddLocalVar(idName, ilGenerator.DeclareLocal(slotType));
        }
    }

    /// <summary>
    /// 动态（object）结果写入未定型的值类型槽位时，该槽位是否可以就地拓宽成 object。
    /// </summary>
    /// <remarks>
    /// 未注解变量是动态类型，可以持有 null。首赋值把槽位定成 int 后，再赋动态结果（可能为 null）
    /// 若按槽位类型收敛，null 会变成 0，后续 <c>y == null</c>、<c>typeof(y)</c> 与解释器/VM 不一致。
    /// 换槽位只在「已发射的代码不会再读旧槽」的位置安全：
    /// 分支体的汇合由 <see cref="ControlFlowTypeAnalyzer"/> 在分支之前预计算，循环头已发射的
    /// ldloc 仍指向旧槽，异步状态机字段同理，所以这三类位置保持原有的运行期收敛行为。
    /// </remarks>
    private bool CanWidenSlotToObject(Type exprType, string? annotation)
    {
        if (exprType != typeof(object)) return false;
        if (local.AsyncStateMachineGenerator is not null) return false;
        // 循环体 / 循环条件 / 迭代语句：循环头已发射的 ldloc 仍指向旧槽。
        if (local.ContinueLabel is not null) return false;
        // 只处理函数/脚本顶层的直线代码；分支体内改槽可能让另一条路径读到未写入的新槽。
        if (local.BlockDepth > 1) return false;
        // 非可空值类型注解固定了存储类型：null 由写槽守卫报 TYPE_ERROR，不放宽。
        return !PinsNonNullableValueTypeAnnotation(annotation);
    }

    /// <summary>注解是否是非可空值类型（固定存储类型，null 必须报 TYPE_ERROR）。</summary>
    private static bool PinsNonNullableValueTypeAnnotation(string? annotation)
    {
        var trimmed = annotation?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        if (DeletionAnalysis.IsConstAnnotation(trimmed))
            trimmed = trimmed["const".Length..].Trim();
        // 可空注解（int?）、联合与交叉注解都不固定为单一值类型。
        if (trimmed.EndsWith('?') || trimmed.Contains('|') || trimmed.Contains('&')) return false;
        return TryResolveScalarAnnotation(trimmed, out var declaredType) && declaredType.IsValueType;
    }

    /// <summary>
    /// 把值类型槽位拓宽成 object 槽位，并把栈顶的本次写入值存进新槽。
    /// 旧值已无未发射的读取者（见 <see cref="CanWidenSlotToObject"/>）。
    /// </summary>
    private void EmitWidenedObjectSlotStore(Type exprType, string idName, string effectiveAnnotation,
        bool needsNullGuard, bool skipWhenCleared)
    {
        var widenedSlot = ilGenerator.DeclareLocal(typeof(object));
        if (exprType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, exprType);
        }

        if (needsNullGuard)
        {
            EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
        }

        // 绑定替换放在右值求值之后：RHS 里对同名变量的读取仍走旧槽。
        local.RemoveLocalVar(idName);
        local.AddLocalVar(idName, widenedSlot);
        local.LocalVarTypes[idName] = typeof(object);
        ilGenerator.Emit(OpCodes.Stloc, widenedSlot);
        local.EmitMarkDeletionFlagValid(ilGenerator, idName);
    }

    /// <summary>
    /// 声明注解是否接受 null（G1）：引用类型与可空注解放行；非可空值类型与
    /// 编译期无法解析的类型名不接受，动态 null 写入必须在写槽前拒绝。
    /// </summary>
    private bool AcceptsNullByAnnotation(string annotation) =>
        TypeChecker.AcceptsNullAnnotation(annotation, name =>
            local.ClassVar.ContainsKey(name) ||
            local.GenericClasses.ContainsKey(name) ||
            local.GlobalStaticClasses.ContainsKey(name));

    /// <summary>
    /// 声明注解是否可解析（与解释器/VM 的声明点校验一致）：
    /// 内置类型、容器/函数类型、联合/交叉与已声明类/接口/枚举都可解析。
    /// </summary>
    private bool IsResolvableAnnotation(string annotation) =>
        TypeChecker.IsResolvableAnnotation(annotation, name =>
            local.ClassVar.ContainsKey(name) ||
            local.GenericClasses.ContainsKey(name) ||
            local.GlobalStaticClasses.ContainsKey(name));

    /// <summary>
    /// 泛型特化函数体内，声明注解里的类型参数要换成实际类型（T -> int）。
    /// 非特化上下文原样返回。
    /// </summary>
    private string? ResolveGenericAnnotation(string? annotation)
    {
        if (string.IsNullOrEmpty(annotation) || local.CurrentGenericTypeResolver is not { } resolver)
            return annotation;

        // const 只是只读标记，真正的类型约束在其后，替换时保留前缀
        if (DeletionAnalysis.IsConstAnnotation(annotation!))
        {
            var typePart = annotation.Length > "const".Length ? annotation["const".Length..].Trim() : "";
            return string.IsNullOrEmpty(typePart)
                ? annotation
                : "const " + resolver.ResolveAnnotation(typePart);
        }

        return resolver.ResolveAnnotation(annotation);
    }

    internal static ITypeInfo? ResolveAnnotationTypeInfo(string? annotation, LocalManager local)
    {
        if (string.IsNullOrWhiteSpace(annotation))
        {
            return null;
        }

        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["const".Length..].Trim();
        }

        if (trimmed.Length == 0)
        {
            return null;
        }

        return local.Interpreter?.TypeAnnotationManager?.GetTypeFamily().GetType(trimmed)
               ?? new PrimitiveTypeInfo(trimmed);
    }

    private static ITypeInfo ResolveAssignedLogicalType(
        LangExpression expression,
        LocalManager local,
        string? effectiveAnnotation)
    {
        var inferred = LogicalTypeResolver.Resolve(expression, local);
        if (string.IsNullOrWhiteSpace(effectiveAnnotation))
        {
            return inferred;
        }

        var normalized = effectiveAnnotation.Trim();
        if (normalized.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["const".Length..].Trim();
        }

        if (normalized.Contains('<') &&
            (inferred is AnyTypeInfo or VoidTypeInfo ||
             inferred.Name is "list" or "array" or "dict" or "dictionary" ||
             inferred.Name.Contains("<any>", StringComparison.Ordinal) ||
             inferred.Name.Contains("<void>", StringComparison.Ordinal)))
        {
            return ResolveAnnotationTypeInfo(normalized, local) ?? inferred;
        }

        return inferred;
    }
}

