using System.Reflection.Emit;
using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// Instance 类的全局函数集成部分
/// </summary>
public partial class Instance
{
    /// <summary>
    /// 尝试通过全局函数注册器执行函数（解释器模式）
    /// </summary>
    /// <returns>如果找到并执行了全局函数返回 true，否则返回 false</returns>
    internal bool TryExecuteGlobalFunction(VariateManager manager, [NotNullWhen(true)] out LangValueType? result)
    {
        // 词法用户绑定优先于同名内置函数（T16）：只要当前作用域或导入表里存在
        // 同名变量/函数/类，调用就按用户绑定解析，不回落到全局函数注册表。
        // 解释器启动时预注册的静态类单例（Assert 等）不算用户绑定：Assert 本身
        // 同时是内置函数，`Assert(actual, expected)` 必须仍按函数调用执行。
        if ((manager.GetValue(Id) is { } existing && !IsPreRegisteredBuiltinObject(existing)) ||
            manager.GetAny(Id) is not null)
        {
            result = null;
            return false;
        }

        // 确保全局函数已初始化
        GlobalFunctionInitializer.EnsureInitialized();

        // 获取重载组
        var overloadGroup = GlobalFunctionRegistry.Instance.GetOverloadGroup(Id.IdName);
        if (overloadGroup is not null)
        {
            // 处理命名参数：将命名参数重新排序为位置参数
            List<LangExpression> orderedArgs;

            // 如果有命名参数，需要先解析一个重载来确定参数顺序
            if (NamedArgs is { Count: > 0 })
            {
                // 使用第一个重载来处理命名参数
                var firstOverload = overloadGroup.Overloads.FirstOrDefault();
                if (firstOverload == null)
                {
                    result = null;
                    return false;
                }
                orderedArgs = ReorderGlobalFunctionArguments(firstOverload, Ids, NamedArgs, Position);
            }
            else
            {
                orderedArgs = Ids;
            }

            // 在解释器模式下，基于运行时参数值解析重载
            var globalFunc = ResolveOverloadForInterpreter(overloadGroup, orderedArgs, manager);
            if (globalFunc is not null)
            {
                // 全局函数的实现直接调用 .NET API（并发原语、IO 等），宿主异常不能逃出解释器：
                // 否则语言 try/catch 抓不到，整个脚本被未处理异常终止。这里与实例方法
                // （TryExecuteInstanceMethod）及 VM 的全局函数调用边界保持同一口径，
                // 把宿主异常包装成可捕获的语言级错误。
                try
                {
                    result = globalFunc.Execute(orderedArgs, manager, Position);
                    return true;
                }
                catch (Old8Exception)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationError(Position,
                        $"调用全局函数 {Id.IdName} 时发生错误: {ex.Message}");
                }
            }
        }

