using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Old8Lang.AST;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// AST 对账：每种可执行节点至少被一个契约用例的源码解析出来，否则须在 <c>ast-node-exemptions.json</c> 写明理由。
/// 新增节点而没有契约用例时失败；豁免的节点一旦被解析出来，也要求清理豁免。
/// </summary>
[Trait("Category", "Conformance")]
public class AstNodeCoverageTests
{
    private static readonly Assembly SyntaxAssembly = typeof(OldStatement).Assembly;

    [Fact]
    public void ExecutableNodes_AreParsedFromContractSources()
    {
        var parsed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in ContractSources().Distinct(StringComparer.Ordinal))
        {
            Collect(source, parsed);
        }

        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "ast-node-exemptions.json");
        var exemptions = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
        var problems = Compare(ExecutableNodes(), parsed, exemptions);

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Compare_DetectsMissingStaleAndUnexplainedNodes()
    {
        string[] nodes = ["Used", "Missing", "Exempt", "Recovered", "Short"];
        var problems = Compare(nodes, new HashSet<string> { "Used", "Recovered" }, new Dictionary<string, string>
        {
            ["Exempt"] = "只由宿主构造，源码无法写出",
            ["Recovered"] = "只由宿主构造，源码无法写出",
            ["Short"] = "无",
            ["Deleted"] = "只由宿主构造，源码无法写出"
        });

        Assert.Equal(["Deleted", "Missing", "Recovered", "Short"],
            problems.Select(p => p.Split('：')[1].Split('（')[0]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Collect_FindsNestedNodes()
    {
        var parsed = new HashSet<string>(StringComparer.Ordinal);
        Collect("func f() {\n    if true { return [1, 2] }\n}", parsed);

        Assert.Contains("FuncInit", parsed);
        Assert.Contains("IfStatement", parsed);
        Assert.Contains("ReturnStatement", parsed);
        Assert.DoesNotContain("WhileStatement", parsed);
    }

    private static List<string> Compare(
        IEnumerable<string> nodes, IReadOnlySet<string> parsed, IReadOnlyDictionary<string, string> exemptions)
    {
        var known = nodes.ToHashSet(StringComparer.Ordinal);
        List<string> problems = [];
        problems.AddRange(known.Where(n => !parsed.Contains(n) && !exemptions.ContainsKey(n)).Order(StringComparer.Ordinal)
            .Select(n => $"没有契约用例解析出该节点：{n}"));
        foreach (var (node, reason) in exemptions)
        {
            if (!known.Contains(node))
            {
                problems.Add($"豁免的节点不存在：{node}");
            }
            else if (parsed.Contains(node))
            {
                problems.Add($"节点已有契约用例，请移除豁免：{node}");
            }
            else if (reason.Trim().Length < 10)
            {
                problems.Add($"豁免缺少理由：{node}");
            }
        }

        return problems;
    }

    /// <summary>语法程序集中可以实例化的语句与表达式节点。</summary>
    private static IEnumerable<string> ExecutableNodes() =>
        from type in SyntaxAssembly.GetTypes()
        where type is { IsAbstract: false, IsClass: true } &&
              (typeof(OldStatement).IsAssignableFrom(type) || typeof(LangExpression).IsAssignableFrom(type))
        select NodeName(type);

    private static string NodeName(Type type) => type.Name.Split('`')[0];

    private static IEnumerable<string> ContractSources()
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
        var registry = CatalogRegistry.Default;
        var cases =
            from type in typeof(ConformanceHarness).Assembly.GetTypes()
            where type.Namespace?.StartsWith("Old8Lang.Tests.Conformance", StringComparison.Ordinal) == true &&
                  !type.ContainsGenericParameters
            from property in type.GetProperties(flags)
            where typeof(IEnumerable<ConformanceCase>).IsAssignableFrom(property.PropertyType)
            from caseDef in (IEnumerable<ConformanceCase>)property.GetValue(null)!
            where caseDef.FeatureIds.Any(registry.HasFeature) || caseDef.ApiIds.Any(registry.HasApi)
            from source in caseDef.SupportFiles.Where(f => f.Key.EndsWith(".old8", StringComparison.Ordinal))
                .Select(f => f.Value).Prepend(caseDef.SourceCode)
            select source;
        return cases;
    }

    private static void Collect(string source, HashSet<string> parsed)
    {
        object? tree;
        try
        {
            tree = IsolatedHostFactory.CreateHost().CreateInterpreter().Build(
                source.Replace(ConformanceCase.TempDirPlaceholder, "/tmp/ast"), "case.old8", new PreprocessorSymbols());
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            return; // 语法负例没有语法树
        }

        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>();
        pending.Push(tree);
        while (pending.TryPop(out var node))
        {
            if (!seen.Add(node))
            {
                continue;
            }

            var type = node.GetType();
            if (type.Assembly == SyntaxAssembly)
            {
                parsed.Add(NodeName(type));
            }

            if (node is IEnumerable items and not string)
            {
                foreach (var item in items)
                {
                    Push(item);
                }
            }

            if (type.Assembly != SyntaxAssembly && node is not ITuple)
            {
                continue;
            }

            for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
            {
                foreach (var field in current.GetFields(
                             BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!field.FieldType.IsPrimitive)
                    {
                        Push(field.GetValue(node));
                    }
                }
            }
        }

        void Push(object? value)
        {
            if (value is not (null or string or Type or Delegate) &&
                (value.GetType().Assembly == SyntaxAssembly || value is IEnumerable or ITuple))
            {
                pending.Push(value);
            }
        }
    }
}
