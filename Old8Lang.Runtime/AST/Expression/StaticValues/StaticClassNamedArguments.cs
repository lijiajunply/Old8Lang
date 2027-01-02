using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.StaticValues;

/// <summary>
/// 静态类方法的形参名表与命名实参绑定。
/// </summary>
/// <remarks>
/// 这里是静态类命名参数的&lt;b>唯一真源&lt;/b>：解释器的 <c>Dot(Instance, manager)</c> 分发、
/// IL 编译期重排、虚拟机编译期重排（<c>VmStaticClassRegistry</c> 转发到这里）
/// 都读同一张表，避免三处各写一份导致「某个模式认得某个参数名、另一个模式不认」。
///
/// 表项按「类名.规范方法名」索引；Assert 同时接受短名（<c>Equal</c>）与长名（<c>AssertEqual</c>），
/// 短名在 <see cref="Canonicalize"/> 里折叠到长名。
/// </remarks>
public static class StaticClassNamedArguments
{
    /// <summary>
    /// 支持命名参数的静态类名。
    /// </summary>
    public static bool IsStaticClass(string className) => className is
        "Assert" or "Task" or "Thread" or "TaskScheduler" or "TestRunner" or "Mock" or "DateTime" or "TimeSpan" or "Bytes";

    /// <summary>
    /// Assert 的短名 → 规范名。其余静态类的方法名本身就是规范名。
    /// </summary>
    private static readonly Dictionary<string, string> AssertAliases = new(StringComparer.Ordinal)
    {
        ["Equal"] = "AssertEqual",
        ["NotEqual"] = "AssertNotEqual",
        ["True"] = "AssertTrue",
        ["False"] = "AssertFalse",
        ["Null"] = "AssertNull",
        ["NotNull"] = "AssertNotNull",
        ["Greater"] = "AssertGreater",
        ["GreaterOrEqual"] = "AssertGreaterOrEqual",
        ["Less"] = "AssertLess",
        ["LessOrEqual"] = "AssertLessOrEqual",
        ["Contains"] = "AssertContains",
        ["NotContains"] = "AssertNotContains",
        ["StartsWith"] = "AssertStartsWith",
        ["EndsWith"] = "AssertEndsWith",
        ["Matches"] = "AssertMatches",
        ["ContainsItem"] = "AssertContainsItem",
        ["NotContainsItem"] = "AssertNotContainsItem",
        ["Empty"] = "AssertEmpty",
        ["NotEmpty"] = "AssertNotEmpty",
        ["Length"] = "AssertLength",
        ["Throws"] = "AssertThrows",
        ["NotThrows"] = "AssertNotThrows",
        ["InstanceOf"] = "AssertInstanceOf",
        ["NotInstanceOf"] = "AssertNotInstanceOf",
    };

