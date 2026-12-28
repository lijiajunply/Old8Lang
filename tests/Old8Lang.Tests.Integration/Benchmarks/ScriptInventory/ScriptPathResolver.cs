using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>解析完整文件路径，并把“先写后读”的临时脚本还原为写入内容。</summary>
internal sealed class ScriptPathResolver(BenchmarkSourceModel model, ScriptOriginResolver resolver)
{
    private const int MaxDepth = 16;

    /// <summary>仅用于写文件目标判定的扩展名追踪；不放宽读文件目录校验，无法证明时返回 null。</summary>
    public IReadOnlyList<string?> WriteExtensions(ExpressionSyntax path, BindingScope scope, int depth)
    {
        if (depth > MaxDepth) return [null];
        if (model.ConstantOf(path) is { HasValue: true, Value: string constant })
            return [ExtensionOf(constant)];

        switch (path)
        {
            case ParenthesizedExpressionSyntax wrapped:
                return WriteExtensions(wrapped.Expression, scope, depth + 1);
            case InterpolatedStringExpressionSyntax interpolated:
                return interpolated.Contents.LastOrDefault() is InterpolatedStringTextSyntax tail
                    ? [ExtensionOf(tail.TextToken.ValueText)]
                    : [null];
            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression):
                return WriteExtensions(binary.Right, scope, depth + 1);
            case InvocationExpressionSyntax invocation when model.SymbolOf(invocation) is IMethodSymbol method &&
                method.ContainingType.ToDisplayString() == "System.IO.Path" && method.Name is "Combine" or "Join" &&
                invocation.ArgumentList.Arguments.Count > 0:
                return WriteExtensions(invocation.ArgumentList.Arguments[^1].Expression, scope, depth + 1);
            case InvocationExpressionSyntax invocation when model.SymbolOf(invocation) is IMethodSymbol method &&
                method.Name == "ResolveTestDataPath" && invocation.ArgumentList.Arguments is [var argument]:
                return WriteExtensions(argument.Expression, scope, depth + 1);
        }

