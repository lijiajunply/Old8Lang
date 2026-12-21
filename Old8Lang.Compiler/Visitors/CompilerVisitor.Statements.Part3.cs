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

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// <summary>
    /// 访问 SetStatement 节点（编译器）
    /// </summary>

    /// <summary>
    /// 无注解重新赋值时，取变量声明时的注解及其对应的 CLR 类型。
    /// </summary>
    /// <remarks>
    /// 绑定的注解在声明处写进 <see cref="LocalManager.LocalVarAnnotations"/>（全局变量在
    /// <c>GlobalVariableScope</c>），这里只读取，不写入。
    /// 期望类型必须由注解本身解析，不能用槽位类型：IL 会把 `o : object <- 1` 的槽位
    /// 按初始值收窄成 int，用槽位类型会把合法的 `o <- "x"` 误判成类型错误。
    /// </remarks>
    private static (string Annotation, Type Expected, bool IsGlobal) ResolveRebindTargetType(LocalManager local, string name)
    {
        if (local.IsCatchShadowed(name))
        {
            return ("", typeof(object), false);
        }

        var annotation = local.GetEffectiveLocalAnnotation(name);
        var isGlobal = false;
        if (string.IsNullOrEmpty(annotation) && local.Globals is { } globals && globals.IsGlobalScoped(name))
        {
            annotation = globals.GetScopedAnnotation(name);
            isGlobal = true;
        }

        if (string.IsNullOrEmpty(annotation))
        {
            return ("", typeof(object), false);
        }

        var expected = new LangId(name, annotation).Accept(new TypeInferenceVisitor(local));
        return (annotation, expected ?? typeof(object), isGlobal);
    }

    /// <summary>
    /// 赋值场景的类型兼容判断（与解释器/VM 的自动转换保持一致）。
    /// </summary>
    private static bool IsTypeCompatibleForAssignment(Type expected, Type actual)
    {
        if (expected == actual || expected.IsAssignableFrom(actual))
        {
            return true;
        }

        // 赋值方向与解释器/VM 的 TypeChecker 一致：只允许 int -> double 的提升。
        // 反向（double -> int）需要显式 `as int` / 构造函数转换，不能静默截断。
        if (expected == typeof(double) && actual == typeof(int))
        {
            return true;
        }

        // 值类型写入 string 注解时有 ToString 转换
        if (expected == typeof(string) && actual.IsValueType)
        {
            return true;
        }

        return false;
    }

    private void EmitDestructuredStore(string name, Type valueType)
    {
        // 先保存栈顶元素，后续写入闭包或字段需要先加载接收者。
        var value = ilGenerator.DeclareLocal(valueType);
        ilGenerator.Emit(OpCodes.Stloc, value);

        void LoadAs(Type targetType)
        {
            ilGenerator.Emit(OpCodes.Ldloc, value);
            if (valueType == targetType) return;
            if (!targetType.IsValueType && valueType.IsValueType && targetType.IsAssignableFrom(valueType))
                ilGenerator.Emit(OpCodes.Box, valueType);
            else if (valueType == typeof(object) && targetType.IsValueType)
                ilGenerator.Emit(OpCodes.Unbox_Any, targetType);
            else if (!valueType.IsValueType && !targetType.IsValueType && !targetType.IsAssignableFrom(valueType))
                ilGenerator.Emit(OpCodes.Castclass, targetType);
            else if (targetType == typeof(double) && valueType == typeof(int))
                ilGenerator.Emit(OpCodes.Conv_R8);
            else if (valueType != targetType && !targetType.IsAssignableFrom(valueType))
                throw new InvalidOperationException($"无法将 {valueType.Name} 赋给 {name}");
        }

        if (local.AsyncStateMachineGenerator is { } asyncStateMachine)
        {
            var fieldType = asyncStateMachine.GetVariableType(name);
            if (fieldType is null && local.Globals is { } asyncGlobals && asyncGlobals.IsSlotScoped(name))
            {
                ilGenerator.Emit(OpCodes.Ldloc, value);
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                    ilGenerator, local, asyncGlobals.ResolveSlotName(name),
                    asyncGlobals.GetScopedType(name), valueType);
                return;
            }

            fieldType ??= valueType;
            local.DefineVariable(ilGenerator, name, fieldType);
            LoadAs(fieldType);
            asyncStateMachine.StoreVariable(ilGenerator, name);
            return;
        }

        if (local.TryGetSharedCapturedLocal(name, out var sharedCaptured))
        {
            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            LoadAs(typeof(object));
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            return;
        }

        if (local.TryGetCapturedLocal(name, out var captured))
        {
            if (captured.DirectField is { } directField)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
                LoadAs(directField.FieldType);
                ilGenerator.Emit(OpCodes.Stfld, directField);
                return;
            }

            local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
            LoadAs(typeof(object));
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            return;
        }

        if (!local.LocalVar.ContainsKey(name) && !local.ArgumentIndices.ContainsKey(name) &&
            local.FieldVar.TryGetValue(name, out var field))
        {
            if (!field.IsStatic)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
            }

            LoadAs(field.FieldType);
            ilGenerator.Emit(field.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld, field);
            return;
        }

        if (local.ArgumentIndices.TryGetValue(name, out var argument))
        {
            LoadAs(local.LocalVarTypes.GetValueOrDefault(name, typeof(object)));
            ilGenerator.Emit(OpCodes.Starg, argument);
            local.EmitMarkDeletionFlagValid(ilGenerator, name);
            return;
        }

        if (!local.LocalVar.ContainsKey(name) && local.Globals is { } globals &&
            (globals.IsSlotScoped(name) || (!local.IsTopLevelScope && globals.IsGlobalScoped(name))))
        {
            var slotName = globals.ResolveSlotName(name);
            globals.Promote(slotName);
            ilGenerator.Emit(OpCodes.Ldloc, value);
            Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                ilGenerator, local, slotName, globals.GetType(slotName), valueType);
            return;
        }

        var target = local.GetOrCreateLocalVar(ilGenerator, name, valueType);
        LoadAs(target.LocalType);
        ilGenerator.Emit(OpCodes.Stloc, target);
        local.EmitMarkDeletionFlagValid(ilGenerator, name);
    }

    /// <summary>
    /// 数组剩余解构 <c>[head, ..tail] &lt;- 来源</c>：
    /// 右值只求值一次，长度/类型校验与暂存由 Runtime 统一完成，再逐项写回目标。
    /// </summary>
    private void EmitRestDestructuring(SetStatement node, ArrayDestructuringPattern pattern)
    {
        PrepareRestDestructuredTargetSlots(pattern);
        node.Value.Accept(this);
        var valueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (valueType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, valueType);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, pattern.Targets.Count);
        ilGenerator.Emit(pattern.Rest.IsDiscard ? OpCodes.Ldc_I4_0 : OpCodes.Ldc_I4_1);
        ilGenerator.Emit(OpCodes.Call,
            typeof(Old8Lang.Execution.RestDestructuringRuntime).GetMethod(
                nameof(Old8Lang.Execution.RestDestructuringRuntime.Stage))!);

        var stagedLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Stloc, stagedLocal);

        // 写回前先按目标注解校验全部定长目标与剩余捕获，失败不修改任何目标。
        for (var validationIndex = 0; validationIndex < pattern.Targets.Count; validationIndex++)
        {
            if (pattern.Targets[validationIndex].IsDiscard) continue;
            EmitValidateStagedTarget(pattern.Targets[validationIndex].Name, stagedLocal, validationIndex);
        }

        if (!pattern.Rest.IsDiscard)
        {
            EmitValidateStagedTarget(pattern.Rest.Name, stagedLocal, pattern.Targets.Count);
        }

        for (var index = 0; index < pattern.Targets.Count; index++)
        {
            var target = pattern.Targets[index];
            if (target.IsDiscard) continue;

            EmitReadonlyAssignmentGuard(target.Name);
            ilGenerator.Emit(OpCodes.Ldloc, stagedLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            // const 目标只落守卫异常：不能再进入存储路径，否则其重定型逻辑会
            // 在本函数后续读取处换成未初始化的新槽，读到 null。
            if (local.IsReadonlyName(target.Name))
            {
                ilGenerator.Emit(OpCodes.Pop);
                continue;
            }

            EmitRestDestructuredTargetStore(target.Name, node.Position);
        }

        if (!pattern.Rest.IsDiscard)
        {
            EmitReadonlyAssignmentGuard(pattern.Rest.Name);
            ilGenerator.Emit(OpCodes.Ldloc, stagedLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, pattern.Targets.Count);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            if (local.IsReadonlyName(pattern.Rest.Name))
            {
                ilGenerator.Emit(OpCodes.Pop);
                return;
            }

            EmitRestDestructuredTargetStore(pattern.Rest.Name, node.Position);
        }
    }

    /// <summary>
    /// 剩余解构的目标可能改变变量的静态类型（例如列表来源解构到同名变量），
    /// 与普通赋值一致改用 object 槽承载。迁移发生在求值与校验之前，先把当前值
    /// 复制进新槽：这样 Stage 抛错（类型/长度校验）后读取目标仍是原值，满足
    /// 「校验失败不改目标」；同时避免 try 块内改换槽位后外层读到未初始化的新槽。
    /// </summary>
    private void PrepareRestDestructuredTargetSlots(ArrayDestructuringPattern pattern)
    {
        foreach (var target in pattern.Targets)
        {
            if (!target.IsDiscard) PrepareDestructuredTargetSlot(target.Name);
        }

        if (!pattern.Rest.IsDiscard) PrepareDestructuredTargetSlot(pattern.Rest.Name);
    }

    /// <summary>
    /// 解构目标若是已定型的局部槽，先迁移到 object 槽并复制当前值，
    /// 使随后写入的任意元素不会落进错误类型的 CLR 槽。
    /// </summary>
    private void PrepareDestructuredTargetSlot(string name)
    {
        if (name == "_" || local.IsReadonlyName(name)) return;
        if (local.GetLocalVar(name) is not { } existing) return;
        var existingType = existing.LocalType;
        if (existingType is null || existingType == typeof(object)) return;
        if (local.TryGetSharedCapturedLocal(name, out _) ||
            local.TryGetCapturedLocal(name, out _) ||
            local.ArgumentIndices.ContainsKey(name))
        {
            return;
        }

        ilGenerator.Emit(OpCodes.Ldloc, existing);
        if (existingType.IsValueType) ilGenerator.Emit(OpCodes.Box, existingType);

        local.RemoveLocalVar(name);
        var slot = ilGenerator.DeclareLocal(typeof(object));
        local.AddLocalVar(name, slot);
        local.LocalVarTypes[name] = typeof(object);
        ilGenerator.Emit(OpCodes.Stloc, slot);
    }

    /// <summary>
    /// 剩余解构的目标可能改变变量的静态类型（例如列表来源解构到同名变量），
    /// 与普通赋值一致改用 object 槽承载，避免把新值硬转成旧槽类型。
    /// </summary>
    private void EmitRestDestructuredTargetStore(string name, SourcePosition position)
    {
        EmitDestructuredObjectFieldStore(name, position);
    }

    private void EmitReadonlyAssignmentGuard(string name)
    {
        if (!local.IsReadonlyName(name)) return;

        ilGenerator.Emit(OpCodes.Ldstr, "object");
        ilGenerator.Emit(OpCodes.Ldstr, name);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowReadonlyAssignment))!);
        ilGenerator.Emit(OpCodes.Pop);
    }

    /// <summary>
    /// 元组解构的一层：栈顶为来源值，先经共享 Runtime 校验长度并取齐元素，
    /// 再把整棵嵌套模式预校验一遍，最后按模式写回。这样后续嵌套分支校验失败时，
    /// 本层与更外层已取出的目标都还没写入，失败保持原子。
    /// </summary>
    private void EmitStagedTuplePattern(SetStatement node, IReadOnlyList<LangExpression> pattern)
    {
        // 槽位迁移必须在取齐与校验之前完成：PrepareDestructuredTargetSlot 会复制当前值到
        // 新的 object 槽，迁移后若校验抛错，后续读取目标仍是原值；写入阶段再迁移则会
        // 让「迁移后的槽」保持未初始化，catch 之后读到 null。
        PrepareStagedTupleTargets(pattern);

        ilGenerator.Emit(OpCodes.Ldc_I4, pattern.Count);
        ilGenerator.Emit(OpCodes.Call,
            typeof(RestDestructuringRuntime).GetMethod(
                nameof(RestDestructuringRuntime.StageTupleFixed),
                new[] { typeof(object), typeof(int) })!);
        var stagedLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Stloc, stagedLocal);

        EmitValidateNestedTupleBranches(pattern, stagedLocal);

        for (var i = 0; i < pattern.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, stagedLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);

            switch (pattern[i])
            {
                case LangId id:
                    EmitReadonlyAssignmentGuard(id.IdName);
                    // 弃元/const 目标：元素已取出，只丢弃、不绑定（const 守卫已抛异常）。
                    if (id.IdName == "_" || local.IsReadonlyName(id.IdName))
                    {
                        ilGenerator.Emit(OpCodes.Pop);
                        break;
                    }

                    // 目标槽已在本层取齐前完成迁移（PrepareStagedTupleTargets），这里按 object 写回。
                    EmitDestructuredObjectFieldStore(id.IdName, node.Position);
                    break;

                case TupleLiteralExpression nested:
                    EmitStagedTuplePattern(node, nested.Elements);
                    break;

                case TupleLangValue nested:
                    EmitStagedTuplePattern(node, nested.Elements);
                    break;

                default:
                    throw new InvalidOperationError(node, "元组解构赋值只支持变量名和嵌套元组");
            }
        }
    }

    /// <summary>
    /// 递归收集嵌套元组模式中的叶子目标，在取齐前统一按需迁移到 object 槽（保留原值）。
    /// </summary>
    private void PrepareStagedTupleTargets(IReadOnlyList<LangExpression> pattern)
    {
        foreach (var element in pattern)
        {
            switch (element)
            {
                case LangId id:
                    if (id.IdName == "_" || local.IsReadonlyName(id.IdName)) break;
                    PrepareDestructuredDynamicSlot(id.IdName);
                    break;
                case TupleLiteralExpression nested:
                    PrepareStagedTupleTargets(nested.Elements);
                    break;
                case TupleLangValue nested:
                    PrepareStagedTupleTargets(nested.Elements);
                    break;
            }
        }
    }

    /// <summary>
    /// 写回之前的嵌套预校验：对整棵嵌套元组模式逐层校验长度，并对带注解的叶子目标
    /// 校验运行期类型，但不写任何目标。任一层元素不足或类型不匹配都会在第一次写入前
    /// 抛出与解释器/VM 一致的语言错误。
    /// </summary>
    private void EmitValidateNestedTupleBranches(
        IReadOnlyList<LangExpression> pattern,
        LocalBuilder stagedLocal)
    {
        for (var i = 0; i < pattern.Count; i++)
        {
            var nested = pattern[i] switch
            {
                TupleLiteralExpression nestedPattern => nestedPattern.Elements,
                TupleLangValue nestedPattern => (IReadOnlyList<LangExpression>)nestedPattern.Elements,
                _ => null
            };
            if (nested is null)
            {
                if (pattern[i] is LangId id)
                {
                    EmitValidateStagedTarget(id.IdName, stagedLocal, i);
                }

                continue;
            }

            ilGenerator.Emit(OpCodes.Ldloc, stagedLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            ilGenerator.Emit(OpCodes.Ldc_I4, nested.Count);
            ilGenerator.Emit(OpCodes.Call,
                typeof(RestDestructuringRuntime).GetMethod(
                    nameof(RestDestructuringRuntime.StageTupleFixed),
                    new[] { typeof(object), typeof(int) })!);
            var nestedStaged = ilGenerator.DeclareLocal(typeof(object[]));
            ilGenerator.Emit(OpCodes.Stloc, nestedStaged);
            EmitValidateNestedTupleBranches(nested, nestedStaged);
        }
    }

    /// <summary>
    /// 解构暂存数组中的一个目标在写回前按声明注解校验类型；无注解、弃元与 const 目标跳过。
    /// </summary>
    private void EmitValidateStagedTarget(string name, LocalBuilder stagedLocal, int index)
    {
        if (name is "_" or "null" || local.IsReadonlyName(name)) return;

        var (annotation, _, _) = ResolveRebindTargetType(local, name);
        if (string.IsNullOrEmpty(annotation)) return;

        ilGenerator.Emit(OpCodes.Ldloc, stagedLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, index);
        ilGenerator.Emit(OpCodes.Ldelem_Ref);
        ilGenerator.Emit(OpCodes.Ldstr, annotation);
        ilGenerator.Emit(OpCodes.Ldstr, name);
        ilGenerator.Emit(OpCodes.Call,
            typeof(RestDestructuringRuntime).GetMethod(
                nameof(RestDestructuringRuntime.ValidateFixedTarget))!);
        ilGenerator.Emit(OpCodes.Pop);
    }

    /// <summary>
    /// 元组解构的单个目标写回：静态类型能安全放进目标槽时按原类型写入；
    /// 否则按解释器的动态重绑定先拓宽 object 槽，再写入原值（不在编译期抛宿主异常）。
    /// </summary>
    private void EmitTupleDestructuredTargetStore(string name, Type valueType, SourcePosition position)
    {
        var slotType = ResolveDestructuredSlotType(name);
        if (slotType is not null && FieldFitsSlot(valueType, slotType))
        {
            EmitDestructuredStore(name, valueType);
            return;
        }

        PrepareDestructuredDynamicSlot(name);
        if (valueType.IsValueType) ilGenerator.Emit(OpCodes.Box, valueType);
        EmitDestructuredObjectFieldStore(name, position);
    }

    /// <summary>
    /// 目标槽当前承载的 CLR 类型（局部/全局槽优先，未声明时回退到类型推断）。
    /// </summary>
    private Type? ResolveDestructuredSlotType(string name)
    {
        if (local.AsyncStateMachineGenerator is null && local.GetLocalVar(name) is { } existing)
        {
            return existing.LocalType;
        }

        if (local.Globals is { } globals && globals.IsSlotScoped(name))
        {
            return globals.GetScopedType(name);
        }
        return local.GetVarType(name);
    }

    /// <summary>
    /// 无注解或注解与槽位不一致的目标按解释器语义动态重绑定：先拓宽成 object 槽，
    /// 使任意运行期值都能写入；注解与槽位一致（含 int → double 提升）时保留原槽。
    /// </summary>
    private void PrepareDestructuredDynamicSlot(string name)
    {
        var (annotation, expected, _) = ResolveRebindTargetType(local, name);
        var slotType = ResolveDestructuredSlotType(name);
        var annotationMatchesSlot = !string.IsNullOrEmpty(annotation) &&
                                    (expected == slotType ||
                                     (expected == typeof(double) && slotType == typeof(int)));
        if (!annotationMatchesSlot) PrepareDestructuredTargetSlot(name);
    }

    /// <summary>值类型的静态值能否直接写入该槽（含装箱与 int → double 提升）。</summary>
    private static bool FieldFitsSlot(Type valueType, Type slotType)
    {
        if (valueType == slotType) return true;
        if (!slotType.IsValueType && slotType.IsAssignableFrom(valueType)) return true;
        return slotType == typeof(double) && valueType == typeof(int);
    }

} 
