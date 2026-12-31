using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime;
using Old8Lang.Syntax;
using Old8Lang.AST.Statement;

namespace Old8Lang.AST.Expression.AnyValues;

/// <summary>
/// 类方法重载列表，用于存储一个方法的所有重载版本
/// </summary>
public partial class MethodOverloadList : LangValueType
{
    /// <summary>
    /// 重载方法列表
    /// </summary>
    public List<FuncLangValue> Overloads { get; }

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="overloads">重载方法列表</param>
    public MethodOverloadList(List<FuncLangValue>? overloads)
    {
        Overloads = overloads ?? [];
    }

    /// <summary>
    /// 添加新的重载
    /// </summary>
    /// <param name="overload">要添加的重载方法</param>
    public void AddOverload(FuncLangValue overload)
    {
        Overloads.Add(overload);
    }

    /// <summary>
    /// 根据参数解析最佳的重载
    /// </summary>
    /// <param name="args">参数表达式列表</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>匹配的重载方法，如果没有匹配则返回null</returns>
    public FuncLangValue? ResolveOverload(List<LangExpression> args, VariateManager manager)
    {
        var argCount = args.Count;

        // 首先查找参数数量完全匹配的重载
        var exactMatches = Overloads.Where(overload =>
            (overload.Ids?.Count ?? 0) == argCount).ToList();

        if (exactMatches.Count == 1)
        {
            return exactMatches[0];
        }

        if (exactMatches.Count > 1)
        {
            // 如果有多个精确匹配，进行类型匹配
            return ResolveByTypeMatching(exactMatches, args, manager);
        }

        // 如果没有精确匹配，查找可以处理这些参数的重载
        var compatibleMatches = Overloads.Where(overload =>
            CanHandleArguments(overload, args)).ToList();

        if (compatibleMatches.Count > 0)
        {
            // 在兼容的方法中，选择参数数量最接近的
            return compatibleMatches
                .OrderBy(overload => Math.Abs((overload.Ids?.Count ?? 0) - argCount))
                .ThenBy(overload => overload.Ids?.Count ?? 0)
                .First();
        }

        return null;
    }

    /// <summary>
    /// 通过类型匹配选择最佳的重载
    /// </summary>
    internal FuncLangValue? ResolveByTypeMatching(List<FuncLangValue> candidates, List<LangExpression> args,
        VariateManager manager)
    {
        var scoredCandidates = new List<(FuncLangValue candidate, int score)>();

        foreach (var candidate in candidates)
        {
            int score = 0;
            if (candidate.Ids is not null)
            {
                for (int i = 0; i < args.Count && i < candidate.Ids.Count; i++)
                {
                    var paramType = candidate.Ids[i].AssumptionType;
                    if (string.IsNullOrEmpty(paramType))
                    {
                        score += 1;
                    }
                    else
                    {
                        var argValue = args[i].Accept(RuntimeVisitors.CreateInterpreter(manager));
                        string actualTypeName = argValue.GetType().Name;
                        if (actualTypeName.Equals(paramType, StringComparison.OrdinalIgnoreCase))
                        {
                            score += 3;
                        }
                        else if (IsCompatibleType(actualTypeName, paramType))
                        {
                            score += 2;
                        }
                        else
                        {
                            score += 1;
                        }
                    }
                }
            }

            scoredCandidates.Add((candidate, score));
        }

        var bestMatch = scoredCandidates.OrderByDescending(x => x.score).FirstOrDefault();
        return bestMatch.score > 0 ? bestMatch.candidate : null;
    }

    /// <summary>
    /// 检查重载是否能处理给定的参数
    /// </summary>
    internal bool CanHandleArguments(FuncLangValue overload, List<LangExpression> args)
    {
        var expectedParams = overload.Ids?.Count ?? 0;
        var actualParams = args.Count;

        if (actualParams > expectedParams)
        {
            return false;
        }

        // 如果实际参数数量小于期望参数数量，检查缺失的参数是否都有默认值
        if (actualParams < expectedParams && overload.Ids is not null)
        {
            for (int i = actualParams; i < expectedParams; i++)
            {
                var parameter = overload.Ids[i];
                if (parameter.DefaultValue is null)
                {
                    return false; // 缺失的参数没有默认值
                }
            }
        }

        return true;
    }

    /// <summary>
    /// 检查类型是否兼容
    /// </summary>
    internal bool IsCompatibleType(string actualType, string expectedType)
    {
        return actualType.ToLowerInvariant().Contains(expectedType.ToLowerInvariant()) ||
               expectedType.ToLowerInvariant().Contains(actualType.ToLowerInvariant());
    }

    public override string ToString()
    {
        return $"MethodOverloadList[{Overloads.Count} overloads]";
    }
}