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
using Old8Lang.Runtime.Options;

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
        typeof(Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker).GetMethod(
            nameof(Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.Mark))!;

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

}
