using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Runtime;

/// <summary>解释器侧惰性序列操作共用的值与来源适配，全局函数和实例方法都从这里走。</summary>
public static class LazySequenceLanguageRuntime
{
    public static FuncLangValue RequireFunction(LangValueType value, SourcePosition position, string name) =>
        value as FuncLangValue
        ?? throw new TypeError(position, $"类型不匹配: {name} 的回调必须是函数，但得到 {value.GetType().Name}");

    public static int RequireCount(LangValueType value, SourcePosition position, string name) =>
        value is IntLangValue intValue
            ? intValue.Value
            : throw new TypeError(position, $"类型不匹配: {name} 的计数必须是整数，但得到 {value.GetType().Name}");

    public static bool RequireBool(LangValueType value, SourcePosition position, string name) =>
        value is BoolLangValue boolValue
            ? boolValue.Value
            : throw new TypeError(position, $"类型不匹配: {name} 的回调必须返回布尔值，但得到 {value.GetType().Name}");

    public static int ToIntCount(object? value, string name) =>
        value is int intValue
            ? intValue
            : throw new TypeError(new SourcePosition(),
                $"类型不匹配: {name} 的计数必须是整数，但得到 {value?.GetType().Name ?? "null"}");

    public static IEnumerable<LangValueType> EnumerateSource(LangValueType source, VariateManager manager) =>
        LazySequenceRuntime.EnumerateSource(source, s => EnumerateInterpreterSource(s, manager));

    private static IEnumerable<LangValueType>? EnumerateInterpreterSource(
        LangValueType source,
        VariateManager manager)
    {
        if (source is GeneratorLangValue generator)
        {
            return LazySequenceRuntime.GuardSingleShot(
                generator,
                () => EnumerateGenerator(generator, manager),
                generator.Position);
        }

        if (source is RangeLangValue range)
        {
            var value = range.Accept(RuntimeVisitors.CreateInterpreter(manager));
            return value is ArrayLangValue array
                ? array.GetItems()
                : throw new TypeError(range, $"类型不匹配: 范围必须展开为数组，但得到 {value.GetType().Name}");
        }

        return null;
    }

    private static IEnumerable<LangValueType> EnumerateGenerator(
        GeneratorLangValue generator,
        VariateManager manager)
    {
        var visitor = RuntimeVisitors.CreateInterpreter(manager);
        try
        {
            while (generator.State != GeneratorLangValue.GeneratorState.Completed)
            {
                var value = generator.Accept(visitor);
                if (generator.State == GeneratorLangValue.GeneratorState.Completed)
                {
                    yield break;
                }

                yield return value;
            }
        }
        finally
        {
            if (generator.State != GeneratorLangValue.GeneratorState.Completed)
            {
                generator.Dispose();
            }
        }
    }

    public static LangValueType InvokeCallback(
        FuncLangValue callback,
        VariateManager manager,
        params LangValueType[] arguments) =>
        callback.Run(manager, [.. arguments]);
}
