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
    extension(GeneratorLangValue generator)
    {
        public LangValueType Run(VariateManager manager, List<LangExpression> args, object? obj = null) =>
            generator.Accept(RuntimeVisitors.CreateInterpreter(manager));
    }

    extension(AsyncGeneratorLangValue generator)
    {
        public LangValueType Run(VariateManager manager, List<LangExpression> args, object? obj = null) =>
            generator.Accept(RuntimeVisitors.CreateInterpreter(manager));

        public TaskLangValue RunAsync(VariateManager manager)
        {
            if (generator.Closed)
            {
                return new TaskLangValue(
                    Task.FromResult<LangValueType>(new VoidLangValue()),
                    generator.CancellationTokenSource?.Token ?? CancellationToken.None, generator.Position);
            }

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

            var task = Task.Run(async () =>
            {
                using var taskScope = LangErrorRuntime.BeginTaskScope();
                if (await generator.StateMachine.MoveNextAsync())
                {
                    generator.State = AsyncGeneratorLangValue.AsyncGeneratorState.Suspended;
                    generator.NextValue = generator.StateMachine.Current;
                    return generator.NextValue ?? new VoidLangValue();
                }

                generator.State = AsyncGeneratorLangValue.AsyncGeneratorState.Completed;
                return new VoidLangValue();
            }, generator.CancellationTokenSource?.Token ?? CancellationToken.None);

            return new TaskLangValue(task, generator.CancellationTokenSource?.Token ?? CancellationToken.None, generator.Position);
        }
    }
}
