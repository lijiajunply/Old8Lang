using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// TryStatement 的解释执行辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class TryStatementRuntimeExtensions
{
    /// <summary>
    /// 生成器上下文模式执行
    /// </summary>
    internal static void RunWithGeneratorContext(this TryStatement node, VariateManager manager)
    {
        var context = manager.GeneratorContext!;

        // yield 挂起时不执行 finally；其余出口（正常完成、return/break/continue、
        // 异常、Dispose 中止）都要执行语言 finally。
        var suspended = false;

        // 异常穿越本语句时，finally 内的完成标志不能泄漏到外层（T20）。
        var exceptionInFlight = false;

        try
        {
            try
            {

        // 检查是否从 catch 块恢复
        bool isResumingFromCatch = !string.IsNullOrEmpty(context.ExecutionPath) &&
                                   context.ExecutionPath.Contains("/catch");

        // 如果从 catch 块恢复，直接执行 catch 块，跳过 try 块
        if (isResumingFromCatch)
        {
            // 执行第一个 catch 块（简化处理，假设只有一个 catch）
            if (node.CatchBlocks.Count > 0)
            {
                var (_, _, _, catchBlock) = node.CatchBlocks[0];

                // 压入 catch 路径
                context.PathStack.Push("/catch");
                try
                {
                    catchBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));

                    // 检查是否 yield
                    if (context.HasYielded)
                    {
                        suspended = true;
                        return;
                    }

                    // 检查是否 return
                    if (manager.IsReturn)
                    {
                    }
                }
                finally
                {
                    context.PathStack.Pop();
                }
            }
        }
        else
        {
            // 正常运行 try 块
            context.PathStack.Push("/try");
            try
            {
                node.TryBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));

                // 检查是否 yield
                if (context.HasYielded)
                {
                    suspended = true;
                    return;
                }

                // 检查try块是否执行了return语句
                if (manager.IsReturn)
                {
                }
            }
            catch (Exception ex) when (IsCatchable(ex))
            {
                // 弹出 try 路径，压入 catch 路径
                context.PathStack.Pop();
                context.PathStack.Push("/catch");

                try
                {
                    // 遍历所有catch块，查找匹配的异常类型
                    foreach (var (exceptionType, exceptionVar, filter, catchBlock) in node.CatchBlocks)
                    {
                        // 如果异常类型为null，则匹配所有异常
                        if (exceptionType is null || IsMatch(ex, exceptionType))
                        {
                            // 检查过滤器
                            if (filter != null)
                            {
                                if (exceptionVar is not null && !string.IsNullOrEmpty(exceptionVar.IdName))
                                {
                                    manager.Set(exceptionVar, BindExceptionValue(ex));
                                }
                                else
                                {
                                    var defaultExceptionVar = new LangId("exception");
                                    manager.Set(defaultExceptionVar, BindExceptionValue(ex));
                                }

                                var filterResult = filter.Accept(RuntimeVisitors.CreateInterpreter(manager));
                                if (filterResult is not BoolLangValue boolValue || !boolValue.Value)
                                {
                                    continue;
                                }
                            }
                            else
                            {
                                if (exceptionVar is not null && !string.IsNullOrEmpty(exceptionVar.IdName))
                                {
                                    manager.Set(exceptionVar, BindExceptionValue(ex));
                                }
                                else
                                {
                                    var defaultExceptionVar = new LangId("exception");
                                    manager.Set(defaultExceptionVar, BindExceptionValue(ex));
                                }
                            }

                            // 执行catch块
                            catchBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));

                            // 检查是否 yield
                            if (context.HasYielded)
                            {
                                suspended = true;
                                return;
                            }

                            // 检查catch块是否执行了return语句
                            if (manager.IsReturn)
                            {
                                return;
                            }

                            // 弹出 catch 路径
                            context.PathStack.Pop();
                            return; // 只执行第一个匹配的catch块
                        }
                    }

                    // 如果没有匹配的catch块，则重新抛出异常
                    throw;
                }
                finally
                {
                    // 确保 catch 路径被弹出（如果还没有弹出）
                    if (context.PathStack.Count > 0 && context.PathStack.Peek() == "/catch")
                    {
                        context.PathStack.Pop();
                    }
                }
            }
            finally
            {
                // 确保 try 路径被弹出（如果还没有弹出）
                if (context.PathStack.Count > 0 && context.PathStack.Peek() == "/try")
                {
                    context.PathStack.Pop();
                }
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
    internal static void RunStandard(this TryStatement node, VariateManager manager)
    {
        // 异常正在穿越本语句时，finally 里的 return/break/continue 只结束 finally 体，
        // 不能把控制标志留给外层 catch/try 后续语句（T20）。
        var exceptionInFlight = false;

        try
        {
            try
            {
                node.TryBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));
            }
            catch (Exception ex) when (IsCatchable(ex))
            {
                // 遍历所有catch块，查找匹配的异常类型
                foreach (var (exceptionType, exceptionVar, filter, catchBlock) in node.CatchBlocks)
                {
                    // 如果异常类型为null，则匹配所有异常
                    if (exceptionType is not null &&
                        !IsMatch(ex, exceptionType)) continue;
                    // 检查过滤器
                    if (filter != null)
                    {
                        // 需要先将异常赋值给变量，以便过滤器可以使用它
                        // 注意：这里需要保存之前的变量状态，以便在过滤器不匹配时恢复
                        // 但为了简单起见，我们假设变量名不会冲突，或者接受副作用

                        if (exceptionVar is not null && !string.IsNullOrEmpty(exceptionVar.IdName))
                        {
                            manager.Set(exceptionVar, BindExceptionValue(ex));
                        }
                        else
                        {
                            var defaultExceptionVar = new LangId("exception");
                            manager.Set(defaultExceptionVar, BindExceptionValue(ex));
                        }

                        var filterResult = filter.Accept(RuntimeVisitors.CreateInterpreter(manager));
                        if (filterResult is not BoolLangValue boolValue || !boolValue.Value)
                        {
                            // 过滤器不匹配，继续下一个catch块
                            continue;
                        }
                    }
                    else
                    {
                        // 没有过滤器，直接赋值变量
                        if (exceptionVar is not null && !string.IsNullOrEmpty(exceptionVar.IdName))
                        {
                            manager.Set(exceptionVar, BindExceptionValue(ex));
                        }
                        else
                        {
                            var defaultExceptionVar = new LangId("exception");
                            manager.Set(defaultExceptionVar, BindExceptionValue(ex));
                        }
                    }

                    // 执行catch块
                    catchBlock.Accept(RuntimeVisitors.CreateInterpreter(manager));

                    return; // 只执行第一个匹配的catch块
                }

                // 如果没有匹配的catch块，则重新抛出异常
                throw;
            }
        }
        catch
        {
            exceptionInFlight = true;
            throw;
        }
        finally
        {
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

    /// <summary>
    /// 该异常是否应进入语言层 catch：语言运行时错误与 <c>throw</c> 携带的原始值。
    /// </summary>
    internal static bool IsCatchable(Exception exception) =>
        exception is Old8Exception or LangThrownException;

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

        return new ErrorLangValue((Old8Exception)exception);
    }

    /// <summary>
    /// 判断异常类型名是否匹配捕获声明。
    /// </summary>
    internal static bool IsMatch(Exception exception, string exceptionType)
    {
        if (string.IsNullOrEmpty(exceptionType) || exceptionType == "Exception" || exceptionType == "Old8Exception")
        {
            return true;
        }

        // 语言层 throw 的值按自身类型名参与匹配（如 throw 一个类实例后 catch (类名 e)）。
        if (exception is LangThrownException thrown)
        {
            return thrown.Value.TypeToString() == exceptionType;
        }

        if (exception is not Old8Exception old8Exception)
        {
            return false;
        }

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
}
