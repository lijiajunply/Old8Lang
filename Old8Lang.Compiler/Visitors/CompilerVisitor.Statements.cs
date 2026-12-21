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

/// <summary>
/// CompilerVisitor - Statement 节点的 Visit 方法实现
/// </summary>
public partial class CompilerVisitor
{
    /// <summary>
    /// 访问 ExtensionDeclaration 节点
    /// </summary>
    public object? VisitExtensionDeclaration(ExtensionDeclaration node)
    {
        // 扩展方法在编译前已由解释器预执行注册进实例方法表（见 ExtensionDeclaration.GenerateIl），
        // 调用点按普通实例方法解析到 ExtensionMethodWrapper，这里无需生成 IL。
        return null;
    }

    /// <summary>
    /// 访问 BreakStatement 节点
    /// </summary>
    public object? VisitBreakStatement(BreakStatement node)
    {
        // 迁移自 BreakStatement.GenerateIl()
        if (local.BreakLabel.HasValue)
        {
            // 语言 finally 处理器内不能 leave 出处理器：指向处理器外循环的 break
            // 改写为完成标志，由 endfinally 之后的派发统一跳转（T19）。
            if (local.IsInFinallyBlock && local.FinallyCompletionStack.Count > 0 &&
                local.FinallyCompletionStack.Peek().OuterBreakTarget == local.BreakLabel.Value)
            {
                EmitFinallyLoopCompletion(2);
                return null;
            }

            // 从 try/catch 内部跳出必须用 leave（br 不能跨越受保护区域边界）
            ilGenerator.Emit(local.IsInProtectedRegion ? OpCodes.Leave : OpCodes.Br, local.BreakLabel.Value);
        }
        else
        {
            throw new InvalidOperationError(node.Position, "Break statement outside of loop",
                "break语句只能在循环内部使用");
        }
        return null;
    }

    /// <summary>
    /// 访问 ContinueStatement 节点
    /// </summary>
    public object? VisitContinueStatement(ContinueStatement node)
    {
        // 迁移自 ContinueStatement.GenerateIl()
        if (local.ContinueLabel.HasValue)
        {
            // 同 break：处理器内不能 leave，用完成标志交给 endfinally 之后的派发（T19）。
            if (local.IsInFinallyBlock && local.FinallyCompletionStack.Count > 0 &&
                local.FinallyCompletionStack.Peek().OuterContinueTarget == local.ContinueLabel.Value)
            {
                EmitFinallyLoopCompletion(3);
                return null;
            }

            ilGenerator.Emit(local.IsInProtectedRegion ? OpCodes.Leave : OpCodes.Br, local.ContinueLabel.Value);
        }
        else
        {
            throw new InvalidOperationError(node.Position, "Continue statement outside of loop",
                "continue语句只能在循环内部使用");
        }
        return null;
    }

    /// <summary>
    /// 语言 finally 内 break(2)/continue(3) 指向处理器外的循环：记录循环完成类型并
    /// 跳到 finally 体末尾，让 CLR 走合法的 endfinally（T19）。
    /// </summary>
    private void EmitFinallyLoopCompletion(int loopKind)
    {
        var context = local.FinallyCompletionStack.Peek();
        ilGenerator.Emit(OpCodes.Ldc_I4, loopKind);
        ilGenerator.Emit(OpCodes.Stloc, context.LoopKind);
        EmitHandlerSafeCompletionTransfer(context);
    }

    /// <summary>
    /// finally 处理器内设置完成标志后的转移：先离开处理器内的嵌套 try 构造
    /// （leave 到它的结束标签，交由构造后的续传检查继续传递），
    /// 直接位于处理器内时跳 finally 体末尾的完成标签。
    /// </summary>
    private void EmitHandlerSafeCompletionTransfer(LocalManager.FinallyCompletionContext context)
    {
        if (local.FinallyExitLabels.Count > 0)
        {
            ilGenerator.Emit(OpCodes.Leave, local.FinallyExitLabels.Peek());
        }
        else
        {
            ilGenerator.Emit(OpCodes.Br, context.EndLabel);
        }
    }

    /// <summary>
    /// 访问 IfStatement 节点
    /// </summary>
    public object? VisitIfStatement(IfStatement node)
    {
        // 分支体是独立块作用域（与解释器一致）：体内首次声明的变量在 if 语句之后不可见，
        // 对进入前已有绑定的赋值仍然写穿。
        // 外层快照兜住「跨分支预计算槽位」新建的绑定；每个分支再各用一层，
        // 保证一个分支里的新声明不会被同级的后续分支看到。
        var statementScope = local.PushBlockScope();
        try
        {
        // 分支里对同一变量赋了不同类型时（int / double / string），
        // 先在分支之前按汇合类型建好槽位，避免后编译的分支替换 LocalBuilder 丢值。
        ControlFlowTypeAnalyzer.PrecomputeBranchSlots(
            node.Children.Select(child => (OldStatement?)child.Block).Append(node.ElseBlock),
            local, ilGenerator);

        // 迁移自 IfStatement.GenerateIl()
        var labelElse = ilGenerator.DefineLabel();
        var labelEnd = ilGenerator.DefineLabel();

        // 分支里临时生效的窄化类型；离开分支后按栈恢复。
        var savedNarrowings = new Stack<(string Variable, Type? Previous)>();

        void PushNarrowing(string variable, Type? type)
        {
            if (type is null) return;
            savedNarrowings.Push((variable, local.NarrowedVarTypes.GetValueOrDefault(variable)));
            local.NarrowedVarTypes[variable] = type;
        }

        void RestoreNarrowings()
        {
            while (savedNarrowings.Count > 0)
            {
                var (variable, previous) = savedNarrowings.Pop();
                if (previous is null) local.NarrowedVarTypes.Remove(variable);
                else local.NarrowedVarTypes[variable] = previous;
            }
        }

        // 处理 if 块
        var ifChild = node[0] as IfChild;
        var ifNarrowing = FlowTypeNarrowing.Analyze(ifChild?.Condition, local);
        if (ifChild is not null)
        {
            var branchScope = local.PushBlockScope();
            try
            {
                ConditionIlHelper.EmitStrictConditionOperand(ifChild.Condition, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Brfalse, labelElse);

                // if 部分
                if (ifNarrowing is { } narrowing)
                {
                    PushNarrowing(narrowing.Variable, narrowing.IfType);
                }

                VisitIsolatedBody(ifChild.Block);
                RestoreNarrowings();
                ilGenerator.Emit(OpCodes.Br, labelEnd);
            }
            finally
            {
                local.PopBlockScope(branchScope);
            }
        }
        // 处理 elif 块
        ilGenerator.MarkLabel(labelElse);
        for (int i = 1; i < node.Count; i++)
        {
            var elifChild = node[i] as IfChild;
            if (elifChild is not null)
            {
                var nextElif = ilGenerator.DefineLabel();
                var branchScope = local.PushBlockScope();
                try
                {
                    ConditionIlHelper.EmitStrictConditionOperand(elifChild.Condition, ilGenerator, local);
                    ilGenerator.Emit(OpCodes.Brfalse, nextElif);

                    // elif 部分
                    var elifNarrowing = FlowTypeNarrowing.Analyze(elifChild.Condition, local);
                    if (elifNarrowing is { } narrowing)
                    {
                        PushNarrowing(narrowing.Variable, narrowing.IfType);
                    }

                    VisitIsolatedBody(elifChild.Block);
                    RestoreNarrowings();
                    ilGenerator.Emit(OpCodes.Br, labelEnd);
                }
                finally
                {
                    local.PopBlockScope(branchScope);
                }

                ilGenerator.MarkLabel(nextElif);
            }
            else if (node[i] is BlockStatement elseBlock)
            {
                // 处理 else 块：else 表示所有条件都不成立，取 if 条件（elif 链同样成立）的补集类型。
                if (ifNarrowing is { } narrowing)
                {
                    PushNarrowing(narrowing.Variable, narrowing.ElseType);
                }

                VisitIsolatedBody(elseBlock);
                RestoreNarrowings();
            }
        }

        // if (x == null) return; 这类早退之后，后续语句处于条件的补集分支里。
        if (node.ElseBlock is null && node.Children.Count() == 1 &&
            ifNarrowing is { ElseType: { } continuationType, Variable: { } continuationVariable } &&
            FlowTypeNarrowing.BlockTerminates(ifChild?.Block))
        {
            local.NarrowedVarTypes[continuationVariable] = continuationType;
        }

        // 结束标签
        ilGenerator.MarkLabel(labelEnd);
        return null;
        }
        finally
        {
            local.PopBlockScope(statementScope);
        }
    }

