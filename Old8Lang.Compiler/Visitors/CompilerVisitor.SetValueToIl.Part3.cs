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
}
