using System.Diagnostics;

namespace Old8Lang.AST.Expression.StaticValues;

/// <summary>
/// 测试运行器 - 提供测试管理和执行功能
/// </summary>
public static class TestRunner
{
    /// <summary>
    /// 测试结果类
    /// </summary>
    public class TestResult
    {
        public string TestName { get; set; } = "";
        public bool Passed { get; set; }
        public string? ErrorMessage { get; set; }
        public long ElapsedMilliseconds { get; set; }

        /// <summary>所属套件名（经 RunSuite 执行时填写）</summary>
        public string? SuiteName { get; set; }

        /// <summary>用例名（经 RunSuite 执行时填写）</summary>
        public string? CaseName { get; set; }

        /// <summary>套件注册顺序</summary>
        public int SuiteOrder { get; set; } = -1;

        /// <summary>用例在所属套件中的注册顺序</summary>
        public int CaseOrder { get; set; } = -1;
    }

    /// <summary>
    /// 测试套件类
    /// </summary>
    public class TestSuite
    {
        public string Name { get; set; } = "";
        public List<TestCase> Tests { get; set; } = [];

        /// <summary>套件注册顺序（0 起始）</summary>
        public int Order { get; set; } = -1;
    }

    /// <summary>
    /// 测试用例类
    /// </summary>
    public class TestCase
    {
        public string Name { get; set; } = "";
        public Action TestAction { get; set; } = () => { };

        /// <summary>用例在所属套件中的注册顺序（0 起始）</summary>
        public int Order { get; set; } = -1;

        /// <summary>由 <see cref="Each"/> 注册时所属的声明；普通用例为空</summary>
        public ParameterizedTest? Parameterized { get; set; }

        /// <summary>在参数化声明中的数据序号（1 起始）；普通用例为 0</summary>
        public int DataIndex { get; set; }
    }

    /// <summary>
    /// 一次 <see cref="Each"/> 声明，由它的各组用例共享
    /// </summary>
    /// <param name="Name">声明时的用例名。</param>
    /// <param name="Order">首组数据在所属套件中的注册顺序。</param>
    public sealed record ParameterizedTest(string Name, int Order);

    internal static readonly List<TestSuite> _testSuites = [];
    internal static TestSuite? _currentSuite;

    /// <summary>
    /// 可选用例筛选器（由显式测试运行宿主配置）；为空时 RunAll/RunSuite 行为保持不变。
    /// </summary>
    public static Func<TestSuite, TestCase, bool>? Filter { get; set; }

    /// <summary>套件注册通知（运行时装载体可用于发现动态注册）</summary>
    public static Action<TestSuite>? SuiteRegistered { get; set; }

    /// <summary>用例注册通知</summary>
    public static Action<TestSuite, TestCase>? TestRegistered { get; set; }

    /// <summary>用例开始执行通知</summary>
    public static Action<TestSuite, TestCase>? TestStarted { get; set; }

    /// <summary>用例执行完成通知（包含结果）</summary>
    public static Action<TestSuite, TestCase, TestResult>? TestCompleted { get; set; }

    // ===== 测试套件管理 =====

    /// <summary>
    /// 描述一个测试套件
    /// </summary>
    /// <param name="suiteName">套件名称</param>
    /// <param name="suiteSetup">套件设置函数</param>
    public static void Describe(string suiteName, Action suiteSetup)
    {
        var suite = new TestSuite { Name = suiteName, Order = _testSuites.Count };
        _testSuites.Add(suite);
        SuiteRegistered?.Invoke(suite);

        var previousSuite = _currentSuite;
        _currentSuite = suite;

        try
        {
            suiteSetup();
        }
        finally
        {
            _currentSuite = previousSuite;
        }
    }

    /// <summary>
    /// 定义一个测试用例
    /// </summary>
    /// <param name="testName">测试名称</param>
    /// <param name="testAction">测试函数</param>
    public static void It(string testName, Action testAction)
    {
        if (_currentSuite == null)
        {
            throw new InvalidOperationException("必须在 Describe 块内部调用 It");
        }

        var testCase = new TestCase
        {
            Name = testName,
            TestAction = testAction,
            Order = _currentSuite.Tests.Count
        };
        _currentSuite.Tests.Add(testCase);
        TestRegistered?.Invoke(_currentSuite, testCase);
    }

    /// <summary>
    /// 定义参数化用例：每组数据注册为一个独立用例
    /// </summary>
    /// <param name="testName">测试名称</param>
    /// <param name="cases">每组数据的显示文字与测试函数</param>
    public static void Each(string testName, IReadOnlyList<(string Data, Action Action)> cases)
    {
        if (_currentSuite == null)
        {
            throw new InvalidOperationException("必须在 Describe 块内部调用 Each");
        }

        var declaration = new ParameterizedTest(testName, _currentSuite.Tests.Count);
        for (var i = 0; i < cases.Count; i++)
        {
            var testCase = new TestCase
            {
                Name = $"{testName} #{i + 1} {cases[i].Data}",
                TestAction = cases[i].Action,
                Order = _currentSuite.Tests.Count,
                Parameterized = declaration,
                DataIndex = i + 1
            };
            _currentSuite.Tests.Add(testCase);
            TestRegistered?.Invoke(_currentSuite, testCase);
        }
    }

    /// <summary>
    /// 定义一个测试用例 (Test 别名)
    /// </summary>
    public static void Test(string testName, Action testAction)
    {
        It(testName, testAction);
    }

    // ===== 测试执行 =====