        return model.SymbolOf(path) switch
        {
            IParameterSymbol parameter => ParameterWriteExtensions(parameter, scope, depth),
            ILocalSymbol local when ScriptOriginResolver.Declaration<VariableDeclaratorSyntax>(local) is not null =>
                AssignedWriteExtensions(local, path, scope, depth),
            IFieldSymbol { Name: nameof(string.Empty), ContainingType.SpecialType: SpecialType.System_String } => [null],
            IFieldSymbol field => AssignedWriteExtensions(field, path, scope, depth),
            _ => [null]
        };
    }

    private static string? ExtensionOf(string value)
    {
        var normalized = value.Replace('\\', '/');
        var segment = normalized.Split('/')[^1];
        var ext = Path.GetExtension(segment);
        return string.IsNullOrEmpty(ext) ? null : ext;
    }

    private List<string?> ParameterWriteExtensions(IParameterSymbol parameter, BindingScope scope, int depth)
    {
        if (scope.Find(parameter) is { Expression: { } bound } binding)
            return [.. WriteExtensions(bound, binding.Scope, depth + 1)];
        if (parameter.ContainingSymbol is not IMethodSymbol method) return [null];

        var result = new List<string?>();
        foreach (var reference in model.ReferencesTo(method))
        {
            var invocation = reference.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault(item =>
                SymbolEqualityComparer.Default.Equals(model.SymbolOf(item)?.OriginalDefinition, method.OriginalDefinition));
            result.AddRange(invocation is not null &&
                            model.MapArguments(invocation.ArgumentList, method).TryGetValue(parameter, out var argument)
                ? WriteExtensions(argument, new BindingScope(), depth + 1)
                : [null]);
        }

        return result.Count > 0 ? result : [null];
    }

    private List<string?> AssignedWriteExtensions(ISymbol symbol, ExpressionSyntax use, BindingScope scope, int depth)
    {
        var values = FieldInitializationProof.FilterProvenPlaceholder(model, symbol, use, resolver.AssignedValues(symbol, use));
        return [.. values.SelectMany(item => WriteExtensions(item, scope, depth + 1))];
    }

    /// <summary>路径可能的完整文本；无法确定时含 null。</summary>
    public IReadOnlyList<string?> Tails(ExpressionSyntax path, BindingScope scope, int depth)
    {
        if (depth > MaxDepth)
        {
            return [null];
        }

        if (model.ConstantOf(path) is { HasValue: true, Value: string constant })
        {
            return [constant.Replace('\\', '/')];
        }

        switch (path)
        {
            case ParenthesizedExpressionSyntax wrapped:
                return Tails(wrapped.Expression, scope, depth + 1);
            case InvocationExpressionSyntax invocation when model.SymbolOf(invocation) is IMethodSymbol method &&
                method.ContainingType.ToDisplayString() == "System.IO.Path" && method.Name is "Combine" or "Join":
                string?[] paths = [string.Empty];
                foreach (var argument in invocation.ArgumentList.Arguments)
                {
                    var parts = Tails(argument.Expression, scope, depth + 1);
                    paths =
                    [
                        .. paths.SelectMany(_ => parts, static (prefix, part) =>
                            prefix is null || part is null || (!string.IsNullOrEmpty(prefix) && (part.StartsWith('/') || part.Contains(':'))) ||
                            part.Split('/').Any(static segment => segment is "." or "..")
                                ? null : string.IsNullOrEmpty(prefix) ? part : prefix.TrimEnd('/') + "/" + part)
                    ];
                }
                return paths;
            case InvocationExpressionSyntax invocation when model.SymbolOf(invocation) is IMethodSymbol method &&
                method.Name == "ResolveTestDataPath" && invocation.ArgumentList.Arguments is [var argument] &&
                method.DeclaringSyntaxReferences is [var declaration] &&
                ((method.ContainingType.ToDisplayString() == "Old8Lang.Benchmarks.Benchmarks.VM.Base.VMBenchmarkBase" &&
                  ExternalCorpusContracts.MatchesSource(declaration.GetSyntax(), "Old8Lang.Benchmarks/Benchmarks/VM/Base/VMBenchmarkBase.cs")) ||
                 (method.ContainingType.ToDisplayString() == "Old8Lang.Benchmarks.Tools.VmHotspotDiagnosticRunner" &&
                  ExternalCorpusContracts.MatchesSource(declaration.GetSyntax(), "Old8Lang.Benchmarks/Tools/VmHotspotDiagnosticRunner.cs"))):
                // These exact helpers' search contracts are separately pinned by ExternalCorpusContracts.
                return [.. Tails(argument.Expression, scope, depth + 1).Select(static name =>
                    name is not null && !name.Contains('/') && !name.Contains('\\') ? "@base/TestData/" + name : null)];
        }

        return model.SymbolOf(path) switch
        {
            IPropertySymbol { Name: "BaseDirectory" } property when
                property.ContainingType.ToDisplayString() is "System.AppContext" or "System.AppDomain" => ["@base"],
            IParameterSymbol parameter => ParameterTails(parameter, scope, depth),
            ILocalSymbol local when ScriptOriginResolver.Declaration<VariableDeclaratorSyntax>(local) is not null =>
                AssignedTails(local, path, scope, depth),
            IFieldSymbol { Name: nameof(string.Empty), ContainingType.SpecialType: SpecialType.System_String } => [string.Empty],
            IFieldSymbol field => AssignedTails(field, path, scope, depth),
            _ => [null]
        };
    }

    /// <summary>同一路径变量若曾传给写文件方法，返回当时写入的内容表达式。</summary>
    public IReadOnlyList<(ExpressionSyntax Contents, BindingScope Scope)> WrittenContents(ExpressionSyntax path)
    {
        var symbol = model.SymbolOf(path);
        if (symbol is not (IFieldSymbol or ILocalSymbol))
        {
            return [];
        }

        var result = new List<(ExpressionSyntax, BindingScope)>();
        foreach (var reference in model.ReferencesTo(symbol))
        {
            if (reference.Parent is not ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax invocation } argument ||
                model.SymbolOf(invocation) is not IMethodSymbol method || !model.IsSource(method))
            {
                continue;
            }

            var parameter = model.MapArguments(invocation.ArgumentList, method)
                .Where(item => item.Value == argument.Expression).Select(static item => item.Key).FirstOrDefault();
            if (parameter is null)
            {
                continue;
            }

            foreach (var (writePath, contents) in Writes(method))
            {
                if (SymbolEqualityComparer.Default.Equals(model.SymbolOf(writePath), parameter))
                {
                    result.Add((contents, resolver.BindCall(method, invocation, new BindingScope())));
                }
            }
        }

        return result;
    }

    /// <summary>File.Write*/Append* 调用的路径与内容实参。</summary>
    public static (ExpressionSyntax Path, ExpressionSyntax Contents)? WriteOf(
        BenchmarkSourceModel model, InvocationExpressionSyntax invocation) =>
        model.SymbolOf(invocation) is IMethodSymbol { ContainingType.Name: "File" } method &&
        method.ContainingType.ContainingNamespace.ToDisplayString() == "System.IO" &&
        (method.Name.StartsWith("Write", StringComparison.Ordinal) || method.Name.StartsWith("Append", StringComparison.Ordinal)) &&
        invocation.ArgumentList.Arguments is [var path, var contents, ..]
            ? (path.Expression, contents.Expression)
            : null;

    private IEnumerable<(ExpressionSyntax Path, ExpressionSyntax Contents)> Writes(IMethodSymbol method) =>
        method.DeclaringSyntaxReferences
            .SelectMany(static item => item.GetSyntax().DescendantNodes().OfType<InvocationExpressionSyntax>())
            .Select(item => WriteOf(model, item))
            .OfType<(ExpressionSyntax, ExpressionSyntax)>();

    private List<string?> ParameterTails(IParameterSymbol parameter, BindingScope scope, int depth)
    {
        if (scope.Find(parameter) is { Expression: { } bound } binding)
        {
            return [.. Tails(bound, binding.Scope, depth + 1)];
        }

        if (parameter.ContainingSymbol is not IMethodSymbol method)
        {
            return [null];
        }

        var result = new List<string?>();
        foreach (var reference in model.ReferencesTo(method))
        {
            var invocation = reference.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault(item =>
                SymbolEqualityComparer.Default.Equals(model.SymbolOf(item)?.OriginalDefinition, method.OriginalDefinition));
            result.AddRange(invocation is not null &&
                            model.MapArguments(invocation.ArgumentList, method).TryGetValue(parameter, out var argument)
                ? Tails(argument, new BindingScope(), depth + 1)
                : [null]);
        }

        return result.Count > 0 ? result : [null];
    }

    private List<string?> AssignedTails(ISymbol symbol, ExpressionSyntax use, BindingScope scope, int depth)
    {
        var values = FieldInitializationProof.FilterProvenPlaceholder(model, symbol, use, resolver.AssignedValues(symbol, use));
        return [.. values.SelectMany(item => Tails(item, scope, depth + 1))];
    }
}

