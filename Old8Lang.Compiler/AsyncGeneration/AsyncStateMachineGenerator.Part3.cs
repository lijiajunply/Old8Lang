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

    /// <summary>
    /// 识别表达式中的 await，并登记到所在区域。
    /// </summary>
    /// <summary>
    /// 识别表达式中的 await，并登记到所在区域。
    /// </summary>
    /// <param name="pendingValues">
    /// 求值该表达式时求值栈上是否已经存在待用值。挂起用 <c>leave</c> 离开受保护区域，
    /// 要求求值栈为空；因此只有栈空位置的 await 才是合法的，其余位置直接报错，
    /// 避免生成损坏的表达式值或无效 IL。
    /// </param>
    private void AnalyzeExpression(LangExpression? expression, AwaitRegion region,
        object? unsupportedContext, bool pendingValues = false)
    {
        if (expression == null) return;

        // 直接检查是否为 await 表达式
        if (expression is AwaitExpression awaitExpr)
        {
            if (unsupportedContext is not null)
            {
                throw new CompilerException(
                    $"IL 模式暂不支持 {unsupportedContext} 中的 await：该位置无法从 MoveNext 入口恢复",
                    awaitExpr.Position);
            }

            if (pendingValues)
            {
                throw new CompilerException(
                    "IL 模式暂不支持表达式内部的 await（挂起时求值栈非空）：请先把 await 的结果赋给变量再参与运算",
                    awaitExpr.Position);
            }

            int stateIndex = GetStateIndex(awaitExpr);
            if (!region.DirectAwaitStates.Contains(stateIndex))
            {
                region.DirectAwaitStates.Add(stateIndex);
            }

            // awaitable 表达式本身在挂起前求值完成；外层若有待用值，会一直存在到挂起。
            AnalyzeExpression(awaitExpr.Expression, region, unsupportedContext, pendingValues: false);
            return;
        }

        // 惰性推导式中的 await 由 AsyncExpressionAwaitLowerer 在分析前提升到栈空位置
        // （临时变量赋值）。若此处仍遇到，说明所在位置无法从 MoveNext 入口恢复，
        // 给出明确错误而不是让代码生成阶段报「分析阶段未登记该节点」。
        if (expression is AST.Expression.Intermediates.LazyComprehension remainingLazy)
        {
            if (AsyncExpressionAwaitLowerer.ContainsAwait(remainingLazy))
            {
                throw new CompilerException(
                    "IL 模式暂不支持该位置的惰性推导式中的 await：请先把 await 结果赋给变量再创建惰性序列",
                    remainingLazy.Position);
            }

            return;
        }

        // 递归检查操作符表达式：左侧先求值，右侧求值时左侧结果已在栈上
        if (expression is Operation op)
        {
            if (op.Left is not null) AnalyzeExpression(op.Left, region, unsupportedContext, pendingValues);
            if (op.Right is not null) AnalyzeExpression(op.Right, region, unsupportedContext, pendingValues: true);
            return;
        }

        // 全局函数 / 方法调用：实参求值前通常会先构造实参数组或加载目标，栈上已有待用值
        if (expression is CallExpression { Arguments: not null } call)
        {
            foreach (var argument in call.Arguments)
            {
                AnalyzeExpression(argument, region, unsupportedContext, pendingValues: true);
            }

            if (call.NamedArguments is not null)
            {
                foreach (var namedArgument in call.NamedArguments)
                {
                    AnalyzeExpression(namedArgument.Value, region, unsupportedContext, pendingValues: true);
                }
            }

            return;
        }

        // 委托 / 函数值调用：被调用表达式先入栈，实参求值时已有待用值
        if (expression is FunctionCallExpression { Arguments: not null } funcCall)
        {
            AnalyzeExpression(funcCall.FunctionExpression, region, unsupportedContext, pendingValues);
            foreach (var param in funcCall.Arguments)
            {
                AnalyzeExpression(param, region, unsupportedContext, pendingValues: true);
            }

            if (funcCall.NamedArguments is not null)
            {
                foreach (var namedArgument in funcCall.NamedArguments)
                {
                    AnalyzeExpression(namedArgument.Value, region, unsupportedContext, pendingValues: true);
                }
            }

            return;
        }

        // 三元表达式：条件被分支指令消耗，两个分支沿用外层的栈状态
        if (expression is TernaryExpression ternary)
        {
            AnalyzeExpression(ternary.Condition, region, unsupportedContext, pendingValues);
            AnalyzeExpression(ternary.TrueExpression, region, unsupportedContext, pendingValues);
            AnalyzeExpression(ternary.FalseExpression, region, unsupportedContext, pendingValues);
            return;
        }

        // match 表达式：被匹配值与各分支结果之间可能留有中间值，按有待用值处理
        if (expression is AST.Expression.Intermediates.MatchExpression match)
        {
            AnalyzeExpression(match.MatchValue, region, unsupportedContext, pendingValues);
            foreach (var matchCase in match.Cases)
            {
                AnalyzeExpression(matchCase.Pattern, region, unsupportedContext, pendingValues: true);
                AnalyzeExpression(matchCase.GuardCondition, region, unsupportedContext, pendingValues: true);
                AnalyzeExpression(matchCase.ResultExpression, region, unsupportedContext, pendingValues: true);
            }

            return;
        }

        // 字符串模板：各插值片段依次拼接，除第一段外都有待用值
        if (expression is AST.Expression.Intermediates.StringTemplateValue template)
        {
            for (int i = 0; i < template.ExpressionList.Count; i++)
            {
                AnalyzeExpression(template.ExpressionList[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is NestedIndexExpression nestedIndexSyntax)
        {
            AnalyzeExpression(nestedIndexSyntax.Target, region, unsupportedContext, pendingValues);
            AnalyzeExpression(nestedIndexSyntax.Index, region, unsupportedContext, pendingValues: true);
            return;
        }

        if (expression is NestedSliceExpression nestedSliceSyntax)
        {
            AnalyzeExpression(nestedSliceSyntax.Target, region, unsupportedContext, pendingValues);
            AnalyzeExpression(nestedSliceSyntax.Start, region, unsupportedContext, pendingValues: true);
            if (nestedSliceSyntax.End is not null)
                AnalyzeExpression(nestedSliceSyntax.End, region, unsupportedContext, pendingValues: true);
            if (nestedSliceSyntax.Step is not null)
                AnalyzeExpression(nestedSliceSyntax.Step, region, unsupportedContext, pendingValues: true);
            return;
        }

        if (expression is IndexExpression indexSyntax)
        {
            AnalyzeExpression(indexSyntax.Key, region, unsupportedContext, pendingValues);
            return;
        }

        if (expression is SliceExpression sliceSyntax)
        {
            if (sliceSyntax.Start is not null)
                AnalyzeExpression(sliceSyntax.Start, region, unsupportedContext, pendingValues);
            if (sliceSyntax.End is not null)
                AnalyzeExpression(sliceSyntax.End, region, unsupportedContext, pendingValues: true);
            if (sliceSyntax.Step is not null)
                AnalyzeExpression(sliceSyntax.Step, region, unsupportedContext, pendingValues: true);
            return;
        }

        if (expression is RangeLiteralExpression rangeSyntax)
        {
            if (rangeSyntax.Start is not null)
                AnalyzeExpression(rangeSyntax.Start, region, unsupportedContext, pendingValues);
            if (rangeSyntax.End is not null)
                AnalyzeExpression(rangeSyntax.End, region, unsupportedContext, pendingValues: true);
            if (rangeSyntax.Step is not null)
                AnalyzeExpression(rangeSyntax.Step, region, unsupportedContext, pendingValues: true);
            return;
        }

        if (expression is TupleLiteralExpression tupleSyntax)
        {
            for (int i = 0; i < tupleSyntax.Elements.Count; i++)
            {
                AnalyzeExpression(tupleSyntax.Elements[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is DictionaryLiteralExpression dictionarySyntax)
        {
            for (int i = 0; i < dictionarySyntax.Entries.Count; i++)
            {
                var entry = dictionarySyntax.Entries[i];
                AnalyzeExpression(entry.Key, region, unsupportedContext, pendingValues || i > 0);
                AnalyzeExpression(entry.Value, region, unsupportedContext, pendingValues: true);
            }

            return;
        }

        if (expression is ListLiteralExpression listSyntax)
        {
            for (int i = 0; i < listSyntax.Elements.Count; i++)
            {
                AnalyzeExpression(listSyntax.Elements[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is ArrayLiteralExpression arraySyntax)
        {
            for (int i = 0; i < arraySyntax.Elements.Count; i++)
            {
                AnalyzeExpression(arraySyntax.Elements[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is SpreadElementExpression spreadSyntax)
        {
            AnalyzeExpression(spreadSyntax.Expression, region, unsupportedContext, pendingValues);
            return;
        }

        if (expression is AST.Expression.Value.ListLangValue { Values: not null } listVal)
        {
            for (int i = 0; i < listVal.Values.Count; i++)
            {
                AnalyzeExpression(listVal.Values[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is AST.Expression.Value.ArrayLangValue { Values: not null } arrayVal)
        {
            for (int i = 0; i < arrayVal.Values.Count; i++)
            {
                AnalyzeExpression(arrayVal.Values[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }
    }

    /// <summary>
    /// 在区域入口发射状态派发链：命中某状态就跳到该状态对应的恢复标签或子区域入口。
    /// </summary>
    private void EmitRegionDispatch(ILGenerator il, AwaitRegion region)
    {
        // 子区域：跳到它的首指令（合法），由子区域自己的派发链继续定位。
        foreach (var childRegionNode in region.ChildRegions)
        {
            if (!_regions.TryGetValue(childRegionNode, out var childRegion)) continue;
            foreach (var stateIndex in CollectAwaitStates(childRegion))
            {
                EmitStateCheck(il, stateIndex, GetOrCreateRegionPreEntryLabel(childRegionNode));
            }
        }

        // 本区域直属的 await：直接跳到恢复标签（同一受保护区域内）。
        foreach (var stateIndex in region.DirectAwaitStates)
        {
            EmitStateCheck(il, stateIndex, GetStateLabel(stateIndex));
        }
    }

    private IEnumerable<int> CollectAwaitStates(AwaitRegion region)
    {
        foreach (var stateIndex in region.DirectAwaitStates) yield return stateIndex;

        foreach (var childRegionNode in region.ChildRegions)
        {
            if (!_regions.TryGetValue(childRegionNode, out var childRegion)) continue;
            foreach (var stateIndex in CollectAwaitStates(childRegion)) yield return stateIndex;
        }
    }

    private void EmitStateCheck(ILGenerator il, int stateIndex, Label target)
    {
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, StateField!);
        il.Emit(OpCodes.Ldc_I4, stateIndex);
        il.Emit(OpCodes.Beq, target);
    }

    private Label GetOrCreateRegionEntryLabel(object regionNode)
    {
        if (_regionEntryLabels.TryGetValue(regionNode, out var label)) return label;
        if (MoveNextIl == null) throw new InvalidOperationException("MoveNext ILGenerator not initialized");
        label = MoveNextIl.DefineLabel();
        _regionEntryLabels[regionNode] = label;
        return label;
    }

    private Label GetOrCreateRegionPreEntryLabel(object regionNode)
    {
        if (_regionPreEntryLabels.TryGetValue(regionNode, out var label)) return label;
        if (MoveNextIl == null) throw new InvalidOperationException("MoveNext ILGenerator not initialized");
        label = MoveNextIl.DefineLabel();
        _regionPreEntryLabels[regionNode] = label;
        return label;
    }

    /// <summary>
    /// 标记受保护区域在 <c>BeginExceptionBlock</c> 之前的落点。
    /// </summary>
    public void MarkProtectedRegionPreEntry(ILGenerator il, object regionNode)
    {
        il.MarkLabel(GetOrCreateRegionPreEntryLabel(regionNode));
        // 落点必须位于 try 之外且是可执行指令：没有这条 nop 时，
        // BeginExceptionBlock 不推进偏移，落点会和 try 首指令重合。
        il.Emit(OpCodes.Nop);
    }

    /// <summary>
    /// 进入受保护区域（try 块 / using 块）：标记区域首指令并发射该区域的派发链。
    /// </summary>
    public void EnterProtectedRegion(ILGenerator il, object regionNode)
    {
        il.MarkLabel(GetOrCreateRegionEntryLabel(regionNode));
        if (_regions.TryGetValue(regionNode, out var region))
        {
            EmitRegionDispatch(il, region);
        }
    }

    /// <summary>
    /// 生成异步状态机类
    /// </summary>
    public void GenerateStateMachine(TypeBuilder typeBuilder)
    {
        TypeBuilder = typeBuilder;

        // 首先添加接口实现
        typeBuilder.AddInterfaceImplementation(typeof(IAsyncStateMachine));

        GenerateStateMachineFields(typeBuilder);
        GenerateMoveNextMethod(typeBuilder);
        GenerateSetStateMachineMethod(typeBuilder);
    }

    /// <summary>
    /// 定义提升的变量（作为字段）
    /// </summary>
    public void DefineVariable(string name, Type type)
    {
        if (HasVariableAlias(name))
        {
            return;
        }

        if (VariableFields.ContainsKey(name))
        {
            // 同名变量在块结束后再次声明：字段沿用第一次的类型，但重新进入当前作用域。
            _visibleVariableNames.Add(name);
            return;
        }
        if (TypeBuilder == null) throw new InvalidOperationException("TypeBuilder not initialized");
        
        var field = TypeBuilder.DefineField(name, type, FieldAttributes.Public);
        VariableFields[name] = field;
        _visibleVariableNames.Add(name);

        if (_captureCellNames.Contains(name))
        {
            GetOrCreateCaptureCellField(name);
        }

        if (_mayBeDeleted?.Invoke(name) == true)
        {
            TrackDeletion(name);
        }
    }

    /// <summary>
    /// 当前变量是否改用 <c>object[1]</c> 共享单元存储（被嵌套闭包捕获）。
    /// </summary>
    public bool IsCaptureCellVariable(string name) => _captureCellFields.ContainsKey(name);

    /// <summary>
    /// 取得或创建变量的共享单元字段（<c>object[1]</c>）。
    /// </summary>
    public FieldBuilder GetOrCreateCaptureCellField(string name)
    {
        if (_captureCellFields.TryGetValue(name, out var existing))
        {
            return existing;
        }

        if (TypeBuilder is null)
        {
            throw new InvalidOperationException("TypeBuilder not initialized");
        }

        var field = TypeBuilder.DefineField($"<>c__cell_{name}", typeof(object[]), FieldAttributes.Public);
        _captureCellFields[name] = field;
        return field;
    }

    /// <summary>
    /// 保证共享单元字段已分配：首次使用时从提升字段复制当前默认值/形参值。
    /// </summary>
    public void EmitEnsureCaptureCellInitialized(ILGenerator il, string name)
    {
        if (_captureCellFields.ContainsKey(name) && VariableFields.TryGetValue(name, out var valueField))
        {
            EmitEnsureCaptureCellInitialized(il, name, valueField);
        }
    }

    private void EmitEnsureCaptureCellInitialized(ILGenerator il, string name, FieldBuilder valueField)
    {
        var cellField = _captureCellFields[name];
        var done = il.DefineLabel();

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, cellField);
        il.Emit(OpCodes.Brtrue, done);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Newarr, typeof(object));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, valueField);
        EmitBoxOrCastObject(il, valueField.FieldType);
        il.Emit(OpCodes.Stelem_Ref);
        il.Emit(OpCodes.Stfld, cellField);

        il.MarkLabel(done);
    }

    /// <summary>
    /// 所有已提升变量的名称与逻辑类型（用于把整个词法作用域打包进闭包）。
    /// </summary>
    public IEnumerable<(string Name, Type Type)> GetHoistedVariables()
    {
        foreach (var (name, field) in VariableFields)
        {
            yield return (name, field.FieldType);
        }
    }

    /// <summary>
    /// 为可能被 `del` 的变量登记有效性字段。
    /// </summary>
    private void TrackDeletion(string name)
    {
        if (!_deletionTracked.Add(name)) return;
        if (TypeBuilder == null) throw new InvalidOperationException("TypeBuilder not initialized");
        _deletionValidFields[name] = TypeBuilder.DefineField(
            $"<>d__valid_{name}", typeof(bool), FieldAttributes.Public);
    }

    public bool IsDeletionTracked(string name) =>
        !HasVariableAlias(name) && _deletionTracked.Contains(name);

    public void EmitCheckDeletionValid(ILGenerator il, string name)
    {
        if (HasVariableAlias(name)) return;
        if (!_deletionValidFields.TryGetValue(name, out var field)) return;

        var validLabel = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Brtrue, validLabel);
        Old8Lang.Runtime.IlSupport.DeletedBindingRuntime.EmitThrowDeleted(il, name);
        il.MarkLabel(validLabel);
    }

    public void EmitMarkDeletionValid(ILGenerator il, string name)
    {
        if (HasVariableAlias(name)) return;
        if (!_deletionValidFields.TryGetValue(name, out var field)) return;

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stfld, field);
    }
}
