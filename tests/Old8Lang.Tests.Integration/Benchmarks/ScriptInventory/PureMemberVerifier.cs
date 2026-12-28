using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>成员及其传递引用的语义闭包；<see cref="Violations"/> 为空才允许反射调用。</summary>
internal sealed record PureClosure(IReadOnlyList<SyntaxNode> Nodes, IReadOnlyList<string> Violations);

/// <summary>
/// 证明脚本生成成员没有外部副作用：传递遍历源码引用，外部成员只允许字符串、数学与集合等纯计算类型。
/// 未列出的外部成员一律视为违规，因此文件、进程、控制台、时钟与解释器调用都会被拒绝。
/// </summary>
internal sealed class PureMemberVerifier(BenchmarkSourceModel model)
{
    private static readonly HashSet<string> AllowedSystemTypes = new(StringComparer.Ordinal)
    {
        "Object", "String", "Char", "Boolean", "Byte", "Int16", "Int32", "Int64", "Single", "Double", "Decimal",
        "Math", "Convert", "Array", "Enum", "Random", "Nullable", "Index", "Range", "Tuple", "ValueTuple",
        "StringComparison", "StringComparer", "StringSplitOptions", "MemoryExtensions", "Span", "ReadOnlySpan",
        "Func", "Action", "IFormatProvider", "ArgumentNullException"
    };

    private static readonly HashSet<string> AllowedNamespaces = new(StringComparer.Ordinal)
    {
        "System.Collections.Generic", "System.Linq", "System.Text", "System.Globalization"
    };

    /// <summary>只读环境查询与内存序列化：不产生外部副作用。</summary>
    private static readonly HashSet<string> AllowedMembers = new(StringComparer.Ordinal)
    {
        "System.Environment.GetEnvironmentVariable", "System.Text.Json.JsonSerializer.Serialize"
    };

    private readonly Dictionary<ISymbol, PureClosure> _cache = new(SymbolEqualityComparer.Default);

