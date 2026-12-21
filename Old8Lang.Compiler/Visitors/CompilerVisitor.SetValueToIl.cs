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

    private void EmitDefaultSetValueToIl(LangExpression expression, string idName, string? annotation = null)
    {
        var declaredAnnotation = DeletionAnalysis.IsConstAnnotation(annotation)
            ? annotation!["const".Length..].Trim()
            : annotation;
        if (!string.IsNullOrEmpty(declaredAnnotation))
        {
            local.LocalVarAnnotations[idName] = declaredAnnotation;
            // 带注解的显式声明重新启用注解：覆盖此前 del 造成的运行期清除。
            local.EmitMarkAnnotationActive(ilGenerator, idName);
        }

        var effectiveAnnotation = !string.IsNullOrEmpty(declaredAnnotation)
            ? declaredAnnotation
            : local.GetEffectiveLocalAnnotation(idName);
        // 无注解写入沿用绑定注解，但绑定可能已在运行期被 del 清除（死分支里的 del 不执行，因此不会清除）。
        var skipWhenCleared = string.IsNullOrEmpty(declaredAnnotation);
        bool NeedsNullGuard(Type valueType) =>
            valueType == typeof(object) && !AcceptsNullByAnnotation(effectiveAnnotation);

        if (local.TryGetSharedCapturedLocal(idName, out var sharedCaptured))
        {
            var sharedValueType = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            EmitAnnotatedWriteGuard(idName, effectiveAnnotation, sharedValueType, skipWhenCleared);
            local.ValidateType(sharedCaptured.Type, sharedValueType, expression.Position);

            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            expression.Accept(this);
            if (NeedsNullGuard(sharedValueType))
            {
                EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
            }

            // 写入值类型可能与创建闭包时的槽位类型不同（如 int 槽位改写 double）。
            // 必须先把共享槽位拓宽到能同时承载两者的类型，否则读取端仍按旧类型拆箱。
            var slotType = WidenSharedCapturedSlot(idName, sharedCaptured, sharedValueType);
            IlTypeCoercion.Emit(ilGenerator, sharedValueType, slotType);
            if (slotType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, slotType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
            return;
        }

        if (local.TryGetCapturedLocal(idName, out var captured))
        {
            var capturedValueType = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            EmitAnnotatedWriteGuard(idName, effectiveAnnotation, capturedValueType, skipWhenCleared);
            local.ValidateType(captured.Type, capturedValueType, expression.Position);

            if (captured.DirectField is { } directField)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
                expression.Accept(this);
                if (NeedsNullGuard(capturedValueType))
                {
                    EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
                }
                if (capturedValueType != directField.FieldType)
                {
                    IlTypeCoercion.Emit(ilGenerator, capturedValueType, directField.FieldType);
                }
                ilGenerator.Emit(OpCodes.Stfld, directField);
                return;
            }

            local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
            expression.Accept(this);
            if (NeedsNullGuard(capturedValueType))
            {
                EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
            }
            if (capturedValueType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, capturedValueType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
            return;
        }

        // 1. 检查是否为字段赋值 (在类的方法中，含沿父链继承的实例/静态字段)
        if (!local.LocalVar.ContainsKey(idName) && !local.ArgumentIndices.ContainsKey(idName) &&
            local.FieldVar.TryGetValue(idName, out var fieldInfo))
        {
            // 静态字段不属于实例：不能压 this，而是用 stsfld 写类型级存储。
            if (!fieldInfo.IsStatic)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
            }

            expression.Accept(this);

            var fieldValueType = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (fieldInfo.FieldType != fieldValueType)
            {
                if (fieldInfo.FieldType == typeof(object) && fieldValueType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, fieldValueType);
                }
                else if (fieldInfo.FieldType.IsValueType && fieldValueType == typeof(object))
                {
                    // G1：动态 null 写入非可空值类型字段时在拆箱前拒绝，不能用 CLR 默认值代替语言校验。
                    EmitAnnotatedNullGuard(idName, IlTypeErrors.TypeName(fieldInfo.FieldType));
                    ilGenerator.Emit(OpCodes.Unbox_Any, fieldInfo.FieldType);
                }
                else if (fieldInfo.FieldType.IsValueType &&
                         typeof(LangValueType).IsAssignableFrom(fieldValueType))
                {
                    // 语言值（如 "42".ToInt() 的 IntLangValue）写入原生类型字段：
                    // 先解包再 unbox，否则会把对象指针写进 int 字段。
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.UnwrapDynamic))!);
                    ilGenerator.Emit(OpCodes.Unbox_Any, fieldInfo.FieldType);
                }
                else
                {
                    // 引用类型字段的窄化写入（object -> string / 用户类）需要铸铁。
                    IlTypeCoercion.Emit(ilGenerator, fieldValueType, fieldInfo.FieldType);
                }
            }

            ilGenerator.Emit(fieldInfo.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld, fieldInfo);
            return;
        }

        // 2. 检查是否为函数参数赋值 (优化访问)
        if (local.ArgumentIndices.TryGetValue(idName, out var argIndex))
        {
            var targetType = local.LocalVarTypes.TryGetValue(idName, out var type) ? type : typeof(object);
            var argValueType = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(int);

            local.ValidateType(targetType, argValueType, expression.Position);

            // 参数被重新赋值后，分支里的窄化结论不再成立。
            var parameterLogicalType = LogicalTypeResolver.Resolve(expression, local);
            local.LogicalVarTypes[idName] = parameterLogicalType;
            if (local.NarrowedVarTypes.TryGetValue(idName, out var narrowedParameter) &&
                ClrTypeLowering.ToClrType(parameterLogicalType) != narrowedParameter)
            {
                local.NarrowedVarTypes.Remove(idName);
            }

            expression.Accept(this);
            // G1：动态值写回非可空值类型形参时，写槽前拒绝运行期 null，
            // 不能用拆箱崩溃（NRE）或 CLR 默认值代替语言校验。
            if (argValueType == typeof(object) &&
                targetType.IsValueType && Nullable.GetUnderlyingType(targetType) is null)
            {
                EmitAnnotatedNullGuard(idName, IlTypeErrors.TypeName(targetType));
            }

            // 形参槽位可能因可空值类型注解而降级为 object：值类型实参必须先装箱，
            // 否则会把 int 位模式直接写进引用槽。
            IlTypeCoercion.Emit(ilGenerator, argValueType, targetType);

            if (argIndex <= 255) ilGenerator.Emit(OpCodes.Starg_S, (byte)argIndex);
            else ilGenerator.Emit(OpCodes.Starg, argIndex);
            local.EmitMarkDeletionFlagValid(ilGenerator, idName);
            return;
        }

        // 3. 局部变量赋值处理
        var exprType = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(int);
        var valueType = exprType;

        // 无注解写入也持续遵守声明注解：注解与右值静态类型不兼容时在写槽前抛 TYPE_ERROR，
        // 与解释器/VM 的写入点校验一致，且不修改原槽位（恢复后变量保持原值）。
        EmitAnnotatedWriteGuard(idName, effectiveAnnotation, exprType, skipWhenCleared);

        var needsNullGuard = NeedsNullGuard(exprType);

        // 可空值类型注解（int? / bool? 等）没有 CLR 载体：局部槽位用 object 承载 null 与装箱值，
        // 与全局槽位、形参和返回值的物理表示一致。
        var annotatedStorageType = IlReturnTypeHelper.ResolveStorage(valueType, annotation);
        if (annotatedStorageType != valueType)
        {
            valueType = annotatedStorageType;
        }

        // catch 块会把捕获的异常赋给外层变量（类型可能与初始值不同，包括值类型变量）。
        // 这类变量的槽位一律用 object 承载：否则 catch 处的赋值会在编译期换掉槽位，
        // 成功路径上写入的值在后续读取时变成未初始化的 null。
        // 同理，可能被 `del` 的变量在删除后注解失效，可能重新绑定 null 等任意值，
        // 物理槽位必须是 object，否则 null 会被按值类型拆箱成默认值。
        if (local.CatchAssignedVariables.Contains(idName) || local.MayBeDeleted(idName))
        {
            valueType = typeof(object);
        }

        // 控制流汇合已经定下槽位类型时，赋值值先转换成该类型再写入，
        // 不能再按当前表达式的类型换槽位（换槽位会让其它分支写入的值丢失）。
        if (local.PrecomputedSlotTypes.TryGetValue(idName, out var precomputedSlotType) &&
            precomputedSlotType != typeof(void) &&
            !local.CatchAssignedVariables.Contains(idName) &&
            !local.MayBeDeleted(idName))
        {
            var slotVar = local.GetLocalVar(idName);
            if (slotVar is null || slotVar.LocalType == precomputedSlotType)
            {
                // 预计算槽位是值类型、右值却是动态 object 时不能收敛到值类型：
                // 对 null 拆箱会抛 NRE，非空动态值也会被转换成默认值。
                // 保留动态写入路径，由下面的槽位拓宽 / 运行期收敛处理。
                if (!(precomputedSlotType.IsValueType && exprType == typeof(object)))
                {
                    valueType = precomputedSlotType;
                    local.LocalVarTypes[idName] = precomputedSlotType;
                }
            }
        }

        // 记录逻辑类型（联合类型、集合元素类型）；显式注解为空集合提供更精确的元素类型。
        var logicalType = ResolveAssignedLogicalType(expression, local, effectiveAnnotation);
        local.LogicalVarTypes[idName] = logicalType;
        if (local.NarrowedVarTypes.TryGetValue(idName, out var narrowedType) &&
            ClrTypeLowering.ToClrType(logicalType) != narrowedType)
        {
            local.NarrowedVarTypes.Remove(idName);
        }

        if (local.LocalVarTypes.TryGetValue(idName, out var existingType))
        {
            if (local.ValidateType(existingType, valueType, expression.Position))
            {
                if (existingType != valueType && !local.StrictTypeChecking)
                {
                    local.LocalVarTypes[idName] = valueType;
                }
            }
        }
        else
        {
            local.LocalVarTypes[idName] = valueType;
        }

        var localVar = local.GetLocalVar(idName);
        var isNewLocal = localVar is null;
        if (localVar is not null)
        {
            if (localVar.LocalType != valueType)
            {
                // object 槽位天然能接收任何值：装箱后写入即可，不要换成新槽位，
                // 否则其它路径上已写入的值会丢失。
                if (localVar.LocalType == typeof(object))
                {
                    expression.Accept(this);
                    if (exprType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, exprType);
                    }

                    if (needsNullGuard) EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
                    ilGenerator.Emit(OpCodes.Stloc, localVar);
                    local.LocalVarTypes[idName] = typeof(object);
                    local.EmitMarkDeletionFlagValid(ilGenerator, idName);
                    return;
                }

                // 动态结果（object）写回具体类型槽：未注解变量允许持有 null，
                // 安全位置（直线代码）把槽位拓宽为 object，否则 null 会被收敛成默认值。
                if (valueType == typeof(object) && localVar.LocalType != typeof(object))
                {
                    if (expression is Operation add && TryEmitIntDynamicAdd(add, localVar))
                    {
                        local.LocalVarTypes[idName] = typeof(int);
                        local.EmitMarkDeletionFlagValid(ilGenerator, idName);
                        return;
                    }

                    if (CanWidenSlotToObject(exprType, effectiveAnnotation))
                    {
                        expression.Accept(this);
                        EmitWidenedObjectSlotStore(exprType, idName, effectiveAnnotation,
                            needsNullGuard, skipWhenCleared);
                        return;
                    }

                    expression.Accept(this);
                    if (exprType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, exprType);
                    }
                    if (needsNullGuard) EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
                    ilGenerator.Emit(OpCodes.Ldtoken, localVar.LocalType);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.CoerceDynamic))!);
                    if (localVar.LocalType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Unbox_Any, localVar.LocalType);
                    }
                    else
                    {
                        ilGenerator.Emit(OpCodes.Castclass, localVar.LocalType);
                    }

                    ilGenerator.Emit(OpCodes.Stloc, localVar);
                    local.LocalVarTypes[idName] = localVar.LocalType;
                    local.EmitMarkDeletionFlagValid(ilGenerator, idName);
                    return;
                }

                local.RemoveLocalVar(idName);
                localVar = ilGenerator.DeclareLocal(valueType);
                local.AddLocalVar(idName, localVar);
            }
        }

        if (isNewLocal)
        {
            // 先求值到不进入 LocalManager 的临时槽，避免 lambda 捕获尚未初始化的目标槽。
            var evaluatedValue = ilGenerator.DeclareLocal(valueType);
            expression.Accept(this);
            if (needsNullGuard) EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
            IlTypeCoercion.Emit(ilGenerator, exprType, valueType);
            ilGenerator.Emit(OpCodes.Stloc, evaluatedValue);

            localVar = ilGenerator.DeclareLocal(valueType);
            local.AddLocalVar(idName, localVar);
            ilGenerator.Emit(OpCodes.Ldloc, evaluatedValue);
            ilGenerator.Emit(OpCodes.Stloc, localVar);
            local.EmitMarkDeletionFlagValid(ilGenerator, idName);
            return;
        }

        expression.Accept(this);
        if (needsNullGuard) EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
        // 栈上值的静态类型（exprType）与槽位类型可能不同（汇合后的数值提升/装箱）
        IlTypeCoercion.Emit(ilGenerator, exprType, localVar!.LocalType);
        ilGenerator.Emit(OpCodes.Stloc, localVar);
        local.EmitMarkDeletionFlagValid(ilGenerator, idName);
    }

    /// <summary>
    /// 写槽前的运行期空值守卫（G1）：栈顶为被写入值，命中 null 时按注解抛 TYPE_ERROR。
    /// skipWhenAnnotationCleared 为 true 时，若该绑定的注解已在运行期被 del 清除则跳过守卫；
    /// 死分支里的 del 不执行，因此不会清除注解。
    /// </summary>
    private void EmitAnnotatedNullGuard(string idName, string annotation, bool skipWhenAnnotationCleared = false)
    {
        if (skipWhenAnnotationCleared && local.TryGetAnnotationClearedFlag(idName, out var clearedFlag))
        {
            var guardLabel = ilGenerator.DefineLabel();
            var doneLabel = ilGenerator.DefineLabel();
            ilGenerator.Emit(OpCodes.Ldloc, clearedFlag);
            ilGenerator.Emit(OpCodes.Brfalse, guardLabel);
            ilGenerator.Emit(OpCodes.Br, doneLabel);
            ilGenerator.MarkLabel(guardLabel);
            EmitAnnotatedNullGuardCore(idName, annotation);
            ilGenerator.MarkLabel(doneLabel);
            return;
        }

        EmitAnnotatedNullGuardCore(idName, annotation);
    }

    private void EmitAnnotatedNullGuardCore(string idName, string annotation)
    {
        ilGenerator.Emit(OpCodes.Dup);
        ilGenerator.Emit(OpCodes.Ldstr, idName);
        ilGenerator.Emit(OpCodes.Ldstr, annotation);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.GuardNonNullableValueTypeWrite))!);
    }

    /// <summary>
    /// 注解与右值静态类型是否确定不兼容（纯判定，不发射 IL）。
    /// </summary>
    /// <remarks>
    /// 只有标量/字符串注解参与静态判定：容器、自定义类与联合注解在 IL 里没有
    /// 一一对应的 CLR 载体，写回校验留给各自的专门路径；动态值（object）只做 G1 空值守卫。
    /// </remarks>
    private static bool IsAnnotatedWriteMismatch(string? annotation, Type? valueType)
    {
        if (valueType is null || valueType == typeof(object) || valueType == typeof(void))
            return false;
        if (typeof(LangValueType).IsAssignableFrom(valueType))
            return false;
        if (!TryResolveScalarAnnotation(annotation, out var declaredType))
            return false;

        return !IsTypeCompatibleForAssignment(declaredType, valueType);
    }

    /// <summary>
    /// 写槽前的注解类型守卫：绑定带可静态判定的注解、右值类型与注解不兼容时，
    /// 按声明注解抛 TYPE_ERROR（与解释器/VM 的写入点校验一致）；失败时不修改槽位。
    /// </summary>
    /// <param name="idName">写入目标绑定名</param>
    /// <param name="annotation">生效的声明注解</param>
    /// <param name="valueType">右值静态类型</param>
    /// <param name="skipWhenAnnotationCleared">注解已在运行期被 del 清除时跳过守卫</param>
    private void EmitAnnotatedWriteGuard(string idName, string annotation, Type? valueType,
        bool skipWhenAnnotationCleared = false)
    {
        if (!IsAnnotatedWriteMismatch(annotation, valueType)) return;

        if (skipWhenAnnotationCleared && local.TryGetAnnotationClearedFlag(idName, out var clearedFlag))
        {
            var guardLabel = ilGenerator.DefineLabel();
            var doneLabel = ilGenerator.DefineLabel();
            ilGenerator.Emit(OpCodes.Ldloc, clearedFlag);
            ilGenerator.Emit(OpCodes.Brfalse, guardLabel);
            ilGenerator.Emit(OpCodes.Br, doneLabel);
            ilGenerator.MarkLabel(guardLabel);
            EmitAnnotatedWriteGuardCore(idName, annotation, valueType!);
            ilGenerator.MarkLabel(doneLabel);
            return;
        }

        EmitAnnotatedWriteGuardCore(idName, annotation, valueType!);
    }

    private void EmitAnnotatedWriteGuardCore(string idName, string annotation, Type valueType)
    {
        ilGenerator.Emit(OpCodes.Ldstr, annotation);
        ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(valueType));
        ilGenerator.Emit(OpCodes.Ldstr, idName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowAssignmentMismatch))!);
        ilGenerator.Emit(OpCodes.Pop);
    }

    /// <summary>
    /// 把标量/字符串注解解析成 IL 里的 CLR 载体；容器、自定义类、联合与未知注解返回 false。
    /// </summary>
    private static bool TryResolveScalarAnnotation(string? annotation, out Type declaredType)
    {
        declaredType = typeof(object);
        var trimmed = annotation?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        if (DeletionAnalysis.IsConstAnnotation(trimmed))
            trimmed = trimmed["const".Length..].Trim();
        // 联合/交叉没有单一载体：不在此判定（避免把合法写入误判成类型不匹配）。
        if (trimmed.Contains('|') || trimmed.Contains('&')) return false;
        if (trimmed.EndsWith('?')) trimmed = trimmed[..^1].Trim();

        declaredType = trimmed.ToLowerInvariant() switch
        {
            "int" => typeof(int),
            "double" => typeof(double),
            "string" => typeof(string),
            "bool" => typeof(bool),
            "char" => typeof(char),
            "long" => typeof(long),
            "ulong" => typeof(ulong),
            "uint" => typeof(uint),
            "short" => typeof(short),
            "ushort" => typeof(ushort),
            "byte" => typeof(byte),
            "sbyte" => typeof(sbyte),
            "float" => typeof(float),
            "decimal" => typeof(decimal),
            _ => typeof(object)
        };
        return declaredType != typeof(object);
    }

    private bool TryEmitIntDynamicAdd(Operation operation, LocalBuilder target)
    {
        if (target.LocalType != typeof(int) ||
            operation is not { Opera: LangParser.LangTokenType.Plus, Left: not null, Right: not null })
            return false;

        var leftType = operation.Left.Accept(new TypeInferenceVisitor(local));
        var rightType = operation.Right.Accept(new TypeInferenceVisitor(local));
        string? helper = (leftType, rightType) switch
        {
            var (left, right) when left == typeof(int) && right == typeof(object) => nameof(IlDynamicArithmetic.AddIntObjectToInt),
            var (left, right) when left == typeof(object) && right == typeof(int) => nameof(IlDynamicArithmetic.AddObjectIntToInt),
            _ => null
        };
        if (helper is null) return false;

        // 两个操作数从左到右各求值一次；辅助器保留动态回退及溢出语义。
        operation.Left.Accept(this);
        operation.Right.Accept(this);
        ilGenerator.Emit(OpCodes.Call, typeof(IlDynamicArithmetic).GetMethod(helper)!);
        ilGenerator.Emit(OpCodes.Stloc, target);
        return true;
    }

    private void EmitOperationSetValueToIl(Operation operation, string idName, string? annotation = null)
    {
        // G1：运算/动态 RHS 与普通赋值共用同一绑定注解；声明后无注解写入也持续遵守。
        var declaredAnnotation = DeletionAnalysis.IsConstAnnotation(annotation)
            ? annotation!["const".Length..].Trim()
            : annotation;
        if (!string.IsNullOrEmpty(declaredAnnotation))
        {
            local.LocalVarAnnotations[idName] = declaredAnnotation;
            // 带注解的显式声明重新启用注解：覆盖此前 del 造成的运行期清除。
            local.EmitMarkAnnotationActive(ilGenerator, idName);
        }

        var effectiveAnnotation = !string.IsNullOrEmpty(declaredAnnotation)
            ? declaredAnnotation
            : local.GetEffectiveLocalAnnotation(idName);
        // 无注解写入沿用绑定注解，但绑定可能已在运行期被 del 清除（死分支里的 del 不执行，因此不会清除）。
        var skipWhenCleared = string.IsNullOrEmpty(declaredAnnotation);
        bool NeedsNullGuard(Type valueType) =>
            valueType == typeof(object) && !AcceptsNullByAnnotation(effectiveAnnotation);

        if (local.TryGetSharedCapturedLocal(idName, out var sharedCaptured))
        {
            var sharedValueType = operation.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            EmitAnnotatedWriteGuard(idName, effectiveAnnotation, sharedValueType, skipWhenCleared);
            local.ValidateType(sharedCaptured.Type, sharedValueType, operation.Position);

            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            operation.Accept(this);
            if (NeedsNullGuard(sharedValueType))
            {
                EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
            }

            var slotType = WidenSharedCapturedSlot(idName, sharedCaptured, sharedValueType);
            IlTypeCoercion.Emit(ilGenerator, sharedValueType, slotType);
            if (slotType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, slotType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
            return;
        }

        if (local.TryGetCapturedLocal(idName, out var captured))
        {
            var capturedValueType = operation.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            EmitAnnotatedWriteGuard(idName, effectiveAnnotation, capturedValueType, skipWhenCleared);
            local.ValidateType(captured.Type, capturedValueType, operation.Position);

            if (captured.DirectField is { } directField)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
                operation.Accept(this);
                if (NeedsNullGuard(capturedValueType))
                {
                    EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
                }
                if (capturedValueType != directField.FieldType)
                {
                    IlTypeCoercion.Emit(ilGenerator, capturedValueType, directField.FieldType);
                }
                ilGenerator.Emit(OpCodes.Stfld, directField);
                return;
            }

            local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
            operation.Accept(this);
            if (NeedsNullGuard(capturedValueType))
            {
                EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
            }
            if (capturedValueType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, capturedValueType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
            return;
        }

        // 2. 字段运算赋值：`calls <- calls + 1` 必须写回实例/静态字段（R09），
        // 不能落到下面新建同名局部，否则字段值永远不变。
        if (!local.LocalVar.ContainsKey(idName) && !local.ArgumentIndices.ContainsKey(idName) &&
            local.FieldVar.TryGetValue(idName, out var fieldInfo))
        {
            var fieldValueType = operation.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            local.ValidateType(fieldInfo.FieldType, fieldValueType, operation.Position);

            // 静态字段属于类型本身：静态方法里没有 this，压 ldarg.0 会生成无效程序。
            if (!fieldInfo.IsStatic)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
            }

            operation.Accept(this);
            if (fieldInfo.FieldType != fieldValueType)
            {
                if (fieldInfo.FieldType == typeof(object) && fieldValueType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, fieldValueType);
                }
                else if (fieldInfo.FieldType.IsValueType && fieldValueType == typeof(object))
                {
                    EmitAnnotatedNullGuard(idName, IlTypeErrors.TypeName(fieldInfo.FieldType));
                    ilGenerator.Emit(OpCodes.Unbox_Any, fieldInfo.FieldType);
                }
                else if (fieldInfo.FieldType.IsValueType &&
                         typeof(LangValueType).IsAssignableFrom(fieldValueType))
                {
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.UnwrapDynamic))!);
                    ilGenerator.Emit(OpCodes.Unbox_Any, fieldInfo.FieldType);
                }
                else
                {
                    IlTypeCoercion.Emit(ilGenerator, fieldValueType, fieldInfo.FieldType);
                }
            }

            ilGenerator.Emit(fieldInfo.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld, fieldInfo);
            local.EmitMarkDeletionFlagValid(ilGenerator, idName);
            return;
        }

        // 3. 形参运算赋值：`i <- i + 1` 必须写回原实参槽（starg）（R04），
        // 不能新建同名局部遮蔽参数，否则循环条件永远读到旧值。
        if (local.ArgumentIndices.TryGetValue(idName, out var argIndex))
        {
            var targetType = local.LocalVarTypes.TryGetValue(idName, out var paramType)
                ? paramType
                : typeof(object);
            var argValueType = operation.Accept(new TypeInferenceVisitor(local)) ?? typeof(int);
            local.ValidateType(targetType, argValueType, operation.Position);

            // 参数被重新赋值后，分支里的窄化结论不再成立。
            var parameterLogicalType = LogicalTypeResolver.Resolve(operation, local);
            local.LogicalVarTypes[idName] = parameterLogicalType;
            if (local.NarrowedVarTypes.TryGetValue(idName, out var narrowedParameter) &&
                ClrTypeLowering.ToClrType(parameterLogicalType) != narrowedParameter)
            {
                local.NarrowedVarTypes.Remove(idName);
            }

            operation.Accept(this);
            if (argValueType == typeof(object) &&
                targetType.IsValueType && Nullable.GetUnderlyingType(targetType) is null)
            {
                EmitAnnotatedNullGuard(idName, IlTypeErrors.TypeName(targetType));
            }

            IlTypeCoercion.Emit(ilGenerator, argValueType, targetType);
            if (argIndex <= 255) ilGenerator.Emit(OpCodes.Starg_S, (byte)argIndex);
            else ilGenerator.Emit(OpCodes.Starg, argIndex);
            local.EmitMarkDeletionFlagValid(ilGenerator, idName);
            return;
        }

        // 运算赋值有独立入口；在发射通用 object 加法前选择类型化累加。
        var accumulator = local.GetLocalVar(idName);
        if (accumulator is not null && TryEmitIntDynamicAdd(operation, accumulator))
        {
            local.LocalVarTypes[idName] = typeof(int);
            local.EmitMarkDeletionFlagValid(ilGenerator, idName);
            return;
        }

        // 首先生成计算值的 IL 指令，将结果压入栈中
        operation.Accept(this);
        var type = operation.Accept(new TypeInferenceVisitor(local));
        if (type is null) return;

        // 注解写回守卫：先把运算结果存进临时槽，命中不兼容时按注解抛 TYPE_ERROR；
        // 注解在运行期被 del 清除时守卫放行，重新载入后按原逻辑写槽。
        if (IsAnnotatedWriteMismatch(effectiveAnnotation, type))
        {
            var guardSlot = ilGenerator.DeclareLocal(type);
            ilGenerator.Emit(OpCodes.Stloc, guardSlot);
            EmitAnnotatedWriteGuard(idName, effectiveAnnotation, type, skipWhenCleared);
            ilGenerator.Emit(OpCodes.Ldloc, guardSlot);
        }

        var existingLocal = local.GetLocalVar(idName);
        if (existingLocal is not null)
        {
            if (existingLocal.LocalType != type)
            {
                // object 槽位能接收任何值：值类型装箱后写入，不能换成新槽位，
                // 否则其它路径（例如 try 成功分支）上写入的值会丢失。
                if (existingLocal.LocalType == typeof(object))
                {
                    if (NeedsNullGuard(type))
                    {
                        EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
                    }
                    if (type.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, type);
                    }

                    ilGenerator.Emit(OpCodes.Stloc, existingLocal);
                    local.LocalVarTypes[idName] = typeof(object);
                    local.EmitMarkDeletionFlagValid(ilGenerator, idName);
                    return;
                }

                // 动态运算结果（object）写回已有具体类型槽（例如 for-in 中的 `sum <- sum + item`）：
                // 循环里必须运行期收敛到原槽位类型，不能替换 LocalBuilder，否则循环开头已生成的
                // ldloc 仍读旧槽；直线代码里未注解变量可以持有 null，改为拓宽成 object 槽位。
                if (type == typeof(object) && existingLocal.LocalType != typeof(object))
                {
                    if (CanWidenSlotToObject(type, effectiveAnnotation))
                    {
                        EmitWidenedObjectSlotStore(type, idName, effectiveAnnotation,
                            NeedsNullGuard(type), skipWhenCleared);
                        return;
                    }

                    if (NeedsNullGuard(type))
                    {
                        EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
                    }
                    ilGenerator.Emit(OpCodes.Ldtoken, existingLocal.LocalType);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.CoerceDynamic))!);
                    if (existingLocal.LocalType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Unbox_Any, existingLocal.LocalType);
                    }
                    else
                    {
                        ilGenerator.Emit(OpCodes.Castclass, existingLocal.LocalType);
                    }

                    ilGenerator.Emit(OpCodes.Stloc, existingLocal);
                    local.LocalVarTypes[idName] = existingLocal.LocalType;
                    local.EmitMarkDeletionFlagValid(ilGenerator, idName);
                    return;
                }

                local.RemoveLocalVar(idName);
                var newLocal = ilGenerator.DeclareLocal(type);
                local.AddLocalVar(idName, newLocal);
                local.LocalVarTypes[idName] = type;
                ilGenerator.Emit(OpCodes.Stloc, newLocal);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Stloc, existingLocal);
            }

            local.EmitMarkDeletionFlagValid(ilGenerator, idName);
        }
        else
        {
            var slotType = local.CatchAssignedVariables.Contains(idName) ? typeof(object) : type;
            slotType = IlReturnTypeHelper.ResolveStorage(slotType, annotation);
            if (NeedsNullGuard(type))
            {
                EmitAnnotatedNullGuard(idName, effectiveAnnotation, skipWhenCleared);
            }
            if (slotType == typeof(object) && type.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, type);
            }

            var newLocal = ilGenerator.DeclareLocal(slotType);
            local.AddLocalVar(idName, newLocal);
            local.LocalVarTypes[idName] = slotType;
            ilGenerator.Emit(OpCodes.Stloc, newLocal);
            local.EmitMarkDeletionFlagValid(ilGenerator, idName);
        }
    }

    private void EmitAsyncFuncSetValueToIl(AsyncFuncLangValue asyncFunc, string idName)
    {
        if (local.TryGetSharedCapturedLocal(idName, out var sharedCaptured))
        {
            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            VisitAsyncFuncLangValue(asyncFunc);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            return;
        }

        if (local.TryGetCapturedLocal(idName, out var captured))
        {
            if (captured.DirectField is { } directField)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
                VisitAsyncFuncLangValue(asyncFunc);
                if (directField.FieldType != typeof(object) && directField.FieldType != typeof(Delegate))
                {
                    ilGenerator.Emit(OpCodes.Castclass, directField.FieldType);
                }
                ilGenerator.Emit(OpCodes.Stfld, directField);
                return;
            }

            local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
            VisitAsyncFuncLangValue(asyncFunc);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            return;
        }

        VisitAsyncFuncLangValue(asyncFunc);
        var lambdaLocal = local.GetOrCreateLocalVar(ilGenerator, idName, typeof(Delegate));
        ilGenerator.Emit(OpCodes.Stloc, lambdaLocal);
        local.LocalVarTypes[idName] = typeof(Delegate);
        local.LocalDelegateReturnTypes[idName] = typeof(Task<object>);
        local.FuncParameters[idName] = asyncFunc.Ids ?? [];
        local.EmitMarkDeletionFlagValid(ilGenerator, idName);
    }

    private void EmitFuncSetValueToIl(FuncLangValue func, string idName)
    {
        // Lambda 表达式类型注解验证
        if (func.IsLambdaExpression)
        {
            func.ValidateLambdaTypeAnnotations(local, idName);
        }

        var methodName = func.Id?.IdName ?? idName;

        // 如果已经是编译好的方法，直接注册
        if (func.Method is not null)
        {
            local.DelegateVar.Add(methodName, func.Method);
            return;
        }

        // 创建一个新的 LocalManager 实例，专门用于函数体的 IL 生成
        var funcLocal = new LocalManager()
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            Globals = local.Globals,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            OwnBody = func.BlockStatement
        };

        funcLocal.InheritLocalVarAnnotations(local);

        foreach (var (key, value) in local.GlobalStaticClasses)
            funcLocal.GlobalStaticClasses[key] = value;

        var funcIds = func.Ids!;
        var parameterTypes = funcIds
            .Select(item => FuncLangValueIlCompilerExtensions.ResolveParameterType(item, funcLocal))
            .ToArray();

        for (var i = 0; i < funcIds.Count; i++)
        {
            if (funcIds[i].IdName == "_") continue; // `_` 形参是弃元，不建立绑定
            funcLocal.LocalVarTypes[funcIds[i].IdName] = parameterTypes[i];
        }

        var returnType = FuncLangValue.GetItemType(func.BlockStatement, funcLocal);

        if (func.IsLambdaExpression)
        {
            // Lambda：在运行时创建绑定当前局部变量的委托实例
            var lambdaDynamic = func.EmitLambdaClosure(ilGenerator, local, methodName);
            EmitAssignDelegateToLocalSlot(idName);
            local.LocalVarTypes[idName] = typeof(Delegate);
            // 同一槽位可能由不同控制流路径绑定不同返回类型；保守汇合为 object，
            // 避免调用点按最后发射分支的类型强转另一条路径的返回值。
            var inferredReturnType = lambdaDynamic.ReturnType;
            if (local.LocalDelegateReturnTypes.TryGetValue(idName, out var previousReturnType) &&
                previousReturnType != inferredReturnType)
            {
                inferredReturnType = typeof(object);
            }
            local.LocalDelegateReturnTypes[idName] = inferredReturnType;
            if (parameterTypes.Length <= 16 &&
                !parameterTypes.Any(static t => t.IsByRef || t.IsPointer) &&
                !lambdaDynamic.ReturnType.IsByRef)
            {
                local.LocalDelegateTypes[idName] = System.Linq.Expressions.Expression.GetDelegateType(
                    [.. parameterTypes, lambdaDynamic.ReturnType]);
            }
            else
            {
                local.LocalDelegateTypes.Remove(idName);
            }
            // 记录 lambda 的形参名，支持对局部队列函数值使用命名实参。
            local.FuncParameters[idName] = funcIds;
        }
        else
        {
            // 普通方法：编译成 DynamicMethod
            var dynamicMethod = new DynamicMethod(
                methodName,
                returnType,
                parameterTypes,
                true
            );

            var methodIl = dynamicMethod.GetILGenerator();
            funcLocal.ReturnLabel = methodIl.DefineLabel();
            if (returnType != typeof(void))
            {
                funcLocal.ReturnValueLocal = methodIl.DeclareLocal(returnType);
            }

            var paramLocals = new LocalBuilder?[funcIds.Count];
            for (var i = 0; i < funcIds.Count; i++)
            {
                var id = funcIds[i];
                if (id.IdName == "_") continue; // `_` 形参是弃元，不建立局部变量
                var paramType = parameterTypes[i];
                var localVar = methodIl.DeclareLocal(paramType);
                paramLocals[i] = localVar;
                funcLocal.AddLocalVar(id.IdName, localVar);
                methodIl.Emit(OpCodes.Ldarg, i);
                methodIl.Emit(OpCodes.Stloc, localVar);
            }

            // 规约入口检查：快照规约引用的标量形参，在进入函数体前检查 requires。
            func.EnsureContractsBound();
            var functionContract = func.Contract;
            var ownerContract = func.OwnerContract;
            Dictionary<int, LocalBuilder>? contractSnapshots = null;
            Action<ILGenerator>? contractLoadThis = null;
            Func<string, FieldInfo?>? contractResolveField = null;
            if (functionContract is not null || ownerContract is not null)
            {
                if (ownerContract is not null || functionContract is { HasImplicitThis: true })
                {
                    contractLoadThis = il => il.Emit(OpCodes.Ldarg_0);
                    contractResolveField = name =>
                        funcLocal.FieldVar.TryGetValue(name, out var field) ? field : null;
                }

                if (functionContract is not null)
                {
                    contractSnapshots = Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitParameterSnapshots(
                        methodIl, functionContract,
                        index => il =>
                        {
                            var local = index < paramLocals.Length ? paramLocals[index] : null;
                            if (local is not null)
                                il.Emit(OpCodes.Ldloc, local);
                            else
                                il.Emit(OpCodes.Ldarg, index);
                        });
                }

                Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitEntryChecks(
                    methodIl, functionContract, ownerContract, contractSnapshots,
                    contractLoadThis, contractResolveField,
                    isConstructor: functionContract?.IsConstructor ?? false);
            }

            methodIl.BeginExceptionBlock();
            // 纯计算函数（无 try/throw）保持无分配入口：不登记调用帧，避免每次调用分配。
            var functionScopeLocal = ErrorSyntaxScanner.ContainsTryOrThrow(func.BlockStatement)
                ? Old8Lang.Error.Enhanced.LangErrorBridge.EmitBeginFunctionScope(methodIl,
                    func.Id?.IdName ?? "anonymous", func.Position)
                : Old8Lang.Error.Enhanced.LangErrorBridge.EmitBeginFunctionScope(methodIl);
            func.BlockStatement.Accept(new CompilerVisitor(methodIl, funcLocal));

            var lastStatement = func.BlockStatement.Count > 0
                ? func.BlockStatement[^1]
                : null;

            if (lastStatement is not Statement.ReturnStatement)
            {
                if (funcLocal.ReturnValueLocal is not null)
                {
                    FuncLangValueIlCompilerExtensions.EmitDefaultReturnValue(
                        methodIl, funcLocal.ReturnValueLocal.LocalType);
                    methodIl.Emit(OpCodes.Stloc, funcLocal.ReturnValueLocal);
                }

                methodIl.Emit(OpCodes.Leave, funcLocal.ReturnLabel.Value);
            }

            methodIl.BeginFinallyBlock();
            Old8Lang.Error.Enhanced.LangErrorBridge.EmitDisposeFunctionScope(methodIl, functionScopeLocal);
            methodIl.EndExceptionBlock();

            methodIl.MarkLabel(funcLocal.ReturnLabel.Value);
            if (functionContract is not null || ownerContract is not null)
            {
                Action<ILGenerator>? loadResult =
                    functionContract is { HasResultValue: true } && funcLocal.ReturnValueLocal is not null
                        ? il => Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitLoadLocalScalar(
                            il, funcLocal.ReturnValueLocal, functionContract.ReturnKind)
                        : null;
                Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitExitChecks(
                    methodIl, functionContract, ownerContract, contractSnapshots,
                    loadResult, contractLoadThis, contractResolveField);
            }

            if (funcLocal.ReturnValueLocal is not null)
            {
                methodIl.Emit(OpCodes.Ldloc, funcLocal.ReturnValueLocal);
            }

            methodIl.Emit(OpCodes.Ret);

            var paramTypeNames = string.Join("_", parameterTypes.Select(t => t.Name));

            if (func.IsGeneric)
            {
                local.DelegateVar.TryAdd(methodName, dynamicMethod);

                var delegateKeyGeneric = $"{methodName}${paramTypeNames}";
                local.DelegateVar.TryAdd(delegateKeyGeneric, dynamicMethod);
            }
            else
            {
                var delegateKey = $"{methodName}${paramTypeNames}";
                local.DelegateVar.TryAdd(delegateKey, dynamicMethod);
            }

            var key = $"{methodName}${paramTypeNames}";
            local.FuncParameters.TryAdd(key, funcIds);
        }
    }

    /// <summary>
    /// 把求值栈顶的委托写入 <paramref name="idName"/> 对应的共享捕获单元、外层捕获槽或当前局部槽位。
    /// </summary>
    private void EmitAssignDelegateToLocalSlot(string idName)
    {
        if (local.TryGetSharedCapturedLocal(idName, out var sharedCaptured))
        {
            // 委托调用按局部槽类型选择调用路径，须与共享环境中的新绑定一致。
            UpdateSharedCapturedSlotType(idName, sharedCaptured, typeof(Delegate));
            var assignedDelegate = ilGenerator.DeclareLocal(typeof(Delegate));
            ilGenerator.Emit(OpCodes.Stloc, assignedDelegate);
            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Ldloc, assignedDelegate);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }
        else if (local.TryGetCapturedLocal(idName, out var captured))
        {
            // RHS 按旧绑定求值一次，再写回原捕获槽；新建同名局部会被捕获读取遮蔽。
            var assignedDelegate = ilGenerator.DeclareLocal(typeof(Delegate));
            ilGenerator.Emit(OpCodes.Stloc, assignedDelegate);
            if (captured.DirectField is { } directField)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
                ilGenerator.Emit(OpCodes.Ldloc, assignedDelegate);
                if (directField.FieldType != typeof(object) && directField.FieldType != typeof(Delegate))
                {
                    ilGenerator.Emit(OpCodes.Castclass, directField.FieldType);
                }
                ilGenerator.Emit(OpCodes.Stfld, directField);
            }
            else
            {
                local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
                ilGenerator.Emit(OpCodes.Ldloc, assignedDelegate);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }
        }
        else
        {
            var lambdaLocal = local.GetOrCreateLocalVar(ilGenerator, idName, typeof(Delegate));
            ilGenerator.Emit(OpCodes.Stloc, lambdaLocal);
            local.EmitMarkDeletionFlagValid(ilGenerator, idName);
        }
    }
}
