namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>语法 × 语境：把每项语法的片段放进各语境。语法规定不能出现的组合生成负例。</summary>
internal static class SyntaxContextMatrix
{
    /// <summary>每项语法在默认档固定抽取的语境数；其余组合由 extended 档运行。</summary>
    private const int SampleSize = 5;

    /// <summary>曾在多数语境中出错、现已修复的语法（CMD-072），默认档继续运行全部语境以防回归。</summary>
    private static readonly HashSet<string> FullyRetained = ["SYN-PAT-003"];

    /// <summary>已修复且曾纳入默认档的单项组合（CMD-076），继续保留以防回归。</summary>
    private static readonly HashSet<(string Feature, string Context)> RetainedCombinations =
        [("SYN-FN-002", "generator"), ("SYN-LEX-008", "module"),
         ("SYN-ERR-002", "top"), ("SYN-ERR-003", "generator")];

    private const string ResultType = ":Result<int, string>";
    private const string ResultTail = "\n    return Result<int, string>.Ok(0)";

    // 不公开：清单会收集所有公开的用例集合，而这里含有默认档不运行的组合。
    internal static IReadOnlyList<ConformanceCase> All { get; } =
    [
        .. from snippet in SyntaxSnippets.All
        where snippet.HasContexts
        from context in SyntaxContexts.All
        let caseDef = Build(snippet, context)
        where caseDef is not null
        select SyntaxMatrixDefects.Apply(caseDef, snippet, context)
    ];

    /// <summary>默认档：固定抽样、全部已登记缺陷、已修复语法的全部语境，以及环境变量指定的特性。</summary>
    public static bool IsInDefaultTier(ConformanceCase caseDef, IReadOnlySet<string> changedFeatures) =>
        caseDef.KnownDefectModes.Count > 0 || FullyRetained.Contains(caseDef.FeatureIds[0]) ||
        RetainedCombinations.Contains((caseDef.FeatureIds[0], caseDef.CaseId.Split('-')[^1])) ||
        changedFeatures.Contains(caseDef.FeatureIds[0]) || IsSampled(caseDef);

    /// <summary>按质数步长取样：每项语法的语境不同，每个语境被抽到的次数接近。</summary>
    public static bool IsSampled(ConformanceCase caseDef)
    {
        var contextName = caseDef.CaseId.Split('-')[^1];
        var featureIndex = SyntaxSnippets.All.ToList().FindIndex(s => s.FeatureId == caseDef.FeatureIds[0]);
        var contextIndex = SyntaxContexts.All.ToList().FindIndex(c => c.Name == contextName);
        var count = SyntaxContexts.All.Count;
        return Enumerable.Range(0, SampleSize).Any(i => (featureIndex * 3 + i * 7) % count == contextIndex);
    }

    public static ConformanceCase? Build(SyntaxSnippet snippet, SyntaxContext context)
    {
        var allowed = IsAllowed(snippet, context);
        if (allowed is null || (allowed == false && snippet.ScopeAnchor is null))
        {
            return null;
        }

        var body = SyntaxContexts.Indent(snippet.Body);
        var isResult = snippet.Scope == SnippetScope.ResultFunction;
        // 清理块等受限 Block 仍是真实 Result 函数语境，包裹后由解析器报精确的位置错误。
        var resultBlock = isResult && context.Shape == ContextShape.Block;
        var useResultSignature = isResult && (allowed == true || resultBlock);
        var useResultTail = useResultSignature && context.Shape != ContextShape.ResultHelper;
        var program = context.Wrap(body + (useResultTail ? ResultTail : ""), useResultSignature ? ResultType : "");
        if (context.Shape == ContextShape.Block && (allowed == true || useResultSignature))
        {
            program = Host(snippet.Scope, program);
        }

        var id = $"CTX-{snippet.FeatureId}-{context.Name}";
        var scenario = $"{snippet.FeatureId}:normal";
        var source = Join(snippet.Prelude, context.Prelude, program);
        if (allowed == false)
        {
            // 报错行是受限语法所在的行，默认为片段第一行。
            var marker = snippet.Body.Split('\n')[snippet.ForbiddenLine].Trim();
            var line = Array.FindIndex(source.Split('\n'), text => text.Trim() == marker) + 1;
            return Contract.Error(id, scenario, source, snippet.ForbiddenCode, line, ExecutionStage.Parse);
        }

        var output = context.Shape == ContextShape.Generator
            ? Join(context.Before, snippet.Output, context.After, snippet.DeferredOutput)
            : Join(context.Before, snippet.Output, snippet.DeferredOutput, context.After);
        return context.InModule
            ? Contract.Ok(id, scenario, "import { ctxRun } from \"./ctx_module.old8\"\nctxRun()", output) with
            {
                SupportFiles = new Dictionary<string, string> { ["ctx_module.old8"] = source }
            }
            : Contract.Ok(id, scenario, source, output);
    }

    /// <summary>null 表示书面语义没有规定，不生成用例。</summary>
    private static bool? IsAllowed(SyntaxSnippet snippet, SyntaxContext context)
    {
        if (snippet.Scope == SnippetScope.ResultFunction && context.ForbidsResultPropagation)
        {
            return false;
        }

        if (snippet.RejectsDeferred && context.Shape == ContextShape.Deferred)
        {
            return false;
        }

        return (snippet.Scope, context.Shape) switch
        {
            (SnippetScope.Anywhere, _) => true,
            (SnippetScope.SyncOnly, ContextShape.AsyncFunction or ContextShape.Generator) => false,
            (SnippetScope.SyncOnly, _) => true,
            (_, ContextShape.Deferred) => null,
            (SnippetScope.FunctionBody, _) => true,
            (SnippetScope.AsyncFunction, ContextShape.Block or ContextShape.AsyncFunction) => true,
            (SnippetScope.ResultFunction, ContextShape.Block or ContextShape.Function or ContextShape.ResultHelper) => true,
            _ => false
        };
    }

    private static string Host(SnippetScope scope, string program) => scope switch
    {
        SnippetScope.FunctionBody => $"func ctxHostRun() {{\n{SyntaxContexts.Indent(program)}\n}}\nctxHostRun()",
        SnippetScope.AsyncFunction => $"async func ctxHostRun() {{\n{SyntaxContexts.Indent(program)}\n}}\nawait ctxHostRun()",
        SnippetScope.ResultFunction => $"func ctxHostRun(){ResultType} {{\n{SyntaxContexts.Indent(program)}{ResultTail}\n}}\nctxHostRun()",
        _ => program
    };

    private static string Join(params string[] parts) => string.Join('\n', parts.Where(part => part.Length > 0));
}
