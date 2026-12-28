using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>追到的一个值及其来源；字符串值即送入解析器的真实脚本。</summary>
internal sealed record ResolvedValue(object? Value, string Id, SyntaxNode Site, bool IsLiteral);

/// <summary>来源无法证明时抛出，由清单汇总为失败，绝不跳过。</summary>
internal sealed class UnresolvedOriginException(SyntaxNode node, string reason)
    : Exception($"{BenchmarkSourceModel.Location(node)} {BenchmarkSourceModel.MemberName(node)}: {reason}");

/// <summary>符号绑定：表达式与其求值环境，用到时才求值。</summary>
internal sealed record Binding(ExpressionSyntax? Expression, BindingScope Scope, object? Constant = null);

internal sealed class BindingScope(BindingScope? parent = null)
{
    private readonly Dictionary<ISymbol, Binding> _bindings = new(SymbolEqualityComparer.Default);

    public Binding? Find(ISymbol symbol) =>
        _bindings.TryGetValue(symbol, out var binding) ? binding : parent?.Find(symbol);

    public void Bind(ISymbol symbol, Binding binding) => _bindings[symbol] = binding;
}

/// <summary>
/// 从消费点反向求脚本值。支持常量、字段与局部赋值、形参（回到全部调用点）、foreach 行、
/// 记录构造实参、纯生成方法和测试数据文件；其余写法一律报未解析。
/// </summary>
internal sealed class ScriptOriginResolver(
    BenchmarkSourceModel model,
    ScriptRegistry registry,
    PureMemberVerifier verifier,
    IScriptValueSource values)
{
    private const int MaxDepth = 32;

    /// <summary>外部语料占位值：内容由登记的专门测试解析，不在此重复。</summary>
    public static readonly object ExternalCorpus = new();

    /// <summary>已被来源覆盖的语法节点，用于反向核对孤立脚本字面量。</summary>
    public List<SyntaxNode> CoveredNodes { get; } = [];

    /// <summary>经目录取值的“记录.属性”，目录之外的构造点须按同一属性补充解析。</summary>
    public HashSet<string> ProvidedProperties { get; } = new(StringComparer.Ordinal);

    public HashSet<string> UsedRegistrations { get; } = new(StringComparer.Ordinal);

    public bool UnusedWrapperHit { get; set; }

    public IReadOnlyList<ResolvedValue> Resolve(ExpressionSyntax expression) =>
        Resolve(expression, new BindingScope(), 0);

    public IReadOnlyList<ResolvedValue> Resolve(ExpressionSyntax expression, BindingScope scope, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new UnresolvedOriginException(expression, "来源追踪层数过深或存在环。");
        }

        if (model.ConstantOf(expression) is { HasValue: true, Value: var constant })
        {
            return [FromConstant(expression, constant)];
        }

        if (expression is MemberAccessExpressionSyntax member && model.SymbolOf(expression) is IPropertySymbol property &&
            registry.Providers.Any(item => item.RecordType == property.ContainingType.Name))
        {
            return ReadProvider(property, member, scope);
        }

        if (expression is MemberAccessExpressionSyntax recordUse && model.SymbolOf(expression) is IPropertySymbol recordProperty &&
            recordProperty.ContainingType.IsRecord && Declaration<ParameterSyntax>(recordProperty) is not null)
        {
            return ResolveRecordProperty(recordUse, recordProperty, scope, depth + 1);
        }

        var results = new List<ResolvedValue>();
        foreach (var row in new ScopeExpander(model, registry, this).Expand(expression, scope, depth))
        {
            results.AddRange(ResolveBound(expression, row, depth + 1));
        }

        return [.. results.DistinctBy(static item => (item.Id, item.Value))];
    }

    private IReadOnlyList<ResolvedValue> ResolveBound(ExpressionSyntax expression, BindingScope scope, int depth) =>
        expression switch
        {
            ParenthesizedExpressionSyntax wrapped => Resolve(wrapped.Expression, scope, depth),
            PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } wrapped =>
                Resolve(wrapped.Operand, scope, depth),
            ConditionalExpressionSyntax conditional =>
                [.. Resolve(conditional.WhenTrue, scope, depth), .. Resolve(conditional.WhenFalse, scope, depth)],
            ElementAccessExpressionSyntax element => Resolve(element.Expression, scope, depth),
            InvocationExpressionSyntax invocation => ResolveInvocation(invocation, scope, depth),
            IdentifierNameSyntax or MemberAccessExpressionSyntax => ResolveSymbol(expression, scope, depth),
            _ => throw new UnresolvedOriginException(expression, $"不支持的脚本来源写法 {expression.Kind()}。")
        };

    private IReadOnlyList<ResolvedValue> ResolveSymbol(ExpressionSyntax expression, BindingScope scope, int depth)
    {
        var symbol = model.SymbolOf(expression)
                     ?? throw new UnresolvedOriginException(expression, "符号无法解析。");
        if (scope.Find(symbol) is { } binding)
        {
            return ResolveBinding(expression, binding, depth);
        }

        switch (symbol)
        {
            case IMethodSymbol method:
                return [new ResolvedValue(method, BenchmarkSourceModel.KeyOf(method), expression, IsLiteral: false)];
            case IPropertySymbol property when registry.Providers.Any(item => item.RecordType == property.ContainingType.Name):
                throw new UnresolvedOriginException(expression, "Catalog property requires an explicit receiver.");
            case IPropertySymbol property when Declaration<PropertyDeclarationSyntax>(property) is { } declaration &&
                                               (declaration.ExpressionBody?.Expression ?? declaration.Initializer?.Value) is { } value:
                return Resolve(value, scope, depth);
            case IFieldSymbol { Name: nameof(string.Empty), ContainingType.SpecialType: SpecialType.System_String }:
                return [new ResolvedValue(string.Empty, "string.Empty", expression, IsLiteral: false)];
            case IFieldSymbol or ILocalSymbol:
                return ResolveAssignments(symbol, expression, scope, depth);
            default:
                throw new UnresolvedOriginException(expression, $"无法追踪 {symbol.Kind} {symbol.Name}。");
        }
    }

    public IReadOnlyList<ResolvedValue> ResolveBinding(ExpressionSyntax use, Binding binding, int depth) =>
        binding.Expression is { } value
            ? Resolve(value, binding.Scope, depth)
            : [new ResolvedValue(binding.Constant, $"{BenchmarkSourceModel.MemberName(use)}#default", use, IsLiteral: false)];

    /// <summary>变量的全部赋值；占位空串仅在证明同接收者读取前已被无条件覆盖时忽略。</summary>
    private List<ResolvedValue> ResolveAssignments(ISymbol symbol, ExpressionSyntax use, BindingScope scope, int depth)
    {
        var assigned = FieldInitializationProof.FilterProvenPlaceholder(model, symbol, use, AssignedValues(symbol, use));
        return [.. assigned.SelectMany(item => Resolve(item, scope, depth))];
    }

    public IReadOnlyList<ExpressionSyntax> AssignedValues(ISymbol symbol, SyntaxNode use)
    {
        var declarator = Declaration<VariableDeclaratorSyntax>(symbol)
                         ?? throw new UnresolvedOriginException(use, $"变量 {symbol.Name} 没有可追踪的声明。");
        var result = new List<ExpressionSyntax>();
        if (declarator.Initializer is { } initializer)
        {
            result.Add(initializer.Value);
        }

        foreach (var name in model.ReferencesTo(symbol))
        {
            ExpressionSyntax target = name.Parent is MemberAccessExpressionSyntax member && member.Name == name ? member : name;
            switch (target.Parent)
            {
                case AssignmentExpressionSyntax assignment when assignment.Left == target:
                    if (!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))
                    {
                        throw new UnresolvedOriginException(assignment, $"变量 {symbol.Name} 使用复合赋值。");
                    }

                    result.Add(assignment.Right);
                    break;
                case ArgumentSyntax argument when !argument.RefKindKeyword.IsKind(SyntaxKind.None) ||
                                                  (argument.Parent is TupleExpressionSyntax { Parent: AssignmentExpressionSyntax deconstruction } tuple &&
                                                   deconstruction.Left == tuple):
                    throw new UnresolvedOriginException(argument, $"变量 {symbol.Name} 经 ref/out 或解构写入。");
            }
        }

        return result.Count > 0
            ? result
            : throw new UnresolvedOriginException(use, $"变量 {symbol.Name} 没有赋值。");
    }

    private IReadOnlyList<ResolvedValue> ResolveInvocation(InvocationExpressionSyntax invocation, BindingScope scope, int depth)
    {
        if (model.SymbolOf(invocation) is not IMethodSymbol method)
        {
            throw new UnresolvedOriginException(invocation, "调用目标无法解析。");
        }

        if (method.MethodKind == MethodKind.DelegateInvoke)
        {
            var results = new List<ResolvedValue>();
            foreach (var target in Resolve(invocation.Expression, scope, depth))
            {
                results.AddRange(target.Value is IMethodSymbol group
                    ? ResolveCall(group, invocation, scope, depth, positional: true)
                    : throw new UnresolvedOriginException(invocation, "委托目标不是方法组。"));
            }

            return results;
        }

        if (method.ContainingType.ToDisplayString() == "System.IO.File" && method.Name == nameof(File.ReadAllText))
        {
            return ResolveFile(invocation.ArgumentList.Arguments[0].Expression, scope, depth);
        }

        return model.IsSource(method)
            ? ResolveCall(method.OriginalDefinition, invocation, scope, depth, positional: false)
            : throw new UnresolvedOriginException(invocation, $"不支持由外部方法 {method.ToDisplayString()} 产生脚本。");
    }

    private IReadOnlyList<ResolvedValue> ResolveCall(
        IMethodSymbol method, InvocationExpressionSyntax invocation, BindingScope scope, int depth, bool positional)
    {
        var call = BindCall(method, invocation, scope, positional);
        var closure = verifier.Verify(method);
        if (method.ReturnType.SpecialType == SpecialType.System_String && closure.Violations.Count == 0)
        {
            var generated = Generate(method, invocation, call, depth);
            var traceScope = new BindingScope(call);
            foreach (var parameter in method.Parameters)
            {
                var sampleKey = $"{BenchmarkSourceModel.KeyOf(method)}.{parameter.Name}";
                if (registry.Samples.TryGetValue(sampleKey, out var sample) && sample.Values.Count > 0)
                {
                    traceScope.Bind(parameter, new Binding(null, call, sample.Values[0]));
                }
            }
            // Coverage follows the returned value and the exact local builder, never content inclusion or
            // all literals in a pure member. Unsupported escapes fail before any coverage is registered.
            CoveredNodes.AddRange(new SourceDependencyTracer(model).TraceReturnedString(method, traceScope));
            return generated;
        }

        var returns = ReturnedExpressions(method);
        if (returns.Count == 0)
        {
            throw new UnresolvedOriginException(invocation,
                $"方法 {BenchmarkSourceModel.KeyOf(method)} 既非纯生成方法也没有可追踪的返回值：{string.Join("; ", closure.Violations.Take(3))}");
        }

        return [.. returns.SelectMany(item => Resolve(item, call, depth))];
    }

    /// <summary>以真实实参调用已证明无副作用的生成方法。</summary>
    private IReadOnlyList<ResolvedValue> Generate(
        IMethodSymbol method, InvocationExpressionSyntax invocation, BindingScope call, int depth)
    {
        IEnumerable<object?[]> rows = [[]];
        foreach (var parameter in method.Parameters)
        {
            var arguments = ArgumentValues(method, parameter, invocation, call, depth);
            rows = rows.SelectMany(_ => arguments, static (row, argument) => (object?[])[.. row, argument]);
        }

        SyntaxNode site = method.DeclaringSyntaxReferences[0].GetSyntax();
        var results = new List<ResolvedValue>();
        foreach (var row in rows)
        {
            var shown = string.Join(", ", row.Select(static item => item ?? "null"));
            var id = $"{site.SyntaxTree.FilePath}::{BenchmarkSourceModel.KeyOf(method)}({shown})@{BenchmarkSourceModel.Position(site)}";
            results.Add(new ResolvedValue(values.Generate(method, row, invocation), id, site, IsLiteral: false));
        }

        return results;
    }

    private IReadOnlyList<object?> ArgumentValues(
        IMethodSymbol method, IParameterSymbol parameter, InvocationExpressionSyntax invocation, BindingScope call, int depth)
    {
        var key = $"{BenchmarkSourceModel.KeyOf(method)}.{parameter.Name}";
        if (registry.Samples.TryGetValue(key, out var sample))
        {
            UsedRegistrations.Add($"sample:{key}");
            return [.. sample.Values];
        }

        var binding = call.Find(parameter)
                      ?? throw new UnresolvedOriginException(invocation, $"形参 {parameter.Name} 没有实参。");
        return [.. ResolveBinding(invocation, binding, depth).Select(static item => item.Value).Distinct()];
    }

    public BindingScope BindCall(IMethodSymbol method, InvocationExpressionSyntax invocation, BindingScope caller, bool positional = false)
    {
        var result = new BindingScope();
        var mapped = model.MapArguments(invocation.ArgumentList, method);
        foreach (var parameter in method.Parameters)
        {
            if (mapped.TryGetValue(parameter, out var argument))
            {
                result.Bind(parameter, new Binding(argument, caller));
            }
            else if (!positional && parameter.HasExplicitDefaultValue)
            {
                result.Bind(parameter, new Binding(null, caller, parameter.ExplicitDefaultValue));
            }
        }

        return result;
    }

    private IReadOnlyList<ResolvedValue> ResolveRecordProperty(
        MemberAccessExpressionSyntax use, IPropertySymbol property, BindingScope scope, int depth)
    {
        if (TryResolveExternalCorpusRecord(use) is { } external)
        {
            return [external];
        }

        var results = new List<ResolvedValue>();
        foreach (var row in new ScopeExpander(model, registry, this).Expand(use.Expression, scope, depth))
            results.AddRange(ReadReceiver(use.Expression, row, depth));
        return results;

        IReadOnlyList<ResolvedValue> ReadReceiver(ExpressionSyntax receiver, BindingScope context, int level)
        {
            if (level > MaxDepth) throw new UnresolvedOriginException(receiver, "Record receiver cycle.");
            var symbol = model.SymbolOf(receiver);
            if (symbol is not null && context.Find(symbol) is { Expression: { } bound } binding)
                return ReadReceiver(bound, binding.Scope, level + 1);
            if (symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } } lambdaParam)
                return ReadLambdaParameterReceiver(receiver, lambdaParam, context, level);
            if (receiver is BaseObjectCreationExpressionSyntax creation && model.SymbolOf(creation) is IMethodSymbol constructor &&
                SymbolEqualityComparer.Default.Equals(constructor.ContainingType.OriginalDefinition, property.ContainingType.OriginalDefinition))
            {
                var arguments = model.MapArguments(creation.ArgumentList, constructor)
                    .Where(item => item.Key.Name == property.Name).ToArray();
                return arguments.Length == 1 ? Resolve(arguments[0].Value, context, level + 1) :
                    throw new UnresolvedOriginException(receiver, "Record source argument is absent or ambiguous.");
            }
            if (symbol is ILocalSymbol or IFieldSymbol)
                return [.. AssignedValues(symbol, receiver).SelectMany(value => ReadReceiver(value, context, level + 1))];
            if (receiver is InvocationExpressionSyntax invocation && symbol is IMethodSymbol method && model.IsSource(method))
            {
                var call = BindCall(method, invocation, context);
                return [.. ReturnedExpressions(method).SelectMany(value => ReadReceiver(value, call, level + 1))];
            }
            throw new UnresolvedOriginException(receiver, "Record property has no exact receiver construction.");
        }

        IReadOnlyList<ResolvedValue> ReadLambdaParameterReceiver(
            ExpressionSyntax receiver, IParameterSymbol lambdaParam, BindingScope context, int level)
        {
            var lambda = receiver.Ancestors().OfType<LambdaExpressionSyntax>().FirstOrDefault(item =>
                item switch
                {
                    SimpleLambdaExpressionSyntax simple => SymbolEqualityComparer.Default.Equals(model.DeclaredSymbolOf(simple.Parameter), lambdaParam),
                    ParenthesizedLambdaExpressionSyntax paren => paren.ParameterList.Parameters.Any(p =>
                        SymbolEqualityComparer.Default.Equals(model.DeclaredSymbolOf(p), lambdaParam)),
                    _ => false
                });
            if (lambda?.Parent is not ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax hostCall } arg ||
                model.SymbolOf(hostCall) is not IMethodSymbol hostMethod || !model.IsSource(hostMethod))
                throw new UnresolvedOriginException(receiver, "Record property has no exact receiver construction.");

            var paramIndex = lambda is ParenthesizedLambdaExpressionSyntax pLambda
                ? pLambda.ParameterList.Parameters.IndexOf(p => SymbolEqualityComparer.Default.Equals(model.DeclaredSymbolOf(p), lambdaParam))
                : 0;
            var delegateParam = model.MapArguments(hostCall.ArgumentList, hostMethod)
                .FirstOrDefault(item => item.Value == arg.Expression).Key;
            if (delegateParam is null)
                throw new UnresolvedOriginException(receiver, "Record property has no exact receiver construction.");

            var hostScope = BindCall(hostMethod, hostCall, context);
            var resolved = new List<ResolvedValue>();
            foreach (var invoke in model.ReferencesTo(delegateParam)
                .Select(static r => r.Parent)
                .OfType<InvocationExpressionSyntax>())
            {
                if (paramIndex < invoke.ArgumentList.Arguments.Count)
                {
                    var passed = invoke.ArgumentList.Arguments[paramIndex].Expression;
                    foreach (var row in new ScopeExpander(model, registry, this).Expand(passed, hostScope, level + 1))
                        resolved.AddRange(ReadReceiver(passed, row, level + 1));
                }
            }

            return resolved.Count > 0
                ? resolved
                : throw new UnresolvedOriginException(receiver, "Record property has no exact receiver construction.");
        }
    }

    private ResolvedValue? TryResolveExternalCorpusRecord(MemberAccessExpressionSyntax use)
    {
        if (model.SymbolOf(use.Expression) is not ILocalSymbol local ||
            local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not ForEachStatementSyntax loop)
            return null;

        var collection = loop.Expression;
        if (model.SymbolOf(collection) is IFieldSymbol field)
        {
            var assigned = AssignedValues(field, collection)
                .Where(static expr => expr is not CollectionExpressionSyntax { Elements.Count: 0 })
                .ToArray();
            if (assigned.Length != 1) return null;
            collection = assigned[0];
        }

        if (collection is CollectionExpressionSyntax { Elements: [SpreadElementSyntax spread] })
            collection = spread.Expression;

        if (model.SymbolOf(collection) is not IPropertySymbol { Name: "SuccessCorpus" } corpusProp ||
            corpusProp.ContainingType.ToDisplayString() != "Old8Lang.Benchmarks.Benchmarks.Parser.ParserBenchmarkCorpus" ||
            corpusProp.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not { } propDecl ||
            !ExternalCorpusContracts.MatchesSource(propDecl, "Old8Lang.Benchmarks/Benchmarks/Parser/ParserBenchmarkCorpus.cs") ||
            !registry.ExternalCorpora.ContainsKey("ParserBenchmarkCorpus.LoadSuccessCorpusCore"))
            return null;

        UsedRegistrations.Add("external:ParserBenchmarkCorpus.LoadSuccessCorpusCore");
        return new ResolvedValue(ExternalCorpus, "external:ParserBenchmarkCorpus.LoadSuccessCorpusCore", use, IsLiteral: false);
    }

    private IReadOnlyList<ResolvedValue> ReadProvider(IPropertySymbol property, MemberAccessExpressionSyntax use, BindingScope scope)
    {
        var provider = registry.Providers.Single(item => item.RecordType == property.ContainingType.Name);
        UsedRegistrations.Add($"provider:{provider.RecordType}");
        ProvidedProperties.Add($"{provider.RecordType}.{property.Name}");
        var selections = new ProviderReceiverResolver(model, registry, this, values).Select(use.Expression, scope, provider.Entries);
        var results = new List<ResolvedValue>();
        foreach (var selected in selections)
        {
            var entry = selected.Entry;
            var proof = verifier.Verify(entry);
            if (proof.Violations.Count > 0)
                throw new UnresolvedOriginException(use, "Provider purity proof failed.");
            var tracer = new SourceDependencyTracer(model);
            var dependencies = tracer.Trace(entry);
            var providerRows = values.ReadProvider(entry, property.Name);
            var allProviderTexts = providerRows.Select(static item => item.Text).ToHashSet(StringComparer.Ordinal);
            foreach (var (name, text) in providerRows)
            {
                if (name != selected.Name &&
                    (property.Type.SpecialType == SpecialType.System_String || !IsAdditionalElement(name, selected.Name))) continue;
                // Matching is restricted to the actual returned source dependency slice of this entry.
                // Never substitute a catalog-wide site or cover dead/unselected constant literals.
                var sites = dependencies.OfType<LiteralExpressionSyntax>()
                    .Where(item => model.ConstantOf(item) is { HasValue: true, Value: string source } && source == text).ToArray();
                if (sites.Length == 1)
                {
                    var site = sites[0];
                    CoveredNodes.Add(site);
                    results.Add(new ResolvedValue(text,
                        $"{entry.ToDisplayString()}::{property.Name}/{name}@{BenchmarkSourceModel.Position(site)}", site, IsLiteral: true));
                }
                else if (sites.Length == 0 && tracer.SawDynamicString)
                {
                    foreach (var node in dependencies)
                    {
                        if (node is InterpolatedStringExpressionSyntax ||
                            (node is LiteralExpressionSyntax literal &&
                             (model.ConstantOf(literal) is not { HasValue: true, Value: string value } || !allProviderTexts.Contains(value))))
                        {
                            CoveredNodes.Add(node);
                        }
                    }

                    var site = entry.DeclaringSyntaxReferences[0].GetSyntax();
                    results.Add(new ResolvedValue(text,
                        $"{entry.ToDisplayString()}::{property.Name}/{name}@{BenchmarkSourceModel.Position(site)}", site, IsLiteral: false));
                }
                else
                {
                    throw new UnresolvedOriginException(use, $"Provider {entry.Name}/{name} has no unique returned source expression ({sites.Length}).");
                }
            }
        }
        return results;
    }

    private static bool IsAdditionalElement(string name, string recordName)
    {
        var prefix = recordName + "[";
        return name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(']') &&
            int.TryParse(name.AsSpan(prefix.Length, name.Length - prefix.Length - 1),
                System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index) && index >= 0;
    }

    private IReadOnlyList<ResolvedValue> ResolveFile(ExpressionSyntax path, BindingScope scope, int depth)
    {
        var association = ExternalCorpusContracts.Association(model, path);
        if (association is not null && registry.ExternalCorpora.ContainsKey(association))
        {
            UsedRegistrations.Add($"external:{association}");
            return [new ResolvedValue(ExternalCorpus, $"external:{association}", path, IsLiteral: false)];
        }

        var paths = new ScriptPathResolver(model, this);
        var written = paths.WrittenContents(path);
        if (written.Count > 0)
        {
            return [.. written.SelectMany(item => Resolve(item.Contents, item.Scope, depth))];
        }

        var names = paths.Tails(path, scope, depth);
        return [.. names.Select(name => new ResolvedValue(
            TestDataName(name) is { } fileName && values.ReadTestData(fileName) is { } text
                ? text
                : throw new UnresolvedOriginException(path, $"读取的脚本文件无法定位：{name ?? "未知路径"}。"),
            $"TestData/{TestDataName(name)}", path, IsLiteral: false))];
    }

    private static string? TestDataName(string? path)
    {
        if (path is null) return null;
        const string prefix = "@base/TestData/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var name = path[prefix.Length..];
        return name.EndsWith(".old8", StringComparison.Ordinal) && !name.Contains('/') && !name.Contains('\\') &&
            name is not "." and not ".." ? name : null;
    }

    private static List<ExpressionSyntax> ReturnedExpressions(IMethodSymbol method)
    {
        var declaration = Declaration<BaseMethodDeclarationSyntax>(method);
        if (declaration?.ExpressionBody is { } arrow)
        {
            return [arrow.Expression];
        }

        return declaration?.Body is { } body
            ? [.. body.DescendantNodes(static node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                .OfType<ReturnStatementSyntax>().Select(static item => item.Expression).OfType<ExpressionSyntax>()]
            : [];
    }

    private ResolvedValue FromConstant(ExpressionSyntax expression, object? value)
    {
        ExpressionSyntax site = expression;
        for (var depth = 0; depth < MaxDepth; depth++)
        {
            if (model.SymbolOf(site) is { } symbol and (IFieldSymbol { IsConst: true } or ILocalSymbol { IsConst: true }) &&
                Declaration<VariableDeclaratorSyntax>(symbol)?.Initializer?.Value is { } initializer)
            {
                site = initializer;
                continue;
            }

            break;
        }

        CoveredNodes.Add(site);
        var name = site.Parent switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left.ToString(),
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } => declarator.Identifier.ValueText,
            _ => "literal"
        };
        var id = $"{site.SyntaxTree.FilePath}::{BenchmarkSourceModel.MemberName(site)}#{name}";
        return new ResolvedValue(value, $"{id}@{BenchmarkSourceModel.Position(site)}", site, IsLiteral: true);
    }

    internal static T? Declaration<T>(ISymbol symbol) where T : SyntaxNode =>
        symbol.DeclaringSyntaxReferences.Select(static item => item.GetSyntax()).OfType<T>().FirstOrDefault();
}