    /// <summary>
    /// 在控制流语句体的块作用域里编译语句体：体内首次声明的局部变量在语句之后不可见。
    /// </summary>
    /// <remarks>
    /// 与解释器一致：if/elif/else/while/for 体是块作用域，体内新声明不泄漏；
    /// 对进入前已有绑定（局部、形参、闭包捕获、全局槽位）的赋值仍然写穿。
    /// </remarks>
    private void VisitIsolatedBody(OldStatement body)
    {
        var scope = local.PushBlockScope();
        try
        {
            body.Accept(this);
        }
        finally
        {
            local.PopBlockScope(scope);
        }
    }

    private static readonly System.Reflection.MethodInfo LocationMarkMethod =
        typeof(Old8Lang.Compiler.Helpers.IlExecutionLocationTracker).GetMethod(
            nameof(Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.Mark))!;

    /// <summary>
    /// 在语句前发射一次位置标记，供 IL 运行期异常定位与反汇编穿插源码使用。
    /// </summary>
    private void EmitLocationMarker(OldStatement statement)
    {
        if (!IlCompilerOptions.DebugLocationsEnabled || statement.Position.Line <= 0)
        {
            return;
        }

        var position = statement.Position;
        var filePath = string.IsNullOrWhiteSpace(position.FileName) ? local.FilePath : position.FileName;
        var offset = ilGenerator.ILOffset;

        ilGenerator.Emit(OpCodes.Ldstr, filePath ?? string.Empty);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Call, LocationMarkMethod);

