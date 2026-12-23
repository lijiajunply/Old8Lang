using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Statement;

/// <summary>
/// TryStatement 的解释执行辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class TryStatementRuntimeExtensions
{

    private static void RunResumedGeneratorCatch(
        TryStatement node,
        VariateManager manager,
        AsyncGeneration.GeneratorExecutionContext context,
        int catchIndex,
        ref bool suspended)
    {
        var clause = node.CatchClauses[catchIndex];
        var catchPath = CatchPath(catchIndex);
        var boundName = clause.BoundName;
        var hiddenBoundKey = GeneratorCatchBoundKey(node, catchIndex);
        context.PathStack.Push(catchPath);
        var restoredHandler = LangErrorRuntime.GetActiveHandlerCapture() is not null;
        var restoredBoundValue = boundName is null ? null : manager.GetValue(new LangId(hiddenBoundKey));
        if (boundName is not null && restoredBoundValue is null)
        {
            restoredBoundValue = manager.GetValue(new LangId(boundName));
        }

        manager.AddChildren();
        var candidateActive = true;
        try
        {
            if (boundName is not null)
            {
                manager.SetLocal(new LangId(boundName), restoredBoundValue ?? VoidLangValue.Instance);
            }

            try
            {
                clause.Body.Accept(RuntimeVisitors.CreateInterpreter(manager));
                if (context.HasYielded)
                {
                    suspended = true;
                    SuspendGeneratorCandidate(manager, node, catchIndex, boundName);
                    // ReSharper disable once RedundantAssignment
                    candidateActive = false;
                    return;
                }

                if (manager.IsReturn)
                {
                }
            }
            finally
            {
                if (candidateActive)
                {
                    FinishGeneratorCandidate(manager, node, catchIndex, boundName);
                    // ReSharper disable once RedundantAssignment
                    candidateActive = false;
                }
            }
        }
        finally
        {
            if (restoredHandler)
            {
                LangErrorRuntime.PopHandler();
            }

            if (context.PathStack.Count > 0 && context.PathStack.Peek() == catchPath)
            {
                context.PathStack.Pop();
            }
        }
    }

    private static string CatchPath(int catchIndex) => $"/catch[{catchIndex}]";

    private static bool IsResumingElse(string? executionPath, string basePath)
    {
        if (string.IsNullOrEmpty(executionPath))
            return false;

        var elsePath = basePath + "/else";
        return executionPath == elsePath ||
               executionPath.StartsWith(elsePath + "/", StringComparison.Ordinal);
    }

    private static void RunGeneratorElse(
        TryStatement node,
        VariateManager manager,
        AsyncGeneration.GeneratorExecutionContext context,
        ref bool suspended)
    {
        if (node.ElseBlock is null)
            return;

        // 分支内首次声明的变量在独立作用域里交给 else；恢复执行时同名值
        // 已由生成器状态机写回，不再重复播种。
        manager.AddChildren();
        try
        {
            var seedAll = !TryElseDefiniteAssignmentValidator.TryGetElseVisibleNames(node, out var allowedNames);
            foreach (var (name, value) in manager.GetTryElseBindings(node))
            {
                if (!seedAll && !allowedNames.Contains(name))
                    continue;
                if (!manager.IsDefined(name))
                    manager.SetLocal(new LangId(name), value);
            }

            context.PathStack.Push("/else");
            try
            {
                node.ElseBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));
                if (context.HasYielded)
                {
                    suspended = true;
                }
            }
            finally
            {
                if (context.PathStack.Count > 0 && context.PathStack.Peek() == "/else")
                {
                    context.PathStack.Pop();
                }
            }
        }
        finally
        {
            // 挂起时 else 作用域里的值要先提升，状态机随后才能保存；
            // 正常完成则丢弃，让 else 局部不泄漏到后继代码。
            if (suspended)
                manager.PromoteCurrentScopeBindings();
            else
                manager.CaptureCurrentScopeForTryElse();
            manager.RemoveChildren();
        }
    }

    private static string GeneratorCatchBoundKey(TryStatement node, int catchIndex) =>
        $"__catch__{node.Position.Line}_{node.Position.Column}_{catchIndex}_bound";

    private static int GetResumingCatchIndex(string? executionPath, string basePath)
    {
        if (string.IsNullOrEmpty(executionPath))
            return -1;

        var prefix = basePath + "/catch[";
        if (!executionPath.StartsWith(prefix, StringComparison.Ordinal))
            return -1;

        var end = executionPath.IndexOf(']', prefix.Length);
        if (end < 0)
            return -1;

        return int.TryParse(executionPath.AsSpan(prefix.Length, end - prefix.Length), out var index)
            ? index
            : -1;
    }

    private static void SuspendGeneratorCandidate(
        VariateManager manager,
        TryStatement node,
        int catchIndex,
        string? boundName)
    {
        if (boundName is not null)
        {
            var boundValue = manager.GetValue(new LangId(boundName));
            if (boundValue is not null)
            {
                manager.AddToParentScope(GeneratorCatchBoundKey(node, catchIndex), boundValue);
            }

            manager.PromoteCurrentScopeBindings(
                new HashSet<string>(StringComparer.Ordinal) { boundName });
        }
        else
        {
            manager.PromoteCurrentScopeBindings();
        }

        manager.RemoveChildren();
    }

    private static void FinishGeneratorCandidate(
        VariateManager manager,
        TryStatement node,
        int catchIndex,
        string? boundName)
    {
        manager.PromoteCurrentScopeBindings(boundName is null
            ? null
            : new HashSet<string>(StringComparer.Ordinal) { boundName });
        manager.RemoveChildren();
        manager.RemoveCurrentScopeBinding(GeneratorCatchBoundKey(node, catchIndex));
    }


    private static void ExecuteMatchedCatch(MatchedCatch matched, VariateManager manager)
    {
        try
        {
            matched.Block.Accept(RuntimeVisitors.CreateInterpreter(manager));
        }
        finally
        {
            try
            {
                if (matched.HandlerPushed)
                    LangErrorRuntime.PopHandler();
            }
            finally
            {
                manager.PromoteCurrentScopeBindings(matched.BoundName is null
                    ? null
                    : new HashSet<string>(StringComparer.Ordinal) { matched.BoundName });
                manager.RemoveChildren();
            }
        }
    }

    /// <summary>
    /// 按声明顺序查找首个匹配的 catch 块，并把异常绑定到 catch 变量
    /// （未命名时绑定 <c>exception</c>）；过滤器求值为假时继续尝试后续块。
    /// 进入候选时登记原值绑定与抛出记录，离开候选时恢复。
    /// </summary>
    private readonly record struct MatchedCatch(
        int ClauseIndex,
        BlockStatement Block,
        string? BoundName,
        bool HandlerPushed);

    /// <summary>
    /// 按声明顺序查找首个匹配的 catch 块，并把异常绑定到 catch 变量
    /// （未命名时绑定 <c>exception</c>）；过滤器只接受布尔真，失败时恢复原异常并尝试后续候选。
    /// </summary>
    private static MatchedCatch? FindMatchingCatchBlock(
        IReadOnlyList<CatchClause> catchClauses,
        Exception exception,
        VariateManager manager)
    {
        var rawCancellation = exception is OperationCanceledException;
        for (var clauseIndex = 0; clauseIndex < catchClauses.Count; clauseIndex++)
        {
            var clause = catchClauses[clauseIndex];
            if (rawCancellation)
            {
                var cancellationBinding = clause.BoundName;
                if (cancellationBinding is null ||
                    !cancellationBinding.StartsWith("__await_using_", StringComparison.Ordinal))
                    continue;
                exception = NormalizeCatchException(exception);
            }
            if (!MatchesClauseTypes(exception, clause, manager))
            {
                continue;
            }

            var boundValue = BindExceptionValue(exception);
            var boundName = clause.BoundName;
            var diagnostic = GetCatchDiagnostic(exception);
            var handlerPushed = false;

            manager.AddChildren();
            try
            {
                if (boundName is not null)
                    manager.SetLocal(new LangId(boundName), boundValue);

                if (diagnostic is not null)
                {
                    LangErrorRuntime.PushHandler(boundValue, diagnostic);
                    handlerPushed = true;
                }

                var accepted = true;
                if (clause.Filter is not null)
                {
                    try
                    {
                        var filterResult = clause.Filter.Accept(RuntimeVisitors.CreateInterpreter(manager));
                        accepted = filterResult is BoolLangValue { Value: true };
                    }
                    catch (Exception filterError) when (IsCatchable(filterError))
                    {
                        accepted = false;
                    }
                }

                if (!accepted)
                {
                    if (handlerPushed)
                    {
                        LangErrorRuntime.PopHandler();
                        handlerPushed = false;
                    }

                    manager.RemoveChildren();
                    continue;
                }

                return new MatchedCatch(clauseIndex, clause.Body, boundName, handlerPushed);
            }
            catch
            {
                if (handlerPushed)
                    LangErrorRuntime.PopHandler();
                manager.RemoveChildren();
                throw;
            }
        }

        return null;
    }

    private static bool MatchesClauseTypes(Exception exception, CatchClause clause, VariateManager manager)
    {
        if (clause.Types.Count == 0)
            return true;

        foreach (var catchType in clause.Types)
        {
            if (IsMatch(exception, catchType.Name, manager))
                return true;
        }

        return false;
    }

    private static CapturedLangError? GetCatchDiagnostic(Exception exception)
    {
        if (exception is LangThrownException thrown)
            return thrown.Diagnostic;
        if (exception is Old8Exception old8)
            return LangErrorRuntime.FromException(old8);
        return null;
    }

    /// <summary>
    /// 该异常是否应进入语言层 catch：语言运行时错误与 <c>throw</c> 携带的原始值。
    /// </summary>
    internal static bool IsCatchable(Exception exception) =>
        exception is Old8Exception or LangThrownException or OperationCanceledException;

    /// <summary>宿主取消异常进入语言层时统一映射为可捕获、可聚合的 OperationCancelledError。</summary>
    internal static Exception NormalizeCatchException(Exception exception)
    {
        if (exception is not OperationCanceledException)
            return exception;
        return new OperationCancelledError(new SourcePosition(),
            string.IsNullOrWhiteSpace(exception.Message) ? "异步操作" : exception.Message);
    }

    /// <summary>
    /// 计算 catch 变量应绑定的值。
    /// </summary>
    /// <remarks>
    /// <c>throw expr</c> 一律把 <c>expr</c> 原样交给 catch（null 仍是 null，字符串/列表/字典保持原类型）；
    /// 运行时产生的语言错误绑定成错误值，供 <c>.Message</c>/<c>.ErrorCode</c>/<c>typeof</c> 访问。
    /// </remarks>
    internal static LangValueType BindExceptionValue(Exception exception)
    {
        if (exception is LangThrownException thrown)
        {
            return thrown.Value;
        }

        var old8 = (Old8Exception)exception;
        var captured = LangErrorRuntime.FromException(old8);
        return new ErrorLangValue(captured.Body, captured.Record, old8);
    }

    /// <summary>
    /// 判断异常类型名是否匹配捕获声明。
    /// </summary>
    internal static bool IsMatch(Exception exception, string exceptionType) =>
        IsMatch(exception, exceptionType, null);

    internal static bool IsMatch(Exception exception, string exceptionType, VariateManager? manager)
    {
        if (string.IsNullOrEmpty(exceptionType) || exceptionType == "Exception" || exceptionType == "Old8Exception")
        {
            return true;
        }

        if (exception is Old8Exception codedException &&
            string.Equals(codedException.ErrorCode, exceptionType, StringComparison.Ordinal))
        {
            return true;
        }

        // 语言层 throw 的值按自身类型名参与匹配（如 throw 一个类实例后 catch (类名 e)）。
        if (exception is LangThrownException thrown)
        {
            if (BusinessErrorRuntime.GetState(thrown.Value) is not null)
            {
                var expectedIdentity = manager?.ResolveTypeTemplate(exceptionType);
                return BusinessErrorRuntime.MatchesExpectedName(thrown.Value, exceptionType, expectedIdentity);
            }

            if (thrown.Value is AnyLangValue instance && manager is not null)
            {
                // 普通类实例按可见类型身份匹配：选择性别名只在调用方绑定别名，
                // 未导入的原名解析不到类型模板时不得按字符串类名命中；
                // 别名解析到同一模板时与原名同样命中（含继承链）。
                var expectedTemplate = manager.ResolveTypeTemplate(exceptionType);
                if (expectedTemplate is null)
                    return false;

                for (var current = instance.Metadata.SourceTemplate;
                     current is not null;
                     current = current.ResolveParentTemplate(manager))
                {
                    if (ReferenceEquals(current, expectedTemplate) ||
                        Equals(current.DeclarationIdentity, expectedTemplate.DeclarationIdentity))
                        return true;
                }

                return false;
            }

            return thrown.Value.TypeToString() == exceptionType;
        }

        if (exception is not Old8Exception old8Exception)
        {
            return false;
        }

        var languageBody = LangErrorRuntime.GetOrCreateBody(old8Exception);
        if (LangErrorTypes.IsSameOrSubtype(languageBody.TypeName, exceptionType))
            return true;

        var currentType = old8Exception.GetType();
        while (currentType is not null)
        {
            // 精确匹配类型名称
            if (currentType.Name == exceptionType)
            {
                return true;
            }

            // 精确匹配完整类型名称（包括命名空间）
            if (currentType.FullName == exceptionType)
            {
                return true;
            }

            // 检查完整命名空间路径中的类型（支持"Error.RuntimeError"格式）
            if (currentType.FullName?.EndsWith($".{exceptionType}") == true ||
                currentType.FullName?.Contains($".{exceptionType}.") == true)
            {
                return true;
            }

            // 移动到父类，支持异常继承关系匹配
            currentType = currentType.BaseType;
        }

        return false;
    }
    extension(TryStatement node)
    {
        /// <summary>
        /// 生成器上下文模式执行
        /// </summary>
        internal void RunWithGeneratorContext(VariateManager manager)
        {
            var context = manager.GeneratorContext!;
            var suspended = false;
            var exceptionInFlight = false;
            var basePath = context.GetCurrentPath();
            var resumingCatchIndex = GetResumingCatchIndex(context.ExecutionPath, basePath);
            var resumingElse = IsResumingElse(context.ExecutionPath, basePath);
            var captureElseBindings = node.ElseBlock is not null;
            if (captureElseBindings)
                manager.BeginTryElseCapture(node);

            try
            {
                try
                {
                    if (resumingCatchIndex >= 0 && resumingCatchIndex < node.CatchClauses.Count)
                    {
                        RunResumedGeneratorCatch(node, manager, context, resumingCatchIndex, ref suspended);
                    }
                    else if (resumingElse)
                    {
                        RunGeneratorElse(node, manager, context, ref suspended);
                    }
                    else
                    {
                        context.PathStack.Push("/try");
                        try
                        {
                            node.TryBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));

                            if (context.HasYielded)
                            {
                                suspended = true;
                                return;
                            }

                            if (manager.IsReturn)
                            {
                            }
                        }
                        catch (Exception ex) when (IsCatchable(ex))
                        {
                            context.PathStack.Pop();
                            var matchedCatch = FindMatchingCatchBlock(node.CatchClauses, ex, manager);
                            if (matchedCatch is null)
                            {
                                throw;
                            }

                            var catchPath = CatchPath(matchedCatch.Value.ClauseIndex);
                            context.PathStack.Push(catchPath);
                            var candidateActive = true;
                            try
                            {
                                try
                                {
                                    matchedCatch.Value.Block.Accept(RuntimeVisitors.CreateInterpreter(manager));
                                    if (context.HasYielded)
                                    {
                                        suspended = true;
                                        SuspendGeneratorCandidate(manager, node, matchedCatch.Value.ClauseIndex,
                                            matchedCatch.Value.BoundName);
                                        // ReSharper disable once RedundantAssignment
                                        candidateActive = false;
                                        return;
                                    }

                                    if (manager.IsReturn)
                                    {
                                    }
                                }
                                finally
                                {
                                    if (candidateActive)
                                    {
                                        FinishGeneratorCandidate(manager, node, matchedCatch.Value.ClauseIndex,
                                            matchedCatch.Value.BoundName);
                                        // ReSharper disable once RedundantAssignment
                                        candidateActive = false;
                                    }
                                }
                            }
                            finally
                            {
                                if (matchedCatch.Value.HandlerPushed)
                                    LangErrorRuntime.PopHandler();
                                if (context.PathStack.Count > 0 && context.PathStack.Peek() == catchPath)
                                    context.PathStack.Pop();
                            }

                            return;
                        }
                        finally
                        {
                            if (context.PathStack.Count > 0 && context.PathStack.Peek() == "/try")
                            {
                                context.PathStack.Pop();
                            }
                        }

                        if (node.ElseBlock is not null &&
                            !manager.IsReturn &&
                            !manager.ControlFlowManager.BreakFlag &&
                            !manager.ControlFlowManager.ContinueFlag)
                        {
                            manager.SealTryElseCapture(node);
                            RunGeneratorElse(node, manager, context, ref suspended);
                        }
                    }
                }
                catch
                {
                    exceptionInFlight = true;
                    throw;
                }
            }
            finally
            {
                if (!suspended && captureElseBindings)
                    manager.EndTryElseCapture(node);

                // 语言 finally：yield 挂起时由恢复/中止路径在真正退出时执行。
                // 执行前临时清空恢复路径与中止标记，让 finally 语句完整执行而不是被恢复逻辑跳过。
                if (!suspended && node.FinallyBlock is not null)
                {
                    var savedPath = context.ExecutionPath;
                    var savedAbort = context.AbortRequested;
                    context.ExecutionPath = null;
                    context.AbortRequested = false;
                    var savedIsReturn = manager.IsReturn;
                    var savedResult = manager.Result;
                    var savedBreak = manager.ControlFlowManager.BreakFlag;
                    var savedContinue = manager.ControlFlowManager.ContinueFlag;
                    try
                    {
                        node.FinallyBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));
                    }
                    finally
                    {
                        context.ExecutionPath = savedPath;
                        context.AbortRequested = savedAbort;
                        if (exceptionInFlight)
                        {
                            // 待传播异常优先：finally 内 return/break/continue 只结束 finally 体。
                            manager.IsReturn = savedIsReturn;
                            manager.Result = savedResult;
                            manager.ControlFlowManager.BreakFlag = savedBreak;
                            manager.ControlFlowManager.ContinueFlag = savedContinue;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 标准模式执行（非生成器）
        /// </summary>
        internal void RunStandard(VariateManager manager)
        {
            // 异常正在穿越本语句时，finally 里的 return/break/continue 只结束 finally 体，
            // 不能把控制标志留给外层 catch/try 后续语句（T20）。
            var exceptionInFlight = false;
            var captureElseBindings = node.ElseBlock is not null;
            if (captureElseBindings)
                manager.BeginTryElseCapture(node);

            try
            {
                try
                {
                    node.TryBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));
                }
                catch (Exception ex) when (IsCatchable(ex))
                {
                    var matchedCatch = FindMatchingCatchBlock(node.CatchClauses, ex, manager);
                    if (matchedCatch is null)
                    {
                        // 如果没有匹配的catch块，则重新抛出异常
                        throw;
                    }

                    ExecuteMatchedCatch(matchedCatch.Value, manager);
                    return; // 只执行第一个匹配的catch块
                }

                // 成功分支：仅当 try 正常落底且没有待完成的离开动作时执行一次。
                if (node.ElseBlock is not null &&
                    !manager.IsReturn &&
                    !manager.ControlFlowManager.BreakFlag &&
                    !manager.ControlFlowManager.ContinueFlag)
                {
                    manager.SealTryElseCapture(node);
                    var elseBindings = manager.GetTryElseBindings(node);
                    // 分支内首次声明的变量只对 else 可见：放进独立作用域，
                    // 不改写进入 try 前已存在的绑定，也不泄漏到 finally / 后继代码。
                    manager.AddChildren();
                    try
                    {
                        var seedAll = !TryElseDefiniteAssignmentValidator.TryGetElseVisibleNames(node, out var allowedNames);
                        foreach (var (name, value) in elseBindings)
                        {
                            if (!seedAll && !allowedNames.Contains(name))
                                continue;
                            if (!manager.IsDefined(name))
                                manager.SetLocal(new LangId(name), value);
                        }

                        node.ElseBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));
                    }
                    finally
                    {
                        manager.CaptureCurrentScopeForTryElse();
                        manager.RemoveChildren();
                    }
                }
            }
            catch
            {
                exceptionInFlight = true;
                throw;
            }
            finally
            {
                if (captureElseBindings)
                    manager.EndTryElseCapture(node);

                if (node.FinallyBlock is not null)
                {
                    if (!exceptionInFlight)
                    {
                        // 待完成的 return/break/continue 只是「离开本语句后生效」，
                        // 不能让它截断 finally 体：块执行器看到标志会在第一条语句后停下，
                        // 于是 finally 里的 await、赋值与嵌套 finally 都不会执行（三模式原先只有解释器如此）。
                        // 先摘掉标志让 finally 完整跑完，finally 自己产生的完成再覆盖回去。
                        var pendingIsReturn = manager.IsReturn;
                        var pendingResult = manager.Result;
                        var pendingBreak = manager.ControlFlowManager.BreakFlag;
                        var pendingContinue = manager.ControlFlowManager.ContinueFlag;
                        manager.IsReturn = false;
                        manager.ControlFlowManager.BreakFlag = false;
                        manager.ControlFlowManager.ContinueFlag = false;
                        try
                        {
                            node.FinallyBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));
                        }
                        finally
                        {
                            // finally 自己的 return 覆盖待完成状态。
                            if (!manager.IsReturn)
                            {
                                if (pendingIsReturn)
                                {
                                    // 待完成的 return 优先于 finally 内的 break/continue：不能改道去执行循环后续
                                    manager.IsReturn = true;
                                    manager.Result = pendingResult;
                                    manager.ControlFlowManager.BreakFlag = false;
                                    manager.ControlFlowManager.ContinueFlag = false;
                                }
                                else if (!manager.ControlFlowManager.BreakFlag &&
                                         !manager.ControlFlowManager.ContinueFlag)
                                {
                                    manager.Result = pendingResult;
                                    manager.ControlFlowManager.BreakFlag = pendingBreak;
                                    manager.ControlFlowManager.ContinueFlag = pendingContinue;
                                }
                            }
                        }
                    }
                    else
                    {
                        // 待传播异常优先：finally 内 return/break/continue 只结束 finally 体，
                        // 执行完恢复进入 finally 前的完成状态，让原异常继续传播。
                        var savedIsReturn = manager.IsReturn;
                        var savedResult = manager.Result;
                        var savedBreak = manager.ControlFlowManager.BreakFlag;
                        var savedContinue = manager.ControlFlowManager.ContinueFlag;
                        try
                        {
                            node.FinallyBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));
                        }
                        finally
                        {
                            manager.IsReturn = savedIsReturn;
                            manager.Result = savedResult;
                            manager.ControlFlowManager.BreakFlag = savedBreak;
                            manager.ControlFlowManager.ContinueFlag = savedContinue;
                        }
                    }
                }
            }
        }
    }
}
