using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>Find the actual catalog entry through the receiver, never through its record type alone.</summary>
internal sealed record ProviderSelection(ISymbol Entry, string Name);

internal sealed class ProviderReceiverResolver(
    BenchmarkSourceModel model, ScriptRegistry registry, ScriptOriginResolver resolver, IScriptValueSource values)
{
    public IReadOnlyList<ProviderSelection> Select(ExpressionSyntax receiver, BindingScope scope, IReadOnlyList<string> entries) =>
        [.. Walk(receiver, scope, entries, 0).DistinctBy(static item => (item.Entry, item.Name))];

    private IReadOnlyList<ProviderSelection> Walk(ExpressionSyntax expression, BindingScope scope, IReadOnlyList<string> entries, int depth)
    {
        if (depth > 24) throw new UnresolvedOriginException(expression, "Catalog receiver cycle.");
        if (expression is ParenthesizedExpressionSyntax wrapped)
            return Walk(wrapped.Expression, scope, entries, depth + 1);
        if (expression is PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed)
            return Walk(suppressed.Operand, scope, entries, depth + 1);
        if (expression is CollectionExpressionSyntax { Elements: [SpreadElementSyntax spread] })
            return Walk(spread.Expression, scope, entries, depth + 1);
        if (expression is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } coalesce)
        {
            var (left, canBeNull) = WalkNullable(coalesce.Left, scope, entries, depth + 1);
            return canBeNull ? [.. left, .. Walk(coalesce.Right, scope, entries, depth + 1)] : left;
        }

        var symbol = model.SymbolOf(expression);
        if (symbol is not null && scope.Find(symbol) is { Expression: { } bound } binding)
            return Walk(bound, binding.Scope, entries, depth + 1);
        if (symbol is IMethodSymbol or IPropertySymbol &&
            entries.Contains($"{symbol.ContainingType.Name}.{symbol.Name}", StringComparer.Ordinal))
            return ReadCatalogEntry(symbol, expression, entries);
        if (symbol is ILocalSymbol local && local.DeclaringSyntaxReferences[0].GetSyntax() is ForEachStatementSyntax loop)
            return Walk(loop.Expression, scope, entries, depth + 1);
        if (symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } } lambdaParam)
        {
            var source = SelectSourceForLambdaParameter(expression, lambdaParam);
            if (source is not null) return Walk(source, scope, entries, depth + 1);
        }
        if (symbol is ILocalSymbol or IFieldSymbol)
        {
            var assigned = resolver.AssignedValues(symbol, expression);
            // A null-forgiving field initializer is a placeholder only when one real assignment exists.
            var actual = assigned.Where(item => !IsNullPlaceholder(item)).ToArray();
            var nullPlaceholders = assigned.Count - actual.Length;
            if (symbol is ILocalSymbol localVar && actual.Length > 1 &&
                actual.Skip(1).All(item => IsSelfFilterAssignment(localVar, item)))
            {
                actual = [actual[0]];
            }
            if (actual.Length != 1 || nullPlaceholders > 1 ||
                (nullPlaceholders > 0 && symbol is not IFieldSymbol))
                throw new UnresolvedOriginException(expression, "Catalog receiver has ambiguous initialization.");
            return Walk(actual[0], scope, entries, depth + 1);
        }
        if (expression is MemberAccessExpressionSyntax member && symbol is IPropertySymbol { Name: "Probe" })
            return Walk(member.Expression, scope, entries, depth + 1);
        if (expression is MemberAccessExpressionSyntax recordMember && symbol is IPropertySymbol recordProperty &&
            recordProperty.ContainingType.IsRecord)
        {
            var (rows, canBeNull) = WalkRecordPropertyNullable(recordMember.Expression, recordProperty, scope, entries, depth + 1);
            if (canBeNull) throw new UnresolvedOriginException(expression, "Catalog record property may be null.");
            return rows;
        }
        // Apply operators in receiver order before associating any source with a consumer.
        if (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax call } &&
            symbol is IMethodSymbol method && method.ContainingType.ToDisplayString() == "System.Linq.Enumerable" &&
            method.ReducedFrom is not null && method.Name is "ToArray" or "ToList" or "Where" or "Single" or "First" or "FirstOrDefault")
        {
            var rows = Walk(call.Expression, scope, entries, depth + 1);
            var arguments = ((InvocationExpressionSyntax)expression).ArgumentList.Arguments;
            if (method.Name is "ToArray" or "ToList")
            {
                if (arguments.Count != 0) throw new UnresolvedOriginException(expression, "Unsupported catalog materialization.");
                return rows;
            }
            if (arguments.Count == 1)
            {
                var predicate = arguments[0].Expression;
                if (method.Name == "Where" && IsNullableFilterGuard(predicate, scope)) return rows;
                if (method.Name == "Single" && IsParamsSourceNameMatch(predicate)) return rows;
                if (method.Name == "FirstOrDefault" && IsRuntimeKeyLookup(predicate)) return rows;
                rows = [.. rows.Where(row => Predicate(predicate, row.Name, scope))];
            }
            else if (arguments.Count != 0 || method.Name == "Where")
                throw new UnresolvedOriginException(expression, "Unsupported catalog predicate overload.");
            return method.Name switch
            {
                "Where" => rows,
                "Single" when rows.Count == 1 => rows,
                "First" or "FirstOrDefault" when rows.Count > 0 => [rows[0]],
                _ => throw new UnresolvedOriginException(expression, "Catalog selection cardinality is not proven.")
            };
        }
        if (expression is InvocationExpressionSyntax invocation && symbol is IMethodSymbol factory && model.IsSource(factory))
        {
            var declaration = ScriptOriginResolver.Declaration<MethodDeclarationSyntax>(factory);
            var returned = declaration?.ExpressionBody?.Expression;
            if (returned is null && declaration?.Body is { Statements.Count: 1 } body &&
                body.Statements[0] is ReturnStatementSyntax result) returned = result.Expression;
            if (returned is null) throw new UnresolvedOriginException(expression, "Catalog factory has no single proven return.");
            return Walk(returned, resolver.BindCall(factory, invocation, scope), entries, depth + 1);
        }
        if (symbol is IParameterSymbol parameter && parameter.ContainingSymbol is IMethodSymbol owner)
        {
            var results = new List<ProviderSelection>();
            foreach (var reference in model.ReferencesTo(owner))
            {
                var callerInvocation = reference.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault(call =>
                    SymbolEqualityComparer.Default.Equals(model.SymbolOf(call)?.OriginalDefinition, owner.OriginalDefinition));
                if (callerInvocation is null || !model.MapArguments(callerInvocation.ArgumentList, owner).TryGetValue(parameter, out var argument))
                    throw new UnresolvedOriginException(expression, "Catalog receiver call is ambiguous.");
                results.AddRange(Walk(argument, new BindingScope(), entries, depth + 1));
            }
            if (results.Count > 0) return results;
            var key = BenchmarkSourceModel.KeyOf(owner);
            if (registry.UnusedWrappers.ContainsKey(key))
            {
                resolver.UsedRegistrations.Add($"unused:{key}");
                resolver.UnusedWrapperHit = true;
                return [];
            }
            throw new UnresolvedOriginException(expression, "Catalog receiver has no caller.");
        }
        throw new UnresolvedOriginException(expression, "Cannot prove exact catalog receiver provenance.");
    }

    private IReadOnlyList<ProviderSelection> ReadCatalogEntry(ISymbol symbol, ExpressionSyntax expression, IReadOnlyList<string> entries)
    {
        var names = values.ReadProvider(symbol, "Name");
        if (names.Any(static row => string.IsNullOrWhiteSpace(row.Name) || row.Name != row.Text))
            throw new UnresolvedOriginException(expression, "Catalog names are absent or ambiguous.");
        var hasProbeWrapper = ElementTypeHasProbe(symbol);
        if (!hasProbeWrapper && names.Select(static row => row.Name).Distinct(StringComparer.Ordinal).Count() != names.Count)
            throw new UnresolvedOriginException(expression, "Catalog names are absent or ambiguous.");

        var selections = names.Select(row => new ProviderSelection(symbol, row.Name)).DistinctBy(static item => item.Name).ToList();
        if ($"{symbol.ContainingType.Name}.{symbol.Name}" == "CrossModeScenarioCatalog.GetCoreScenarios" &&
            entries.Contains("Stage4CollectionScenarioCatalog.BuildScenarios", StringComparer.Ordinal))
        {
            var stage4 = model.Nodes<MethodDeclarationSyntax>()
                .Where(static item => BenchmarkSourceModel.MemberName(item) == "Stage4CollectionScenarioCatalog.BuildScenarios")
                .Select(model.DeclaredSymbolOf).OfType<IMethodSymbol>().SingleOrDefault();
            if (stage4 is not null)
            {
                var stage4Names = values.ReadProvider(stage4, "Name");
                var stage4Set = stage4Names.Select(static row => row.Name).ToHashSet(StringComparer.Ordinal);
                selections.RemoveAll(item => stage4Set.Contains(item.Name));
                selections.AddRange(stage4Names.Select(row => new ProviderSelection(stage4, row.Name)));
            }
        }
        return selections;
    }

    private (IReadOnlyList<ProviderSelection> Selections, bool CanBeNull) WalkNullable(
        ExpressionSyntax expression, BindingScope scope, IReadOnlyList<string> entries, int depth)
    {
        if (depth > 24) throw new UnresolvedOriginException(expression, "Catalog receiver cycle.");
        if (IsNullPlaceholder(expression)) return ([], true);
        if (expression is ParenthesizedExpressionSyntax wrapped)
            return WalkNullable(wrapped.Expression, scope, entries, depth + 1);
        var symbol = model.SymbolOf(expression);
        if (symbol is not null && scope.Find(symbol) is { } binding)
        {
            return binding.Expression is { } bound
                ? WalkNullable(bound, binding.Scope, entries, depth + 1)
                : binding.Constant is null ? ([], true) : throw new UnresolvedOriginException(expression, "Non-null constant catalog binding.");
        }
        if (expression is MemberAccessExpressionSyntax recordMember && symbol is IPropertySymbol recordProperty &&
            recordProperty.ContainingType.IsRecord)
            return WalkRecordPropertyNullable(recordMember.Expression, recordProperty, scope, entries, depth + 1);
        if (symbol is IParameterSymbol parameter && parameter.ContainingSymbol is IMethodSymbol owner)
        {
            var rows = new List<ProviderSelection>();
            var canBeNull = false;
            var callers = 0;
            foreach (var reference in model.ReferencesTo(owner))
            {
                var invocation = reference.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault(call =>
                    SymbolEqualityComparer.Default.Equals(model.SymbolOf(call)?.OriginalDefinition, owner.OriginalDefinition));
                if (invocation is null) throw new UnresolvedOriginException(expression, "Catalog receiver call is ambiguous.");
                callers++;
                if (model.MapArguments(invocation.ArgumentList, owner).TryGetValue(parameter, out var argument))
                {
                    var (part, partNull) = WalkNullable(argument, new BindingScope(), entries, depth + 1);
                    rows.AddRange(part);
                    canBeNull |= partNull;
                }
                else if (parameter.HasExplicitDefaultValue && parameter.ExplicitDefaultValue is null) canBeNull = true;
                else throw new UnresolvedOriginException(expression, "Catalog receiver call is missing required argument.");
            }
            if (callers == 0) throw new UnresolvedOriginException(expression, "Catalog receiver has no caller.");
            return (rows, canBeNull);
        }
        return (Walk(expression, scope, entries, depth + 1), false);
    }

    private (IReadOnlyList<ProviderSelection> Selections, bool CanBeNull) WalkRecordPropertyNullable(
        ExpressionSyntax receiver, IPropertySymbol property, BindingScope scope, IReadOnlyList<string> entries, int depth)
    {
        if (depth > 24) throw new UnresolvedOriginException(receiver, "Record catalog receiver cycle.");
        var symbol = model.SymbolOf(receiver);
        if (symbol is not null && scope.Find(symbol) is { Expression: { } bound } binding)
            return WalkRecordPropertyNullable(bound, property, binding.Scope, entries, depth + 1);
        if (receiver is BaseObjectCreationExpressionSyntax creation && model.SymbolOf(creation) is IMethodSymbol constructor &&
            SymbolEqualityComparer.Default.Equals(constructor.ContainingType.OriginalDefinition, property.ContainingType.OriginalDefinition))
        {
            var mapped = model.MapArguments(creation.ArgumentList, constructor);
            var target = constructor.Parameters.SingleOrDefault(item => item.Name == property.Name)
                ?? throw new UnresolvedOriginException(receiver, "Record catalog property has no constructor parameter.");
            if (mapped.TryGetValue(target, out var argument))
                return WalkNullable(argument, scope, entries, depth + 1);
            if (target.HasExplicitDefaultValue && target.ExplicitDefaultValue is null)
                return ([], true);
            throw new UnresolvedOriginException(receiver, "Record catalog argument is absent.");
        }
        if (symbol is IParameterSymbol parameter && parameter.ContainingSymbol is IMethodSymbol owner)
        {
            var rows = new List<ProviderSelection>();
            var canBeNull = false;
            var callers = 0;
            foreach (var reference in model.ReferencesTo(owner))
            {
                var callerInvocation = reference.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault(call =>
                    SymbolEqualityComparer.Default.Equals(model.SymbolOf(call)?.OriginalDefinition, owner.OriginalDefinition));
                if (callerInvocation is null || !model.MapArguments(callerInvocation.ArgumentList, owner).TryGetValue(parameter, out var argument))
                    throw new UnresolvedOriginException(receiver, "Record catalog receiver call is ambiguous.");
                callers++;
                var (part, partNull) = WalkRecordPropertyNullable(argument, property, new BindingScope(), entries, depth + 1);
                rows.AddRange(part);
                canBeNull |= partNull;
            }
            if (callers == 0) throw new UnresolvedOriginException(receiver, "Record catalog receiver has no caller.");
            return (rows, canBeNull);
        }
        throw new UnresolvedOriginException(receiver, "Cannot prove record catalog property provenance.");
    }

    private ExpressionSyntax? SelectSourceForLambdaParameter(ExpressionSyntax expression, IParameterSymbol lambdaParam)
    {
        foreach (var lambda in expression.Ancestors().OfType<LambdaExpressionSyntax>())
        {
            var declared = lambda switch
            {
                SimpleLambdaExpressionSyntax simple => model.DeclaredSymbolOf(simple.Parameter),
                ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } paren =>
                    model.DeclaredSymbolOf(paren.ParameterList.Parameters[0]),
                _ => null
            };
            if (!SymbolEqualityComparer.Default.Equals(declared, lambdaParam)) continue;
            if (lambda.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax selectCall } invocation } &&
                model.SymbolOf(invocation) is IMethodSymbol { Name: "Select" } method &&
                method.ContainingType.ToDisplayString() == "System.Linq.Enumerable")
                return selectCall.Expression;
        }
        return null;
    }

    private bool IsSelfFilterAssignment(ILocalSymbol local, ExpressionSyntax rhs)
    {
        if (!rhs.Ancestors().Any(static node => node is IfStatementSyntax)) return false;
        if (rhs is CollectionExpressionSyntax { Elements: [SpreadElementSyntax spread] }) rhs = spread.Expression;
        return rhs is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: var target } } invocation &&
            SymbolEqualityComparer.Default.Equals(model.SymbolOf(target), local) &&
            model.SymbolOf(invocation) is IMethodSymbol { Name: "Where" } method &&
            method.ContainingType.ToDisplayString() == "System.Linq.Enumerable";
    }

    private bool IsNullableFilterGuard(ExpressionSyntax predicate, BindingScope scope)
    {
        var body = predicate switch
        {
            SimpleLambdaExpressionSyntax { Body: ExpressionSyntax expr } => expr,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1, Body: ExpressionSyntax expr } => expr,
            _ => null
        };
        if (body is null) return false;
        if (body is InvocationExpressionSyntax helperCall && model.SymbolOf(helperCall) is IMethodSymbol helper &&
            model.IsSource(helper) && ScriptOriginResolver.Declaration<MethodDeclarationSyntax>(helper)?.ExpressionBody?.Expression is { } helperBody)
        {
            return IsNullOrWhitespaceOrExpr(helperBody, resolver.BindCall(helper, helperCall, scope));
        }
        return IsNullOrWhitespaceOrExpr(body, scope);
    }

    private bool IsNullOrWhitespaceOrExpr(ExpressionSyntax expression, BindingScope scope)
    {
        if (expression is ParenthesizedExpressionSyntax wrapped) return IsNullOrWhitespaceOrExpr(wrapped.Expression, scope);
        if (expression is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalOrExpression } orExpr)
            return IsNullOrWhitespaceCheck(orExpr.Left, scope) || IsNullOrWhitespaceOrExpr(orExpr.Left, scope);
        return false;
    }

    private bool IsNullOrWhitespaceCheck(ExpressionSyntax expression, BindingScope scope)
    {
        if (expression is ParenthesizedExpressionSyntax wrapped) return IsNullOrWhitespaceCheck(wrapped.Expression, scope);
        if (expression is IsPatternExpressionSyntax { Pattern: ConstantPatternSyntax constant } isExpr &&
            IsNullPlaceholder(constant.Expression))
            return IsNullableFilterSource(isExpr.Expression, scope);
        if (expression is InvocationExpressionSyntax invocation &&
            model.SymbolOf(invocation) is IMethodSymbol { Name: "IsNullOrWhiteSpace" or "IsNullOrEmpty", ContainingType.SpecialType: SpecialType.System_String } &&
            invocation.ArgumentList.Arguments is [var arg])
            return IsNullableFilterSource(arg.Expression, scope);
        return false;
    }

    private bool IsNullableFilterSource(ExpressionSyntax expression, BindingScope scope)
    {
        if (model.ConstantOf(expression) is { HasValue: true, Value: not null }) return false;
        var symbol = model.SymbolOf(expression);
        if (symbol is not null && scope.Find(symbol) is { Expression: { } bound } binding)
            return IsNullableFilterSource(bound, binding.Scope);
        return symbol is IParameterSymbol or IPropertySymbol or ILocalSymbol &&
            model.TypeOf(expression)?.SpecialType == SpecialType.System_String;
    }

    private bool IsParamsSourceNameMatch(ExpressionSyntax predicate)
    {
        var (parameter, body) = predicate switch
        {
            SimpleLambdaExpressionSyntax { Body: ExpressionSyntax expr } lambda => (lambda.Parameter, expr),
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1, Body: ExpressionSyntax expr } lambda =>
                (lambda.ParameterList.Parameters[0], expr),
            _ => ((ParameterSyntax?)null, (ExpressionSyntax?)null)
        };
        if (parameter is null || body is not BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression } eq)
            return false;
        var paramSymbol = model.DeclaredSymbolOf(parameter);
        if (eq.Left is not MemberAccessExpressionSyntax left ||
            model.SymbolOf(left) is not IPropertySymbol { Name: "Name" } ||
            !SymbolEqualityComparer.Default.Equals(model.SymbolOf(left.Expression), paramSymbol))
            return false;
        return model.SymbolOf(eq.Right) is IPropertySymbol prop &&
            prop.GetAttributes().Any(static attr => attr.AttributeClass?.Name is "ParamsSourceAttribute" or "ParamsSource");
    }

    private bool IsRuntimeKeyLookup(ExpressionSyntax predicate)
    {
        var (parameter, body) = predicate switch
        {
            SimpleLambdaExpressionSyntax { Body: ExpressionSyntax expr } lambda => (lambda.Parameter, expr),
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1, Body: ExpressionSyntax expr } lambda =>
                (lambda.ParameterList.Parameters[0], expr),
            _ => ((ParameterSyntax?)null, (ExpressionSyntax?)null)
        };
        if (parameter is null || body is not BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression } andExpr)
            return false;
        var paramSymbol = model.DeclaredSymbolOf(parameter);
        return IsParamPropertyEqualsLocalOrParam(andExpr.Left, paramSymbol) &&
            IsParamPropertyEqualsLocalOrParam(andExpr.Right, paramSymbol);
    }

    private bool IsParamPropertyEqualsLocalOrParam(ExpressionSyntax expression, ISymbol? paramSymbol) =>
        expression is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression, Left: MemberAccessExpressionSyntax left, Right: var right } &&
        SymbolEqualityComparer.Default.Equals(model.SymbolOf(left.Expression), paramSymbol) &&
        model.SymbolOf(left) is IPropertySymbol { Type.SpecialType: SpecialType.System_String } &&
        model.SymbolOf(right) is ILocalSymbol or IParameterSymbol &&
        !model.ConstantOf(right).HasValue;

    private static bool ElementTypeHasProbe(ISymbol symbol)
    {
        var type = symbol switch
        {
            IMethodSymbol method => method.ReturnType,
            IPropertySymbol property => property.Type,
            _ => null
        };
        if (type is IArrayTypeSymbol array) type = array.ElementType;
        else if (type is INamedTypeSymbol { TypeArguments.Length: 1 } generic) type = generic.TypeArguments[0];
        return type is INamedTypeSymbol named && named.GetMembers("Probe").OfType<IPropertySymbol>().Any();
    }

    private bool Predicate(ExpressionSyntax predicate, string name, BindingScope scope)
    {
        var (parameter, body) = predicate switch
        {
            SimpleLambdaExpressionSyntax { Body: ExpressionSyntax expr } lambda => (lambda.Parameter, expr),
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1, Body: ExpressionSyntax expr } lambda =>
                (lambda.ParameterList.Parameters[0], expr),
            _ => throw new UnresolvedOriginException(predicate, "Catalog predicate is not a single-parameter expression.")
        };
        if (model.DeclaredSymbolOf(parameter) is not IParameterSymbol parameterSymbol)
            throw new UnresolvedOriginException(predicate, "Catalog predicate parameter is unresolved.");
        return Evaluate(body) is bool accepted ? accepted :
            throw new UnresolvedOriginException(body, "Catalog predicate is not Boolean.");

        object? Evaluate(ExpressionSyntax expression)
        {
            if (model.ConstantOf(expression) is { HasValue: true, Value: var constant }) return constant;
            if (expression is ParenthesizedExpressionSyntax wrapped) return Evaluate(wrapped.Expression);
            if (expression is IsPatternExpressionSyntax isPattern)
                return MatchPattern(isPattern.Pattern, Evaluate(isPattern.Expression));
            if (expression is MemberAccessExpressionSyntax member &&
                model.SymbolOf(member) is IPropertySymbol { Name: "Name", Type.SpecialType: SpecialType.System_String } property &&
                SymbolEqualityComparer.Default.Equals(model.SymbolOf(member.Expression), parameterSymbol) &&
                SymbolEqualityComparer.Default.Equals(property.ContainingType, parameterSymbol.Type)) return name;
            if (expression is BinaryExpressionSyntax binary)
            {
                // Evaluate both sides: an unsupported branch must never be hidden by short-circuiting.
                var left = Evaluate(binary.Left);
                var right = Evaluate(binary.Right);
                return binary.Kind() switch
                {
                    SyntaxKind.EqualsExpression when left is string && right is string => Equals(left, right),
                    SyntaxKind.NotEqualsExpression when left is string && right is string => !Equals(left, right),
                    SyntaxKind.LogicalAndExpression when left is bool a && right is bool b => a && b,
                    SyntaxKind.LogicalOrExpression when left is bool a && right is bool b => a || b,
                    _ => throw new UnresolvedOriginException(binary, "Unsupported catalog predicate operator.")
                };
            }
            if (expression is PrefixUnaryExpressionSyntax unary && unary.IsKind(SyntaxKind.LogicalNotExpression) &&
                Evaluate(unary.Operand) is bool value) return !value;
            if (model.SymbolOf(expression) is { } boundSymbol && scope.Find(boundSymbol) is { Expression: { } bound })
            {
                if (model.ConstantOf(bound) is { HasValue: true, Value: var boundValue }) return boundValue;
                throw new UnresolvedOriginException(bound, "Catalog predicate binding is not a constant.");
            }
            throw new UnresolvedOriginException(expression, "Catalog predicate cannot be proven exactly.");
        }

        bool MatchPattern(PatternSyntax pattern, object? subject) => pattern switch
        {
            ParenthesizedPatternSyntax wrapped => MatchPattern(wrapped.Pattern, subject),
            ConstantPatternSyntax constant when model.ConstantOf(constant.Expression) is { HasValue: true, Value: var expected } =>
                Equals(subject, expected),
            BinaryPatternSyntax binary when binary.IsKind(SyntaxKind.OrPattern) =>
                MatchPattern(binary.Left, subject) | MatchPattern(binary.Right, subject),
            BinaryPatternSyntax binary when binary.IsKind(SyntaxKind.AndPattern) =>
                MatchPattern(binary.Left, subject) & MatchPattern(binary.Right, subject),
            UnaryPatternSyntax unary when unary.IsKind(SyntaxKind.NotPattern) =>
                !MatchPattern(unary.Pattern, subject),
            _ => throw new UnresolvedOriginException(pattern, "Unsupported catalog pattern predicate.")
        };
    }

    private static bool IsNullPlaceholder(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal => literal.IsKind(SyntaxKind.NullLiteralExpression),
        PostfixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.SuppressNullableWarningExpression) => IsNullPlaceholder(unary.Operand),
        _ => false
    };
}