        IlDebugMap.Current?.Add(ilGenerator, offset, new SourcePosition(position.Line, position.Column, filePath));
    }

    /// <summary>
    /// 访问 BlockStatement 节点
    /// </summary>
    public object? VisitBlockStatement(BlockStatement node)
    {
        // 入口块判定必须在 BlockDepth 自增前完成。
        var isEntryBlock = local.IsTopLevelScope && local.BlockDepth == 0;
        // 块内的窄化结论不能泄漏到块外（例如 if 分支里 `x is int` 的结论）。
        var savedNarrowedTypes = new Dictionary<string, Type>(local.NarrowedVarTypes);

        // 入口块里函数/类声明可以排在 import 之前：静态导入虽被提升进 ImportStatements，
        // 但保留源码顺序，声明会先于导入编译，此刻导入模块变量还没有槽位映射（批次 51）。
        // 先只登记元数据，模块体仍由下面的 ImportStatement 按原顺序内联。
        if (isEntryBlock)
        {
            PreRegisterImportedModuleVariables(node);
        }

        // 函数体入口：预扫描嵌套块，按声明身份登记被闭包看到的绑定，
        // 让它们在声明/形参所属生命周期就分配共享单元。
        if (local.BlockDepth == 0 &&
            local.CapturePlan is null &&
            local.OwnBody is not null &&
            ReferenceEquals(local.OwnBody, node))
        {
            var capturePlan = Old8Lang.Compiler.Helpers.CaptureCellPlanner.Build(node, local);
            local.CapturePlan = capturePlan;
            Old8Lang.Compiler.Helpers.CaptureCellPlanner.EmitParameterCells(ilGenerator, local, capturePlan);
        }

        local.BlockDepth++;
        try
        {
            // 迁移自 BlockStatement.GenerateIl()
            // 先登记块内全部类声明：子类写在父类之前时，编译子类要能按前向声明找到父类。
            RegisterForwardClassDeclarations(node, local);

            if (isEntryBlock)
            {
                // 入口块的 ImportStatements 同时含导入与函数/类声明（源码顺序）。
                // 声明写在 import 之前时函数体也要能引用导入的别名/普通符号，因此先把
                // 导入按源码顺序编译，再编译声明；声明本身没有运行期效果，提前导入不改变
                // 可观察顺序，导入之间的相对顺序保持不变（批次 52）。
                foreach (var statement in node.ImportStatements)
                {
                    if (statement is ImportStatement)
                    {
                        EmitLocationMarker(statement);
                        statement.Accept(this);
                    }
                }

                foreach (var statement in node.ImportStatements)
                {
                    if (statement is not ImportStatement)
                    {
                        EmitLocationMarker(statement);
                        statement.Accept(this);
                    }
                }
            }
            else
            {
                // 先生成导入语句的IL
                node.GenerateImportIl(ilGenerator, local);
            }

            // 生成其他语句的IL
            for (int i = 0; i < node.Count; i++)
            {
                var statement = node[i];
                if (statement is null)
                {
                    continue;
                }

                // FuncRunStatement 的 Accept 会把访问直接转发给内部表达式，绕过它自己 GenerateIl 里
                // 「丢弃非 void 结果」的那段逻辑，导致裸调用语句在栈上留下一个值、生成无效 IL
                // （例如 `d.ForEach(f)`、`l.Count()`）。这里直接走 GenerateIl。
                if (statement is FuncRunStatement funcRunStatement)
                {
                    EmitLocationMarker(funcRunStatement);
                    funcRunStatement.Accept(this);
                    continue;
                }

                EmitLocationMarker(statement);
                statement.Accept(this);
            }

            return null;
        }
        finally
        {
            local.BlockDepth--;
            local.NarrowedVarTypes.Clear();
            foreach (var (variable, narrowedType) in savedNarrowedTypes)
            {
                local.NarrowedVarTypes[variable] = narrowedType;
            }
        }
    }

    /// <summary>
    /// 访问 WhileStatement 节点（编译器）
    /// </summary>
    public object? VisitWhileStatement(WhileStatement node)
    {
        // 循环体是块作用域（与解释器一致）：体内首次声明的变量在循环之后不可见。
        // 快照在循环入口前建立，跨分支预计算出的新槽位也归本作用域所有。
        var bodyScope = local.PushBlockScope();
        try
        {
        // 创建循环标签
        var loopStart = ilGenerator.DefineLabel();
        var loopEnd = ilGenerator.DefineLabel();

        // 保存当前的break和continue标签，以便嵌套循环使用
        var oldBreakLabel = local.BreakLabel;
        var oldContinueLabel = local.ContinueLabel;

        // 设置当前循环的break和continue标签
        local.BreakLabel = loopEnd;
        local.ContinueLabel = loopStart; // while循环中continue直接跳转到循环开始

        // 循环体内跨分支换槽的迁移必须在循环入口前完成一次（T041）
        ControlFlowTypeAnalyzer.PrecomputeLoopBodySlots(node.Block, local, ilGenerator);

        // 循环开始标签
        ilGenerator.MarkLabel(loopStart);

        // 检查循环条件（object 静态类型统一转换成原生 bool）
        ConditionIlHelper.EmitBoolOperand(node.Condition, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Brfalse, loopEnd); // 如果条件为false，跳转到循环结束

        VisitIsolatedBody(node.Block);

        // 跳转回循环开始
        ilGenerator.Emit(OpCodes.Br, loopStart); // 跳转到循环开始

        // 循环结束标签
        ilGenerator.MarkLabel(loopEnd);

        // 恢复之前的break和continue标签
        local.BreakLabel = oldBreakLabel;
        local.ContinueLabel = oldContinueLabel;

        return null;
        }
        finally
        {
            local.PopBlockScope(bodyScope);
        }
    }

    /// <summary>
    /// 访问 ForStatement 节点（编译器）
    /// </summary>
    public object? VisitForStatement(ForStatement node)
    {
        // 循环体是块作用域（与解释器一致）：体内首次声明的变量在循环之后不可见。
        // 快照在循环变量遮蔽之前建立，循环变量由 EndLoopVariableShadow 单独恢复。
        var bodyScope = local.PushBlockScope();
        try
        {
        // 循环变量在解释器中属于循环作用域。若同名顶层变量已被提升为全局槽位，
        // 循环内必须用局部变量遮蔽它，否则循环结束后函数会读到循环变量的最终值。
        (SharedCapturedLocal? Shared, CapturedLocal? Captured)? detachedLoopCapture = null;
        if (node.Init.Id is { } loopId && !string.IsNullOrEmpty(loopId.IdName) && loopId.IdName != "_")
            detachedLoopCapture = local.DetachCapturedLocal(loopId.IdName);
        var shadow = node.BeginLoopVariableShadow(ilGenerator, local);
        // 初始化表达式与循环变量的局部槽位已在 BeginLoopVariableShadow 中处理。
        if (shadow is null)
        {
            node.Init.Accept(this);
        }
        else if (node.Init.Id is { } capturedLoopId &&
                 Old8Lang.Compiler.Helpers.CaptureCellPlanner.IsCapturedLoopVariable(local, capturedLoopId) &&
                 local.GetLocalVar(capturedLoopId.IdName) is { } loopSlot)
        {
            var loopType = local.LocalVarTypes.TryGetValue(capturedLoopId.IdName, out var loopDeclared)
                ? loopDeclared
                : loopSlot.LocalType;
            Old8Lang.Compiler.Helpers.CaptureCellPlanner.EmitLoopVariableCell(
                ilGenerator, local, capturedLoopId, loopSlot, loopType);
        }

        // 创建循环标签
        var loopStart = ilGenerator.DefineLabel();
        var loopEnd = ilGenerator.DefineLabel();
        var continueLabel = ilGenerator.DefineLabel();

        // 保存当前的break和continue标签，以便嵌套循环使用
        var oldBreakLabel = local.BreakLabel;
        var oldContinueLabel = local.ContinueLabel;

        // 设置当前循环的break和continue标签
        local.BreakLabel = loopEnd;
        local.ContinueLabel = continueLabel;

        // 循环体内跨分支换槽的迁移必须在循环入口前完成一次（T041）
        ControlFlowTypeAnalyzer.PrecomputeLoopBodySlots(node.Block, local, ilGenerator);

        // 跳转到循环开始
        ilGenerator.MarkLabel(loopStart);

        // 检查循环条件（object 静态类型统一转换成原生 bool）
        ConditionIlHelper.EmitBoolOperand(node.Condition, ilGenerator, local);
        ilGenerator.Emit(OpCodes.Brfalse, loopEnd); // 如果条件为false，跳转到循环结束

        node.Block.Accept(this);

        // continue标签：执行循环迭代语句
        ilGenerator.MarkLabel(continueLabel);
        if (node.Init.Id is { } nextIterationLoopId)
            Old8Lang.Compiler.Helpers.CaptureCellPlanner.EmitFreshLoopVariableCell(
                ilGenerator, local, nextIterationLoopId);
        node.Operation.Accept(this);

        // 跳转回循环开始
        ilGenerator.Emit(OpCodes.Br, loopStart); // 跳转到循环开始

        // 循环结束标签
        ilGenerator.MarkLabel(loopEnd);

        // 恢复之前的break和continue标签
        local.BreakLabel = oldBreakLabel;
        local.ContinueLabel = oldContinueLabel;

        ForStatementRuntimeExtensions.EndLoopVariableShadow(local, ilGenerator, shadow);
        if (node.Init.Id is { } shadowedLoopId && detachedLoopCapture is { } detached)
        {
            local.SharedCapturedLocals.Remove(shadowedLoopId.IdName);
            local.CapturedLocals.Remove(shadowedLoopId.IdName);
            local.RestoreCapturedLocal(shadowedLoopId.IdName, detached.Shared, detached.Captured);
        }

        return null;
        }
        finally
        {
            local.PopBlockScope(bodyScope);
        }
    }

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

    /// <summary>
    /// 释放枚举器（仅当它实现 IDisposable，如同步生成器 IlSyncGenerator）。
    /// <paramref name="loadEnumerator"/> 负责发射加载枚举器的指令。
    /// </summary>
    private void EmitDisposeEnumerator(Action loadEnumerator)
    {
        var disposeDoneLabel = ilGenerator.DefineLabel();
        var disposableLocal = ilGenerator.DeclareLocal(typeof(IDisposable));
        loadEnumerator();
        ilGenerator.Emit(OpCodes.Isinst, typeof(IDisposable));
        ilGenerator.Emit(OpCodes.Stloc, disposableLocal);
        ilGenerator.Emit(OpCodes.Ldloc, disposableLocal);
        ilGenerator.Emit(OpCodes.Brfalse, disposeDoneLabel);
        ilGenerator.Emit(OpCodes.Ldloc, disposableLocal);
        ilGenerator.Emit(OpCodes.Callvirt, typeof(IDisposable).GetMethod(nameof(IDisposable.Dispose))!);
        ilGenerator.MarkLabel(disposeDoneLabel);
    }

    /// <summary>
    /// 对象解构把栈顶字段值写入目标绑定：捕获槽按槽位写入、已有局部/字段/形参按原类型还原、
    /// 新变量按 object 声明。逐项赋值，中途失败时已完成的绑定保留。
    /// </summary>
    private void EmitDestructuredObjectFieldStore(string aliasName, SourcePosition position)
    {
        var valueLocal = ilGenerator.DeclareLocal(typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, valueLocal);

        if (local.TryGetSharedCapturedLocal(aliasName, out var sharedCaptured))
        {
            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
            return;
        }

        if (local.TryGetCapturedLocal(aliasName, out var captured))
        {
            if (captured.DirectField is { } directField)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
                ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
                IlTypeCoercion.Emit(ilGenerator, typeof(object), directField.FieldType);
                ilGenerator.Emit(OpCodes.Stfld, directField);
            }
            else
            {
                local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
                ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }

            local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
            return;
        }

        if (!local.LocalVar.ContainsKey(aliasName) && !local.ArgumentIndices.ContainsKey(aliasName) &&
            local.FieldVar.TryGetValue(aliasName, out var fieldInfo))
        {
            if (!fieldInfo.IsStatic)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
            }

            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            IlTypeCoercion.Emit(ilGenerator, typeof(object), fieldInfo.FieldType);
            ilGenerator.Emit(fieldInfo.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld, fieldInfo);
            return;
        }

        if (local.ArgumentIndices.TryGetValue(aliasName, out var argIndex))
        {
            var parameterType = local.GetVarType(aliasName) ?? typeof(object);
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            IlTypeCoercion.Emit(ilGenerator, typeof(object), parameterType);
            if (argIndex <= 255) ilGenerator.Emit(OpCodes.Starg_S, (byte)argIndex);
            else ilGenerator.Emit(OpCodes.Starg, argIndex);
            local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
            return;
        }

        // 顶层脚本里被其他函数读取的绑定是全局槽：必须走全局写入，
        // 否则后续引用会被判为「未声明」。
        if (!local.LocalVar.ContainsKey(aliasName) && local.Globals is { } globals &&
            (globals.IsSlotScoped(aliasName) || (!local.IsTopLevelScope && globals.IsGlobalScoped(aliasName))))
        {
            var slotName = globals.ResolveSlotName(aliasName);
            globals.Promote(slotName);
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                ilGenerator, local, slotName, globals.GetType(slotName), typeof(object));
            return;
        }

        var existingLocal = local.AsyncStateMachineGenerator is null ? local.GetLocalVar(aliasName) : null;
        var targetType = existingLocal?.LocalType ?? local.GetVarType(aliasName);
        if (targetType is not null && targetType != typeof(object) && targetType != typeof(void))
        {
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            IlTypeCoercion.Emit(ilGenerator, typeof(object), targetType);
            local.StoreVariable(ilGenerator, aliasName, position);
            local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
            return;
        }

        local.DefineVariable(ilGenerator, aliasName, typeof(object));
        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        local.StoreVariable(ilGenerator, aliasName, position);
        local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
    }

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
                        new[] { typeof(object), typeof(int) })!);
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
                    node.Value is ListLiteralExpression { Elements.Count: 0 } ||
                    node.Value is ListLangValue { Value.Count: 0, Values.Count: 0 };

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
                    node.Value is ListLiteralExpression { Elements.Count: 0 } ||
                    node.Value is ListLangValue { Value.Count: 0, Values.Count: 0 };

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
                        if (name == "null" || name == "_") continue;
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
                            new[] { typeof(object), typeof(int) })!);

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

    /// <summary>
    /// 按目标字段/属性类型转换栈顶值（非 this 形式的成员写入）。
    /// </summary>
    /// <remarks>
    /// 未标注类型的字段在 IL 里是 <c>object</c>；写入值类型时必须装箱，
    /// 否则字段保存的是裸值类型，后续读取会把它当作对象引用，直接使进程崩溃。
    /// </remarks>
    /// <summary>
    /// 成员写入的 null 守卫（G1）：非可空值类型字段拒绝动态 null，
    /// 在字段转换/写入前抛 TYPE_ERROR，而不是退化为拆箱 NRE。
    /// </summary>
    private void EmitMemberNullGuard(Type memberType, string memberName, Type? valueType)
    {
        if (valueType != typeof(object) || !memberType.IsValueType ||
            Nullable.GetUnderlyingType(memberType) is not null)
        {
            return;
        }

        ilGenerator.Emit(OpCodes.Dup);
        ilGenerator.Emit(OpCodes.Ldstr, memberName);
        ilGenerator.Emit(OpCodes.Ldstr, memberType.Name);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.GuardNonNullableValueTypeWrite))!);
    }

    private void EmitFieldValueConversion(Type targetType, Type? valueType)
    {
        if (valueType is null || valueType == targetType) return;

        if (targetType == typeof(object) && valueType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, valueType);
            return;
        }

        if (targetType.IsValueType && valueType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, targetType);
            return;
        }

        if (targetType.IsValueType && typeof(LangValueType).IsAssignableFrom(valueType))
        {
            // 语言值（IntLangValue/StringLangValue…）写入原生类型字段：先解包再 unbox。
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.UnwrapDynamic))!);
            ilGenerator.Emit(OpCodes.Unbox_Any, targetType);
            return;
        }

        if (SetStatementRuntimeExtensions.IsNumericType(targetType) &&
            SetStatementRuntimeExtensions.IsNumericType(valueType))
        {
            SetStatementRuntimeExtensions.EmitNumericConversion(ilGenerator, targetType);
        }
    }

    /// <summary>
    /// 访问 ReturnStatement 节点（编译器）
    /// </summary>
    private void EmitReturnConversion(Type expected, Type actual)
    {
        var expectedUnderlying = Nullable.GetUnderlyingType(expected);
        var actualUnderlying = Nullable.GetUnderlyingType(actual);

        if (ReturnStatementRuntimeExtensions.NeedsRuntimeConversion(expected, actual))
        {
            if (actual.IsValueType) ilGenerator.Emit(OpCodes.Box, actual);
            ilGenerator.Emit(OpCodes.Ldtoken, expected);
            ilGenerator.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
            ilGenerator.Emit(OpCodes.Call, typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ConvertReturn))!);
            ilGenerator.Emit(expected.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, expected);
        }
        else if (expectedUnderlying is not null && actualUnderlying is null)
        {
            if (actual == typeof(object))
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, expected);
            }
            else
            {
                if (actual != expectedUnderlying &&
                    ReturnStatementRuntimeExtensions.IsNumericType(expectedUnderlying) &&
                    ReturnStatementRuntimeExtensions.IsNumericType(actual))
                {
                    ReturnStatementRuntimeExtensions.EmitNumericConversion(ilGenerator, actual, expectedUnderlying);
                }

                ilGenerator.Emit(OpCodes.Newobj, expected.GetConstructor([expectedUnderlying])!);
            }
        }
        else if (expected.IsValueType && actual == typeof(object))
            ilGenerator.Emit(OpCodes.Unbox_Any, expected);
        else if (!expected.IsValueType && actual.IsValueType)
            ilGenerator.Emit(OpCodes.Box, actual);
        else if (ReturnStatementRuntimeExtensions.IsNumericType(expected) && ReturnStatementRuntimeExtensions.IsNumericType(actual))
            ReturnStatementRuntimeExtensions.EmitNumericConversion(ilGenerator, actual, expected);
        else if (!expected.IsValueType && !actual.IsValueType)
            ilGenerator.Emit(OpCodes.Castclass, expected);
    }

    private static bool ShouldValidateErasedNullableAnnotation(Type expectedReturnType, string? annotation)
    {
        if (expectedReturnType != typeof(object) || string.IsNullOrWhiteSpace(annotation))
            return false;

        var trimmed = annotation.Trim();
        return trimmed.EndsWith('?') && !trimmed.Contains('|') && !trimmed.Contains('&');
    }

    private void EmitAnnotatedNullableReturnValidation(Type? actualType, string annotation)
    {
        if (actualType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, actualType);
        }

        ilGenerator.Emit(OpCodes.Ldstr, annotation.Trim());
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ConvertAnnotatedReturn))!);
    }

    public object? VisitReturnStatement(ReturnStatement node)
    {

        // 检查是否在finally块中使用了return语句，这在.NET IL中是不允许的。
        // 语言 try-finally 的 finally 体（有完成状态上下文）例外：改写为完成标志，
        // 由 endfinally 之后的派发执行真正的返回（T19）。defer 的 finally 与
        // 异步 finally 没有上下文，仍按原规则拒绝。
        var inLanguageFinally = local.IsInFinallyBlock &&
                                local.FinallyCompletionStack.Count > 0 &&
                                local.ReturnLabel is not null;
        if (local.IsInFinallyBlock && !inLanguageFinally)
        {
            throw new CompilerException("在finally块中不允许使用return语句", node.Position);
        }

        // 获取返回值表达式的类型
        var returnType = node.Expression.Accept(new TypeInferenceVisitor(local));

        // 返回表达式在所有可达路径上都抛出：没有返回值需要存储、转换或做类型校验。
        if (NoNormalExitType.Is(returnType))
        {
            node.Expression.Accept(this);
            return null;
        }

        var runtimeTypeErrorEmitted = false;

        // 验证返回类型是否与函数声明的返回类型匹配
        if (local.ReturnValueLocal is not null)
        {
            var expectedReturnType = local.ReturnValueLocal.LocalType;

            // 检查返回类型是否兼容
            if (returnType is not null && expectedReturnType != typeof(object))
            {
                // 检查类型是否兼容：完全匹配、可赋值、或基本类型转换
                bool isCompatible = expectedReturnType == returnType ||
                                   expectedReturnType.IsAssignableFrom(returnType) ||
                                   returnType == typeof(object) ||
                                   ReturnStatementRuntimeExtensions.IsBasicTypeConversionAllowed(expectedReturnType, returnType);

                // 如果返回类型不匹配且不能自动转换：不要生成无效 IL，也不做编译期拒绝——
                // 解释器/虚拟机是在运行期报 TYPE_ERROR。这里发射运行期 TypeError，
                // 并压入一个默认值占位（helper 不会返回）。
                if (!isCompatible)
                {
                    ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(expectedReturnType));
                    ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(returnType));
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowReturnMismatch))!);

                    if (expectedReturnType.IsValueType)
                    {
                        var defaultLocal = ilGenerator.DeclareLocal(expectedReturnType);
                        ilGenerator.Emit(OpCodes.Ldloca, defaultLocal);
                        ilGenerator.Emit(OpCodes.Initobj, expectedReturnType);
                        ilGenerator.Emit(OpCodes.Ldloc, defaultLocal);
                    }
                    else
                    {
                        ilGenerator.Emit(OpCodes.Ldnull);
                    }

                    runtimeTypeErrorEmitted = true;
                }
            }
        }

        // 加载返回表达式的值到栈上（对于void类型，LoadIlValue不会加载任何值）。
        // 已经压入运行期 TypeError 的默认值占位时跳过求值。
        if (runtimeTypeErrorEmitted)
        {
            // 占位值已在栈上
        }
        else
        {
            if (node.Expression is FuncLangValue or LambdaExpression)
            {
                var prevReturnExpr = local.IsCompilingReturnExpression;
                local.IsCompilingReturnExpression = true;
                try
                {
                    node.Expression.Accept(this);
                }
                finally
                {
                    local.IsCompilingReturnExpression = prevReturnExpr;
                }
            }
            else
            {
                node.Expression.Accept(this);
            }
        }

        // 检查是否在异步状态机中且没有被 finally 块捕获
        if (local is { AsyncStateMachineGenerator: not null, ReturnLabel: null })
        {
            var type = node.Expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(void);
            local.AsyncStateMachineGenerator.EmitReturn(ilGenerator, type);
            return null;
        }

        // 如果函数使用了try-finally结构（ReturnLabel不为null），必须使用Leave指令
        if (local.ReturnLabel is not null)
        {
            // 如果有返回值局部变量（非void函数），存储返回值
            if (local.ReturnValueLocal is not null)
            {
                // 获取返回值局部变量的类型
                var returnValueType = local.ReturnValueLocal.LocalType;

                // 如果返回表达式的类型与返回值局部变量的类型不匹配，进行类型转换
                if (!runtimeTypeErrorEmitted && ShouldValidateErasedNullableAnnotation(returnValueType, local.ReturnTypeAnnotation))
                {
                    EmitAnnotatedNullableReturnValidation(returnType, local.ReturnTypeAnnotation!);
                }
                else if (!runtimeTypeErrorEmitted && returnType != null && returnType != returnValueType)
                {
                    EmitReturnConversion(returnValueType, returnType);
                }

                // 存储返回值到局部变量
                ilGenerator.Emit(OpCodes.Stloc, local.ReturnValueLocal);
            }
            else if (returnType is not null)
            {
                // 没有返回值局部变量（如顶层代码或void函数）时，返回表达式仍会留下一个语言值
                // （void 字面量是 VoidLangValue 单例），Leave 前必须清空求值栈。
                ilGenerator.Emit(OpCodes.Pop);
            }
            // 语言 finally 内不能 leave 出处理器：设置返回完成标志并跳到 finally 体末尾，
            // 由 endfinally 之后的派发执行 Leave ReturnLabel（T19）。
            if (inLanguageFinally)
            {
                var finallyContext = local.FinallyCompletionStack.Peek();
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
                ilGenerator.Emit(OpCodes.Stloc, finallyContext.ReturnFlag);
                EmitHandlerSafeCompletionTransfer(finallyContext);
            }
            else
            {
                // 使用Leave指令退出try块，跳转到函数结束标签
                ilGenerator.Emit(OpCodes.Leave, local.ReturnLabel.Value);
            }
        }
        else
        {
            // 没有使用defer，直接返回
            // 只有当返回值类型是 Task<object> 时，才进行异步包装
            // 这表明当前函数是异步函数
            if (local.ReturnValueLocal is not null)
            {
                var expectedReturnType = local.ReturnValueLocal.LocalType;
                if (!runtimeTypeErrorEmitted && ShouldValidateErasedNullableAnnotation(expectedReturnType, local.ReturnTypeAnnotation))
                {
                    EmitAnnotatedNullableReturnValidation(returnType, local.ReturnTypeAnnotation!);
                }
                else if (!runtimeTypeErrorEmitted && returnType != null && returnType != expectedReturnType)
                {
                    EmitReturnConversion(expectedReturnType, returnType);
                }
            }
            else if (returnType is not null)
            {
                // void 方法的返回表达式仍会留下一个语言值（如 VoidLangValue），
                // CLR void 方法 Ret 前必须清空求值栈。
                ilGenerator.Emit(OpCodes.Pop);
            }

            if (returnType == typeof(Task<object>))
            {
                // 返回值已经是 Task<object>，直接返回
                ilGenerator.Emit(OpCodes.Ret);
            }
            else
            {
                // 对于同步函数，直接返回值，不进行任何包装
                ilGenerator.Emit(OpCodes.Ret);
            }
        }
    
    
        return null;
    }

    /// <summary>
    /// 访问 ThrowStatement 节点（编译器）
    /// </summary>
    public object? VisitThrowStatement(ThrowStatement node)
    {
        if (node.IsBare)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateRethrowException),
                    [typeof(int), typeof(int), typeof(string)])!);
            ilGenerator.Emit(OpCodes.Throw);
            return null;
        }

        var valueLocal = ilGenerator.DeclareLocal(typeof(object));
        node.Expression!.Accept(this);
        var exprType = node.Expression.Accept(new TypeInferenceVisitor(local));
        if (exprType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, exprType);
        }
        ilGenerator.Emit(OpCodes.Stloc, valueLocal);

        if (node.HasExplicitCause)
        {
            var causeLocal = ilGenerator.DeclareLocal(typeof(object));
            node.CauseExpression!.Accept(this);
            var causeType = node.CauseExpression.Accept(new TypeInferenceVisitor(local));
            if (causeType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, causeType);
            }
            ilGenerator.Emit(OpCodes.Stloc, causeLocal);

            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            ilGenerator.Emit(OpCodes.Ldloc, causeLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateThrowException),
                    [typeof(object), typeof(object), typeof(bool), typeof(int), typeof(int), typeof(string)])!);
            ilGenerator.Emit(OpCodes.Throw);
            return null;
        }

        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateThrowException),
                [typeof(object), typeof(int), typeof(int), typeof(string)])!);
        ilGenerator.Emit(OpCodes.Throw);

        return null;
    }

    /// <summary>
    /// 访问 ThrowExpression 节点（编译器）：与 throw 语句相同的载荷/原因桥接，求值即抛出、不产生正常值。
    /// </summary>
    public object? VisitThrowExpression(ThrowExpression node)
    {
        var valueLocal = ilGenerator.DeclareLocal(typeof(object));
        node.Expression.Accept(this);
        var exprType = node.Expression.Accept(new TypeInferenceVisitor(local));
        if (exprType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, exprType);
        }
        ilGenerator.Emit(OpCodes.Stloc, valueLocal);

        if (node.HasExplicitCause)
        {
            var causeLocal = ilGenerator.DeclareLocal(typeof(object));
            node.CauseExpression!.Accept(this);
            var causeType = node.CauseExpression.Accept(new TypeInferenceVisitor(local));
            if (causeType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, causeType);
            }
            ilGenerator.Emit(OpCodes.Stloc, causeLocal);

            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            ilGenerator.Emit(OpCodes.Ldloc, causeLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateThrowException),
                    [typeof(object), typeof(object), typeof(bool), typeof(int), typeof(int), typeof(string)])!);
            ilGenerator.Emit(OpCodes.Throw);
            return null;
        }

        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateThrowException),
                [typeof(object), typeof(int), typeof(int), typeof(string)])!);
        ilGenerator.Emit(OpCodes.Throw);

        return null;
    }

    /// <summary>defer 闭包命名计数器（仅用于生成可读的方法名）。</summary>
    private int _ilDeferClosureIndex;

    /// <summary>
    /// 访问 DeferStatement 节点（编译器）
    /// </summary>
    /// <remarks>
    /// defer 属于函数作用域：本语句所在位置只「注册」动作，执行发生在函数出口
    /// （<c>LocalManager.GenerateDeferIL</c> 在 finally 中统一按 LIFO 执行）。
    /// 动作是零参闭包，因此循环内每轮各注册一次、执行时读到变量当时的值；
    /// 执行在独立调用帧里发生，不会提前触发 using 的 finally，也不会因某个动作抛异常
    /// 而跳过其余动作（异常由 <see cref="DeferredStack.RunAll"/> 捕获并打印）。
    /// </remarks>
    public object? VisitDeferStatement(DeferStatement node)
    {
        var asyncStateMachine = local.AsyncStateMachineGenerator as AsyncStateMachineGenerator;

        // IL 模式下的defer实现
        // 1. 惰性分配并初始化延迟动作栈；异步状态机把栈提升为字段以跨 await 保存
        if (asyncStateMachine is not null)
            asyncStateMachine.EmitEnsureDeferredStack(ilGenerator);
        else
            local.EmitEnsureDeferredStack(ilGenerator);

        // 2. 把 defer 体包装成零参 lambda 并捕获当前可见变量
        var deferBody = new BlockStatement([node.Statement], node.Position);
        var deferFunc = new FuncLangValue(
            null, [], deferBody, position: node.Position, isLambda: true);

        if (asyncStateMachine is null)
            ilGenerator.Emit(OpCodes.Ldloc, local.DeferredStackLocal!);
        deferFunc.EmitLambdaClosure(ilGenerator, local, $"<defer_{_ilDeferClosureIndex++}>");

        // 3. 注册到延迟动作栈（栈顶为最后注册，执行时先运行）
        ilGenerator.Emit(OpCodes.Callvirt,
            typeof(DeferredStack).GetMethod(nameof(DeferredStack.Push))!);

        return null;
    }

    /// <summary>
    /// 访问 SelectStatement 节点（编译器）
    /// </summary>
    public object? VisitSelectStatement(SelectStatement node)
    {

        // 实现 select 语句的轮询策略：
        // 1. 无限循环检查所有 case
        // 2. 如果任意 case 就绪，执行对应块并退出
        // 3. 如果有 default 且所有 case 未就绪，执行 default 并退出
        // 4. 否则短暂休眠后继续循环

        var loopStart = ilGenerator.DefineLabel(); // 轮询循环开始
        var loopEnd = ilGenerator.DefineLabel(); // 轮询循环结束
        var defaultLabel = ilGenerator.DefineLabel(); // default 分支
        var sleepLabel = ilGenerator.DefineLabel(); // 休眠逻辑

        // 循环开始
        ilGenerator.MarkLabel(loopStart);

        // 遍历所有 case，尝试非阻塞操作
        foreach (var selectCase in node.Cases)
        {
            var caseBlockEnd = ilGenerator.DefineLabel();

            if (selectCase.IsReceive)
            {
                // 接收 case: 尝试非阻塞接收
                // var receiveResult = ResourceManager.TryReceiveChannel(channelId, 0);
                // if (receiveResult.Success) { 执行块; return; }

                // 加载 channelId
                selectCase.ChannelExpression.Accept(this);

                // 加载超时时间 0（非阻塞）
                ilGenerator.Emit(OpCodes.Ldc_I4_0);

                // 调用 ResourceManager.TryReceiveChannel(int, int)
                var tryReceiveMethod = typeof(ResourceManager).GetMethod(
                    nameof(ResourceManager.TryReceiveChannel),
                    [typeof(int), typeof(int)]);
                if (tryReceiveMethod != null) ilGenerator.Emit(OpCodes.Call, tryReceiveMethod);

                // 结果存储到临时局部变量
                var receiveResultLocal = ilGenerator.DeclareLocal(typeof(ChannelReceiveResult));
                ilGenerator.Emit(OpCodes.Stloc, receiveResultLocal);

                // 检查 receiveResult.Success
                ilGenerator.Emit(OpCodes.Ldloca, receiveResultLocal);
                var successProperty = typeof(ChannelReceiveResult).GetProperty(nameof(ChannelReceiveResult.Success));
                if (successProperty?.GetMethod != null)
                {
                    ilGenerator.Emit(OpCodes.Call, successProperty.GetMethod);

                    // 如果 Success == false，跳过此 case
                    ilGenerator.Emit(OpCodes.Brfalse, caseBlockEnd);

                    // Success == true: 设置变量（如果有）并执行块；`_` 是弃元，不建立绑定
                    if (selectCase.VariableName is not null && selectCase.VariableName != "_")
                    {
                        // 获取 receiveResult.Value（通道里承载的原始运行期值，静态类型为 object）
                        ilGenerator.Emit(OpCodes.Ldloca, receiveResultLocal);
                        var valueProperty =
                            typeof(ChannelReceiveResult).GetProperty(nameof(ChannelReceiveResult.Value));
                        if (valueProperty?.GetMethod != null)
                        {
                            ilGenerator.Emit(OpCodes.Call, valueProperty.GetMethod);

                            // 与普通赋值共用存储路径：按目标变量槽的实际 CLR 类型收敛后写回。
                            // 不能沿用「新建 LangValueType 槽再 stloc」的写法：目标变量已存在时槽位类型
                            // 由已有绑定决定（如 int），把对象引用直接写进值类型槽会读到垃圾值/0；
                            // 目标变量被闭包捕获或提升为状态机字段时新建局部槽也不会被读取端看到。
                            EmitDestructuredStore(selectCase.VariableName, typeof(object));
                        }
                    }
                }

                // 执行 case 块
                selectCase.BlockStatement.Accept(this);

                // 跳转到循环结束（退出 select）
                ilGenerator.Emit(OpCodes.Br, loopEnd);
            }
            else
            {
                // 发送 case: 尝试非阻塞发送
                // if (ResourceManager.TrySendChannel(channelId, value, 0)) { 执行块; return; }

                // 加载 channelId
                selectCase.ChannelExpression.Accept(this);

                // 加载要发送的值
                selectCase.SendValueExpression!.Accept(new CompilerVisitor(ilGenerator, local));
                var sendValueType = selectCase.SendValueExpression.Accept(new TypeInferenceVisitor(local));
                if (sendValueType is { IsValueType: true })
                {
                    ilGenerator.Emit(OpCodes.Box, sendValueType);
                }

                // 加载超时时间 0（非阻塞）
                ilGenerator.Emit(OpCodes.Ldc_I4_0);

                // 调用 ResourceManager.TrySendChannel(int, object, int)
                var trySendMethod = typeof(ResourceManager).GetMethod(
                    nameof(ResourceManager.TrySendChannel),
                    [typeof(int), typeof(object), typeof(int)]);
                if (trySendMethod != null) ilGenerator.Emit(OpCodes.Call, trySendMethod);

                // 如果返回 false，跳过此 case
                ilGenerator.Emit(OpCodes.Brfalse, caseBlockEnd);

                // 返回 true: 执行 case 块
                selectCase.BlockStatement.Accept(this);

                // 跳转到循环结束（退出 select）
                ilGenerator.Emit(OpCodes.Br, loopEnd);
            }

            // case 块结束标签
            ilGenerator.MarkLabel(caseBlockEnd);
        }

        // 所有 case 都未就绪
        if (node.DefaultCase is not null)
        {
            // 有 default 分支：执行 default 并退出
            ilGenerator.MarkLabel(defaultLabel);
            node.DefaultCase.Accept(this);
            ilGenerator.Emit(OpCodes.Br, loopEnd);
        }
        else
        {
            // 无 default 分支：休眠 1ms 后继续轮询
            ilGenerator.MarkLabel(sleepLabel);

            // Thread.Sleep(1)
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            var sleepMethod = typeof(Thread).GetMethod(
                nameof(Thread.Sleep),
                [typeof(int)]);
            if (sleepMethod != null) ilGenerator.Emit(OpCodes.Call, sleepMethod);

            // 继续循环
            ilGenerator.Emit(OpCodes.Br, loopStart);
        }

        // 循环结束标签
        ilGenerator.MarkLabel(loopEnd);
    
    
        return null;
    }

    /// <summary>
    /// 访问 EnumInit 节点（编译器）
    /// </summary>
    public object? VisitEnumInit(EnumInit node)
    {

        // 检查枚举是否已经存在
        if (local.ClassVar.ContainsKey(node.EnumName))
        {
            return null;
        }

        // 确保有动态程序集和模块
        var moduleBuilder = local.EnsureDynamicModule();

        // 定义枚举类型
        var enumBuilder = moduleBuilder.DefineEnum(
            node.EnumName,
            TypeAttributes.Public,
            typeof(int)); // 枚举基础类型为 int

        // 计算枚举成员的实际值
        int currentValue = 0;
        var enumValues = new Dictionary<string, int>();

        foreach (var (memberName, memberValueExpr) in node.Members)
        {
            if (memberValueExpr is not null)
            {
                // 有显式赋值：与解释器一致，接受整数字面量与整型常量表达式（如 1 + 2）。
                if (EnumMemberValueEvaluator.TryEvaluate(memberValueExpr, out var intValue))
                {
                    currentValue = intValue;
                }
                else
                {
                    throw new SyntaxError(node.Position, $"枚举成员 '{memberName}' 的值必须是整数常量");
                }
            }

            // 定义枚举成员
            enumBuilder.DefineLiteral(memberName, currentValue);
            enumValues[memberName] = currentValue;
            currentValue++; // 下一个未赋值的成员值自动递增
        }

        // 创建枚举类型
        var createdEnumType = enumBuilder.CreateType();

        // 将枚举类型添加到 LocalManager
        local.ClassVar[node.EnumName] = createdEnumType;
    
    
        return null;
    }

    /// <summary>
    /// 访问 ExternStatement 节点（编译器）
    /// </summary>
    public object? VisitExternStatement(ExternStatement node)
    {

        // 使用工厂创建对应的提供者
        var provider = ExternProviderFactory.CreateProvider(node.ExternType);

        // 检查是否支持 IL 模式
        if (!provider.SupportsCompilation)
        {
            throw new InvalidOperationError(node,
                $"{node.ExternType} 类型的 extern 函数不支持 IL 模式，仅支持解释模式执行。");
        }

        // 委托给提供者生成 IL 代码
        provider.GenerateIL(node.DllName, node.Functions, node.DefaultCallingConvention, ilGenerator, local);

        return null;
    
    }

    /// <summary>
    /// 访问 FileHeaderDirective 节点（编译器）
    /// </summary>
    public object? VisitFileHeaderDirective(FileHeaderDirective node)
    {
        // 文件头指令在 IL 模式下不需要生成代码
        return null;
    }

    /// <summary>
    /// 访问 UsingStatement 节点（编译器）
    /// </summary>
    /// <remarks>
    /// 块出口通过共享的 <see cref="LifecycleRuntime.Dispose"/> 释放资源：用户类实例按
    /// <c>dispose</c> → <c>Dispose</c> 调用且恰好一次，dispose 抛出的异常被捕获并打印到
    /// stderr（与 defer 同规），不向 using 之外传播。
    /// </remarks>
    public object? VisitUsingStatement(UsingStatement node)
    {

        // 1. 创建局部变量存储资源
        Label? suspendedDisposeSkipLabel = null;
        node.ResourceExpression.Accept(this);
        var resourceType = node.ResourceExpression.Accept(new TypeInferenceVisitor(local));
        if (resourceType != null)
        {
            var resourceLocal = ilGenerator.DeclareLocal(resourceType);
            ilGenerator.Emit(OpCodes.Stloc, resourceLocal);

            // 2. 如果有变量名，添加到局部变量（`_` 是弃元，不建立绑定）
            if (node.VariableName is not null && node.VariableName != "_")
            {
                local.AddLocalVar(node.VariableName, resourceLocal);
                local.LocalVarTypes[node.VariableName] = resourceType;
            }

            // 3. 生成try-finally
            // 父区域派发先落到 try 之前的落点，再顺序进入 try 首指令。
            if (local.AsyncStateMachineGenerator is not null)
            {
                local.AsyncStateMachineGenerator.MarkProtectedRegionPreEntry(ilGenerator, node);
            }

            ilGenerator.BeginExceptionBlock();

            // 异步状态机：using 体也是可恢复的受保护区域，首指令处发射派发链
            if (local.AsyncStateMachineGenerator is not null)
            {
                local.AsyncStateMachineGenerator.EnterProtectedRegion(ilGenerator, node);
            }

            // try块：执行BlockStatement
            node.BlockStatement.Accept(this);

            // finally块
            ilGenerator.BeginFinallyBlock();

            // 挂起返回时不要提前释放资源（与用户 finally 同理）
            if (local.AsyncStateMachineGenerator is not null)
            {
                suspendedDisposeSkipLabel = ilGenerator.DefineLabel();
                local.AsyncStateMachineGenerator.EmitSuspendedFinallyGuard(
                    ilGenerator, suspendedDisposeSkipLabel.Value);
            }

            // 加载资源（值类型装箱成 object 后交给统一的释放逻辑）
            ilGenerator.Emit(OpCodes.Ldloc, resourceLocal);
            if (resourceType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, resourceType);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(LifecycleRuntime).GetMethod(nameof(LifecycleRuntime.Dispose))!);

            if (suspendedDisposeSkipLabel is not null)
            {
                ilGenerator.MarkLabel(suspendedDisposeSkipLabel.Value);
            }

            ilGenerator.EndExceptionBlock();
        }
        else
        {
            // 类型推断失败时不建立绑定，丢弃表达式结果（与旧行为一致，但不进入异常块）
            ilGenerator.Emit(OpCodes.Pop);
        }

        return null;
    
    }

    /// <summary>
    /// 访问 FuncRunStatement 节点（表达式语句，按原实现销毁调用结果）
    /// </summary>
    public object? VisitFuncRunStatement(FuncRunStatement node)
    {
        // 迁移自 FuncRunStatement.GenerateIl()
        if (node.Expression is null) return null;

        node.Expression.Accept(this);
        var outputType = node.Expression is Operation operation
            ? OperationTypeCache.Get(local, operation) ?? node.Expression.Accept(new TypeInferenceVisitor(local))
            : node.Expression.Accept(new TypeInferenceVisitor(local));
        // 无正常出口的表达式不留下值，不能出栈。
        if (outputType != typeof(void) && !NoNormalExitType.Is(outputType)) ilGenerator.Emit(OpCodes.Pop);
        return null;
    }
}
