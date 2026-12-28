using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>
/// 把表达式里的自由变量展开为全部可能取值行。同一调用点、foreach 元素或记录构造的多个值作为一行一起绑定，
/// 因此（工作者数, 每工作者消息数）等成对参数保持真实组合，不做笛卡尔积。
/// </summary>
internal sealed class ScopeExpander(BenchmarkSourceModel model, ScriptRegistry registry, ScriptOriginResolver resolver)
{
    public IReadOnlyList<BindingScope> Expand(ExpressionSyntax expression, BindingScope scope, int depth)
    {
        IReadOnlyList<BindingScope> rows = [scope];
        foreach (var source in FreeSources(expression, scope))
        {
            rows = [.. rows.SelectMany(row => source.Key switch
            {
                IMethodSymbol method => CallRows(method, expression, row),
                _ => throw new UnresolvedOriginException(expression, "未知的取值来源。")
            })];
        }

        foreach (var loop in FreeLoops(expression, scope))
        {
            rows = [.. rows.SelectMany(row => LoopRows(loop, row, depth))];
        }

        return rows;
    }

    /// <summary>逐元素列出集合表达式；展开项或运行期集合视为无法证明。</summary>
    private IReadOnlyList<(ExpressionSyntax Element, BindingScope Scope)> Elements(
        ExpressionSyntax expression, BindingScope scope, int depth)
    {
        if (depth > 16)
        {
            throw new UnresolvedOriginException(expression, "集合来源追踪层数过深。");
        }

        IEnumerable<ExpressionSyntax>? items = expression switch
        {
            ImplicitArrayCreationExpressionSyntax array => array.Initializer.Expressions,
            ArrayCreationExpressionSyntax { Initializer: { } initializer } => initializer.Expressions,
            InitializerExpressionSyntax initializer => initializer.Expressions,
            CollectionExpressionSyntax collection when collection.Elements.All(static item => item is ExpressionElementSyntax) =>
                collection.Elements.Cast<ExpressionElementSyntax>().Select(static item => item.Expression),
            _ => null
        };
        if (items is not null)
        {
            return [.. items.Select(item => (item, scope))];
        }

        if (expression is CastExpressionSyntax cast)
        {
            return Elements(cast.Expression, scope, depth + 1);
        }

        var symbol = model.SymbolOf(expression);
        if (symbol is IParameterSymbol && scope.Find(symbol) is { Expression: { } bound } binding)
        {
            return Elements(bound, binding.Scope, depth + 1);
        }

        if (symbol is not (ILocalSymbol or IFieldSymbol))
        {
            throw new UnresolvedOriginException(expression, "foreach 的集合无法静态枚举。");
        }

        return [.. resolver.AssignedValues(symbol, expression).SelectMany(item => Elements(item, scope, depth + 1))];
    }

    private IEnumerable<BindingScope> LoopRows(CommonForEachStatementSyntax loop, BindingScope scope, int depth)
    {
        foreach (var collection in Expand(loop.Expression, scope, depth + 1))
        {
            foreach (var (element, elementScope) in Elements(loop.Expression, collection, depth: 0))
            {
                var row = new BindingScope(collection);
                if (loop is ForEachStatementSyntax simple)
                {
                    row.Bind(model.DeclaredSymbolOf(simple)!, new Binding(element, elementScope));
                }
                else
                {
                    BindTuple((ForEachVariableStatementSyntax)loop, element, elementScope, row);
                }

                yield return row;
            }
        }
    }

    private void BindTuple(ForEachVariableStatementSyntax loop, ExpressionSyntax element, BindingScope scope, BindingScope row)
    {
        if (loop.Variable is not DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax names } ||
            element is not TupleExpressionSyntax tuple || tuple.Arguments.Count != names.Variables.Count)
        {
            throw new UnresolvedOriginException(loop, "解构 foreach 的元素不是等长元组字面量。");
        }