    /// <summary>
    /// 运行所有测试
    /// </summary>
    /// <returns>所有测试的结果列表</returns>
    public static List<TestResult> RunAll()
    {
        var allResults = new List<TestResult>();

        foreach (var suite in _testSuites)
        {
            var results = RunSuite(suite);
            allResults.AddRange(results);
        }

        return allResults;
    }

    /// <summary>
    /// 运行指定的测试套件
    /// </summary>
    /// <param name="suite">测试套件</param>
    /// <returns>测试结果列表</returns>
    public static List<TestResult> RunSuite(TestSuite suite)
    {
        var results = new List<TestResult>();

        foreach (var test in suite.Tests)
        {
            if (Filter is not null && !Filter(suite, test))
            {
                continue;
            }

            TestStarted?.Invoke(suite, test);
            var result = RunTest($"{suite.Name} > {test.Name}", test.TestAction);
            result.SuiteName = suite.Name;
            result.CaseName = test.Name;
            result.SuiteOrder = suite.Order;
            result.CaseOrder = test.Order;
            TestCompleted?.Invoke(suite, test, result);
            results.Add(result);
        }

        return results;
    }

    /// <summary>
    /// 运行单个测试
    /// </summary>
    /// <param name="testName">测试名称</param>
    /// <param name="testAction">测试函数</param>
    /// <returns>测试结果</returns>
    public static TestResult RunTest(string testName, Action testAction)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = new TestResult { TestName = testName };

        try
        {
            testAction();
            result.Passed = true;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            result.Passed = false;
            result.ErrorMessage = ex.Message;
        }
        finally
        {
            stopwatch.Stop();
            result.ElapsedMilliseconds = stopwatch.ElapsedMilliseconds;
        }

        return result;
    }

    /// <summary>
    /// 清除所有已注册的测试
    /// </summary>
    public static void Clear()
    {
        _testSuites.Clear();
        _currentSuite = null;
    }

    /// <summary>
    /// 获取已注册的测试套件数量
    /// </summary>
    public static int GetSuiteCount()
    {
        return _testSuites.Count;
    }

    /// <summary>
    /// 获取所有测试的总数量
    /// </summary>
    public static int GetTestCount()
    {
        var count = 0;
        foreach (var suite in _testSuites)
        {
            count += suite.Tests.Count;
        }
        return count;
    }

    // ===== 测试报告 =====

    /// <summary>
    /// 打印测试结果摘要
    /// </summary>
    /// <param name="results">测试结果列表</param>
    public static void PrintSummary(List<TestResult> results)
    {
        var passed = 0;
        var failed = 0;
        var totalTime = 0L;

        foreach (var result in results)
        {
            if (result.Passed)
                passed++;
            else
                failed++;
            totalTime += result.ElapsedMilliseconds;
        }

        ExecutionOutput.WriteLine("\n" + new string('=', 60));
        ExecutionOutput.WriteLine("测试结果摘要");
        ExecutionOutput.WriteLine(new string('=', 60));
        ExecutionOutput.WriteLine($"总测试数: {results.Count}");
        ExecutionOutput.WriteLine($"通过: {passed}");
        ExecutionOutput.WriteLine($"失败: {failed}");
        ExecutionOutput.WriteLine($"总耗时: {totalTime}ms");
        ExecutionOutput.WriteLine(new string('=', 60));
    }

    /// <summary>
    /// 打印详细的测试结果
    /// </summary>
    /// <param name="results">测试结果列表</param>
    public static void PrintDetailed(List<TestResult> results)
    {
        ExecutionOutput.WriteLine("\n详细测试结果:");
        ExecutionOutput.WriteLine(new string('-', 60));

        foreach (var result in results)
        {
            var status = result.Passed ? "✓ 通过" : "✗ 失败";
            ExecutionOutput.WriteLine($"{status} | {result.TestName} ({result.ElapsedMilliseconds}ms)");

            if (!result.Passed && result.ErrorMessage != null)
            {
                ExecutionOutput.WriteLine($"  错误: {result.ErrorMessage}");
            }
        }

        ExecutionOutput.WriteLine(new string('-', 60));
    }

    /// <summary>
    /// 运行所有测试并打印报告
    /// </summary>
    public static void RunAllWithReport()
    {
        var results = RunAll();
        PrintDetailed(results);
        PrintSummary(results);
    }

    /// <summary>
    /// 获取测试统计信息
    /// </summary>
    /// <param name="results">测试结果列表</param>
    /// <returns>包含统计信息的字典</returns>
    public static Dictionary<string, object> GetStatistics(List<TestResult> results)
    {
        var passed = 0;
        var failed = 0;
        var totalTime = 0L;
        var minTime = long.MaxValue;
        var maxTime = 0L;

        foreach (var result in results)
        {
            if (result.Passed)
                passed++;
            else
                failed++;

            totalTime += result.ElapsedMilliseconds;
            if (result.ElapsedMilliseconds < minTime)
                minTime = result.ElapsedMilliseconds;
            if (result.ElapsedMilliseconds > maxTime)
                maxTime = result.ElapsedMilliseconds;
        }

        var avgTime = results.Count > 0 ? totalTime / results.Count : 0;

        return new Dictionary<string, object>
        {
            { "total", results.Count },
            { "passed", passed },
            { "failed", failed },
            { "totalTime", totalTime },
            { "avgTime", avgTime },
            { "minTime", minTime == long.MaxValue ? 0 : minTime },
            { "maxTime", maxTime }
        };
    }
}
