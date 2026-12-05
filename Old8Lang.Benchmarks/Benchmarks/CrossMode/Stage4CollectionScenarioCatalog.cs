namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

/// <summary>阶段 4 专项；显式设置 OLD8_BENCH_STAGE4=1 后复用既有校验和测量边界。</summary>
public static class Stage4CollectionScenarioCatalog
{
    public static IEnumerable<CrossModeScenario> GetScenarios()
    {
        if (Environment.GetEnvironmentVariable("OLD8_BENCH_STAGE4") != "1") yield break;

        var list = CrossModeScenarioCatalog.GetListScenario();
        foreach (int n in new[] { 1_000, 5_000, 10_000, 20_000 })
        {
            yield return list with
            {
                Name = $"Stage4_List_{n}", OperationsCount = n,
                SourceCode = list.SourceCode.Replace("runList(10000)", $"runList({n})"),
                ExpectedResult = (long)n * (n - 1) / 2,
                CSharpBaseline = () => BuildSum(n, false),
                CSharpDynamicBaseline = () => BuildSum(n, true)
            };
            foreach (var task in Phase5WorkloadRunner.GetRealWorldScenarios().Where(s =>
                         s.Name.Contains("ObjectAggregate") || s.Name.Contains("CollectionFilterSum")))
            {
                bool orders = task.Name.Contains("ObjectAggregate");
                yield return task with
                {
                    Name = $"Stage4_{(orders ? "Object" : "Filter")}_{n}", OperationsCount = n,
                    SourceCode = task.SourceCode.Replace("(5000)", $"({n})"),
                    ExpectedResult = orders ? n / 100 * 4800L : FilterSum(n),
                    CSharpBaseline = () => orders ? Orders(n, false) : Filter(n, false),
                    CSharpDynamicBaseline = () => orders ? Orders(n, true) : Filter(n, true)
                };
            }
        }

        foreach (string operation in new[] { "AddDiscard", "AddConsume", "Index", "Enumerate", "Remove", "Dictionary" })
        {
            const int n = 10_000;
            string body = operation switch
            {
                "AddDiscard" => "items.Add(i)",
                "AddConsume" => "v:int <- items.Add(i)\nsum <- sum + v",
                "Index" => "items.Add(i)",
                "Enumerate" => "items.Add(i)",
                "Remove" => "items.Add(i)",
                _ => "items.Add(i)"
            };
            string tail = operation switch
            {
                "Index" => "i <- 0\nwhile i < n { sum <- sum + items[i]\ni <- i + 1 }",
                "Enumerate" => "for v in items { sum <- sum + v }",
                "Remove" => "i <- 0\nwhile i < n { sum <- sum + items.Pop()\ni <- i + 1 }",
                "AddDiscard" => "sum <- items.Count()",
                _ => ""
            };
            string source = $$"""
                func run(n:int) -> int {
                    items:list <- {}
                    sum:int <- 0
                    i:int <- 0
                    while i < n {
                        {{body}}
                        i <- i + 1
                    }
                    {{tail}}
                    return sum
                }
                result:int <- run({{n}})
                """;
            if (operation == "Dictionary") source = $$"""
                func run(n:int) -> int {
                    values:dict <- {"value": 7}
                    sum:int <- 0
                    i:int <- 0
                    while i < n { sum <- sum + values["value"]
                        i <- i + 1 }
                    return sum
                }
                result:int <- run({{n}})
                """;
            yield return new CrossModeScenario($"Stage4_{operation}_{n}", "Collection", n, "elements", source,
                "result", operation == "AddDiscard" ? n : operation == "Dictionary" ? n * 7 : (long)n * (n - 1) / 2,
                () => Operations(operation, n, false), CSharpDynamicBaseline: () => Operations(operation, n, true));
        }
    }

    private static long FilterSum(int n) => Enumerable.Range(0, n).Where(v => v % 3 == 0).Sum(v => (long)v * 2);

    private static long BuildSum(int n, bool dynamic)
    {
        if (!dynamic)
        {
            var values = new List<int>();
            for (int i = 0; i < n; i++) values.Add(i);
            int sum = 0;
            for (int i = 0; i < n; i++) sum += values[i];
            return sum;
        }
        var items = new List<object?>();
        for (int i = 0; i < n; i++) items.Add(i);
        int total = 0;
        for (int i = 0; i < n; i++) total += (int)items[i]!;
        return total;
    }

    private sealed record Order(int Amount, int Discount)
    {
        public int Net() => Amount > 50 ? Amount - Discount : Amount;
    }

    private static long Orders(int n, bool dynamic)
    {
        if (dynamic)
        {
            var items = new List<object?>();
            for (int i = 0; i < n; i++) items.Add(new Order(i % 100 + 1, 5));
            int sum = 0;
            for (int i = 0; i < n; i++) sum += ((Order)items[i]!).Net();
            return sum;
        }
        var orders = new List<Order>(n);
        for (int i = 0; i < n; i++) orders.Add(new Order(i % 100 + 1, 5));
        int total = 0;
        for (int i = 0; i < n; i++) total += orders[i].Net();
        return total;
    }

    private static long Filter(int n, bool dynamic)
    {
        if (dynamic)
        {
            var src = new List<object?>();
            for (int i = 0; i < n; i++) src.Add(i);
            var filtered = new List<object?>();
            for (int i = 0; i < n; i++) if ((int)src[i]! % 3 == 0) filtered.Add((int)src[i]! * 2);
            int total = 0;
            for (int i = 0; i < filtered.Count; i++) total += (int)filtered[i]!;
            return total;
        }
        var source = new List<int>(n);
        for (int i = 0; i < n; i++) source.Add(i);
        var result = new List<int>();
        for (int i = 0; i < n; i++) if (source[i] % 3 == 0) result.Add(source[i] * 2);
        int sum = 0;
        for (int i = 0; i < result.Count; i++) sum += result[i];
        return sum;
    }

    private static long Operations(string operation, int n, bool dynamic)
    {
        if (operation == "Dictionary")
        {
            var values = new Dictionary<object, object> { ["value"] = 7 };
            int sum = 0;
            for (int i = 0; i < n; i++) sum += (int)values["value"];
            return sum;
        }
        if (!dynamic)
        {
            var values = new List<int>();
            int sum = 0;
            for (int i = 0; i < n; i++) { values.Add(i); if (operation == "AddConsume") sum += i; }
            if (operation == "AddDiscard") return values.Count;
            if (operation == "Enumerate") { foreach (int value in values) sum += value; }
            if (operation == "Index") { for (int i = 0; i < n; i++) sum += values[i]; }
            if (operation == "Remove") { for (int i = 0; i < n; i++) { sum += values[^1]; values.RemoveAt(values.Count - 1); } }
            return sum;
        }
        var items = new List<object?>();
        int total = 0;
        for (int i = 0; i < n; i++) { items.Add(i); if (operation == "AddConsume") total += (int)items[^1]!; }
        if (operation == "AddDiscard") return items.Count;
        if (operation == "Enumerate") { foreach (object? value in items) total += (int)value!; }
        if (operation == "Index") { for (int i = 0; i < n; i++) total += (int)items[i]!; }
        if (operation == "Remove") { for (int i = 0; i < n; i++) { total += (int)items[^1]!; items.RemoveAt(items.Count - 1); } }
        return total;
    }
}
