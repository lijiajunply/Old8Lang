using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Generators;

/// <summary>
/// 生成器与异步生成器的执行辅助扩展（替代遗留 *.Split.cs 分片，保持 AST 定义与执行解耦）。
/// </summary>
public static class GeneratorExecutionExtensions
{
    public static LangValueType Run(this GeneratorLangValue generator, VariateManager manager, List<LangExpression> args, object? obj = null) =>
        generator.Accept(RuntimeVisitors.CreateInterpreter(manager));

    public static LangValueType Run(this AsyncGeneratorLangValue generator, VariateManager manager, List<LangExpression> args, object? obj = null) =>
        generator.Accept(RuntimeVisitors.CreateInterpreter(manager));

    public static TaskLangValue RunAsync(this AsyncGeneratorLangValue generator, VariateManager manager)
    {
        if (generator.Closed)
        {
            return new TaskLangValue(
                Task.FromResult<LangValueType>(new VoidLangValue()),
                generator.CancellationTokenSource?.Token ?? CancellationToken.None, generator.Position);
        }

        EnsureStateMachine(generator, manager);
        // 生成器状态机内部按生成器实例复用单个专用后台线程；这里只等待下一步结果，
        // 不会为每个 yield 新建 OS 线程。
        var token = generator.CancellationTokenSource?.Token ?? CancellationToken.None;
        var task = MoveNextAsync(generator);
        return new TaskLangValue(task, token, generator.Position);
    }

    private static async Task<LangValueType> MoveNextAsync(AsyncGeneratorLangValue generator)
    {
        if (await generator.StateMachine!.MoveNextAsync().ConfigureAwait(false))
        {
            generator.State = AsyncGeneratorLangValue.AsyncGeneratorState.Suspended;
            generator.NextValue = generator.StateMachine.Current;
            return generator.NextValue ?? new VoidLangValue();
        }

        generator.State = AsyncGeneratorLangValue.AsyncGeneratorState.Completed;
        return new VoidLangValue();
    }

    // 外层生成器已在工作线程运行。直接恢复内层迭代，避免每层同步等待另一个工作线程。
    internal static void ResumeNested(this AsyncGeneratorLangValue generator, VariateManager manager)
    {
        if (generator.Closed) return;
        EnsureStateMachine(generator, manager);
        MoveNext(generator);
    }

    private static void EnsureStateMachine(AsyncGeneratorLangValue generator, VariateManager manager)
    {
        if (generator.StateMachine is null)
        {
            var baseManager = generator.AsyncFunc.CapturedScope ?? manager;
            var generatorManager = baseManager.CloneForGenerator();
            foreach (var (paramName, paramValue) in generator.ParameterValues)
            {
                generatorManager.SetParameter(new LangId(paramName), paramValue);
            }

            generator.StateMachine = new AsyncGeneratorStateMachine(generator.AsyncFunc, generatorManager,
                generator.CancellationTokenSource?.Token ?? CancellationToken.None);
        }
    }

    private static LangValueType MoveNext(AsyncGeneratorLangValue generator)
    {
        using var taskScope = LangErrorRuntime.BeginTaskScope();
        if (generator.StateMachine!.MoveNext())
        {
            generator.State = AsyncGeneratorLangValue.AsyncGeneratorState.Suspended;
            generator.NextValue = generator.StateMachine.Current;
            return generator.NextValue ?? new VoidLangValue();
        }

        generator.State = AsyncGeneratorLangValue.AsyncGeneratorState.Completed;
        return new VoidLangValue();
    }
}