        for (var index = 0; index < names.Variables.Count; index++)
        {
            if (names.Variables[index] is SingleVariableDesignationSyntax name)
            {
                row.Bind(model.DeclaredSymbolOf(name)!, new Binding(tuple.Arguments[index].Expression, scope));
            }
        }
    }

    private List<BindingScope> CallRows(IMethodSymbol method, ExpressionSyntax use, BindingScope scope)
    {
        var rows = new List<BindingScope>();
        var key = BenchmarkSourceModel.KeyOf(method);
        foreach (var reference in model.ReferencesTo(method))
        {
            ExpressionSyntax target = reference.Parent is MemberAccessExpressionSyntax member && member.Name == reference
                ? member
                : reference;
            if (target.Parent is not InvocationExpressionSyntax invocation || invocation.Expression != target)
            {
                if (reference.Ancestors().OfType<InvocationExpressionSyntax>().Any(static item =>
                        item.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" }))
                {
                    continue;
                }

                if (target.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax selectCall } selectInvocation } &&
                    model.SymbolOf(selectInvocation) is IMethodSymbol { Name: "Select" } selectMethod &&
                    selectMethod.ContainingType.ToDisplayString() == "System.Linq.Enumerable" &&
                    method.Parameters.Length == 1)
                {
                    foreach (var (element, elementScope) in Elements(selectCall.Expression, new BindingScope(), depth: 0))
                    {
                        var selectRow = new BindingScope(scope);
                        selectRow.Bind(method.Parameters[0], new Binding(element, elementScope));
                        rows.Add(selectRow);
                    }

                    continue;
                }

                throw new UnresolvedOriginException(use, $"方法 {key} 被当作委托传递，形参来源无法枚举。");
            }

            var call = resolver.BindCall(method, invocation, new BindingScope());
            var row = new BindingScope(scope);
            foreach (var parameter in method.Parameters)
            {
                if (call.Find(parameter) is { } binding)
                {
                    row.Bind(parameter, binding);
                }
            }

            rows.Add(row);
        }

        if (rows.Count > 0)
        {
            return rows;
        }

        if (!registry.UnusedWrappers.ContainsKey(key))
        {
            throw new UnresolvedOriginException(use, $"方法 {key} 没有调用方，且未登记。");
        }

        resolver.UsedRegistrations.Add($"unused:{key}");
        resolver.UnusedWrapperHit = true;
        return rows;
    }

    /// <summary>该记录类型的全部构造与 with 表达式。</summary>
    public static IEnumerable<ExpressionSyntax> CreationsOf(BenchmarkSourceModel model, INamedTypeSymbol record) =>
        model.Nodes<ExpressionSyntax>()
            .Where(static item => item is BaseObjectCreationExpressionSyntax or WithExpressionSyntax)
            .Where(item => SymbolEqualityComparer.Default.Equals(model.TypeOf(item)?.OriginalDefinition, record.OriginalDefinition));

    private IEnumerable<IGrouping<ISymbol, ISymbol>> FreeSources(ExpressionSyntax expression, BindingScope scope) =>
        FreeSymbols(expression, scope)
            .Where(IsMethodParameter)
            .GroupBy<ISymbol, ISymbol>(static item => item is IPropertySymbol ? item.ContainingType : item.ContainingSymbol,
                SymbolEqualityComparer.Default);

    private IEnumerable<CommonForEachStatementSyntax> FreeLoops(ExpressionSyntax expression, BindingScope scope) =>
        FreeSymbols(expression, scope)
            .OfType<ILocalSymbol>()
            .Select(static item => item.DeclaringSyntaxReferences[0].GetSyntax())
            .Select(static item => item as CommonForEachStatementSyntax ??
                                   (item is SingleVariableDesignationSyntax
                                       ? item.Ancestors().OfType<StatementSyntax>().FirstOrDefault() as ForEachVariableStatementSyntax
                                       : null))
            .OfType<CommonForEachStatementSyntax>()
            .Distinct();

    /// <summary>Include receivers: records must be resolved through actual receiver values, never all creations of a type.</summary>
    private IEnumerable<ISymbol> FreeSymbols(ExpressionSyntax expression, BindingScope scope) =>
        expression.DescendantNodesAndSelf(static node => node is not AnonymousFunctionExpressionSyntax)
            .OfType<IdentifierNameSyntax>().Select(model.SymbolOf).OfType<ISymbol>()
            .Where(item => item is IPropertySymbol or ILocalSymbol { IsConst: false } or IParameterSymbol && scope.Find(item) is null)
            .Distinct<ISymbol>(SymbolEqualityComparer.Default);

    private static bool IsMethodParameter(ISymbol symbol) =>
        symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.LocalFunction } };
}