    /// <summary>
    /// 静态类方法的形参名（顺序与实现签名一致）。
    /// </summary>
    /// <remarks>
    /// 参数名以 <see cref="TestRunnerClassLangValue"/> / <see cref="MockLibClassLangValue"/> /
    /// <see cref="AssertClassLangValue"/> 各实现方法里报错文案写明的顺序为准，
    /// 并与 <c>Docs/API_REFERENCE.md</c> §6 的表格保持一致。
    /// 变长参数（<c>Mock.VerifyLastCallArgs</c> 的 <c>...expectedArgs</c>）只登记固定形参，
    /// 变长部分必须用位置实参。
    /// </remarks>
    private static readonly Dictionary<string, string[]> ParameterNames = new(StringComparer.Ordinal)
    {
        // ===== Assert =====
        ["Assert.AssertEqual"] = ["expected", "actual", "message"],
        ["Assert.AssertNotEqual"] = ["notExpected", "actual", "message"],
        ["Assert.AssertTrue"] = ["condition", "message"],
        ["Assert.AssertFalse"] = ["condition", "message"],
        ["Assert.AssertNull"] = ["value", "message"],
        ["Assert.AssertNotNull"] = ["value", "message"],
        ["Assert.AssertGreater"] = ["value", "other", "message"],
        ["Assert.AssertGreaterOrEqual"] = ["value", "other", "message"],
        ["Assert.AssertLess"] = ["value", "other", "message"],
        ["Assert.AssertLessOrEqual"] = ["value", "other", "message"],
        ["Assert.AssertContains"] = ["text", "substring", "message"],
        ["Assert.AssertNotContains"] = ["text", "substring", "message"],
        ["Assert.AssertStartsWith"] = ["text", "prefix", "message"],
        ["Assert.AssertEndsWith"] = ["text", "suffix", "message"],
        ["Assert.AssertMatches"] = ["text", "pattern", "message"],
        ["Assert.AssertContainsItem"] = ["collection", "item", "message"],
        ["Assert.AssertNotContainsItem"] = ["collection", "item", "message"],
        ["Assert.AssertEmpty"] = ["collection", "message"],
        ["Assert.AssertNotEmpty"] = ["collection", "message"],
        ["Assert.AssertLength"] = ["collection", "expectedLength", "message"],
        ["Assert.AssertThrows"] = ["action", "message"],
        ["Assert.AssertNotThrows"] = ["action", "message"],
        ["Assert.AssertInstanceOf"] = ["obj", "expectedType", "message"],
        ["Assert.AssertNotInstanceOf"] = ["obj", "unexpectedType", "message"],

        // ===== Task =====
        ["Task.Delay"] = ["milliseconds", "cancellationToken"],
        ["Task.WhenAll"] = ["tasks"],
        ["Task.WhenAny"] = ["tasks"],
        ["Task.WaitAll"] = ["tasks"],
        ["Task.WaitAny"] = ["tasks"],
        ["Task.Completed"] = [],
        ["Task.FromResult"] = ["result"],
        ["Task.FromException"] = ["message"],
        ["Task.Run"] = ["action", "cancellationToken"],
        ["Task.StartNew"] = ["action", "cancellationToken"],
        ["Task.Retry"] = ["factory", "attempts", "delay", "shouldRetry", "token"],
        ["Task.Factory.StartNew"] = ["action", "scheduler"],

        // ===== DateTime / TimeSpan =====
        ["DateTime.Now"] = [],
        ["DateTime.UtcNow"] = [],
        ["DateTime.Today"] = [],
        ["DateTime.Parse"] = ["text", "mode"],
        ["DateTime.TryParse"] = ["text", "mode"],
        ["DateTime.SetClock"] = ["value"],
        ["DateTime.ClearClock"] = [],
        ["TimeSpan.Zero"] = [],
        ["TimeSpan.FromMilliseconds"] = ["value"],
        ["TimeSpan.FromSeconds"] = ["value"],
        ["TimeSpan.FromMinutes"] = ["value"],
        ["TimeSpan.FromHours"] = ["value"],
        ["TimeSpan.FromDays"] = ["value"],
        ["TimeSpan.FromTicks"] = ["value"],

        // ===== Thread =====
        ["Thread.Sleep"] = ["milliseconds"],
        ["Thread.Delay"] = ["milliseconds"],
        ["Thread.WhenAll"] = ["tasks"],
        ["Thread.WhenAny"] = ["tasks"],
        ["Thread.CurrentThread"] = [],

        // ===== TaskScheduler =====
        ["TaskScheduler.Default"] = [],

        // ===== Bytes =====
        ["Bytes.Alloc"] = ["length"],
        ["Bytes.FromUtf8"] = ["value"],
        ["Bytes.FromHex"] = ["hex"],
        ["Bytes.FromBase64"] = ["value"],
        ["Bytes.FromList"] = ["values"],

        // ===== TestRunner =====
        ["TestRunner.Describe"] = ["suiteName", "suiteSetup"],
        ["TestRunner.It"] = ["testName", "testAction"],
        ["TestRunner.Test"] = ["testName", "testAction"],
        ["TestRunner.Each"] = ["testName", "cases", "testAction"],
        ["TestRunner.RunTest"] = ["testName", "testAction"],
        ["TestRunner.RunAll"] = [],
        ["TestRunner.RunSuite"] = ["suite"],
        ["TestRunner.Clear"] = [],
        ["TestRunner.GetSuiteCount"] = [],
        ["TestRunner.GetTestCount"] = [],
        ["TestRunner.PrintSummary"] = ["results"],
        ["TestRunner.PrintDetailed"] = ["results"],
        ["TestRunner.RunAllWithReport"] = [],
        ["TestRunner.GetStatistics"] = ["results"],

        // ===== Mock =====
        ["Mock.CreateMock"] = ["name"],
        ["Mock.CreateMockWithReturns"] = ["name", "returnValues"],
        ["Mock.CreateStub"] = ["name"],
        ["Mock.CreateSpy"] = ["name"],
        ["Mock.VerifyCalled"] = ["mock", "methodName"],
        ["Mock.VerifyNotCalled"] = ["mock", "methodName"],
        ["Mock.VerifyCallCount"] = ["mock", "methodName", "expectedCount"],
        ["Mock.VerifyCalledOnce"] = ["mock", "methodName"],
        ["Mock.VerifyLastCallArgs"] = ["mock", "methodName"],
        ["Mock.StubReturns"] = ["stub", "methodReturns"],
        ["Mock.GetCallSummary"] = ["mock"],
        ["Mock.PrintCalls"] = ["mock", "methodName"],
    };

    /// <summary>
    /// 把「类名.源码方法名」折叠成「类名.规范方法名」（目前只有 Assert 有短名别名）。
    /// </summary>
    public static string Canonicalize(string qualifiedName)
    {
        const string assertPrefix = "Assert.";
        if (!qualifiedName.StartsWith(assertPrefix, StringComparison.Ordinal))
        {
            return qualifiedName;
        }

        var methodName = qualifiedName[assertPrefix.Length..];
        return AssertAliases.TryGetValue(methodName, out var canonical)
            ? assertPrefix + canonical
            : qualifiedName;
    }

