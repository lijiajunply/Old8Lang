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

/// <summary>Partial implementation split from CompilerVisitor.SetValueToIl.</summary>
public partial class CompilerVisitor
{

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
}
