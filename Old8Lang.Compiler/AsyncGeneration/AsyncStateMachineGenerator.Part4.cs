using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AsyncGeneration;

/// <summary>Partial implementation split from AsyncStateMachineGenerator.</summary>
public partial class AsyncStateMachineGenerator
{

    public void EmitDeleteVariable(ILGenerator il, string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Stfld, aliasField);
            return;
        }

        if (!_deletionValidFields.TryGetValue(name, out var validField)) return;
        if (!VariableFields.TryGetValue(name, out var valueField)) return;

        il.Emit(OpCodes.Ldarg_0);
        if (valueField.FieldType.IsValueType)
        {
            il.Emit(OpCodes.Ldflda, valueField);
            il.Emit(OpCodes.Initobj, valueField.FieldType);
        }
        else
        {
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Stfld, valueField);
        }

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stfld, validField);
    }

    /// <summary>
    /// 加载变量（从字段）
    /// </summary>
    public void LoadVariable(ILGenerator il, string name)
    {
        if (TryLoadVariable(il, name)) return;
        throw new Exception($"Variable '{name}' not found in async state machine fields");
    }

    /// <summary>
    /// 尝试从状态机字段加载变量；未提升时返回 false，不发射任何指令。
    /// </summary>
    public bool TryLoadVariable(ILGenerator il, string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, aliasField);
            EmitUnboxOrCast(il, aliasField.FieldType);
            return true;
        }

        if (IsVariableShadowed(name)) return false;
        if (!_visibleVariableNames.Contains(name)) return false;
        if (!VariableFields.TryGetValue(name, out var field)) return false;

        if (_captureCellFields.TryGetValue(name, out var cellField))
        {
            EmitEnsureCaptureCellInitialized(il, name, field);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, cellField);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelem_Ref);
            EmitUnboxOrCast(il, field.FieldType);
            return true;
        }

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        return true;
    }

    private static void EmitUnboxOrCast(ILGenerator il, Type type)
    {
        if (type.IsValueType)
        {
            il.Emit(OpCodes.Unbox_Any, type);
        }
        else if (type != typeof(object))
        {
            il.Emit(OpCodes.Castclass, type);
        }
    }

    /// <summary>
    /// 捕获快照读取：已删除的绑定压入删除标记而不是抛错，否则删除后
    /// 创建不引用该绑定的闭包也会失败；闭包体内真正读取时仍由守卫抛错。
    /// 恒压入 <see cref="object"/>；未提升为字段时返回 false 且不发射指令。
    /// </summary>
    public bool TryLoadVariableSnapshotObject(ILGenerator il, string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, aliasField);
            EmitBoxOrCastObject(il, aliasField.FieldType);
            return true;
        }

        if (IsVariableShadowed(name)) return false;
        if (!_visibleVariableNames.Contains(name)) return false;
        if (!VariableFields.TryGetValue(name, out var field)) return false;

        if (_captureCellFields.TryGetValue(name, out var cellField))
        {
            EmitEnsureCaptureCellInitialized(il, name, field);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, cellField);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelem_Ref);
            return true;
        }

        if (!_deletionValidFields.TryGetValue(name, out var validField))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, field);
            EmitBoxOrCastObject(il, field.FieldType);
            return true;
        }

        var loadValue = il.DefineLabel();
        var done = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, validField);
        il.Emit(OpCodes.Brtrue, loadValue);
        Old8Lang.Runtime.IlSupport.DeletedBindingRuntime.EmitLoadSentinel(il);
        il.Emit(OpCodes.Castclass, typeof(object));
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(loadValue);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        EmitBoxOrCastObject(il, field.FieldType);
        il.MarkLabel(done);
        return true;
    }

    private static void EmitBoxOrCastObject(ILGenerator il, Type type)
    {
        if (type.IsValueType)
        {
            il.Emit(OpCodes.Box, type);
        }
        else if (type != typeof(object))
        {
            il.Emit(OpCodes.Castclass, typeof(object));
        }
    }

    public Type? GetVariableType(string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            return aliasField.FieldType;
        }

        return _visibleVariableNames.Contains(name) && VariableFields.TryGetValue(name, out var field)
            ? field.FieldType
            : null;
    }

    /// <summary>
    /// 存储变量（到字段）
    /// </summary>
    public void StoreVariable(ILGenerator il, string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            var aliasTemp = il.DeclareLocal(aliasField.FieldType);
            il.Emit(OpCodes.Stloc, aliasTemp);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, aliasTemp);
            il.Emit(OpCodes.Stfld, aliasField);
            return;
        }

        if (_visibleVariableNames.Contains(name) && VariableFields.TryGetValue(name, out var field))
        {
            if (_captureCellFields.TryGetValue(name, out var cellField))
            {
                // 闭包与 MoveNext 共享同一单元：写入单元前先装箱为 object。
                var boxedValue = il.DeclareLocal(typeof(object));
                EmitBoxOrCastObject(il, field.FieldType);
                il.Emit(OpCodes.Stloc, boxedValue);
                EmitEnsureCaptureCellInitialized(il, name, field);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, cellField);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ldloc, boxedValue);
                il.Emit(OpCodes.Stelem_Ref);
                return;
            }

            var tempLocal = il.DeclareLocal(field.FieldType);
            il.Emit(OpCodes.Stloc, tempLocal);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, tempLocal);
            il.Emit(OpCodes.Stfld, field);
        }
        else
        {
            throw new Exception($"Variable '{name}' not found in async state machine fields");
        }
    }

    /// <summary>
    /// 生成状态机字段
    /// </summary>
    private void GenerateStateMachineFields(TypeBuilder typeBuilder)
    {
        StateField = typeBuilder.DefineField("<>1__state", typeof(int), FieldAttributes.Public);
        BuilderField = typeBuilder.DefineField("<>t__builder", typeof(AsyncTaskMethodBuilder<object>), FieldAttributes.Public);
        _returnValueField = typeBuilder.DefineField("<>r__returnValue", typeof(object), FieldAttributes.Public);
        if (IsAsyncGenerator)
        {
            YieldEmitterField = typeBuilder.DefineField("<>y__emitter", typeof(IlAsyncYieldEmitter), FieldAttributes.Public);
        }
    }

    public bool RequiresAsyncCatch(TryStatement tryStmt) => _asyncCatchTryStatements.Contains(tryStmt);

    public bool RequiresAsyncFinally(TryStatement tryStmt) => _asyncFinallyTryStatements.Contains(tryStmt);

    public object GetFinallyGuardRegionKey(TryStatement tryStmt)
    {
        if (_finallyGuardRegionKeys.TryGetValue(tryStmt, out var key)) return key;
        key = new object();
        _finallyGuardRegionKeys[tryStmt] = key;
        return key;
    }

    public void PushAsyncFinallyScope(string reasonFieldName, Label finallyLabel)
    {
        _asyncFinallyStack.Push((reasonFieldName, finallyLabel));
    }

    public void PopAsyncFinallyScope()
    {
        if (_asyncFinallyStack.Count > 0)
        {
            _asyncFinallyStack.Pop();
        }
    }

    public void EmitAsyncFinallyReturnContinuation(ILGenerator il)
    {
        if (_asyncFinallyStack.Count > 0)
        {
            var (outerReasonFieldName, outerFinallyLabel) = _asyncFinallyStack.Peek();
            il.Emit(OpCodes.Ldc_I4_2);
            StoreVariable(il, outerReasonFieldName);
            il.Emit(OpCodes.Leave, outerFinallyLabel);
            return;
        }

        il.Emit(OpCodes.Leave, _completeLabel!.Value);
    }

    private bool ContainsSuspendPoint(OldStatement? statement)
    {
        switch (statement)
        {
            case null:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                return false;
            case AsyncForInStatement:
                return true;
            case BlockStatement block:
                for (var i = 0; i < block.Count; i++)
                {
                    if (ContainsSuspendPoint(block[i])) return true;
                }
                return false;
            case SetStatement setStmt:
                return ContainsSuspendPoint(setStmt.Value);
            case FuncRunStatement funcRunStmt:
                return ContainsSuspendPoint(funcRunStmt.Expression);
            case ReturnStatement returnStmt:
                return ContainsSuspendPoint(returnStmt.Expression);
            case ThrowStatement throwStmt:
                return (throwStmt.Expression is not null && ContainsSuspendPoint(throwStmt.Expression)) ||
                       (throwStmt.CauseExpression is not null && ContainsSuspendPoint(throwStmt.CauseExpression));
            case YieldStatement yieldStmt:
                return IsAsyncGenerator || ContainsSuspendPoint(yieldStmt.YieldExpression);
            case DeferStatement deferStmt:
                return ContainsSuspendPoint(deferStmt.Statement);
            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    if (ContainsSuspendPoint(child.Condition) || ContainsSuspendPoint(child.Block)) return true;
                }
                return ContainsSuspendPoint(ifStmt.ElseBlock);
            case WhileStatement whileStmt:
                return ContainsSuspendPoint(whileStmt.Condition) || ContainsSuspendPoint(whileStmt.Block);
            case ForStatement forStmt:
                return ContainsSuspendPoint(forStmt.Init) ||
                       ContainsSuspendPoint(forStmt.Condition) ||
                       ContainsSuspendPoint(forStmt.Operation) ||
                       ContainsSuspendPoint(forStmt.Block);
            case ForInStatement forInStmt:
                return ContainsSuspendPoint(forInStmt.Expression) || ContainsSuspendPoint(forInStmt.Body);
            case SwitchStatement switchStmt:
                if (ContainsSuspendPoint(switchStmt.SwitchExpression)) return true;
                foreach (var c in switchStmt.SwitchCaseList)
                {
                    if (ContainsSuspendPoint(c.Expression) || ContainsSuspendPoint(c.BlockStatement)) return true;
                }
                return ContainsSuspendPoint(switchStmt.DefaultBlockStatement);
            case SelectStatement selectStmt:
                foreach (var c in selectStmt.Cases)
                {
                    if (ContainsSuspendPoint(c.BlockStatement)) return true;
                }
                return ContainsSuspendPoint(selectStmt.DefaultCase);
            case UsingStatement usingStmt:
                return ContainsSuspendPoint(usingStmt.ResourceExpression) || ContainsSuspendPoint(usingStmt.BlockStatement);
            case TryStatement tryStmt:
                if (ContainsSuspendPoint(tryStmt.TryBlock)) return true;
                foreach (var clause in tryStmt.CatchClauses)
                {
                    if (ContainsSuspendPoint(clause.Filter) || ContainsSuspendPoint(clause.Body)) return true;
                }
                return ContainsSuspendPoint(tryStmt.ElseBlock) || ContainsSuspendPoint(tryStmt.FinallyBlock);
            default:
                for (var i = 0; i < statement.Count; i++)
                {
                    if (ContainsSuspendPoint(statement[i])) return true;
                }
                return false;
        }
    }

    private static bool ContainsSuspendPoint(LangExpression? expression)
    {
        switch (expression)
        {
            case null:
                return false;
            case AwaitExpression:
                return true;
            case Operation op:
                return ContainsSuspendPoint(op.Left) || ContainsSuspendPoint(op.Right);
            case CallExpression call:
                return (call.Arguments?.Any(ContainsSuspendPoint) ?? false) ||
                       (call.NamedArguments?.Any(a => ContainsSuspendPoint(a.Value)) ?? false);
            case FunctionCallExpression funcCall:
                return ContainsSuspendPoint(funcCall.FunctionExpression) ||
                       (funcCall.Arguments?.Any(ContainsSuspendPoint) ?? false) ||
                       (funcCall.NamedArguments?.Any(a => ContainsSuspendPoint(a.Value)) ?? false);
            case TernaryExpression ternary:
                return ContainsSuspendPoint(ternary.Condition) ||
                       ContainsSuspendPoint(ternary.TrueExpression) ||
                       ContainsSuspendPoint(ternary.FalseExpression);
            case AST.Expression.Intermediates.MatchExpression match:
                return ContainsSuspendPoint(match.MatchValue) ||
                       match.Cases.Any(c => ContainsSuspendPoint(c.Pattern) ||
                                            ContainsSuspendPoint(c.GuardCondition) ||
                                            ContainsSuspendPoint(c.ResultExpression));
            case AST.Expression.Intermediates.StringTemplateValue template:
                return template.ExpressionList.Any(ContainsSuspendPoint);
            case NestedIndexExpression nestedIndex:
                return ContainsSuspendPoint(nestedIndex.Target) || ContainsSuspendPoint(nestedIndex.Index);
            case NestedSliceExpression nestedSlice:
                return ContainsSuspendPoint(nestedSlice.Target) ||
                       ContainsSuspendPoint(nestedSlice.Start) ||
                       ContainsSuspendPoint(nestedSlice.End) ||
                       ContainsSuspendPoint(nestedSlice.Step);
            case IndexExpression indexExpr:
                return ContainsSuspendPoint(indexExpr.Key);
            case SliceExpression sliceExpr:
                return ContainsSuspendPoint(sliceExpr.Start) ||
                       ContainsSuspendPoint(sliceExpr.End) ||
                       ContainsSuspendPoint(sliceExpr.Step);
            case RangeLiteralExpression rangeExpr:
                return ContainsSuspendPoint(rangeExpr.Start) || ContainsSuspendPoint(rangeExpr.End) ||
                       ContainsSuspendPoint(rangeExpr.Step);
            case TupleLiteralExpression tupleExpr:
                return tupleExpr.Elements.Any(ContainsSuspendPoint);
            case DictionaryLiteralExpression dictExpr:
                return dictExpr.Entries.Any(e => ContainsSuspendPoint(e.Key) || ContainsSuspendPoint(e.Value));
            case ListLiteralExpression listExpr:
                return listExpr.Elements.Any(ContainsSuspendPoint);
            case ArrayLiteralExpression arrayExpr:
                return arrayExpr.Elements.Any(ContainsSuspendPoint);
            case AST.Expression.Value.ListLangValue { Values: not null } listVal:
                return listVal.Values.Any(ContainsSuspendPoint);
            case AST.Expression.Value.ArrayLangValue { Values: not null } arrayVal:
                return arrayVal.Values.Any(ContainsSuspendPoint);
            default:
                return false;
        }
    }

    public void EmitYield(ILGenerator il, YieldStatement yieldStmt, Type valueType)
    {
        if (YieldEmitterField is null)
        {
            throw new InvalidOperationException("当前异步状态机不是异步生成器，无法发射 yield");
        }

        var stateIndex = GetAwaitNodeStateIndex(yieldStmt);

        var tempValue = il.DeclareLocal(typeof(object));
        if (valueType == typeof(void))
        {
            il.Emit(OpCodes.Ldnull);
        }
        else if (valueType.IsValueType)
        {
            il.Emit(OpCodes.Box, valueType);
        }
        il.Emit(OpCodes.Stloc, tempValue);

        // 调用非阻塞 YieldAsync 获取恢复任务，并直接纳入异步状态机挂起/恢复协议。
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, YieldEmitterField);
        il.Emit(OpCodes.Ldloc, tempValue);
        il.Emit(OpCodes.Callvirt, typeof(IlAsyncYieldEmitter).GetMethod(nameof(IlAsyncYieldEmitter.YieldAsync))!);

        var awaiterType = typeof(TaskAwaiter);
        var awaiterLocal = il.DeclareLocal(awaiterType);
        il.Emit(OpCodes.Callvirt, typeof(Task).GetMethod(nameof(Task.GetAwaiter))!);
        il.Emit(OpCodes.Stloc, awaiterLocal);

        var completedLabel = il.DefineLabel();
        il.Emit(OpCodes.Ldloca, awaiterLocal);
        il.Emit(OpCodes.Call, awaiterType.GetProperty(nameof(TaskAwaiter.IsCompleted))!.GetGetMethod()!);
        il.Emit(OpCodes.Brtrue, completedLabel);

        EmitAwaitYield(il, stateIndex, awaiterLocal);
        EmitAwaitResume(il, stateIndex, awaiterLocal);

        il.MarkLabel(completedLabel);
        il.Emit(OpCodes.Ldloca, awaiterLocal);
        il.Emit(OpCodes.Call, awaiterType.GetMethod(nameof(TaskAwaiter.GetResult))!);
    }
    
    /// <summary>
    /// 获取或创建 awaiter 字段
    /// </summary>
    private FieldBuilder GetOrCreateAwaiterField(int stateIndex, Type awaiterType)
    {
        if (TypeBuilder == null) throw new InvalidOperationException("TypeBuilder not initialized");
        
        if (AwaiterFields.TryGetValue(stateIndex, out var field))
        {
            return field;
        }
        
        // 创建新的 awaiter 字段
        field = TypeBuilder.DefineField($"<>u__{stateIndex}", awaiterType, FieldAttributes.Public);
        AwaiterFields[stateIndex] = field;
        return field;
    }
}
