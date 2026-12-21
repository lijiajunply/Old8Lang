using System.Reflection.Emit;
using Old8Lang.Syntax;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Concurrency;
using Old8Lang.Execution;
using Old8Lang.ExternProviders;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Collections;
using System.Reflection;
using Old8Lang.LangParser;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Semantic;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// <summary>
    /// 加载定长元组第 <paramref name="indexOffset"/> 个字段（处理 8 项以上的 Rest 续接），返回字段类型。
    /// </summary>
    private Type EmitLoadTupleField(SetStatement node, LocalBuilder tupleLocal, Type tupleType, int indexOffset)
    {
        var currentType = tupleType;
        var index = indexOffset;
        ilGenerator.Emit(OpCodes.Ldloca, tupleLocal);
        while (index >= 7)
        {
            var rest = currentType.GetField("Rest") ??
                       throw new InvalidOperationError(node, $"元组解构赋值索引 {indexOffset} 超出范围");
            ilGenerator.Emit(OpCodes.Ldflda, rest);
            currentType = rest.FieldType;
            index -= 7;
        }

        var field = currentType.GetField($"Item{index + 1}") ??
                    throw new InvalidOperationError(node, $"元组解构赋值索引 {indexOffset} 超出范围");
        ilGenerator.Emit(OpCodes.Ldfld, field);
        return field.FieldType;
    }

    /// <summary>
    /// 定长 <see cref="System.ValueTuple"/> 的字段总数（含 <c>Rest</c> 续接的 8 项以上）。
    /// </summary>
    private static int CountTupleArity(Type tupleType)
    {
        var count = 0;
        var current = tupleType;
        while (true)
        {
            var items = 0;
            while (current.GetField($"Item{items + 1}") is not null)
            {
                items++;
            }

            count += items;
            if (items < 7 || current.GetField("Rest") is not { } rest)
            {
                return count;
            }

            current = rest.FieldType;
        }
    }

    public object? VisitDelStatement(DelStatement node)
    {
        var name = node.Id.IdName;

        if (local.IsReadonlyName(name))
        {
            local.ReportError($"不能删除只读变量 '{name}'", node.Position);
        }

        // 锁定保护（T10）：同一编译单元里 lock() 登记过的绑定不可 del
        if (local.IsLockedName(name))
        {
            local.ReportError($"不能删除被锁定的变量 '{name}'", node.Position);
        }

        // 异步／生成器状态机：字段跨挂起点保存，清空旧值并翻转有效性字段。
        if (local.AsyncStateMachineGenerator is { } asyncState &&
            asyncState.GetVariableType(name) is not null)
        {
            asyncState.EmitCheckDeletionValid(ilGenerator, name);
            asyncState.EmitDeleteVariable(ilGenerator, name);
            return null;
        }

        // 共享捕获单元：写入删除标记后，外层与所有闭包都能观察到删除。
        if (local.TryGetSharedCapturedLocal(name, out var shared))
        {
            local.EmitLoadSharedCaptureCell(ilGenerator, shared);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            DeletedBindingRuntime.EmitEnsureNotDeleted(ilGenerator, name);
            ilGenerator.Emit(OpCodes.Pop);
            local.EmitLoadSharedCaptureCell(ilGenerator, shared);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            DeletedBindingRuntime.EmitLoadSentinel(ilGenerator);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            return null;
        }

        // 外层闭包捕获槽位：含删除标记的捕获必须经对象槽承载。
        if (local.TryGetCapturedLocal(name, out var captured))
        {
            if (captured.DirectField is { } directField)
            {
                if (directField.FieldType != typeof(object))
                {
                    local.ReportError($"可删除的捕获变量 '{name}' 不能使用类型化直存字段", node.Position);
                }

                ilGenerator.Emit(OpCodes.Ldarg_0);
                ilGenerator.Emit(OpCodes.Ldfld, directField);
                DeletedBindingRuntime.EmitEnsureNotDeleted(ilGenerator, name);
                ilGenerator.Emit(OpCodes.Pop);
                ilGenerator.Emit(OpCodes.Ldarg_0);
                DeletedBindingRuntime.EmitLoadSentinel(ilGenerator);
                ilGenerator.Emit(OpCodes.Stfld, directField);
                local.EmitMarkAnnotationCleared(ilGenerator, name);
                return null;
            }

            local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            DeletedBindingRuntime.EmitEnsureNotDeleted(ilGenerator, name);
            ilGenerator.Emit(OpCodes.Pop);
            local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
            DeletedBindingRuntime.EmitLoadSentinel(ilGenerator);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            local.EmitMarkAnnotationCleared(ilGenerator, name);
            return null;
        }

        // 类字段不是作用域绑定，`del` 不作用于字段。
        if (!local.LocalVar.ContainsKey(name) && !local.ArgumentIndices.ContainsKey(name) &&
            local.FieldVar.ContainsKey(name))
        {
            local.ReportError($"不能删除类字段 '{name}'", node.Position);
        }

        if (local.ArgumentIndices.TryGetValue(name, out var argumentIndex))
        {
            local.EmitCheckDeletionFlag(ilGenerator, name);
            var argumentType = local.LocalVarTypes.GetValueOrDefault(name, typeof(object));
            local.EmitDeleteArgumentValue(ilGenerator, name, argumentType, argumentIndex);
            local.EmitMarkAnnotationCleared(ilGenerator, name);
            return null;
        }

        if (local.GetLocalVar(name) is { } slot)
        {
            local.EmitCheckDeletionFlag(ilGenerator, name);
            local.EmitDeleteLocalValue(ilGenerator, name, slot);
            local.EmitMarkAnnotationCleared(ilGenerator, name);
            return null;
        }

        if (local.Globals is { } globals &&
            (globals.IsSlotScoped(name) || (!local.IsTopLevelScope && globals.IsGlobalScoped(name))))
        {
            var slotName = globals.ResolveSlotName(name);
            // 全局槽位被 lock() 锁定时，函数体里的 del 同样被拒绝（T10）
            if (globals.LockedNames.Contains(slotName))
            {
                local.ReportError($"不能删除被锁定的变量 '{name}'", node.Position);
            }

            globals.Promote(slotName);
            if (local.IsPersistedAssemblyMode && local.PersistedTypeBuilder is not null)
            {
                var field = Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.GetOrCreateGlobalField(
                    local, slotName, globals.GetType(slotName));
                ilGenerator.Emit(OpCodes.Ldsfld, field);
                DeletedBindingRuntime.EmitBeginDeleteGlobal(ilGenerator, slotName);
                ilGenerator.Emit(OpCodes.Stsfld, field);
            }
            else
            {
                RuntimeGlobals.EmitDelete(ilGenerator, slotName);
            }

            RuntimeGlobals.EmitMarkAnnotationCleared(ilGenerator, slotName);
            return null;
        }

        if (local.DelegateVar.ContainsKey(name) || local.PersistedStaticMethods.ContainsKey(name))
        {
            local.ReportError($"不能删除函数声明 '{name}'", node.Position);
            return null;
        }

        if (local.ClassVar.ContainsKey(name))
        {
            local.ReportError($"不能删除类声明 '{name}'", node.Position);
            return null;
        }

        if (local.GlobalStaticClasses.ContainsKey(name))
        {
            local.ReportError($"不能删除模块 '{name}'", node.Position);
            return null;
        }

        local.ReportError($"变量 '{name}' 未声明", node.Position);
        return null;
    }

    /// <summary>
    /// 生成切片赋值 <c>xs[start:end] &lt;- values</c> 的 IL。
    /// 目标集合、起止边界、步长标记与右侧值按序压栈后调用
    /// <see cref="SliceAssignmentRuntime.Assign"/>，语义与解释器一致。
    /// </summary>
    private void EmitSliceAssignment(SetStatement node, LangExpression target)
    {
        var slice = target is SliceExpression syntax
            ? Runtime.LiteralCollectionRuntimeFactory.CreateSlice(syntax)
            : (SliceLangValue)target;

        EmitSliceAssignmentCore(node, slice.Id, slice.Start, slice.End, slice.Step);
    }

    /// <summary>嵌套切片赋值 <c>matrix[0][start:end] &lt;- values</c>：内层集合按表达式求出后复用同一助手。</summary>
    private void EmitNestedSliceAssignment(SetStatement node, NestedSliceExpression nested)
    {
        EmitSliceAssignmentCore(node, nested.Target, nested.Start, nested.End, nested.Step);
    }

    private void EmitSliceAssignmentCore(SetStatement node, LangExpression collectionExpr,
        LangExpression? start, LangExpression? end, LangExpression? step)
    {
        // 目标集合（值类型集合先装箱，助手按 object 接收）
        collectionExpr.Accept(this);
        var collectionType = collectionExpr.Accept(new TypeInferenceVisitor(local));
        if (collectionType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, collectionType);
        }

        // 起止边界与步长：省略边界时占位 0，由助手按解释器口径补默认值；
        // 是否给出边界的标记紧跟其后，助手据此区分「显式 0」与「缺省」。
        EmitSliceBound(start, 0);
        EmitSliceBound(end, 0);
        EmitSliceBound(step, 1);

        ilGenerator.Emit(start is not null ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        ilGenerator.Emit(end is not null ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);

        // 右侧值
        node.Value.Accept(this);
        var valuesType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (valuesType != typeof(void) && valuesType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, valuesType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(SliceAssignmentRuntime).GetMethod(nameof(SliceAssignmentRuntime.Assign))!);
    }

    /// <summary>为切片写入压入一个整数边界；表达式为 null 时用 <paramref name="fallback"/> 占位。</summary>
    private void EmitSliceBound(LangExpression? bound, int fallback)
    {
        if (bound is null)
        {
            ilGenerator.Emit(fallback == 1 ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            return;
        }

        bound.Accept(this);
        var boundType = bound.Accept(new TypeInferenceVisitor(local));
        if (boundType is not null && boundType != typeof(int))
        {
            TypeConversion.GenerateTypeConversionIl(ilGenerator, boundType, typeof(int), bound);
        }
    }

    public object? VisitSetStatement(SetStatement node)
    {
        // 数组剩余解构：[head, ..tail] <- 来源
        if (node.DestructuringPattern is { } restDestructuring)
        {
            EmitRestDestructuring(node, restDestructuring);
            return null;
        }

        // 弃元赋值：`_` 永远只是弃元，只求值、不创建变量。
        if (node.Id is LangId { IdName: "_" })
        {
            node.Value.Accept(this);
            var discardType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(void);
            if (discardType != typeof(void) && !NoNormalExitType.Is(discardType))
            {
                ilGenerator.Emit(OpCodes.Pop);
            }

            return null;
        }

        var tuplePattern = node.LeftExpression switch
        {
            TupleLiteralExpression syntax => syntax.Elements,
            TupleLangValue legacy => (IReadOnlyList<LangExpression>)legacy.Elements,
            _ => null
        };
        if (tuplePattern is not null)
        {
            var tupleType = node.Value.Accept(new TypeInferenceVisitor(local));
            if (tuplePattern.Any(element => element is TupleLiteralExpression or TupleLangValue) ||
                tupleType is null || !tupleType.IsValueType ||
                !typeof(System.Runtime.CompilerServices.ITuple).IsAssignableFrom(tupleType))
            {
                // 右值静态类型未知或模式含嵌套元组：逐层先取齐再写回。
                node.Value.Accept(this);
                if (tupleType?.IsValueType == true)
                    ilGenerator.Emit(OpCodes.Box, tupleType);
                EmitStagedTuplePattern(node, tuplePattern);
                return null;
            }

            if (tuplePattern.Count > CountTupleArity(tupleType))
            {
                // 模式元素多于右侧定长元组：在写任何目标之前抛 INVALID_OPERATION_ERROR，
                // 与解释器/虚拟机同为可捕获的运行期错误（而不是编译期整体失败）。
                node.Value.Accept(this);
                ilGenerator.Emit(OpCodes.Box, tupleType);
                ilGenerator.Emit(OpCodes.Ldc_I4, tuplePattern.Count);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(RestDestructuringRuntime).GetMethod(
                        nameof(RestDestructuringRuntime.StageTupleFixed),
                        [typeof(object), typeof(int)])!);
                ilGenerator.Emit(OpCodes.Pop);

                // 该路径运行期必定抛出；仍按普通解构声明目标，避免后续引用
                // （例如 catch 之后的读取）被判为「变量未声明」而变成编译期错误。
                foreach (var element in tuplePattern)
                {
                    if (element is LangId { IdName: var targetName } && targetName != "_")
                    {
                        ilGenerator.Emit(OpCodes.Ldnull);
                        EmitDestructuredObjectFieldStore(targetName, node.Position);
                    }
                }

                return null;
            }

            node.Value.Accept(this);
            var tupleLocal = ilGenerator.DeclareLocal(tupleType);
            ilGenerator.Emit(OpCodes.Stloc, tupleLocal);

            // 带注解的目标统一先校验：任一不匹配都在写任何目标之前抛 TYPE_ERROR，
            // 与解释器/VM 的「先校验后写入」一致。
            for (var i = 0; i < tuplePattern.Count; i++)
            {
                if (tuplePattern[i] is not LangId validationId) continue;
                // 弃元与 const 目标不写回，类型校验交给各自守卫。
                if (validationId.IdName == "_" || local.IsReadonlyName(validationId.IdName)) continue;
                var (annotation, _, _) = ResolveRebindTargetType(local, validationId.IdName);
                if (string.IsNullOrEmpty(annotation)) continue;

                var validationFieldType = EmitLoadTupleField(node, tupleLocal, tupleType, i);
                if (validationFieldType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, validationFieldType);
                }

                ilGenerator.Emit(OpCodes.Ldstr, annotation);
                ilGenerator.Emit(OpCodes.Ldstr, validationId.IdName);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(RestDestructuringRuntime).GetMethod(
                        nameof(RestDestructuringRuntime.ValidateFixedTarget))!);
                ilGenerator.Emit(OpCodes.Pop);
            }

            for (var i = 0; i < tuplePattern.Count; i++)
            {
                if (tuplePattern[i] is not LangId id)
                    throw new InvalidOperationError(node, "元组解构赋值只支持变量名");

                EmitReadonlyAssignmentGuard(id.IdName);

                var fieldType = EmitLoadTupleField(node, tupleLocal, tupleType, i);
                // 弃元目标：跳过绑定，成员读取仍然执行；const 目标只落守卫异常。
                if (id.IdName == "_" || local.IsReadonlyName(id.IdName))
                {
                    ilGenerator.Emit(OpCodes.Pop);
                    continue;
                }

                EmitTupleDestructuredTargetStore(id.IdName, fieldType, node.Position);
            }
            return null;
        }

        if (Runtime.LiteralCollectionRuntimeFactory.TryCreateNestedIndex(node.LeftExpression, out var nestedIndexAccess))
        {
            // 成员或方法结果后再索引的赋值（例如 node.data_dict[key]）会被解析成
            // NestedIndexAccess。静态元素类型在这里通常不可知，交给运行期分派，
            // 既可写字典也保留列表/数组的负索引行为。
            nestedIndexAccess.BaseExpression.Accept(this);
            var baseType = nestedIndexAccess.BaseExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (baseType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, baseType);
            }

            nestedIndexAccess.NestedIndex.Accept(this);
            var keyType = nestedIndexAccess.NestedIndex.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (keyType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, keyType);
            }

            node.Value.Accept(this);
            var valueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (valueType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, valueType);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.SetObjectItem))!);
            ilGenerator.Emit(OpCodes.Pop);
            return null;
        }

        // 切片赋值：xs[start:end] <- values。IL 里列表是 List<object>、数组是 CLR 数组、
        // 字符串是 string，没有解释器的 ILangList 包装，因此降级到共享运行期助手，
        // 由它按解释器语义完成替换/插入/删除与错误表面。
        if (node.LeftExpression is SliceExpression or SliceLangValue)
        {
            EmitSliceAssignment(node, node.LeftExpression);
            return null;
        }

        // 嵌套切片赋值：matrix[0][start:end] <- values
        if (node.LeftExpression is NestedSliceExpression nestedSliceTarget)
        {
            EmitNestedSliceAssignment(node, nestedSliceTarget);
            return null;
        }

        if (node.Id is not null && !string.IsNullOrEmpty(node.Id.IdName))
        {
            // 泛型特化函数体内，声明注解里的类型参数要换成实际类型（T -> int），
            // 否则校验与槽位记录都会拿未替换的 T 去比较。
            var resolvedAnnotation = ResolveGenericAnnotation(node.Id.AssumptionType);

            // const 变量重赋值：给出专门的只读诊断，不能静默写入。
            // 右值先求值，保持与解释器「先求值、后报错」的顺序。
            if (local.IsReadonlyName(node.Id.IdName) &&
                !DeletionAnalysis.IsConstAnnotation(node.Id.AssumptionType))
            {
                node.Value.Accept(this);
                var readonlyValueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                if (readonlyValueType != typeof(void))
                {
                    ilGenerator.Emit(OpCodes.Pop);
                }

                ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(readonlyValueType));
                ilGenerator.Emit(OpCodes.Ldstr, node.Id.IdName);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowReadonlyAssignment))!);
                ilGenerator.Emit(OpCodes.Pop);
                return null;
            }

            // `const` 是绑定级标记：在声明点登记到当前函数的只读集合，
            // 只影响本函数（以及捕获它的闭包）后续写入，不再泄漏成全局名。
            if (DeletionAnalysis.IsConstAnnotation(node.Id.AssumptionType))
            {
                local.MarkReadonlyName(node.Id.IdName);
            }

            var isNullLiteralValue =
                node.Value is NullLangValue or ScalarLiteralExpression { Kind: LiteralKind.Null };

            // 非可空值类型显式赋 null：与解释器/VM 一致，运行期抛 TYPE_ERROR。
            // 注解本身是静态信息，无需先求值右值（null 字面量没有副作用）。
            if (!string.IsNullOrEmpty(resolvedAnnotation) && isNullLiteralValue)
            {
                var declaredType = node.Id.Accept(new TypeInferenceVisitor(local));
                var nullTargetAnnotation = resolvedAnnotation.Trim();
                if (declaredType is { IsValueType: true } &&
                    Nullable.GetUnderlyingType(declaredType) is null &&
                    !nullTargetAnnotation.EndsWith('?') &&
                    !nullTargetAnnotation.Contains('|') &&
                    !nullTargetAnnotation.Contains('&'))
                {
                    ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(declaredType));
                    ilGenerator.Emit(OpCodes.Ldstr, "null");
                    ilGenerator.Emit(OpCodes.Ldstr, node.Id.IdName);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowAssignmentMismatch))!);
                    ilGenerator.Emit(OpCodes.Pop);

                    // 运行期必然抛错；声明占位局部变量，保证后续读取仍能通过编译。
                    var fallbackLocal = ilGenerator.DeclareLocal(declaredType);
                    local.AddLocalVar(node.Id.IdName, fallbackLocal);
                    local.LocalVarTypes[node.Id.IdName] = declaredType;
                    return null;
                }
            }

            // 无法解析的类型注解：与解释器/VM 一致，在声明赋值点抛 TYPE_ERROR，
            // 不能把未知注解静默降级成 object 放行（只有 null 变体此前有守卫）。
            if (!string.IsNullOrEmpty(resolvedAnnotation) &&
                !IsResolvableAnnotation(resolvedAnnotation))
            {
                // 先求值右值，保持解释器「先求值、后报错」的顺序。
                node.Value.Accept(this);
                var unknownValueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                if (unknownValueType != typeof(void))
                {
                    ilGenerator.Emit(OpCodes.Pop);
                }

                ilGenerator.Emit(OpCodes.Ldstr, resolvedAnnotation.Trim());
                ilGenerator.Emit(OpCodes.Ldstr, isNullLiteralValue
                    ? "null"
                    : IlTypeErrors.TypeName(unknownValueType));
                ilGenerator.Emit(OpCodes.Ldstr, node.Id.IdName);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowAssignmentMismatch))!);
                ilGenerator.Emit(OpCodes.Pop);

                // 运行期必然抛错；声明占位局部变量，保证后续读取仍能通过编译。
                var unresolvedFallbackLocal = ilGenerator.DeclareLocal(typeof(object));
                local.AddLocalVar(node.Id.IdName, unresolvedFallbackLocal);
                local.LocalVarTypes[node.Id.IdName] = typeof(object);
                return null;
            }

            // 如果有类型注解,进行编译时类型检查
            // G1：列表/数组/字典注解属引用类型，`<- null` 不能再按「实际值不是列表」拒绝。
            if (!string.IsNullOrEmpty(resolvedAnnotation) && !isNullLiteralValue)
            {
                CollectionTypeValidator.ValidateCollectionTypeAnnotation(
                    resolvedAnnotation,
                    node.Value,
                    local,
                    node.Id.IdName,
                    node.Position
                );
            }

            // 带类型注解的赋值：静态已知的不兼容类型在运行期报 TYPE_ERROR
            // （与解释器/VM 一致），而不是把值强写进错误类型的局部变量/槽位。
            if (!string.IsNullOrEmpty(resolvedAnnotation))
            {
                var annotatedType = node.Id.Accept(new TypeInferenceVisitor(local));
                var assignedType = node.Value.Accept(new TypeInferenceVisitor(local));
                // 空列表/空字典字面量由后面的专门分支生成目标容器类型，不在此判断。
                var isEmptyCollectionLiteral =
                    node.Value is ListLiteralExpression { Elements.Count: 0 } or
                    ListLangValue { Value.Count: 0, Values.Count: 0 };

                if (!isEmptyCollectionLiteral &&
                    annotatedType is not null && assignedType is not null &&
                    annotatedType != typeof(object) && assignedType != typeof(object) &&
                    !IsTypeCompatibleForAssignment(annotatedType, assignedType))
                {
                    // 报错信息优先使用源码注解原文（如 int?），与解释器可观察诊断一致。
                    var expectedTypeName = string.IsNullOrWhiteSpace(resolvedAnnotation)
                        ? IlTypeErrors.TypeName(annotatedType)
                        : resolvedAnnotation.Trim();
                    ilGenerator.Emit(OpCodes.Ldstr, expectedTypeName);
                    ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(assignedType));
                    ilGenerator.Emit(OpCodes.Ldstr, node.Id.IdName);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowAssignmentMismatch))!);
                    ilGenerator.Emit(OpCodes.Pop);

                    // 运行期必然抛错；声明占位局部变量，保证后续读取仍能通过编译。
                    var fallbackLocal = ilGenerator.DeclareLocal(annotatedType);
                    local.AddLocalVar(node.Id.IdName, fallbackLocal);
                    local.LocalVarTypes[node.Id.IdName] = annotatedType;
                    return null;
                }
            }

            // 无注解的重新赋值：沿用变量声明时的注解做同样的校验。
            // `x : int <- 42; x <- "hello"` 之前把字符串强写进 int 槽位并输出 hello，
            // 而解释器/VM 都报 TYPE_ERROR。这里在写入前拒绝，诊断口径与解释器一致。
            // 集合/引用类型的注解仍由集合校验器负责，这里只覆盖标量注解（值类型与 string），
            // 避免与 list<T> 这类泛型注解的既有规则重复判定。
            if (string.IsNullOrEmpty(node.Id.AssumptionType))
            {
                var (declaredAnnotation, declaredType, isGlobalBinding) =
                    ResolveRebindTargetType(local, node.Id.IdName);
                var reboundType = node.Value.Accept(new TypeInferenceVisitor(local));
                var expectedType = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
                var actualType = reboundType is null
                    ? null
                    : Nullable.GetUnderlyingType(reboundType) ?? reboundType;
                var isEmptyCollectionLiteral =
                    node.Value is ListLiteralExpression { Elements.Count: 0 } or
                    ListLangValue { Value.Count: 0, Values.Count: 0 };

                if (!string.IsNullOrEmpty(declaredAnnotation) &&
                    (expectedType.IsValueType || expectedType == typeof(string)) &&
                    !isEmptyCollectionLiteral &&
                    actualType is not null && actualType != typeof(object) && actualType != typeof(void) &&
                    !IsTypeCompatibleForAssignment(expectedType, actualType))
                {
                    // `del` 会在运行期清除声明注解；清除后再赋值必须放行到普通写入路径。
                    // 只有能证明注解不会被清除（没有清除标记）时才在编译期直接拒绝。
                    var canBeCleared = isGlobalBinding ||
                                       local.TryGetAnnotationClearedFlag(node.Id.IdName, out _);
                    System.Reflection.Emit.Label? allowAssignLabel =
                        canBeCleared ? ilGenerator.DefineLabel() : null;

                    if (isGlobalBinding)
                    {
                        var annotationBindingName = local.Globals?.ResolveSlotName(node.Id.IdName) ?? node.Id.IdName;
                        ilGenerator.Emit(OpCodes.Ldstr, annotationBindingName);
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(RuntimeGlobals).GetMethod(nameof(RuntimeGlobals.IsAnnotationCleared))!);
                        ilGenerator.Emit(OpCodes.Brtrue, allowAssignLabel!.Value);
                    }
                    else if (local.TryGetAnnotationClearedFlag(node.Id.IdName, out var clearedFlag))
                    {
                        ilGenerator.Emit(OpCodes.Ldloc, clearedFlag);
                        ilGenerator.Emit(OpCodes.Brtrue, allowAssignLabel!.Value);
                    }

                    ilGenerator.Emit(OpCodes.Ldstr, declaredAnnotation.Trim());
                    ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(actualType));
                    ilGenerator.Emit(OpCodes.Ldstr, node.Id.IdName);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowAssignmentMismatch))!);
                    ilGenerator.Emit(OpCodes.Pop);

                    if (allowAssignLabel is { } allowAssign)
                    {
                        ilGenerator.MarkLabel(allowAssign);
                    }
                    else
                    {
                        return null;
                    }
                }
            }

            // 被函数体访问的顶层变量存放在运行期全局槽位中：
            // 顶层和函数体都通过槽位读写，避免复用 OldLangRun 的 LocalBuilder。
            if (node.TryEmitGlobalStore(ilGenerator, local))
            {
                return null;
            }

            // 预扫描命中且在声明所属生命周期尚未分配单元：在求值右值前创建共享单元，
            // 后续外层读写与闭包都使用同一单元。
            if (local.AsyncStateMachineGenerator is null)
                Old8Lang.Compiler.Helpers.CaptureCellPlanner.PrepareDeclarationCell(
                    ilGenerator, local, node, resolvedAnnotation);

            // 异步模式：使用变量提升
            if (local.AsyncStateMachineGenerator != null)
            {
                node.Value.Accept(this);
                var valueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                // 确保 void 类型被视为 object (null)
                if (valueType == typeof(void)) valueType = typeof(object);

                local.DefineVariable(ilGenerator, node.Id.IdName, valueType);
                var targetType = local.AsyncStateMachineGenerator.GetVariableType(node.Id.IdName) ?? valueType;
                if (targetType != valueType)
                {
                    if (targetType == typeof(object))
                    {
                        if (valueType.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, valueType);
                        }
                    }
                    else if (valueType == typeof(object))
                    {
                        ilGenerator.Emit(OpCodes.Ldtoken, targetType);
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.CoerceDynamic))!);
                        if (targetType.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Unbox_Any, targetType);
                        }
                        else
                        {
                            ilGenerator.Emit(OpCodes.Castclass, targetType);
                        }
                    }
                    else if (targetType == typeof(double) && valueType == typeof(int))
                    {
                        ilGenerator.Emit(OpCodes.Conv_R8);
                    }
                    else if (targetType == typeof(int) && valueType == typeof(double))
                    {
                        ilGenerator.Emit(OpCodes.Conv_I4);
                    }
                }

                local.StoreVariable(ilGenerator, node.Id.IdName, node.Position);
                return null;
            }

            // 空花括号字面量在语法层默认是列表；显式 dict 注解应当消除该歧义，
            // 在 IL 中生成真正的空 Dictionary，才能继续调用 Keys/Values 等字典方法。
            if ((node.Value is ListLiteralExpression { Elements.Count: 0 } or ListLangValue { Value.Count: 0, Values.Count: 0 }) &&
                resolvedAnnotation is not null &&
                (resolvedAnnotation.Equals("dict", StringComparison.OrdinalIgnoreCase) ||
                 resolvedAnnotation.Equals("dictionary", StringComparison.OrdinalIgnoreCase)))
            {
                EmitSetValueToIl(new DictionaryLangValue(position: node.Value.Position), node.Id.IdName,
                    resolvedAnnotation);
            }
            // 未加类型注解的空花括号可能在首次索引写入时成为列表或字典。以 object
            // 保存，避免先固定为 List<object> 后再以字符串键写入而生成无效 IL。
            else if ((node.Value is ListLiteralExpression { Elements.Count: 0 } or ListLangValue { Value.Count: 0, Values.Count: 0 }) &&
                     local.GetLocalVar(node.Id.IdName) is null &&
                     !local.TryGetSharedCapturedLocal(node.Id.IdName, out _))
            {
                node.Value.Accept(this);
                var target = local.GetOrCreateLocalVar(ilGenerator, node.Id.IdName, typeof(object));
                ilGenerator.Emit(OpCodes.Stloc, target);
                if (!string.IsNullOrEmpty(resolvedAnnotation))
                {
                    var emptyAnnotation = DeletionAnalysis.IsConstAnnotation(resolvedAnnotation)
                        ? resolvedAnnotation["const".Length..].Trim()
                        : resolvedAnnotation.Trim();
                    local.LocalVarAnnotations[node.Id.IdName] = emptyAnnotation;
                    if (ResolveAnnotationTypeInfo(emptyAnnotation, local) is { } emptyType)
                        local.LogicalVarTypes[node.Id.IdName] = emptyType;
                    local.EmitMarkAnnotationActive(ilGenerator, node.Id.IdName);
                }
                local.EmitMarkDeletionFlagValid(ilGenerator, node.Id.IdName);
            }
            else
            {
                // 普通变量赋值: name <- value
                EmitSetValueToIl(node.Value, node.Id.IdName, resolvedAnnotation);
            }
        }
        else if (node.LeftExpression is not null)
        {
            if (node.LeftExpression is Operation operation)
            {
                // 处理数组解构赋值: [a, b, c] <- array
                if (operation is { Left: LangId { IdName: "array_destruct" }, Opera: LangTokenType.LeftBracket })
                {
                    // 解析解构的标识符列表
                    var identifiersStr = operation.Right?.ToString() ??
                                         throw new InvalidOperationError(node, "数组解构赋值需要有效的标识符列表");
                    var identStrs = identifiersStr.Split(',');

                    // 与剩余解构走同一条「先校验后写入」路径：来源类型与长度校验由 Runtime
                    // 一次完成，目标槽位先拓宽为 object，避免把引用写进既有 int 等定型槽。
                    var names = identStrs.Select(s => s.Trim()).ToArray();
                    foreach (var name in names)
                    {
                        if (name is "null" or "_") continue;
                        PrepareDestructuredTargetSlot(name);
                    }

                    node.Value.Accept(this);
                    var valueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (valueType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, valueType);
                    }

                    ilGenerator.Emit(OpCodes.Ldc_I4, names.Length);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Execution.RestDestructuringRuntime).GetMethod(
                            nameof(Old8Lang.Execution.RestDestructuringRuntime.StageArrayFixed),
                            [typeof(object), typeof(int)])!);

                    var stagedLocal = ilGenerator.DeclareLocal(typeof(object[]));
                    ilGenerator.Emit(OpCodes.Stloc, stagedLocal);

                    // 写回前先按目标注解校验全部元素（含后续写入的），失败不修改任何目标。
                    for (var validationIndex = 0; validationIndex < names.Length; validationIndex++)
                    {
                        EmitValidateStagedTarget(names[validationIndex], stagedLocal, validationIndex);
                    }

                    for (var i = 0; i < names.Length; i++)
                    {
                        var identStr = names[i];
                        if (identStr == "null") continue; // 跳过空元素
                        // 弃元目标：跳过绑定。
                        if (identStr == "_") continue;

                        EmitReadonlyAssignmentGuard(identStr);
                        ilGenerator.Emit(OpCodes.Ldloc, stagedLocal);
                        ilGenerator.Emit(OpCodes.Ldc_I4, i);
                        ilGenerator.Emit(OpCodes.Ldelem_Ref);
                        if (local.IsReadonlyName(identStr))
                        {
                            ilGenerator.Emit(OpCodes.Pop);
                            continue;
                        }

                        EmitRestDestructuredTargetStore(identStr, node.Position);
                    }

                    return null;
                }

                // 处理对象解构赋值: {name, age} <- person
                if (operation is { Left: LangId { IdName: "object_destruct" }, Opera: LangTokenType.LeftBrace })
                {
                    // 解析解构的属性列表
                    var propertiesStr = operation.Right?.ToString() ??
                                        throw new InvalidOperationError(node, "对象解构赋值需要有效的属性列表");
                    var propStrings = propertiesStr.Split(',');

                    // 生成右侧对象值的IL
                    node.Value.Accept(this);
                    var objectValueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (objectValueType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, objectValueType);
                    }

                    // 保存右侧对象值到局部变量
                    var objLocal = ilGenerator.DeclareLocal(typeof(object));
                    ilGenerator.Emit(OpCodes.Stloc, objLocal);

                    // 遍历属性列表，生成解构赋值IL
                    foreach (var propStr in propStrings)
                    {
                        var propStrTrimmed = propStr.Trim();
                        string propName, aliasName;

                        if (propStrTrimmed.Contains(":"))
                        {
                            // 处理带别名的对象解构：name: newName
                            var parts = propStrTrimmed.Split(':');
                            propName = parts[0].Trim();
                            aliasName = parts[1].Trim();
                        }
                        else
                        {
                            // 只有属性名，没有别名
                            propName = propStrTrimmed;
                            aliasName = propStrTrimmed;
                        }

                        // 加载对象与字段名，经 Runtime 统一入口按解释器基线读取实例字段
                        ilGenerator.Emit(OpCodes.Ldloc, objLocal);
                        ilGenerator.Emit(OpCodes.Ldstr, propName);
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(ObjectDestructuringRuntime).GetMethod(
                                nameof(ObjectDestructuringRuntime.GetField))!);

                        // 显式别名 `_` 是弃元：属性读取仍然执行，只丢弃结果。
                        if (propStrTrimmed.Contains(":") && aliasName == "_")
                        {
                            ilGenerator.Emit(OpCodes.Pop);
                            continue;
                        }

                        EmitReadonlyAssignmentGuard(aliasName);
                        if (local.IsReadonlyName(aliasName))
                        {
                            ilGenerator.Emit(OpCodes.Pop);
                            continue;
                        }

                        EmitDestructuredObjectFieldStore(aliasName, node.Position);
                    }

                    return null;
                }

                // 处理成员访问或索引访问赋值: left.right <- value 或 left[right] <- value
                if (operation is { Opera: LangTokenType.Dot, Right: LangId memberId })
                {
                    // 成员访问赋值: left.right <- value

                    // super.field <- value：没有父类时与读取/super.method() 同口径，
                    // 在写入点抛运行期 INVALID_OPERATION_ERROR（批次 47）。
                    if (operation.Left is SuperExpression &&
                        !DotOperatorILHelper.EmitSuperFieldParentGuard(ilGenerator, local, operation,
                            memberId.Position))
                    {
                        return null;
                    }

                    // 类名仅用于解析静态成员，并不是可加载的运行期变量。
                    if (operation.Left is LangId classId &&
                        local.ClassVar.TryGetValue(classId.IdName, out var classType))
                    {
                        // TypeBuilder 在 CreateType 前不支持反射查询字段；当前类的
                        // FieldVar 已持有相应的 FieldBuilder。
                        FieldInfo? staticField = classType is TypeBuilder && classType == local.InClassEnv
                            ? local.FieldVar.GetValueOrDefault(memberId.IdName)
                            : classType.GetField(memberId.IdName,
                                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                        if (staticField is not null && !staticField.IsStatic)
                        {
                            staticField = null;
                        }
                        if (staticField is not null)
                        {
                            node.Value.Accept(this);
                            var valueType = node.Value.Accept(new TypeInferenceVisitor(local));
                            if (staticField.FieldType == typeof(object) && valueType?.IsValueType == true)
                            {
                                ilGenerator.Emit(OpCodes.Box, valueType);
                            }
                            else if (staticField.FieldType.IsValueType && valueType == typeof(object))
                            {
                                ilGenerator.Emit(OpCodes.Unbox_Any, staticField.FieldType);
                            }

                            ilGenerator.Emit(OpCodes.Stsfld, staticField);
                            return null;
                        }

                        var staticProperty = classType.GetProperty(memberId.IdName,
                            BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                        var staticSetter = staticProperty?.GetSetMethod();
                        if (staticSetter is not null && staticSetter.IsStatic)
                        {
                            node.Value.Accept(this);
                            ilGenerator.Emit(OpCodes.Call, staticSetter);
                            return null;
                        }
                    }

                    // 泛型类型引用（如 Counter<T>.count）不是 LangId；其 OutputType
                    // 已是具体特化类型，仍应直接写入静态字段，不能先实例化接收者。
                    if (operation.Left is GenericInstanceExpression { IsFunctionCall: false } genericStaticOwner)
                    {
                        var specializedType = genericStaticOwner.Accept(new TypeInferenceVisitor(local));
                        FieldInfo? staticField = local.FieldVar.GetValueOrDefault(memberId.IdName);
                        if (staticField?.IsStatic != true)
                        {
                            staticField = specializedType is TypeBuilder && specializedType == local.InClassEnv
                                ? local.FieldVar.GetValueOrDefault(memberId.IdName)
                                : specializedType?.GetField(memberId.IdName,
                                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                        }
                        if (staticField is not null && !staticField.IsStatic)
                        {
                            staticField = null;
                        }

                        // 泛型类的静态字段由未特化类名的外壳类型承载，特化类型不各存一份；
                        // 特化类型上找不到时回到外壳，保证 Counter<int>.total / Counter.total 共享存储。
                        if (staticField is null &&
                            DotOperatorILHelper.TryResolveGenericStaticShell(genericStaticOwner, local) is { } shellType)
                        {
                            var shellField = shellType.GetField(memberId.IdName,
                                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                            if (shellField is { IsStatic: true })
                            {
                                staticField = shellField;
                            }
                        }

                        if (staticField is not null)
                        {
                            node.Value.Accept(this);
                            var valueType = node.Value.Accept(new TypeInferenceVisitor(local));
                            if (staticField.FieldType == typeof(object) && valueType?.IsValueType == true)
                            {
                                ilGenerator.Emit(OpCodes.Box, valueType);
                            }
                            else if (staticField.FieldType.IsValueType && valueType == typeof(object))
                            {
                                ilGenerator.Emit(OpCodes.Unbox_Any, staticField.FieldType);
                            }

                            ilGenerator.Emit(OpCodes.Stsfld, staticField);
                            return null;
                        }
                    }

                    // 检查是否是this访问（如this.name <- value）
                    if ((operation.Left is LangId { IdName: "this" } || operation.Left is ThisExpression) &&
                        local.InClassEnv is not null)
                    {
                        // 先查找字段信息，区分静态字段与实例字段，避免静态字段多余压栈 this 并错发 Stfld
                        if (local.FieldVar.TryGetValue(memberId.IdName, out var fieldInfo))
                        {
                            // 找到了字段
                        }
                        // 如果 FieldVar 中没有，尝试从当前类型或父类中获取
                        else if (local.InClassEnv is TypeBuilder typeBuilder)
                        {
                            // 对于 TypeBuilder，尝试从基类中查找字段
                            var baseType = typeBuilder.BaseType;
                            while (baseType is not null && baseType != typeof(object))
                            {
                                fieldInfo = baseType.GetField(memberId.IdName,
                                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                                if (fieldInfo is not null) break;
                                baseType = baseType.BaseType;
                            }
                        }
                        else
                        {
                            // 对于已创建的类型，直接获取字段
                            fieldInfo = local.InClassEnv.GetField(memberId.IdName,
                                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                        }

                        if (fieldInfo is null)
                        {
                            var thisSetter = DotOperatorILHelper.FindSyntheticPropertyAccessor(
                                local.InClassEnv, memberId.IdName, isWrite: true, local, out var thisSetterInitOnly);
                            if (thisSetter is not null)
                            {
                                DotOperatorILHelper.EnsureSyntheticAccessorAccessible(
                                    thisSetter, local.InClassEnv, local, memberId.IdName, memberId.Position);
                                new ThisExpression().Accept(new CompilerVisitor(ilGenerator, local));
                                if (thisSetterInitOnly)
                                {
                                    ilGenerator.Emit(OpCodes.Dup);
                                    ilGenerator.Emit(OpCodes.Ldstr, memberId.IdName);
                                    ilGenerator.Emit(OpCodes.Call,
                                        typeof(Old8Lang.Execution.PropertyInitGuard).GetMethod(
                                            nameof(Old8Lang.Execution.PropertyInitGuard.EnsureInitializing))!);
                                }
                                node.Value.Accept(this);
                                var setterValueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                                var setterParamType = DotOperatorILHelper.GetSyntheticAccessorParameterType(
                                    thisSetter, local.InClassEnv, local);
                                if (setterParamType == typeof(object) && setterValueType.IsValueType)
                                    ilGenerator.Emit(OpCodes.Box, setterValueType);
                                else if (setterParamType.IsValueType && setterValueType == typeof(object))
                                    ilGenerator.Emit(OpCodes.Unbox_Any, setterParamType);
                                ilGenerator.Emit(thisSetter.IsStatic ? OpCodes.Call : OpCodes.Callvirt, thisSetter);
                                if (DotOperatorILHelper.GetSyntheticAccessorReturnType(thisSetter, local.InClassEnv, local) != typeof(void))
                                    ilGenerator.Emit(OpCodes.Pop);
                                return null;
                            }
                            // 字段只能由类体声明；只在 init 里写 this.x <- ... 不创建字段。
                            // 以前这里会把 this 留在求值栈上直接 return，导致运行期
                            // “Common Language Runtime detected an invalid program”，
                            // 现在改为编译期给出明确诊断。
                            // 泛型类的方法在特化类型（Box_Int32）上编译，诊断里还原成用户写的类名。
                            var className = local.GenericClassSpecializations
                                .FirstOrDefault(pair => pair.Value == local.InClassEnv).Key
                                ?.Split('$')[0];
                            throw new FieldNotDeclaredError(node, memberId.IdName,
                                string.IsNullOrEmpty(className) ? local.InClassEnv.Name : className);
                        }

                        // 静态字段通过 this.staticField <- value 写入时，直接发射 Stsfld，不压栈 this
                        if (fieldInfo.IsStatic)
                        {
                            node.Value.Accept(this);
                            var staticFieldValueType = node.Value.Accept(new TypeInferenceVisitor(local));
                            EmitMemberNullGuard(fieldInfo.FieldType, memberId.IdName, staticFieldValueType);
                            EmitFieldValueConversion(fieldInfo.FieldType, staticFieldValueType);
                            ilGenerator.Emit(OpCodes.Stsfld, fieldInfo);
                            return null;
                        }

                        // 加载 node；捕获 node 的 lambda 会从闭包环境读取实例。
                        new ThisExpression().Accept(new CompilerVisitor(ilGenerator, local));

                        if (fieldInfo is FieldBuilder && local.TryGetCapturedLocal("this", out _))
                        {
                            ilGenerator.Emit(OpCodes.Ldstr, memberId.IdName);
                            node.Value.Accept(this);
                            var dynamicValueType = node.Value.Accept(new TypeInferenceVisitor(local));
                            if (dynamicValueType?.IsValueType == true)
                            {
                                ilGenerator.Emit(OpCodes.Box, dynamicValueType);
                            }

                            ilGenerator.Emit(OpCodes.Call,
                                typeof(DotOperatorILHelper).GetMethod(
                                    nameof(DotOperatorILHelper.SetDynamicObjectPropertyInCurrentClass))!);
                            return null;
                        }

                        // 加载右值
                        node.Value.Accept(this);
                        var thisFieldValueType = node.Value.Accept(new TypeInferenceVisitor(local));
                        EmitMemberNullGuard(fieldInfo.FieldType, memberId.IdName, thisFieldValueType);

                        // 值类型与字段类型不匹配时按字段类型转换（含语言值解包）
                        EmitFieldValueConversion(fieldInfo.FieldType, thisFieldValueType);

                        ilGenerator.Emit(OpCodes.Stfld, fieldInfo);
                        new ThisExpression().Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Ldstr, memberId.IdName);
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                                nameof(Old8Lang.Execution.ObjectInitializerRuntime.MarkMemberAssigned))!);

                        return null;
                    }

                    // 非this访问，正常处理。先确定接收者静态类型，再按三条路径发射：
                    // 静态字段/属性写入；类体内尚未 CreateType 的字段；运行期动态写入。
                    // 接收者与右值一旦入栈都必须被消费，否则顶层方法会因栈失衡被 CLR 拒绝。
                    var leftType = operation.Left!.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);

                    FieldInfo? memberField = null;
                    PropertyInfo? memberProperty = null;
                    FieldInfo? pendingMember = null;
                    MethodInfo? syntheticSetter = null;
                    var syntheticSetterInitOnly = false;
                    // 持久化模式下 CreateType() 返回的仍是 TypeBuilder，IsCreated() 为 true 时可直接反射字段并发射 stfld。
                    if (LocalManager.CanUseTypeToken(leftType, local.IsPersistedAssemblyMode) && leftType != typeof(object))
                    {
                        memberField = leftType.GetField(memberId.IdName);
                        if (memberField is null)
                        {
                            var candidate = leftType.GetProperty(memberId.IdName);
                            if (candidate is not null && candidate.GetSetMethod() is not null)
                            {
                                memberProperty = candidate;
                            }
                        }
                    }
                    else if (leftType is TypeBuilder && leftType == local.InClassEnv &&
                             local.FieldVar.TryGetValue(memberId.IdName, out var pendingField))
                    {
                        pendingMember = pendingField;
                    }

                    if (memberField is null && memberProperty is null && pendingMember is null)
                    {
                        syntheticSetter = DotOperatorILHelper.FindSyntheticPropertyAccessor(
                            leftType, memberId.IdName, isWrite: true, local, out syntheticSetterInitOnly);
                        if (syntheticSetter is not null)
                        {
                            DotOperatorILHelper.EnsureSyntheticAccessorAccessible(
                                syntheticSetter, leftType, local, memberId.IdName, memberId.Position);

                        }
                    }

                    // 加载左对象
                    operation.Left!.Accept(new CompilerVisitor(ilGenerator, local));

                    if (syntheticSetter is not null)
                    {
                        if (syntheticSetterInitOnly)
                        {
                            ilGenerator.Emit(OpCodes.Dup);
                            ilGenerator.Emit(OpCodes.Ldstr, memberId.IdName);
                            ilGenerator.Emit(OpCodes.Call,
                                typeof(Old8Lang.Execution.PropertyInitGuard).GetMethod(
                                    nameof(Old8Lang.Execution.PropertyInitGuard.EnsureInitializing))!);
                        }
                        node.Value.Accept(this);
                        var setterValueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                        var setterParamType = DotOperatorILHelper.GetSyntheticAccessorParameterType(
                            syntheticSetter, leftType, local);
                        if (setterParamType == typeof(object) && setterValueType.IsValueType)
                            ilGenerator.Emit(OpCodes.Box, setterValueType);
                        else if (setterParamType.IsValueType && setterValueType == typeof(object))
                            ilGenerator.Emit(OpCodes.Unbox_Any, setterParamType);
                        ilGenerator.Emit(syntheticSetter.IsStatic ? OpCodes.Call : OpCodes.Callvirt, syntheticSetter);
                        if (DotOperatorILHelper.GetSyntheticAccessorReturnType(syntheticSetter, leftType, local) != typeof(void))
                            ilGenerator.Emit(OpCodes.Pop);
                        return null;
                    }

                    if (memberField is not null)
                    {
                        if (memberField.IsPrivate &&
                            !Equals(memberField.DeclaringType, local.InClassEnv) &&
                            Old8Lang.Runtime.Contracts.ContractTypeRegistry.TryGet(memberField.DeclaringType, out var invariantClassContract) &&
                            invariantClassContract is not null &&
                            invariantClassContract.FieldKinds.ContainsKey(memberId.IdName))
                        {
                            throw new Old8Lang.Error.AccessViolationError(node, memberId.IdName,
                                invariantClassContract.ClassName, "private");
                        }

                        // 加载右值
                        node.Value.Accept(this);
                        var memberValueType = node.Value.Accept(new TypeInferenceVisitor(local));
                        EmitMemberNullGuard(memberField.FieldType, memberId.IdName, memberValueType);
                        // 非 this 形式的字段写入同样要按字段类型转换：
                        // 未标注类型的字段是 object，写入 int 时若不装箱，
                        // 字段里存的就是裸 int32，读取时会被当作对象引用，
                        // 运行期直接段错误（而不是抛托管异常）。
                        EmitFieldValueConversion(memberField.FieldType, memberValueType);

                        ilGenerator.Emit(OpCodes.Stfld, memberField);
                    }
                    else if (memberProperty is not null)
                    {
                        node.Value.Accept(this);
                        var propertyValueType = node.Value.Accept(new TypeInferenceVisitor(local));
                        EmitMemberNullGuard(memberProperty.PropertyType, memberId.IdName, propertyValueType);
                        EmitFieldValueConversion(memberProperty.PropertyType, propertyValueType);
                        ilGenerator.Emit(OpCodes.Callvirt, memberProperty.GetSetMethod()!);
                    }
                    else if (pendingMember is not null)
                    {
                        node.Value.Accept(this);
                        var pendingValueType = node.Value.Accept(new TypeInferenceVisitor(local));
                        EmitMemberNullGuard(pendingMember.FieldType, memberId.IdName, pendingValueType);
                        EmitFieldValueConversion(pendingMember.FieldType, pendingValueType);
                        ilGenerator.Emit(OpCodes.Stfld, pendingMember);
                    }
                    else
                    {
                        // object 接收者（如被提升为全局槽位的变量）或静态类型上找不到可写成员：
                        // 与成员读取一致，交给运行期按实例实际类型写入。不能什么都不发射，
                        // 否则接收者与右值留在求值栈上，生成无效 IL（R08）。
                        ilGenerator.Emit(OpCodes.Ldstr, memberId.IdName);
                        node.Value.Accept(this);
                        var dynamicValueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                        if (dynamicValueType.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, dynamicValueType);
                        }

                        ilGenerator.Emit(OpCodes.Call,
                            typeof(DotOperatorILHelper).GetMethod(nameof(DotOperatorILHelper.SetDynamicObjectProperty))!);
                    }
                }
                else if (operation.Opera == LangTokenType.Dot && Runtime.LiteralCollectionRuntimeFactory.TryCreateIndex(operation.Right, out var nestedListItem))
                {
                    // 解析器将 obj.field[key] 表示为 obj . LangListItem(field, key)，
                    // 而不是以 obj.field 作为索引表达式。先在运行期读取该字段，再用
                    // 动态集合写入器完成索引赋值；这也覆盖初始类型为 object 的空字段。
                    operation.Left!.Accept(new CompilerVisitor(ilGenerator, local));
                    var receiverType = operation.Left.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (receiverType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, receiverType);
                    }

                    ilGenerator.Emit(OpCodes.Ldstr, nestedListItem.ListId.IdName);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(DotOperatorILHelper).GetMethod(nameof(DotOperatorILHelper.GetDynamicObjectProperty))!);

                    nestedListItem.Key.Accept(this);
                    var keyType = nestedListItem.Key.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (keyType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, keyType);
                    }

                    node.Value.Accept(this);
                    var valueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (valueType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, valueType);
                    }

                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.SetObjectItem))!);
                    ilGenerator.Emit(OpCodes.Pop);
                    return null;
                }
                else if (operation.Opera == LangTokenType.Dot)
                {
                    // 索引访问赋值: left[right] <- value
                    // 加载左对象
                    operation.Left!.Accept(new CompilerVisitor(ilGenerator, local));
                    // 获取左对象类型
                    var leftType = operation.Left.Accept(new TypeInferenceVisitor(local))!;
                    // 加载索引
                    operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));

                    if (leftType == typeof(object))
                    {
                        var rightType = operation.Right.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                        if (rightType.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, rightType);
                        }

                        node.Value.Accept(this);
                        var dynamicValueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                        if (dynamicValueType.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, dynamicValueType);
                        }

                        ilGenerator.Emit(OpCodes.Call,
                            typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.SetObjectItem))!);
                        ilGenerator.Emit(OpCodes.Pop);
                        return null;
                    }

                    // 非动态集合保留其原生索引和值类型，直接由下方分支发射。
                    node.Value.Accept(this);

                    if (leftType.IsArray)
                    {
                        // 数组索引赋值
                        var elementType = leftType.GetElementType()!;
                        // 获取值的类型
                        var valueType = node.Value.Accept(new TypeInferenceVisitor(local))!;
                        // 如果值类型与元素类型不匹配，添加类型转换或装箱指令
                        if (valueType != elementType)
                        {
                            if (elementType.IsValueType && !valueType.IsValueType)
                            {
                                // 值类型数组，引用类型值需要拆箱
                                ilGenerator.Emit(OpCodes.Unbox_Any, elementType);
                            }
                            else if (!elementType.IsValueType && valueType.IsValueType)
                            {
                                // 引用类型数组，值类型值需要装箱
                                ilGenerator.Emit(OpCodes.Box, valueType);
                            }
                            // 对于其他类型不匹配情况，IL会在运行时处理
                        }

                        // 根据元素类型选择适当的 Stelem 指令
                        if (elementType.IsValueType)
                        {
                            // 对于值类型数组，使用 Stelem 指令
                            ilGenerator.Emit(OpCodes.Stelem, elementType);
                        }
                        else
                        {
                            // 对于引用类型数组，使用 Stelem_Ref 指令
                            ilGenerator.Emit(OpCodes.Stelem_Ref);
                        }
                    }
                    else if (leftType.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(List<>))
                    {
                        // List<T>索引赋值，调用索引器的setter方法
                        var genericArguments = leftType.GetGenericArguments();
                        var itemType = genericArguments[0];
                        // 获取值的类型
                        var valueType = node.Value.Accept(new TypeInferenceVisitor(local))!;
                        // 如果值类型与列表元素类型不匹配，添加类型转换或装箱指令
                        if (valueType != itemType)
                        {
                            if (itemType.IsValueType && !valueType.IsValueType)
                            {
                                // 值类型列表，引用类型值需要拆箱
                                ilGenerator.Emit(OpCodes.Unbox_Any, itemType);
                            }
                            else if (!itemType.IsValueType && valueType.IsValueType)
                            {
                                // 引用类型列表，值类型值需要装箱
                                ilGenerator.Emit(OpCodes.Box, valueType);
                            }
                            // 对于其他类型不匹配情况，IL会在运行时处理
                        }

                        var indexer = leftType.GetProperty("Item")!;
                        ilGenerator.Emit(OpCodes.Callvirt, indexer.GetSetMethod()!);
                    }
                    else if (leftType.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                    {
                        // Dictionary<TKey, TValue>索引赋值，调用索引器的setter方法
                        var indexer = leftType.GetProperty("Item")!;
                        ilGenerator.Emit(OpCodes.Callvirt, indexer.GetSetMethod()!);
                    }
                }
            }
            else if (Runtime.LiteralCollectionRuntimeFactory.TryCreateIndex(node.LeftExpression, out var listItem))
            {
                // 处理LangListItem索引赋值: listId[key] <- value
                // 获取集合类型
                var listType = listItem.ListId.Accept(new TypeInferenceVisitor(local));

                // 元组在 IL 里是 ValueTuple<...>，写入路径只覆盖数组与 List<T>。
                // 不拦截会让 tuple/index/value 三个值滞留在求值栈上，验证期判为无效程序；
                // 这里改为与 VM 一致的语言级错误。
                if (listType is { IsGenericType: true } &&
                    listType.GetGenericTypeDefinition().FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) == true)
                {
                    throw new TypeError(node, "无法对类型 Tuple 执行索引赋值");
                }

                // 加载集合对象
                listItem.ListId.Accept(this);

                if (listType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(listType))
                {
                    listItem.Key.Accept(this);
                    var keyType = listItem.Key.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (keyType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, keyType);
                    }

                    node.Value.Accept(this);
                    var valueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (valueType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, valueType);
                    }

                    ilGenerator.Emit(OpCodes.Callvirt,
                        typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject._setitem))!);
                    return null;
                }

                if (listType == typeof(object))
                {
                    listItem.Key.Accept(this);
                    var keyType = listItem.Key.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (keyType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, keyType);
                    }

                    node.Value.Accept(this);
                    var valueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (valueType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, valueType);
                    }

                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.SetObjectItem))!);

                    // SetObjectItem 可能把空集合提升并返回新对象，需要写回绑定。
                    // 异步状态机里绑定已提升为 MoveNext 外的字段，LocalVar 中的
                    // LocalBuilder 属于启动方法，不能用于 MoveNext 发射。
                    if (local.AsyncStateMachineGenerator is not null &&
                        local.AsyncStateMachineGenerator.GetVariableType(listItem.ListId.IdName) is not null)
                    {
                        local.StoreVariable(ilGenerator, listItem.ListId.IdName, node.Position);
                    }
                    else if (local.GetLocalVar(listItem.ListId.IdName) is { } target)
                    {
                        ilGenerator.Emit(OpCodes.Stloc, target);
                    }
                    else if (local.ArgumentIndices.TryGetValue(listItem.ListId.IdName, out var argumentIndex))
                    {
                        // 形参不是局部槽：空列表提升为字典时 SetObjectItem 会返回新集合，
                        // 必须写回参数槽，函数内后续读取才能看到提升后的对象。
                        ilGenerator.Emit(OpCodes.Starg, argumentIndex);
                    }
                    else if (local.Globals is { } globals && globals.IsSlotScoped(listItem.ListId.IdName))
                    {
                        var slotName = globals.ResolveSlotName(listItem.ListId.IdName);
                        Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                            ilGenerator, local, slotName,
                            globals.GetType(slotName), typeof(object));
                    }
                    else
                    {
                        throw new InvalidOperationError(node,
                            $"无法写回动态集合 '{listItem.ListId.IdName}'");
                    }

                    return null;
                }

                // DictionaryLangValue 是解释器的语言值：键与值都要包装成语言值后调用 Set，
                // 否则原生 string/int 会被当作 LangValueType 传入，生成无效 IL。
                if (listType == typeof(DictionaryLangValue))
                {
                    IlValueBridge.EmitLoadWrapped(listItem.Key, ilGenerator, local);
                    IlValueBridge.EmitLoadWrapped(node.Value, ilGenerator, local);
                    ilGenerator.Emit(OpCodes.Callvirt,
                        typeof(DictionaryLangValue).GetMethod(nameof(DictionaryLangValue.Set))!);
                    return null;
                }

                // 其余语言集合（ListLangValue / ArrayLangValue / TupleLangValue 等 ILangList）：
                // 解释器的写入是「索引与值都转成语言值后调用 Set」（含元素类型转换，例如
                // char 列表写入字符串 'Q'）。这里必须发射这个调用——什么都不发射会让
                // 集合、索引、值三个值滞留在求值栈上，CLR 判为无效程序（IL001）。
                if (listType is not null && typeof(ILangList).IsAssignableFrom(listType))
                {
                    IlValueBridge.EmitLoadWrapped(listItem.Key, ilGenerator, local);
                    IlValueBridge.EmitLoadWrapped(node.Value, ilGenerator, local);
                    ilGenerator.Emit(OpCodes.Callvirt, typeof(ILangList).GetMethod(nameof(ILangList.Set))!);
                    return null;
                }

                // 对于字典，需要在加载键和值时进行类型转换
                if (listType!.IsGenericType && listType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                {
                    var genericArgs = listType.GetGenericArguments();
                    var dictKeyType = genericArgs[0];
                    var dictValueType = genericArgs[1];

                    // 加载键并进行类型转换
                    listItem.Key.Accept(this);
                    var keyType = listItem.Key.Accept(new TypeInferenceVisitor(local));
                    if (keyType != dictKeyType)
                    {
                        if (dictKeyType.IsValueType && !keyType!.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Unbox_Any, dictKeyType);
                        }
                        else if (!dictKeyType.IsValueType && keyType!.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, keyType);
                        }
                    }

                    // 加载值并进行类型转换
                    node.Value.Accept(this);
                    var valueType = node.Value.Accept(new TypeInferenceVisitor(local));
                    if (valueType != dictValueType)
                    {
                        if (dictValueType.IsValueType && !valueType!.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Unbox_Any, dictValueType);
                        }
                        else if (!dictValueType.IsValueType && valueType!.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, valueType);
                        }
                    }

                    // 调用字典的set_Item方法
                    var indexer = listType.GetProperty("Item")!;
                    ilGenerator.Emit(OpCodes.Callvirt, indexer.GetSetMethod()!);
                    return null;
                }

                // 对于非字典类型，按原来的方式加载。
                if (listType == typeof(string))
                {
                    // 字符串是不可变的，不支持赋值
                    throw new InvalidOperationError(node, "字符串是不可变的，不支持索引赋值");
                }

                if (listType.IsArray ||
                    listType.IsGenericType && listType.GetGenericTypeDefinition() == typeof(List<>))
                {
                    // 索引键按 object 传入，由运行期辅助器校验必须是整数并归一化负索引：
                    // 直接把键 Unbox_Any 成 int 会在字符串键时生成无效 IL（IL 静默得到错误结果），
                    // 或抛出裸 CLR 异常。错误码与解释器一致（TYPE_ERROR）。
                    listItem.Key.Accept(this);
                    var keyType = listItem.Key.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (keyType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, keyType);
                    }

                    node.Value.Accept(this);
                    var assignedType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (assignedType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, assignedType);
                    }

                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlIndexHelper).GetMethod(listType.IsArray
                            ? nameof(IlIndexHelper.SetArrayItem)
                            : nameof(IlIndexHelper.SetListItem))!);
                    return null;
                }

                // 其它集合类型沿用历史行为：按 int 下标发射键与值。
                listItem.EmitIntIndex(ilGenerator, local);
                node.Value.Accept(this);
            }
        }
    
    
        return null;
    }

} 