    /// <summary>
    /// 取静态类方法的形参名。
    /// </summary>
    public static bool TryGetParameterNames(string qualifiedName, out string[] parameterNames) =>
        ParameterNames.TryGetValue(Canonicalize(qualifiedName), out parameterNames!);

    /// <summary>
    /// 解释器：把 <see cref="Instance"/> 的位置实参与命名实参按形参名重排后求值。
    /// </summary>
    /// <remarks>
    /// 没有命名实参时按原顺序求值，不做任何额外分配；有命名实参时先重排表达式再求值，
    /// 保证「按名绑定」与「按序求值」两件事分离，且错误阶段与其它模式一致（<see cref="ArgumentError"/>）。
    /// </remarks>
    public static List<LangValueType> Evaluate(Instance instance, string className,
        Func<LangExpression, LangValueType> evaluate)
    {
        if (instance.NamedArgs.Count == 0)
        {
            return [.. instance.Ids.Select(evaluate)];
        }

        var ordered = ReorderExpressions($"{className}.{instance.Id.IdName}", instance.Ids,
            instance.NamedArgs, instance.Position);
        return [.. ordered.Select(evaluate)];
    }

    /// <summary>
    /// 把位置实参表达式与命名实参重排成连续的实参表达式列表。
    /// </summary>
    public static List<LangExpression> ReorderExpressions(string qualifiedName,
        IReadOnlyList<LangExpression> positionalArgs, IReadOnlyList<NamedArgument> namedArgs,
        SourcePosition position)
    {
        var namedPairs = namedArgs.Select(named => (named.Name, named.Value)).ToList();
        if (!TryReorder(qualifiedName, positionalArgs, namedPairs, new NullLangValue(position),
                out var ordered, out var error))
        {
            throw new ArgumentError(position, error);
        }

        return ordered;
    }

    /// <summary>
    /// IL / 虚拟机：按源码类名与方法名重排实参表达式。
    /// </summary>
    public static Instance ReorderInstance(string className, Instance instance)
    {
        if (instance.NamedArgs.Count == 0)
        {
            return instance;
        }

        var ordered = ReorderExpressions($"{className}.{instance.Id.IdName}", instance.Ids,
            instance.NamedArgs, instance.Position);
        return new Instance(instance.Id, ordered, instance.Position);
    }

    /// <summary>
    /// 按形参名把「位置实参 + 命名实参」重排为连续位置实参列表。
    /// </summary>
    /// <typeparam name="T">实参表示（表达式或已求值对象）</typeparam>
    /// <param name="qualifiedName">「类名.方法名」，如 <c>Assert.Equal</c></param>
    /// <param name="positionalArgs">位置实参</param>
    /// <param name="namedArgs">命名实参</param>
    /// <param name="missingDefault">占位值（仅用于内部槽位，不会出现在结果里）</param>
    /// <param name="orderedArgs">重排后的连续实参</param>
    /// <param name="error">失败原因（<see cref="ArgumentError"/> 的消息正文）</param>
    public static bool TryReorder<T>(string qualifiedName, IReadOnlyList<T> positionalArgs,
        IReadOnlyList<(string Name, T Value)> namedArgs, T missingDefault,
        out List<T> orderedArgs, out string error)
    {
        orderedArgs = [];
        error = "";

        if (!TryGetParameterNames(qualifiedName, out var paramNames))
        {
            error = $"静态类方法 {qualifiedName} 不支持命名参数";
            return false;
        }

        if (positionalArgs.Count > paramNames.Length)
        {
            error = $"静态类方法 {qualifiedName} 最多接受 {paramNames.Length} 个参数，但提供了 {positionalArgs.Count} 个位置参数";
            return false;
        }

        var slots = new T[paramNames.Length];
        var filled = new bool[paramNames.Length];
        for (var i = 0; i < paramNames.Length; i++)
        {
            slots[i] = missingDefault;
        }

        for (var i = 0; i < positionalArgs.Count; i++)
        {
            slots[i] = positionalArgs[i];
            filled[i] = true;
        }

        foreach (var (name, value) in namedArgs)
        {
            var idx = Array.FindIndex(paramNames, p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                error = $"静态类方法 {qualifiedName} 没有名为 '{name}' 的参数（可用：{string.Join(", ", paramNames)}）";
                return false;
            }

            if (filled[idx])
            {
                error = $"静态类方法 {qualifiedName} 的参数 '{name}' 被重复指定";
                return false;
            }

            slots[idx] = value;
            filled[idx] = true;
        }

        var lastFilled = -1;
        for (var i = paramNames.Length - 1; i >= 0; i--)
        {
            if (filled[i])
            {
                lastFilled = i;
                break;
            }
        }

        for (var i = 0; i <= lastFilled; i++)
        {
            if (!filled[i])
            {
                error = $"静态类方法 {qualifiedName} 缺少必填位置参数 '{paramNames[i]}'";
                return false;
            }

            orderedArgs.Add(slots[i]);
        }

        return true;
    }
}