    public PureClosure Verify(ISymbol entry)
    {
        if (_cache.TryGetValue(entry, out var cached))
        {
            return cached;
        }

        var nodes = new List<SyntaxNode>();
        var violations = new List<string>();
        var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var pending = new Queue<ISymbol>();
        Enqueue(entry);
        while (pending.TryDequeue(out var symbol))
        {
            EnqueueStaticInitializers(symbol.ContainingType);
            foreach (var node in Bodies(symbol))
            {
                nodes.Add(node);
                Inspect(node);
            }
        }

        var closure = new PureClosure(nodes, violations);
        _cache.Add(entry, closure);
        return closure;

        void Enqueue(ISymbol symbol)
        {
            if (visited.Add(symbol))
            {
                pending.Enqueue(symbol);
            }
        }

        // 首次访问类型会触发其静态初始化，因此静态字段与自动属性的初始化器也必须纯净。
        void EnqueueStaticInitializers(INamedTypeSymbol? type)
        {
            foreach (var constructor in type?.StaticConstructors ?? [])
            {
                if (!constructor.IsImplicitlyDeclared) Enqueue(constructor);
            }
            foreach (var member in type?.GetMembers() ?? [])
            {
                if (member is IFieldSymbol { IsStatic: true, IsConst: false, IsImplicitlyDeclared: false } or
                    IPropertySymbol { IsStatic: true } &&
                    member.DeclaringSyntaxReferences.Any(static item =>
                        item.GetSyntax() is VariableDeclaratorSyntax or PropertyDeclarationSyntax { Initializer: not null }))
                {
                    Enqueue(member);
                }
            }
        }

        void Inspect(SyntaxNode root)
        {
            foreach (var node in root.DescendantNodesAndSelf())
            {
                if (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation &&
                    model.SymbolOf(invocation) is IMethodSymbol called &&
                    called.Name is "Add" or "AddRange" or "Clear" or "Remove" or "RemoveAt" or "Insert" or "Sort" or
                        "Reverse" or "Append" or "AppendLine" or "AppendFormat" or "Enqueue" or "Dequeue" or "Push" or "Pop" or "Next" &&
                    (called.IsStatic
                        ? invocation.ArgumentList.Arguments.Any(argument => RootedInStaticState(argument.Expression, 0))
                        : RootedInStaticState(access.Expression, 0)))
                {
                    violations.Add($"{BenchmarkSourceModel.Location(node)} Mutates shared static receiver.");
                }
                if (node is AssignmentExpressionSyntax { Left: ElementAccessExpressionSyntax element } &&
                    RootedInStaticState(element.Expression, 0))
                {
                    violations.Add($"{BenchmarkSourceModel.Location(node)} Writes shared static element.");
                }
                if (node is AssignmentExpressionSyntax assignment &&
                    model.SymbolOf(assignment.Left) is { IsStatic: true } target and (IFieldSymbol or IPropertySymbol))
                {
                    violations.Add($"{BenchmarkSourceModel.Location(node)} 写入静态成员 {target.ToDisplayString()}");
                }

                if (node is not (SimpleNameSyntax or BaseObjectCreationExpressionSyntax))
                {
                    continue;
                }

                var symbol = model.SymbolOf(node);
                if (symbol is not (IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol))
                {
                    continue;
                }

                var definition = symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced : symbol.OriginalDefinition;
                if (model.IsSource(definition))
                {
                    // 反射调用时实例未经构造，因此入口不得读取自身实例状态。
                    if (!entry.IsStatic && !definition.IsStatic && definition is IFieldSymbol or IPropertySymbol &&
                        SymbolEqualityComparer.Default.Equals(definition.ContainingType, entry.ContainingType))
                    {
                        violations.Add($"{BenchmarkSourceModel.Location(node)} 读取实例状态 {definition.Name}");
                    }

                    Enqueue(definition);
                }
                else if (!IsAllowed(definition))
                {
                    violations.Add($"{BenchmarkSourceModel.Location(node)} 引用未获准的 {definition.ToDisplayString()}");
                }
            }
        }

        bool RootedInStaticState(ExpressionSyntax expression, int depth)
        {
            if (depth > 16) return true;
            var symbol = model.SymbolOf(expression);
            if (symbol is IFieldSymbol { IsStatic: true, IsConst: false } or IPropertySymbol { IsStatic: true }) return true;
            if (symbol is ILocalSymbol local &&
                ScriptOriginResolver.Declaration<VariableDeclaratorSyntax>(local)?.Initializer?.Value is { } value)
                return RootedInStaticState(value, depth + 1);
            // A mutable parameter or returned reference may alias shared state; absence of a proof is a blocker.
            if (symbol is IParameterSymbol parameter && parameter.Type.IsReferenceType &&
                parameter.Type.SpecialType != SpecialType.System_String) return true;
            if (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax fluent } chained &&
                model.SymbolOf(chained) is IMethodSymbol fluentMethod &&
                fluentMethod.ContainingType.ToDisplayString() == "System.Text.StringBuilder" &&
                fluentMethod.Name is "Append" or "AppendLine" or "AppendFormat" or "Insert")
                return RootedInStaticState(fluent.Expression, depth + 1);
            if (expression is InvocationExpressionSyntax && model.TypeOf(expression) is { IsReferenceType: true } type &&
                type.SpecialType != SpecialType.System_String) return true;
            return expression is MemberAccessExpressionSyntax receiver && RootedInStaticState(receiver.Expression, depth + 1);
        }
    }

    private static IEnumerable<SyntaxNode> Bodies(ISymbol symbol)
    {
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            var node = reference.GetSyntax();
            if (node is not TypeDeclarationSyntax type)
            {
                yield return node;
                continue;
            }

            // 主构造函数或隐式构造函数：只执行成员初始化器，不执行类型内的其他成员。
            foreach (var member in type.Members)
            {
                if (member is FieldDeclarationSyntax field)
                {
                    yield return field;
                }
                else if (member is PropertyDeclarationSyntax { Initializer: { } initializer })
                {
                    yield return initializer;
                }
            }
        }
    }

    private static bool IsAllowed(ISymbol symbol)
    {
        var type = symbol.ContainingType;
        if (type is null || type.IsAnonymousType || type.TypeKind == TypeKind.Enum)
        {
            return true;
        }

        while (type.ContainingType is not null)
        {
            type = type.ContainingType;
        }

        // 无种子的 Random 会让生成结果不可复现。
        if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor, Parameters.IsEmpty: true } && type.Name == "Random")
        {
            return false;
        }

        var space = type.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        return AllowedNamespaces.Contains(space) ||
               (space == "System" && AllowedSystemTypes.Contains(type.Name)) ||
               AllowedMembers.Contains($"{space}.{type.Name}.{symbol.Name}") ||
               IsException(type);
    }

    private static bool IsException(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == "System.Exception")
            {
                return true;
            }
        }

        return false;
    }
}