/// <summary>证明字段空串占位初值在同接收者上于读取前已被无条件覆盖；无法证明时保留空值。</summary>
internal static class FieldInitializationProof
{
    public static IReadOnlyList<ExpressionSyntax> FilterProvenPlaceholder(
        BenchmarkSourceModel model, ISymbol symbol, ExpressionSyntax use, IReadOnlyList<ExpressionSyntax> assigned)
    {
        if (symbol is not IFieldSymbol field || assigned.Count <= 1 ||
            ScriptOriginResolver.Declaration<VariableDeclaratorSyntax>(field)?.Initializer?.Value is not { } placeholder ||
            !IsEmptyStringPlaceholder(model, placeholder) ||
            !IsDefinitelyOverwritten(model, field, use))
        {
            return assigned;
        }

        return [.. assigned.Where(item => item != placeholder)];
    }

    public static bool IsEmptyStringPlaceholder(BenchmarkSourceModel model, ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax wrapped)
        {
            expression = wrapped.Expression;
        }

        return model.ConstantOf(expression) is { HasValue: true, Value: "" } ||
               model.SymbolOf(expression) is IFieldSymbol
               {
                   Name: nameof(string.Empty),
                   ContainingType.SpecialType: SpecialType.System_String
               };
    }

    private static bool IsDefinitelyOverwritten(BenchmarkSourceModel model, IFieldSymbol field, ExpressionSyntax use)
    {
        var useAccess = use.Parent is MemberAccessExpressionSyntax m && m.Name == use ? m : use;
        if (EnclosingMethod(model, useAccess) is not { } useMethod)
        {
            return false;
        }

        var useReceiver = GetReceiver(model, field, useAccess, useMethod);
        if (useReceiver.Kind == ReceiverKind.Unknown)
        {
            return false;
        }

        foreach (var name in model.ReferencesTo(field))
        {
            ExpressionSyntax target = name.Parent is MemberAccessExpressionSyntax member && member.Name == name ? member : name;
            if (target.Parent is not AssignmentExpressionSyntax assignment || assignment.Left != target ||
                !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
                EnclosingMethod(model, assignment) is not { } assignMethod)
            {
                continue;
            }

            var assignReceiver = GetReceiver(model, field, target, assignMethod);
            if (SymbolEqualityComparer.Default.Equals(assignMethod, useMethod) &&
                SameReceiver(assignReceiver, useReceiver) &&
                DominatesInMethod(model, assignment, useAccess, useReceiver))
            {
                return true;
            }

            if (useReceiver.Kind == ReceiverKind.This && assignReceiver.Kind == ReceiverKind.This &&
                IsLifecycleSetupBeforeUse(assignMethod, useMethod, useReceiver.Type!, assignReceiver.Type!) &&
                IsUnconditionalInMethod(assignment, assignMethod))
            {
                return true;
            }
        }

        return false;
    }

    private static bool DominatesInMethod(
        BenchmarkSourceModel model, AssignmentExpressionSyntax assignment, ExpressionSyntax useAccess, Receiver useReceiver)
    {
        if (assignment.Span.End > useAccess.SpanStart ||
            assignment.Parent is not ExpressionStatementSyntax statement ||
            statement.Parent is not BlockSyntax assignBlock)
        {
            return false;
        }

        // Reject if useAccess is not inside assignBlock or crosses a lambda/local function boundary.
        var inAssignBlock = false;
        for (SyntaxNode? current = useAccess; current is not null; current = current.Parent)
        {
            if (current == assignBlock)
            {
                inAssignBlock = true;
                break;
            }

            if (current is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
            {
                return false;
            }
        }

        if (!inAssignBlock)
        {
            return false;
        }

        if (assignBlock.DescendantNodes(static node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<LabeledStatementSyntax>()
            .Any(label => label.SpanStart > statement.SpanStart && label.SpanStart < useAccess.SpanStart))
        {
            return false;
        }

        if (useReceiver.Kind == ReceiverKind.Symbol && useReceiver.Symbol is { } recvSymbol)
        {
            foreach (var reference in model.ReferencesTo(recvSymbol))
            {
                if (reference.SpanStart <= assignment.Span.End || reference.SpanStart >= useAccess.SpanStart)
                {
                    continue;
                }

                if ((reference.Parent is AssignmentExpressionSyntax reassign && reassign.Left == reference) ||
                    (reference.Parent is ArgumentSyntax arg && !arg.RefKindKeyword.IsKind(SyntaxKind.None)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsLifecycleSetupBeforeUse(
        IMethodSymbol assignMethod, IMethodSymbol useMethod, INamedTypeSymbol useType, INamedTypeSymbol assignType)
    {
        if (!InheritsOrEquals(useType, assignType) || IsOverriddenIn(assignMethod, useType))
        {
            return false;
        }

        if (HasAttribute(assignMethod, "BenchmarkDotNet.Attributes.GlobalSetupAttribute", useMethod.Name))
        {
            return HasAnyAttribute(useMethod,
                "BenchmarkDotNet.Attributes.BenchmarkAttribute",
                "BenchmarkDotNet.Attributes.IterationSetupAttribute",
                "BenchmarkDotNet.Attributes.GlobalCleanupAttribute",
                "BenchmarkDotNet.Attributes.IterationCleanupAttribute");
        }

        if (HasAttribute(assignMethod, "BenchmarkDotNet.Attributes.IterationSetupAttribute", useMethod.Name))
        {
            return HasAnyAttribute(useMethod,
                "BenchmarkDotNet.Attributes.BenchmarkAttribute",
                "BenchmarkDotNet.Attributes.IterationCleanupAttribute");
        }

        return false;
    }

    private static bool IsUnconditionalInMethod(AssignmentExpressionSyntax assignment, IMethodSymbol assignMethod)
    {
        var methodDecl = ScriptOriginResolver.Declaration<BaseMethodDeclarationSyntax>(assignMethod);
        if (methodDecl is null)
        {
            return false;
        }

        if (assignment.Parent is ArrowExpressionClauseSyntax arrow && arrow.Parent == methodDecl)
        {
            return true;
        }

        if (assignment.Parent is not ExpressionStatementSyntax statement || methodDecl.Body is not { } body)
        {
            return false;
        }

        for (SyntaxNode? current = statement.Parent; current is not null && current != body; current = current.Parent)
        {
            if (current is BlockSyntax)
            {
                continue;
            }

            if (current is TryStatementSyntax tryStmt && tryStmt.Catches.Count == 0 &&
                tryStmt.Block.Span.Contains(statement.Span))
            {
                continue;
            }

            return false;
        }

        return !body.DescendantNodes(static node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<ReturnStatementSyntax>()
            .Any(ret => ret.SpanStart < assignment.SpanStart);
    }

    private static IMethodSymbol? EnclosingMethod(BenchmarkSourceModel model, SyntaxNode node) =>
        node.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault() is { } decl
            ? model.DeclaredSymbolOf(decl) as IMethodSymbol
            : null;

    private static Receiver GetReceiver(
        BenchmarkSourceModel model, IFieldSymbol field, ExpressionSyntax access, IMethodSymbol enclosingMethod)
    {
        if (field.IsStatic)
        {
            return new Receiver(ReceiverKind.Static, field.ContainingType, null);
        }

        if (access is IdentifierNameSyntax or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax })
        {
            return new Receiver(ReceiverKind.This, enclosingMethod.ContainingType, null);
        }

        if (access is MemberAccessExpressionSyntax { Expression: var receiver } &&
            model.SymbolOf(receiver) is { } symbol and (ILocalSymbol or IParameterSymbol or IFieldSymbol))
        {
            return new Receiver(ReceiverKind.Symbol, null, symbol);
        }

        return new Receiver(ReceiverKind.Unknown, null, null);
    }

    private static bool SameReceiver(Receiver left, Receiver right) =>
        left.Kind == right.Kind && left.Kind switch
        {
            ReceiverKind.Static => SymbolEqualityComparer.Default.Equals(left.Type, right.Type),
            ReceiverKind.This => SymbolEqualityComparer.Default.Equals(left.Type, right.Type),
            ReceiverKind.Symbol => SymbolEqualityComparer.Default.Equals(left.Symbol, right.Symbol),
            _ => false
        };

    private static bool InheritsOrEquals(INamedTypeSymbol derived, INamedTypeSymbol baseType)
    {
        for (INamedTypeSymbol? current = derived; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, baseType.OriginalDefinition))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOverriddenIn(IMethodSymbol baseMethod, INamedTypeSymbol derived)
    {
        if (SymbolEqualityComparer.Default.Equals(baseMethod.ContainingType, derived))
        {
            return false;
        }

        for (INamedTypeSymbol? current = derived;
             current is not null && !SymbolEqualityComparer.Default.Equals(current, baseMethod.ContainingType);
             current = current.BaseType)
        {
            if (current.GetMembers(baseMethod.Name).OfType<IMethodSymbol>()
                .Any(method => Overrides(method, baseMethod)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Overrides(IMethodSymbol candidate, IMethodSymbol target)
    {
        for (IMethodSymbol? current = candidate.OverriddenMethod; current is not null; current = current.OverriddenMethod)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, target.OriginalDefinition))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAttribute(IMethodSymbol method, string fullName, string targetMethodName)
    {
        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != fullName)
            {
                continue;
            }

            var targetArg = attribute.NamedArguments.FirstOrDefault(static item => item.Key == "Target");
            if (targetArg.Key is not null)
            {
                return targetArg.Value.Value is string single && single == targetMethodName;
            }

            var targetsArg = attribute.NamedArguments.FirstOrDefault(static item => item.Key == "Targets");
            if (targetsArg.Key is not null)
            {
                return !targetsArg.Value.IsNull &&
                       targetsArg.Value.Values.Any(item => item.Value is string name && name == targetMethodName);
            }

            return true;
        }

        return false;
    }

    private static bool HasAnyAttribute(IMethodSymbol method, params string[] fullNames) =>
        method.GetAttributes().Any(attribute =>
            attribute.AttributeClass?.ToDisplayString() is { } name && fullNames.Contains(name, StringComparer.Ordinal));

    private enum ReceiverKind { Unknown, Static, This, Symbol }

    private readonly record struct Receiver(ReceiverKind Kind, INamedTypeSymbol? Type, ISymbol? Symbol);
}
