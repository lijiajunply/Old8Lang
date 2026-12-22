using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Generators;

/// <summary>AsyncGeneratorLangValue 的执行辅助入口（异步推进；IL 生成已拆至 AsyncGeneratorMethodEmitter）。</summary>
public partial class AsyncGeneratorLangValue
{
    /// <summary>
    /// 作为可调用对象执行，返回下一个值
    /// </summary>
    /// <param name="manager">变量管理器</param>
    /// <param name="args">参数列表（生成器调用不需要参数）</param>
    /// <param name="obj">对象实例（生成器调用不需要）</param>
    /// <returns>生成器的下一个值</returns>
    public LangValueType Run(VariateManager manager, List<LangExpression> args, object? obj = null)
    {
        // 异步生成器调用不需要参数，忽略args
        return Accept(RuntimeVisitors.CreateInterpreter(manager));
    }
    /// <summary>
    /// 异步运行生成器，返回下一个值的 Task
    /// </summary>
    /// <param name="manager">变量管理器</param>
    /// <returns>包含下一个值的 TaskLangValue</returns>
    public TaskLangValue RunAsync(VariateManager manager)
    {
        // 已提前关闭的生成器不再推进：返回已完成的任务，让消费方立即看到结束状态。
        if (Closed)
        {
            return new TaskLangValue(
                Task.FromResult<LangValueType>(new VoidLangValue()),
                CancellationTokenSource?.Token ?? CancellationToken.None, Position);
        }

        // 如果状态机还未初始化，则创建它
        if (StateMachine is null)
        {
            // 优先使用AsyncFunc捕获的闭包，如果没有则使用传入的manager
            var baseManager = AsyncFunc.CapturedScope ?? manager;

            // 为生成器创建独立的变量环境
            var generatorManager = baseManager.CloneForGenerator();

            // 设置参数值到生成器环境中；形参绑定到生成器专用帧，不能用 Set 写回外层同名变量
            foreach (var (paramName, paramValue) in ParameterValues)
            {
                generatorManager.SetParameter(new LangId(paramName), paramValue);
            }

            // 创建异步状态机
            StateMachine = new AsyncGeneratorStateMachine(AsyncFunc, generatorManager,
                CancellationTokenSource?.Token ?? CancellationToken.None);
        }

        // 异步获取下一个值
        var task = Task.Run(async () =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            if (await StateMachine.MoveNextAsync())
            {
                // 还有更多值
                State = AsyncGeneratorState.Suspended;
                NextValue = StateMachine.Current;
                return NextValue ?? new VoidLangValue();
            }

            // 生成器完成
            State = AsyncGeneratorState.Completed;
            return new VoidLangValue();
        }, CancellationTokenSource?.Token ?? CancellationToken.None);

        return new TaskLangValue(task, CancellationTokenSource?.Token ?? CancellationToken.None, Position);
    }
}
