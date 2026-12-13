using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.StaticValues;

/// <summary>
/// Task/Thread 静态 WhenAll/WhenAny 共用的参数解包：校验单个 Array/List 参数并逐项转成任务值
/// </summary>
internal static class StaticTaskArgumentBinder
{
    internal static List<T> RequireTaskArray<T>(List<LangValueType> args, string methodName,
        SourcePosition position, string expectedTypeName) where T : LangValueType
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(position,
                $"{methodName} 期望 1 个参数(任务数组),但提供了 {args.Count} 个");
        }

        var taskList = args[0];
        if (taskList is not ILangList list)
        {
            // 创建临时节点用于错误报告
            var tempNode = new NullLangValue(position);
            throw new TypeError(tempNode, "Array/List", taskList.TypeToString());
        }

        var tasks = new List<T>();
        foreach (var item in list.GetItems())
        {
            if (item is not T task)
            {
                var tempNode = new NullLangValue(position);
                throw new TypeError(tempNode, expectedTypeName, item.TypeToString());
            }

            tasks.Add(task);
        }

        return tasks;
    }
}