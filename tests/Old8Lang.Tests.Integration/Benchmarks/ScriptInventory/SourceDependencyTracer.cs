using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>Slice returned source values and local builder arguments; unrelated closure literals stay uncovered.</summary>
internal sealed class SourceDependencyTracer(BenchmarkSourceModel model)
{
    private readonly HashSet<SyntaxNode> _values = [];
    private readonly HashSet<SyntaxNode> _expressions = [];
    private readonly HashSet<ISymbol> _visited = new(SymbolEqualityComparer.Default);

    /// <summary>True when <see cref="Trace"/> observed dynamic string construction (interpolation, StringBuilder, Replace, or concatenation).</summary>
    public bool SawDynamicString { get; private set; }

    public IReadOnlyList<SyntaxNode> Trace(ISymbol entry)
    {
        VisitMember(entry);
        return [.. _values];
    }

    /// <summary>A string-result slice, with call arguments bound only when a returned value uses them.</summary>
    public IReadOnlyList<SyntaxNode> TraceReturnedString(IMethodSymbol entry, BindingScope entryScope)
    {
        var result = new HashSet<SyntaxNode>();
        var active = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        VisitReturns(entry, entryScope, 0);
        return [.. result];

        void VisitReturns(IMethodSymbol method, BindingScope scope, int depth)
        {
            if (depth > 32 || !active.Add(method))
                throw new UnresolvedOriginException(method.DeclaringSyntaxReferences[0].GetSyntax(), "Returned string dependency cycle.");
            try
            {
                var declaration = ScriptOriginResolver.Declaration<MethodDeclarationSyntax>(method)
                    ?? throw new UnresolvedOriginException(entry.DeclaringSyntaxReferences[0].GetSyntax(), "Unknown string-returning declaration.");
                if (declaration.ExpressionBody is { } arrow) VisitString(arrow.Expression, scope, depth + 1);
                else if (declaration.Body is { } block)
                {
                    var returned = block.DescendantNodes(static node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                        .OfType<ReturnStatementSyntax>().ToArray();
                    if (returned.Length != 1 || returned[0].Expression is not { } value)
                        throw new UnresolvedOriginException(block, "Returned string has ambiguous return paths.");
                    VisitString(value, scope, depth + 1);
                }
            }
            finally { active.Remove(method); }
        }

        void VisitString(ExpressionSyntax expression, BindingScope scope, int depth)
        {
            if (depth > 32) throw new UnresolvedOriginException(expression, "Returned string dependency depth exceeded.");
            var symbol = model.SymbolOf(expression);
            if (symbol is not null && scope.Find(symbol) is { } binding)
            {
                if (binding.Expression is { } bound) VisitString(bound, binding.Scope, depth + 1);
                return;
            }
            switch (expression)
            {
                case LiteralExpressionSyntax:
                    result.Add(expression);
                    return;
                case InterpolatedStringExpressionSyntax interpolated:
                    result.Add(expression);
                    foreach (var part in interpolated.Contents.OfType<InterpolationSyntax>())
                        if (model.TypeOf(part.Expression)?.SpecialType == SpecialType.System_String)
                            VisitString(part.Expression, scope, depth + 1);
                    return;
                case ParenthesizedExpressionSyntax wrapped:
                    VisitString(wrapped.Expression, scope, depth + 1);
                    return;
                case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression):
                    foreach (var operand in new[] { binary.Left, binary.Right })
                        if (model.TypeOf(operand)?.SpecialType == SpecialType.System_String) VisitString(operand, scope, depth + 1);
                    return;
                case ConditionalExpressionSyntax conditional:
                    if (TryEvalBool(conditional.Condition, scope) is not { } chosen)
                        throw new UnresolvedOriginException(conditional, "Returned string condition is not proven.");
                    VisitString(chosen ? conditional.WhenTrue : conditional.WhenFalse, scope, depth + 1);
                    return;
                case InvocationExpressionSyntax invocation when symbol is IMethodSymbol method:
                    if (method.ContainingType.ToDisplayString() == "System.Text.StringBuilder" && method.Name == "ToString" &&
                        invocation.Expression is MemberAccessExpressionSyntax receiver && invocation.ArgumentList.Arguments.Count == 0)
                    {
                        VisitBuilder(receiver.Expression, scope, invocation, depth + 1);
                        return;
                    }
                    if (method.ContainingType.SpecialType == SpecialType.System_String && method.Name is "Join" or "Concat")
                    {
                        foreach (var argument in invocation.ArgumentList.Arguments)
                        {
                            var argType = model.TypeOf(argument.Expression);
                            if (argType?.SpecialType == SpecialType.System_String)
                                VisitString(argument.Expression, scope, depth + 1);
                            else if (IsStringEnumerable(argType))
                                VisitStringCollection(argument.Expression, scope, invocation, depth + 1);
                            else if (!model.ConstantOf(argument.Expression).HasValue)
                                throw new UnresolvedOriginException(argument.Expression, "Unsupported string.Join/Concat argument.");
                        }
                        return;
                    }
                    if (model.IsSource(method) && method.ReturnType.SpecialType == SpecialType.System_String)
                    {
                        var call = new BindingScope();
                        foreach (var (parameter, argument) in model.MapArguments(invocation.ArgumentList, method))
                            call.Bind(parameter, new Binding(argument, scope));
                        VisitReturns(method, call, depth + 1);
                        return;
                    }
                    break;
            }
            if (symbol is ILocalSymbol or IFieldSymbol { IsConst: true })
            {
                if (!active.Add(symbol)) throw new UnresolvedOriginException(expression, "Returned string alias cycle.");
                try
                {
                    var declaration = ScriptOriginResolver.Declaration<VariableDeclaratorSyntax>(symbol);
                    if (declaration?.Initializer is null)
                        throw new UnresolvedOriginException(expression, "Returned string has no proven initializer.");
                    if (declaration?.Initializer is { } initializer) VisitString(initializer.Value, scope, depth + 1);
                    foreach (var reference in model.ReferencesTo(symbol))
                        if (reference.Parent is AssignmentExpressionSyntax assignment && assignment.Left == reference)
                        {
                            if (!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
                                reference.Ancestors().Any(static node => node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                                throw new UnresolvedOriginException(assignment, "Ambiguous returned string mutation.");
                            if (reference.SpanStart >= expression.SpanStart) continue;
                            VisitString(assignment.Right, scope, depth + 1);
                        }
                    return;
                }
                finally { active.Remove(symbol); }
            }
            if (model.ConstantOf(expression).HasValue) return;
            throw new UnresolvedOriginException(expression, "Returned string dependency is not proven.");
        }

        void VisitBuilder(ExpressionSyntax expression, BindingScope scope, InvocationExpressionSyntax returned, int depth)
        {
            if (depth > 32) throw new UnresolvedOriginException(expression, "Returned builder alias cycle.");
            if (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax fluent } chained &&
                model.SymbolOf(chained) is IMethodSymbol fluentTarget &&
                fluentTarget.ContainingType.ToDisplayString() == "System.Text.StringBuilder" &&
                fluentTarget.Name is "Append" or "AppendLine" or "AppendFormat" or "Insert")
            {
                VisitBuilder(fluent.Expression, scope, returned, depth + 1);
                foreach (var argument in chained.ArgumentList.Arguments)
                    if (model.TypeOf(argument.Expression)?.SpecialType == SpecialType.System_String)
                        VisitString(argument.Expression, scope, depth + 1);
                return;
            }
            if (expression is BaseObjectCreationExpressionSyntax creation &&
                model.TypeOf(creation)?.ToDisplayString() == "System.Text.StringBuilder")
            {
                if (creation.ArgumentList is { } arguments)
                    foreach (var argument in arguments.Arguments)
                        if (model.TypeOf(argument.Expression)?.SpecialType == SpecialType.System_String)
                            VisitString(argument.Expression, scope, depth + 1);
                return;
            }
            var symbol = model.SymbolOf(expression);
            if (symbol is not ILocalSymbol local || !active.Add(local))
                throw new UnresolvedOriginException(expression, "Returned builder must have an exact local receiver.");
            try
            {
                var declaration = ScriptOriginResolver.Declaration<VariableDeclaratorSyntax>(local);
                if (declaration?.Initializer is not { } initializer)
                    throw new UnresolvedOriginException(expression, "Returned builder has no initializer.");
                VisitBuilder(initializer.Value, scope, returned, depth + 1);
                foreach (var reference in model.ReferencesTo(local))
                {
                    if (reference.SpanStart >= returned.SpanStart) continue;
                    if (reference.Ancestors().Any(static node => node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                        throw new UnresolvedOriginException(reference, "Returned builder escapes into an unproven closure.");
                    if (reference.Parent is MemberAccessExpressionSyntax lengthAccess && lengthAccess.Expression == reference &&
                        model.SymbolOf(lengthAccess) is IPropertySymbol { Name: "Length" } prop &&
                        prop.ContainingType.ToDisplayString() == "System.Text.StringBuilder" &&
                        lengthAccess.Parent is not AssignmentExpressionSyntax)
                        continue;
                    if (reference.Parent is not MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax mutation } access ||
                        access.Expression != reference || model.SymbolOf(mutation) is not IMethodSymbol target ||
                        target.ContainingType.ToDisplayString() != "System.Text.StringBuilder")
                        throw new UnresolvedOriginException(reference, "Returned builder escaped or has an unsupported mutation.");
                    if (target.Name == "ToString" && mutation.ArgumentList.Arguments.Count == 0) continue;
                    if (target.Name is not ("Append" or "AppendLine" or "AppendFormat" or "Insert"))
                        throw new UnresolvedOriginException(reference, "Returned builder escaped or has an unsupported mutation.");
                    var current = mutation;
                    while (true)
                    {
                        foreach (var argument in current.ArgumentList.Arguments)
                            if (model.TypeOf(argument.Expression)?.SpecialType == SpecialType.System_String)
                                VisitString(argument.Expression, scope, depth + 1);
                        if (current.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax next } nextAccess &&
                            nextAccess.Expression == current && model.SymbolOf(next) is IMethodSymbol nextTarget &&
                            nextTarget.ContainingType.ToDisplayString() == "System.Text.StringBuilder" &&
                            nextTarget.Name is "Append" or "AppendLine" or "AppendFormat" or "Insert")
                        {
                            current = next;
                            continue;
                        }
                        break;
                    }
                }
            }
            finally { active.Remove(local); }
        }

        void VisitStringCollection(ExpressionSyntax expression, BindingScope scope, InvocationExpressionSyntax returned, int depth)
        {
            if (depth > 32) throw new UnresolvedOriginException(expression, "Returned string collection cycle.");
            switch (expression)
            {
                case CollectionExpressionSyntax collection when collection.Elements.All(static item => item is ExpressionElementSyntax):
                    foreach (var item in collection.Elements.Cast<ExpressionElementSyntax>())
                        VisitString(item.Expression, scope, depth + 1);
                    return;
                case ImplicitArrayCreationExpressionSyntax array:
                    foreach (var item in array.Initializer.Expressions) VisitString(item, scope, depth + 1);
                    return;
                case ArrayCreationExpressionSyntax { Initializer: { } arrayInit }:
                    foreach (var item in arrayInit.Expressions) VisitString(item, scope, depth + 1);
                    return;
                case BaseObjectCreationExpressionSyntax creation when IsStringEnumerable(model.TypeOf(creation)):
                    if (creation.Initializer is { } init)
                        foreach (var item in init.Expressions) VisitString(item, scope, depth + 1);
                    return;
            }
            var symbol = model.SymbolOf(expression);
            if (symbol is not ILocalSymbol local || !active.Add(local))
                throw new UnresolvedOriginException(expression, "Returned string collection must have an exact local receiver.");
            try
            {
                var declaration = ScriptOriginResolver.Declaration<VariableDeclaratorSyntax>(local);
                if (declaration?.Initializer is not { } initializer)
                    throw new UnresolvedOriginException(expression, "Returned string collection has no initializer.");
                VisitStringCollection(initializer.Value, scope, returned, depth + 1);
                foreach (var reference in model.ReferencesTo(local))
                {
                    if (reference.SpanStart >= returned.SpanStart) continue;
                    if (reference.Ancestors().Any(static node => node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                        throw new UnresolvedOriginException(reference, "Returned string collection escapes into an unproven closure.");
                    if (reference.Parent is MemberAccessExpressionSyntax countAccess && countAccess.Expression == reference &&
                        model.SymbolOf(countAccess) is IPropertySymbol { Name: "Count" or "Length" })
                        continue;
                    if (reference.Parent is not MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax mutation } access ||
                        access.Expression != reference || model.SymbolOf(mutation) is not IMethodSymbol target ||
                        target.Name is not ("Add" or "AddRange" or "Insert"))
                        throw new UnresolvedOriginException(reference, "Returned string collection escaped or has an unsupported mutation.");
                    foreach (var argument in mutation.ArgumentList.Arguments)
                    {
                        var argType = model.TypeOf(argument.Expression);
                        if (argType?.SpecialType == SpecialType.System_String)
                            VisitString(argument.Expression, scope, depth + 1);
                        else if (IsStringEnumerable(argType))
                            VisitStringCollection(argument.Expression, scope, returned, depth + 1);
                    }
                }
            }
            finally { active.Remove(local); }
        }

        bool? TryEvalBool(ExpressionSyntax expression, BindingScope scope)
        {
            if (model.ConstantOf(expression) is { HasValue: true, Value: bool constant }) return constant;
            if (expression is ParenthesizedExpressionSyntax wrapped) return TryEvalBool(wrapped.Expression, scope);
            if (expression is PrefixUnaryExpressionSyntax unary && unary.IsKind(SyntaxKind.LogicalNotExpression) &&
                TryEvalBool(unary.Operand, scope) is { } negated) return !negated;
            if (expression is BinaryExpressionSyntax binary &&
                (binary.IsKind(SyntaxKind.EqualsExpression) || binary.IsKind(SyntaxKind.NotEqualsExpression)) &&
                TryEvalConstant(binary.Left, scope, out var left) &&
                TryEvalConstant(binary.Right, scope, out var right))
            {
                var eq = Equals(left, right);
                return binary.IsKind(SyntaxKind.EqualsExpression) ? eq : !eq;
            }
            if (model.SymbolOf(expression) is { } sym && scope.Find(sym) is { } binding)
            {
                if (binding.Expression is { } bound) return TryEvalBool(bound, binding.Scope);
                if (binding.Constant is bool defaultBool) return defaultBool;
            }
            return null;
        }

        bool TryEvalConstant(ExpressionSyntax expression, BindingScope scope, out object? value)
        {
            if (model.ConstantOf(expression) is { HasValue: true, Value: var constant })
            {
                value = constant;
                return true;
            }
            if (expression is ParenthesizedExpressionSyntax wrapped)
                return TryEvalConstant(wrapped.Expression, scope, out value);
            if (model.SymbolOf(expression) is { } sym && scope.Find(sym) is { } binding)
            {
                if (binding.Expression is { } bound) return TryEvalConstant(bound, binding.Scope, out value);
                value = binding.Constant;
                return true;
            }
            value = null;
            return false;
        }

        static bool IsStringEnumerable(ITypeSymbol? type) => type switch
        {
            IArrayTypeSymbol array => array.ElementType.SpecialType == SpecialType.System_String,
            INamedTypeSymbol { TypeArguments: [var element] } => element.SpecialType == SpecialType.System_String,
            _ => false
        };
    }

    private void VisitMember(ISymbol member)
    {
        if (!_visited.Add(member)) return;
        foreach (var reference in member.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax();
            switch (declaration)
            {
                case VariableDeclaratorSyntax { Initializer.Value: { } value }: Visit(value); break;
                case ForEachStatementSyntax loop: Visit(loop.Expression); break;
                case PropertyDeclarationSyntax property:
                    if (property.ExpressionBody is { } body) Visit(body.Expression);
                    if (property.Initializer is { } initializer) Visit(initializer.Value);
                    break;
                case MethodDeclarationSyntax method:
                    if (method.ExpressionBody is { } arrow) Visit(arrow.Expression);
                    if (method.Body is { } block)
                    {
                        foreach (var result in block.DescendantNodes(static node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
                        {
                            if (result is ReturnStatementSyntax { Expression: { } returned }) Visit(returned);
                            if (result is YieldStatementSyntax { Expression: { } yielded }) Visit(yielded);
                        }
                    }
                    break;
            }
        }
    }

    private void VisitNode(SyntaxNode node)
    {
        if (node is AnonymousFunctionExpressionSyntax) return;
        if (node is ExpressionSyntax expression) Visit(expression);
        else foreach (var child in node.ChildNodes()) VisitNode(child);
    }

    private void Visit(ExpressionSyntax expression)
    {
        if (!_expressions.Add(expression)) return;
        if (expression is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax)
        {
            _values.Add(expression);
            if (expression is InterpolatedStringExpressionSyntax interpolated)
            {
                SawDynamicString = true;
                foreach (var interpolation in interpolated.Contents.OfType<InterpolationSyntax>())
                    Visit(interpolation.Expression);
            }
            return;
        }
        if (expression is AnonymousFunctionExpressionSyntax) return;
        if (expression is InvocationExpressionSyntax invoked && model.SymbolOf(invoked) is IMethodSymbol invokedMethod &&
            ((invokedMethod.ContainingType.SpecialType == SpecialType.System_String && invokedMethod.Name is "Replace" or "Join" or "Concat" or "Format") ||
             invokedMethod.ContainingType.ToDisplayString() == "System.Text.StringBuilder"))
        {
            SawDynamicString = true;
        }
        if (expression is BinaryExpressionSyntax addExpr && addExpr.IsKind(SyntaxKind.AddExpression) &&
            model.TypeOf(addExpr)?.SpecialType == SpecialType.System_String)
        {
            SawDynamicString = true;
        }
        if (model.SymbolOf(expression) is { } symbol && model.IsSource(symbol))
        {
            VisitMember(symbol);
            if (symbol is ILocalSymbol or IFieldSymbol)
            {
                foreach (var reference in model.ReferencesTo(symbol))
                {
                    if (reference.Parent is AssignmentExpressionSyntax assignment && assignment.Left == reference)
                        Visit(assignment.Right);
                    // A returned local builder's mutations contribute their arguments, not entire methods.
                    if (reference.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax invocation } access &&
                        access.Expression == reference && model.SymbolOf(invocation) is IMethodSymbol target &&
                        ((target.ContainingType.ToDisplayString() == "System.Text.StringBuilder" &&
                          target.Name is "Append" or "AppendLine" or "AppendFormat" or "Insert") ||
                         target.Name is "Add" or "AddRange" or "Insert"))
                        foreach (var argument in invocation.ArgumentList.Arguments) Visit(argument.Expression);
                }
            }
        }
        foreach (var child in expression.ChildNodes())
        {
            if (child is ExpressionSyntax value) Visit(value);
            else if (child is ArgumentListSyntax arguments)
                foreach (var argument in arguments.Arguments) Visit(argument.Expression);
            else VisitNode(child);
        }
    }
}