        result = null;
        return false;
    }

    /// <summary>
    /// 解释器启动时预注册的静态类单例（Task/Thread/Assert 等）。它们是内置设施，
    /// 不是用户绑定，不应阻止同名内置函数的调用解析。
    /// </summary>
    private static bool IsPreRegisteredBuiltinObject(LangValueType value) => value is
        AssertClassLangValue or TaskClassLangValue or ThreadClassLangValue or DateTimeClassLangValue or TimeSpanClassLangValue or
        TaskSchedulerClassLangValue or TestRunnerClassLangValue or MockLibClassLangValue or
        CancellationTokenSourceConstructor or TaskCompletionSourceConstructor;

    /// <summary>
    /// 词法用户绑定优先于同名内置函数（T16）：IL 模式下存在用户函数/局部委托/类/泛型函数
    /// 等绑定时，调用与返回类型推断都不查全局函数注册表。
    /// 顶层函数按 `name$参数类型` 注册，故同时做前缀匹配。
    /// </summary>
    internal bool HasUserBinding(LocalManager local)
    {
        var name = Id.IdName;
        if (local.DelegateVar.ContainsKey(name) ||
            local.LocalDelegateTypes.ContainsKey(name) ||
            local.FuncParameters.ContainsKey(name) ||
            local.HasLocalBinding(name) ||
            local.ClassVar.ContainsKey(name) ||
            local.GenericFunctions.ContainsKey(name))
        {
            return true;
        }

        var prefix = $"{name}$";
        foreach (var key in local.DelegateVar.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        foreach (var key in local.FuncParameters.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 尝试通过全局函数注册器生成 IL 代码（IL 模式）
    /// </summary>
    /// <returns>如果找到并生成了 IL 代码返回 true，否则返回 false</returns>
    internal bool TryGenerateGlobalFunctionIl(ILGenerator ilGenerator, LocalManager local)
    {
        // 词法用户绑定优先（T16）
        if (HasUserBinding(local))
            return false;

        // 确保全局函数已初始化
        GlobalFunctionInitializer.EnsureInitialized();

        // 使用重载解析查找最匹配的全局函数
        var globalFunc = GlobalFunctionRegistry.Instance.ResolveFunction(Id.IdName, Ids, local);
        if (globalFunc is not null)
        {
            // 处理命名参数：将命名参数重新排序为位置参数
            List<LangExpression> orderedArgs;
            if (NamedArgs is { Count: > 0 })
            {
                orderedArgs = ReorderGlobalFunctionArguments(globalFunc, Ids, NamedArgs, Position);
            }
            else
            {
                orderedArgs = Ids;
            }

            globalFunc.GenerateIl(orderedArgs, ilGenerator, local, Position);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 尝试通过全局函数注册器获取返回类型（IL 模式）
    /// </summary>
    /// <returns>如果找到了全局函数返回其返回类型，否则返回 null</returns>
    internal Type? TryGetGlobalFunctionReturnType(LocalManager local)
    {
        // 词法用户绑定优先（T16）：返回类型按用户绑定推断
        if (HasUserBinding(local))
            return null;

        // 确保全局函数已初始化
        GlobalFunctionInitializer.EnsureInitialized();

        // 使用重载解析查找最匹配的全局函数
        var globalFunc = GlobalFunctionRegistry.Instance.ResolveFunction(Id.IdName, Ids, local);
        if (globalFunc is not null)
        {
            // 处理命名参数：将命名参数重新排序为位置参数
            List<LangExpression> orderedArgs;
            if (NamedArgs is { Count: > 0 })
            {
                orderedArgs = ReorderGlobalFunctionArguments(globalFunc, Ids, NamedArgs, Position);
            }
            else
            {
                orderedArgs = Ids;
            }

            return globalFunc.GetReturnType(orderedArgs, local);
        }

        return null;
    }

    /// <summary>
    /// 将位置参数和命名参数重新排序为完整的位置参数列表（用于全局函数调用）
    /// </summary>
    /// <param name="globalFunc">全局函数</param>
    /// <param name="positionalArgs">位置参数列表</param>
    /// <param name="namedArgs">命名参数列表</param>
    /// <param name="callPosition">调用位置</param>
    /// <returns>重新排序后的参数列表</returns>
    internal List<LangExpression> ReorderGlobalFunctionArguments(
        IGlobalFunction globalFunc,
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs,
        SourcePosition callPosition)
    {
        // 检查全局函数是否支持命名参数
        if (globalFunc.ParameterNames is null || globalFunc.ParameterNames.Length == 0)
        {
            throw new ArgumentError(callPosition,
                $"全局函数 '{globalFunc.Names[0]}' 不支持命名参数。" +
                $"该函数只能使用位置参数调用。");
        }

        var parameterNames = globalFunc.ParameterNames;

        // 1. 验证命名参数的合法性
        ValidateNamedArguments(namedArgs);

        // 2. 创建参数槽位数组
        var paramSlots = new LangExpression?[parameterNames.Length];
        var parameterFilled = new bool[parameterNames.Length];

        // 3. 填充位置参数
        for (int i = 0; i < positionalArgs.Count; i++)
        {
            if (i >= parameterNames.Length)
            {
                throw new ArgumentError(callPosition,
                    $"全局函数 '{globalFunc.Names[0]}' 期望最多 {parameterNames.Length} 个参数，但位置参数提供了 {positionalArgs.Count} 个");
            }

            paramSlots[i] = positionalArgs[i];
            parameterFilled[i] = true;
        }

        // 4. 填充命名参数
        foreach (var namedArg in namedArgs)
        {
            // 查找参数索引
            int paramIndex = -1;
            for (int i = 0; i < parameterNames.Length; i++)
            {
                if (parameterNames[i] == namedArg.Name)
                {
                    paramIndex = i;
                    break;
                }
            }

            if (paramIndex == -1)
            {
                throw new ArgumentError(namedArg.Position,
                    $"全局函数 '{globalFunc.Names[0]}' 没有名为 '{namedArg.Name}' 的参数。" +
                    $"可用的参数名称: {string.Join(", ", parameterNames)}");
            }

            // 检查是否已经通过位置参数提供
            if (parameterFilled[paramIndex])
            {
                throw new ArgumentError(namedArg.Position,
                    $"参数 '{namedArg.Name}' 已经通过位置参数提供，不能重复指定");
            }

            paramSlots[paramIndex] = namedArg.Value;
            parameterFilled[paramIndex] = true;
        }

        // 5. 验证所有必需参数都已提供
        // 注意：全局函数可能有可选参数（MinParameterCount < MaxParameterCount）
        int requiredCount = globalFunc.MinParameterCount;
        for (int i = 0; i < requiredCount; i++)
        {
            if (!parameterFilled[i])
            {
                throw new ArgumentError(callPosition,
                    $"全局函数 '{globalFunc.Names[0]}' 的必需参数 '{parameterNames[i]}' (第{i + 1}个参数) 未提供值");
            }
        }

        // 6. 转换为列表并返回（只返回已填充的参数）
        var result = new List<LangExpression>();
        for (int i = 0; i < paramSlots.Length; i++)
        {
            if (paramSlots[i] is not null)
            {
                result.Add(paramSlots[i]!);
            }
            else if (i < requiredCount)
            {
                // 必需参数未填充，这不应该发生（前面已经检查过）
                throw new ArgumentError(callPosition,
                    $"内部错误：全局函数 '{globalFunc.Names[0]}' 的参数槽位 {i} 未被填充");
            }
            // 可选参数未填充，不添加到结果中
        }

        return result;
    }

    /// <summary>
    /// 验证命名参数的合法性
    /// </summary>
    /// <param name="namedArgs">命名参数列表</param>
    /// <param name="callPosition">调用位置</param>
    internal void ValidateNamedArguments(List<NamedArgument> namedArgs)
    {
        // 检查命名参数是否重复
        var seenNames = new HashSet<string>();
        foreach (var namedArg in namedArgs.Where(namedArg => !seenNames.Add(namedArg.Name)))
        {
            throw new ArgumentError(namedArg.Position,
                $"命名参数 '{namedArg.Name}' 重复指定");
        }
    }

    /// <summary>
    /// 在解释器模式下基于运行时参数值解析重载
    /// </summary>
    internal IGlobalFunction? ResolveOverloadForInterpreter(OverloadGroup overloadGroup, List<LangExpression> parameters, VariateManager manager)
    {
        if (overloadGroup.Overloads.Count == 0)
            return null;

        // 如果只有一个重载，直接返回
        if (overloadGroup.Overloads.Count == 1)
            return overloadGroup.Overloads[0];

        // 先执行参数表达式获取运行时值
        var paramValues = parameters.Select(p => p.Accept(RuntimeVisitors.CreateInterpreter(manager))).ToList();

        // 获取参数的 Old8Lang 类型名称
        var paramTypes = paramValues.Select(v => OverloadResolver.GetRuntimeValueType(v)).ToList();

        // 计算每个重载的匹配分数
        var candidates = new List<(IGlobalFunction func, int score)>();

        foreach (var overload in overloadGroup.Overloads)
        {
            var score = OverloadResolver.CalculateTotalMatchScore(overload, paramTypes);
            if (score >= 0)
            {
                candidates.Add((overload, score));
            }
        }

        if (candidates.Count == 0)
        {
            // 没有精确匹配，尝试找一个可以接受参数数量的重载
            foreach (var overload in overloadGroup.Overloads)
            {
                if (OverloadResolver.CanAcceptParameters(overload, paramTypes))
                {
                    return overload;
                }
            }
            return null;
        }

        // 选择分数最高的重载
        return candidates.OrderByDescending(c => c.score).First().func;
    }
}
