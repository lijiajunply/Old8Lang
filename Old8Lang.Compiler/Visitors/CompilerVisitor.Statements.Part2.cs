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

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// <summary>
    /// 访问 ForInStatement 节点（编译器）
    /// </summary>
    public object? VisitForInStatement(ForInStatement node)
    {

        var ty = node.Expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        var loopElementSourceType = ResolveCollectionElementSourceType(node.Expression);

        // 对于字典类型，使用特殊处理
        if (ty == typeof(Dictionary<object, object>))
        {
            // 循环体是块作用域：体内首次声明的变量在循环之后不可见（与解释器一致）。
            var dictionaryScope = local.PushBlockScope();
            try
            {
                // 循环体内跨分支换槽的迁移必须在循环入口前完成一次（T041）
                ControlFlowTypeAnalyzer.PrecomputeLoopBodySlots(node.Body, local, ilGenerator);
                node.GenerateDictionaryIl(ilGenerator, local);
                return null;
            }
            finally
            {
                local.PopBlockScope(dictionaryScope);
            }
        }

        // 非字典类型，使用普通的IEnumerator处理
        var current = ilGenerator.DeclareLocal(typeof(object));

        // 来源是 stream（IAsyncEnumerable）时，普通 for-in 也按阻塞方式消费；
        // 直接把 IAsyncEnumerable 当 IEnumerable 调 GetEnumerator 会抛 MissingMethodException。
        var isAsyncStream = typeof(IAsyncEnumerable<object>).IsAssignableFrom(ty);
        var useDynamicAdapter = !isAsyncStream && !typeof(IEnumerable).IsAssignableFrom(ty);
        var getEnumeratorMethod = isAsyncStream
            ? typeof(IlAsyncLoopEnumerator).GetMethod(nameof(IlAsyncLoopEnumerator.CreateBlockingEnumerator))!
            : useDynamicAdapter
                ? typeof(ForInIterableAdapter).GetMethod(nameof(ForInIterableAdapter.GetEnumerator))!
                : typeof(IEnumerable).GetMethod("GetEnumerator")!;
        var getEnumeratorOpCode = isAsyncStream || useDynamicAdapter ? OpCodes.Call : OpCodes.Callvirt;
        var moveNextMethod = typeof(IEnumerator).GetMethod("MoveNext")!;
        var getCurrentMethod = typeof(IEnumerator).GetProperty("Current")!.GetGetMethod()!;

        // 定义循环标签
        var loopStart = ilGenerator.DefineLabel();
        var loopEnd = ilGenerator.DefineLabel();
        var continueLabel = ilGenerator.DefineLabel();

        // 循环体是块作用域：体内首次声明的变量在循环之后不可见（与解释器一致）。
        // 快照在循环变量遮蔽之前建立，循环变量由 EndForInVariableShadow 单独恢复。
        var loopScope = local.PushBlockScope();
        try
        {
        // 循环体内跨分支换槽的迁移必须在循环入口前完成一次（T041）
        ControlFlowTypeAnalyzer.PrecomputeLoopBodySlots(node.Body, local, ilGenerator);

        // 保存当前的break和continue标签
        var oldBreakLabel = local.BreakLabel;
        var oldContinueLabel = local.ContinueLabel;

        // 设置当前循环的break和continue标签
        local.BreakLabel = loopEnd;
        local.ContinueLabel = continueLabel;

        var asyncStateMachine = local.AsyncStateMachineGenerator;
        if (asyncStateMachine is not null)
        {
            // T17：枚举器必须跨 yield/await 存活，提升为状态机字段（CLR 局部槽在挂起恢复后丢失）。
            var enumVarName = $"<>forin_enum_{_forInEnumSequence++}";
            local.DefineVariable(ilGenerator, enumVarName, typeof(IEnumerator));
            node.Expression.Accept(this);
            ilGenerator.Emit(getEnumeratorOpCode, getEnumeratorMethod);
            local.StoreVariable(ilGenerator, enumVarName, node.Position);

            // T15：循环（含体内挂起点）包进 try/finally：正常耗尽、break、return 与异常都由 finally 释放枚举器；
            // 挂起返回时状态字段非负，finally 守卫跳过释放，恢复后从区域派发继续循环。
            asyncStateMachine.MarkProtectedRegionPreEntry(ilGenerator, node);
            ilGenerator.BeginExceptionBlock();
            asyncStateMachine.EnterProtectedRegion(ilGenerator, node);

            // 循环开始
            ilGenerator.MarkLabel(loopStart);

            // 调用MoveNext
            local.LoadVariable(ilGenerator, enumVarName, node.Position);
            ilGenerator.Emit(OpCodes.Callvirt, moveNextMethod);
            ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

            // 获取当前元素
            local.LoadVariable(ilGenerator, enumVarName, node.Position);
            ilGenerator.Emit(OpCodes.Callvirt, getCurrentMethod);
            EmitForInElementConversion(node);
            ilGenerator.Emit(OpCodes.Stloc, current);

            EmitForInVariableBinding(node, current);

            // 生成循环体
            node.Body.Accept(this);

            // 继续标签
            ilGenerator.MarkLabel(continueLabel);

            // 跳回循环开始
            ilGenerator.Emit(OpCodes.Br, loopStart);

            // 循环结束
            ilGenerator.MarkLabel(loopEnd);

            ilGenerator.BeginFinallyBlock();
            var suspendedDisposeSkipLabel = ilGenerator.DefineLabel();
            asyncStateMachine.EmitSuspendedFinallyGuard(ilGenerator, suspendedDisposeSkipLabel);
            EmitDisposeEnumerator(() => local.LoadVariable(ilGenerator, enumVarName, node.Position));
            ilGenerator.MarkLabel(suspendedDisposeSkipLabel);
            ilGenerator.EndExceptionBlock();
        }
        else
        {
            var enumerator = ilGenerator.DeclareLocal(typeof(IEnumerator));

            // 获取枚举器（来源表达式先按外层绑定求值）
            node.Expression.Accept(this);
            ilGenerator.Emit(getEnumeratorOpCode, getEnumeratorMethod);
            ilGenerator.Emit(OpCodes.Stloc, enumerator);

            // 循环变量用独立局部槽位遮蔽同名外层/全局绑定，循环结束后恢复（与解释器、VM 一致）。
            var loopVarShadow = BeginForInVariableShadow(node, loopElementSourceType);

            // 函数体的 return 平时直接 ret；包 try/finally 后必须经 leave 才能触发 finally。
            // 顶层/异步回退编译已自带 ReturnLabel，直接复用；普通函数在此临时建立返回标签。
            var previousReturnLabel = local.ReturnLabel;
            Label? tempReturnLabel = null;
            Label? afterReturnLabel = null;
            if (previousReturnLabel is null && ContainsReturnStatement(node.Body))
            {
                tempReturnLabel = ilGenerator.DefineLabel();
                afterReturnLabel = ilGenerator.DefineLabel();
                local.ReturnLabel = tempReturnLabel.Value;
            }

            ilGenerator.BeginExceptionBlock();

            // 循环开始
            ilGenerator.MarkLabel(loopStart);

            // 调用MoveNext
            ilGenerator.Emit(OpCodes.Ldloc, enumerator);
            ilGenerator.Emit(OpCodes.Callvirt, moveNextMethod);
            ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

            // 获取当前元素
            ilGenerator.Emit(OpCodes.Ldloc, enumerator);
            ilGenerator.Emit(OpCodes.Callvirt, getCurrentMethod);
            EmitForInElementConversion(node);
            ilGenerator.Emit(OpCodes.Stloc, current);

            EmitForInVariableBinding(node, current, loopVarShadow?.LoopLocal);

            // 生成循环体
            node.Body.Accept(this);

            // 继续标签
            ilGenerator.MarkLabel(continueLabel);

            // 跳回循环开始
            ilGenerator.Emit(OpCodes.Br, loopStart);

            // 循环结束
            ilGenerator.MarkLabel(loopEnd);

            // 若枚举器实现了 IDisposable（如同步生成器 IlSyncGenerator），
            // 正常耗尽、break、return 与异常都经 finally 释放以触发 finally/using 清理
            ilGenerator.BeginFinallyBlock();
            EmitDisposeEnumerator(() => ilGenerator.Emit(OpCodes.Ldloc, enumerator));
            ilGenerator.EndExceptionBlock();

            // 循环变量只属于循环作用域：恢复同名外层/全局绑定
            EndForInVariableShadow(loopVarShadow);

            if (tempReturnLabel is not null)
            {
                ilGenerator.Emit(OpCodes.Br, afterReturnLabel!.Value);
                ilGenerator.MarkLabel(tempReturnLabel.Value);
                if (local.ReturnValueLocal is not null)
                {
                    ilGenerator.Emit(OpCodes.Ldloc, local.ReturnValueLocal);
                }
                ilGenerator.Emit(OpCodes.Ret);
                ilGenerator.MarkLabel(afterReturnLabel!.Value);
                local.ReturnLabel = previousReturnLabel;
            }
        }

        // 恢复之前的break和continue标签
        local.BreakLabel = oldBreakLabel;
        local.ContinueLabel = oldContinueLabel;
    
    
        return null;
        }
        finally
        {
            local.PopBlockScope(loopScope);
        }
    }

    /// <summary>
    /// 同一方法内多个同步 for-in 的状态机字段编号。
    /// </summary>
    private int _forInEnumSequence;

    /// <summary>
    /// for-in 元素类型适配：int 数组/泛型集合先拆箱再装箱以保持统一性。
    /// 字符串迭代的元素保持语言 Char 值（原生 char），不再转成单字符 string。
    /// </summary>
    private void EmitForInElementConversion(ForInStatement node)
    {
        var exprType = node.Expression.Accept(new TypeInferenceVisitor(local));
        if (exprType is null) return;

        if (exprType.IsArray && exprType.GetElementType() == typeof(int))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            ilGenerator.Emit(OpCodes.Box, typeof(int)); // 重新装箱以保持统一性
        }
        else if (exprType.IsGenericType && exprType.GetGenericArguments().Length > 0 &&
                 exprType.GetGenericArguments()[0] == typeof(int))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            ilGenerator.Emit(OpCodes.Box, typeof(int)); // 重新装箱以保持统一性
        }
    }

    private sealed class ForInVariableShadowState
    {
        public string Name = "";
        public LocalBuilder? LoopLocal;
        public LocalBuilder? PreviousLocal;
        public bool HadPreviousLocal;
        public Type? PreviousType;
        public bool HadPreviousType;
        public string? PreviousAnnotation;
        public bool HadPreviousAnnotation;
        public ITypeInfo? PreviousLogical;
        public bool HadPreviousLogical;
        public SharedCapturedLocal? PreviousSharedCaptured;
        public CapturedLocal? PreviousCaptured;
    }

    /// <summary>
    /// 从集合表达式的源类型注解/逻辑类型提取元素类型（如 list&lt;list&lt;User&gt;&gt; → list&lt;User&gt;），
    /// 让循环体内的嵌套泛型调用保留集合元素类型证据。
    /// </summary>
    private string? ResolveCollectionElementSourceType(LangExpression expression)
    {
        if (expression is not LangId id)
        {
            return null;
        }

        var annotation = local.GetEffectiveLocalAnnotation(id.IdName);
        var elementType = GenericTypeInference.ResolveCollectionElementType(annotation);
        if (elementType is not null)
        {
            return elementType;
        }

        if (local.LogicalVarTypes.TryGetValue(id.IdName, out var logical))
        {
            elementType = GenericTypeInference.ResolveCollectionElementType(logical.Name);
            if (elementType is not null)
            {
                return elementType;
            }
        }

        if (local.NarrowedVarTypes.TryGetValue(id.IdName, out var narrowed))
        {
            return GenericTypeInference.ResolveCollectionElementType(narrowed.Name);
        }

        return null;
    }

    /// <summary>
    /// 为同步 for-in 循环变量建立独立局部槽位，遮蔽同名外层/全局绑定。
    /// </summary>
    /// <remarks>
    /// 循环结束后由 <see cref="EndForInVariableShadow"/> 恢复外层绑定；
    /// 异步状态机里的循环变量是方法级字段，无法用局部槽位遮蔽，保持既有绑定。
    /// </remarks>
    private ForInVariableShadowState? BeginForInVariableShadow(ForInStatement node, string? elementSourceType)
    {
        if (node.Ids.Count == 0 || local.AsyncStateMachineGenerator is not null)
        {
            return null;
        }

        var name = node.Ids[0].IdName;
        if (string.IsNullOrEmpty(name) || name == "_")
        {
            return null;
        }

        var loopLocal = ilGenerator.DeclareLocal(typeof(object));
        var hadPreviousLocal = local.LocalVar.TryGetValue(name, out var previousLocal);
        var hadPreviousType = local.LocalVarTypes.TryGetValue(name, out var previousType);
        var hadPreviousAnnotation = local.LocalVarAnnotations.TryGetValue(name, out var previousAnnotation);
        var hadPreviousLogical = local.LogicalVarTypes.TryGetValue(name, out var previousLogical);
        var detached = local.DetachCapturedLocal(name);
        local.LocalVar[name] = loopLocal;
        local.LocalVarTypes[name] = typeof(object);
        if (!string.IsNullOrWhiteSpace(elementSourceType))
        {
            local.LocalVarAnnotations[name] = elementSourceType;
            local.LogicalVarTypes[name] =
                ResolveAnnotationTypeInfo(elementSourceType, local) ?? new PrimitiveTypeInfo(elementSourceType);
        }
        else
        {
            local.LocalVarAnnotations.Remove(name);
            local.LogicalVarTypes.Remove(name);
        }

        return new ForInVariableShadowState
        {
            Name = name,
            LoopLocal = loopLocal,
            PreviousLocal = previousLocal,
            HadPreviousLocal = hadPreviousLocal,
            PreviousType = previousType,
            HadPreviousType = hadPreviousType,
            PreviousAnnotation = previousAnnotation,
            HadPreviousAnnotation = hadPreviousAnnotation,
            PreviousLogical = previousLogical,
            HadPreviousLogical = hadPreviousLogical,
            PreviousSharedCaptured = detached.Shared,
            PreviousCaptured = detached.Captured
        };
    }

    private void EndForInVariableShadow(ForInVariableShadowState? shadow)
    {
        if (shadow is null)
        {
            return;
        }

        var info = shadow;
        if (info.HadPreviousLocal && info.PreviousLocal is not null)
        {
            local.LocalVar[info.Name] = info.PreviousLocal;
        }
        else
        {
            local.LocalVar.Remove(info.Name);
        }

        if (info.HadPreviousType && info.PreviousType is not null)
        {
            local.LocalVarTypes[info.Name] = info.PreviousType;
        }
        else
        {
            local.LocalVarTypes.Remove(info.Name);
        }

        if (info.HadPreviousAnnotation && info.PreviousAnnotation is not null)
        {
            local.LocalVarAnnotations[info.Name] = info.PreviousAnnotation;
        }
        else
        {
            local.LocalVarAnnotations.Remove(info.Name);
        }

        if (info.HadPreviousLogical && info.PreviousLogical is not null)
        {
            local.LogicalVarTypes[info.Name] = info.PreviousLogical;
        }
        else
        {
            local.LogicalVarTypes.Remove(info.Name);
        }

        // 移除循环变量自己的捕获映射，再恢复外层同名捕获/共享单元。
        local.SharedCapturedLocals.Remove(info.Name);
        local.CapturedLocals.Remove(info.Name);
        local.RestoreCapturedLocal(info.Name, info.PreviousSharedCaptured, info.PreviousCaptured);
    }

    /// <summary>
    /// for-in 循环变量绑定（`_` 是弃元，不建立绑定）。
    /// 多个标识符时按运行期元素逐项解构（元组取对应项，非元组只绑定第一个标识符）。
    /// </summary>
    private void EmitForInVariableBinding(ForInStatement node, LocalBuilder current, LocalBuilder? shadowLocal = null)
    {
        if (node.Ids.Count <= 1)
        {
            if (node.Ids[0].IdName == "_")
            {
                return;
            }

            EmitBindForInVariable(node.Ids[0], current, shadowLocal);
            return;
        }

        // 多标识符：第 i 个变量承接元素解构出的第 i 项。遮蔽槽位只针对第一个标识符。
        var extractLoopItem = typeof(ForInElementConverter).GetMethod(
            nameof(ForInElementConverter.ExtractLoopItem))!;
        foreach (var (id, index) in node.Ids.Select((id, index) => (id, index)))
        {
            if (id.IdName == "_")
            {
                continue;
            }

            var itemLocal = ilGenerator.DeclareLocal(typeof(object));
            ilGenerator.Emit(OpCodes.Ldloc, current);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Call, extractLoopItem);
            ilGenerator.Emit(OpCodes.Stloc, itemLocal);
            EmitBindForInVariable(id, itemLocal, index == 0 ? shadowLocal : null);
        }
    }

    /// <summary>
    /// 把一个已求值的循环元素（<paramref name="valueLocal"/>）绑定到指定标识符。
    /// </summary>
    private void EmitBindForInVariable(LangId id, LocalBuilder valueLocal, LocalBuilder? shadowLocal)
    {
        if (local.AsyncStateMachineGenerator != null)
        {
            local.DefineVariable(ilGenerator, id.IdName, typeof(object));
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            local.StoreVariable(ilGenerator, id.IdName, id.Position);
            return;
        }

        // 被闭包捕获的循环变量按轮创建共享单元，闭包与后续直接读写使用同一单元。
        if (Old8Lang.Compiler.Helpers.CaptureCellPlanner.EmitLoopVariableCell(
                ilGenerator, local, id, valueLocal, typeof(object)))
        {
            if (shadowLocal is not null)
            {
                ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
                ilGenerator.Emit(OpCodes.Stloc, shadowLocal);
            }

            local.EmitMarkDeletionFlagValid(ilGenerator, id.IdName);
            return;
        }

        // 循环变量已由 BeginForInVariableShadow 建立独立槽位：只写该槽位，
        // 不走同名捕获/外层绑定的写回路径。
        if (shadowLocal is not null)
        {
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            ilGenerator.Emit(OpCodes.Stloc, shadowLocal);
            local.EmitMarkDeletionFlagValid(ilGenerator, id.IdName);
            return;
        }

        local.AddLocalVar(id.IdName, valueLocal);
        local.EmitMarkDeletionFlagValid(ilGenerator, id.IdName);

        // 同名变量可能已被外层 lambda 的捕获单元接管：标识符读取优先走捕获槽位，
        // 循环变量赋值必须写到同一存储，否则循环体读到的是捕获时的旧值。
        if (local.TryGetSharedCapturedLocal(id.IdName, out _) ||
            local.TryGetCapturedLocal(id.IdName, out _))
        {
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            EmitDestructuredStore(id.IdName, typeof(object));
        }
    }

} 
