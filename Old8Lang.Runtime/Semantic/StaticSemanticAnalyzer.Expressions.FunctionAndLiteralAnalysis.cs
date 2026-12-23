using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Statement;
using Old8Lang.Syntax;

namespace Old8Lang.Semantic;

partial class StaticSemanticAnalyzer
{
    internal StaticType AnalyzeFunctionDeclaration(
        FunctionDecl fn,
        StaticType? receiverType,
        bool analyzeBody,
        FlowState? outerFlow)
    {
        return AnalyzeFunctionDeclaration(fn.Syntax, receiverType, analyzeBody, fn.Position);
    }

    private IReadOnlyList<StaticTextEdit>? BuildLambdaAnnotationEdit(LangId param, StaticType type)
    {
        if (type.IsUnknown || param.Position.Line <= 0) return null;
        var col = param.Position.Column + param.IdName.Length;
        return [new StaticTextEdit(_uri, param.Position.Line, col, param.Position.Line, col, $": {type.DisplayName}")];
    }

    private IReadOnlyList<StaticTextEdit>? BuildExplicitDynamicAnnotationEdit(LangId param)
    {
        if (param.Position.Line <= 0) return null;
        var col = param.Position.Column + param.IdName.Length;
        return [new StaticTextEdit(_uri, param.Position.Line, col, param.Position.Line, col, ": any")];
    }

    private static StaticType MergeReturnTypes(IEnumerable<StaticType> types)
    {
        var list = types.Where(t => !t.IsVoid).ToList();
        if (list.Count == 0) return StaticType.Void;
        var merged = list[0];
        for (var i = 1; i < list.Count; i++) merged = MergeTypes(merged, list[i]);
        return merged;
    }

    private StaticType InferListLiteral(IReadOnlyList<LangExpression> elements, string container, StaticType? expected)
    {
        var expectedElement = expected is { IsList: true } or { IsLazy: true } ? expected.ElementType : null;
        StaticType? elementType = null;
        foreach (var element in elements)
        {
            var type = element is LambdaExpression lambda
                ? AnalyzeLambda(lambda, null, expectedElement, "列表字面量", out _)
                : InferExpression(element, expectedElement);
            elementType = elementType is null ? type : MergeTypes(elementType, type);
        }

        return new StaticType(container, [elementType ?? expectedElement ?? Unknown]);
    }

    private StaticType InferDictionaryLiteral(DictionaryLiteralExpression dict, StaticType? expected)
    {
        StaticType? keyType = null;
        StaticType? valueType = null;
        var expectedKey = expected is { IsDict: true } ? expected.KeyType : Unknown;
        var expectedValue = expected is { IsDict: true } ? expected.ValueType : Unknown;
        foreach (var item in dict.Items)
        {
            if (item is DictionarySpreadItem spread)
            {
                var spreadType = InferExpression(spread.Source);
                if (spreadType.IsDict)
                {
                    keyType = keyType is null ? spreadType.KeyType : MergeTypes(keyType, spreadType.KeyType);
                    valueType = valueType is null ? spreadType.ValueType : MergeTypes(valueType, spreadType.ValueType);
                }
                continue;
            }
            if (item is not DictionaryKeyValueItem entry) continue;
            var key = InferExpression(entry.Key, expectedKey.IsUnknown ? null : expectedKey);
            var value = InferExpression(entry.Value, expectedValue.IsUnknown ? null : expectedValue);
            keyType = keyType is null ? key : MergeTypes(keyType, key);
            valueType = valueType is null ? value : MergeTypes(valueType, value);
        }

        return new StaticType("dict", [keyType ?? expectedKey, valueType ?? expectedValue]);
    }

    private StaticType InferTupleLiteral(TupleLiteralExpression tuple, StaticType? expected)
    {
        var args = new List<StaticType>();
        for (var i = 0; i < tuple.Elements.Count; i++)
        {
            var expectedElement = expected is { IsTuple: true } && i < expected.Arguments.Count ? expected.Arguments[i] : null;
            args.Add(InferExpression(tuple.Elements[i], expectedElement));
        }

        return new StaticType("tuple", args, false, tuple.FieldNames);
    }

    private StaticType InferIndex(LangId target, LangExpression key, bool isSafe, SourcePosition position)
    {
        var targetType = InferIdentifier(target, true);
        InferExpression(key);
        if (!isSafe && (targetType.IsNullable || targetType.IsNull))
        {
            Report(StaticDiagnosticCodes.NullDereference,
                $"索引访问目标 '{target.IdName}' 的类型 {targetType.DisplayName} 可能为 null",
                position, "nullability", proofError: true);
        }

        if (targetType.IsList || targetType.IsLazy || targetType.IsTuple)
        {
            var elem = targetType.IsTuple ? MergeTypes(targetType.ElementType, targetType.Arguments.LastOrDefault() ?? Unknown) : targetType.ElementType;
            return isSafe ? elem.AsNullable() : elem;
        }

        if (targetType.IsDict)
            return isSafe ? targetType.ValueType.AsNullable() : targetType.ValueType;
        if (targetType.Name == "string")
            return StaticType.Char;
        return Unknown;
    }

    private StaticType InferNestedIndex(NestedIndexExpression index)
    {
        var targetType = InferExpression(index.Target);
        InferExpression(index.Index);
        if (!index.IsSafe && (targetType.IsNullable || targetType.IsNull))
        {
            Report(StaticDiagnosticCodes.NullDereference,
                $"索引访问目标的类型 {targetType.DisplayName} 可能为 null", index.Position, "nullability", proofError: true);
        }

        StaticType result = targetType.IsList || targetType.IsLazy ? targetType.ElementType
            : targetType.IsDict ? targetType.ValueType
            : targetType.Name == "string" ? StaticType.Char : Unknown;
        return index.IsSafe ? result.AsNullable() : result;
    }

    private StaticType InferPatternCondition(PatternConditionExpression pattern)
    {
        var matchedType = InferExpression(pattern.MatchedValue);
        if (pattern.BindingName is not null)
        {
            var bound = pattern.TypeName is { Length: > 0 } tn ? StaticType.Parse(tn) : matchedType;
            AddBinding(pattern.BindingName, bound, explicitType: pattern.TypeName is { Length: > 0 },
                pattern.MatchedValue.Position, isDynamicBoundary: false);
        }

        foreach (var binding in pattern.BindingNames)
        {
            if (string.Equals(binding, pattern.BindingName, StringComparison.Ordinal))
                continue;
            AddBinding(binding, matchedType, explicitType: false, pattern.MatchedValue.Position,
                isDynamicBoundary: false);
        }

        return StaticType.Bool;
    }

    private StaticType InferLinqExpression(LinqExpression linq, StaticType? expected)
    {
        // LINQ syntax is lowered to collection calls with lambdas; reuse collection inference when possible.
        return TryInferLinq(linq, expected);
    }

    private StaticType TryInferLinq(LinqExpression linq, StaticType? expected)
    {
        _ = expected;
        // Minimal support: infer from the LINQ expression's source expression if exposed.
        var property = linq.GetType().GetProperties()
            .FirstOrDefault(p => typeof(LangExpression).IsAssignableFrom(p.PropertyType) &&
                                 p.Name.Contains("Source", StringComparison.OrdinalIgnoreCase));
        if (property?.GetValue(linq) is LangExpression source)
        {
            var sourceType = InferExpression(source);
            return sourceType.IsList || sourceType.IsLazy ? new StaticType("list", [sourceType.ElementType]) : Unknown;
        }

        return Unknown;
    }

    private StaticType InferListComprehension(ListComprehension comprehension, StaticType? expected)
    {
        _ = expected;
        var element = StaticType.Unknown;
        foreach (var expr in SafeChildExpressions(comprehension))
        {
            element = InferExpression(expr);
        }

        return new StaticType("list", [element]);
    }

    private StaticType InferLazyComprehension(LazyComprehension comprehension, StaticType? expected)
    {
        _ = expected;
        var element = StaticType.Unknown;
        foreach (var expr in SafeChildExpressions(comprehension))
        {
            element = InferExpression(expr);
        }

        return new StaticType("lazy", [element]);
    }

    private StaticType InferDslExpression(DslExpression dsl)
    {
        foreach (var expr in SafeChildExpressions(dsl)) InferExpression(expr);
        return Unknown;
    }

    private StaticType InferStringTemplate(StringTemplateValue template)
    {
        foreach (var expr in SafeChildExpressions(template)) InferExpression(expr);
        return StaticType.String;
    }

    private IEnumerable<LangExpression> SafeChildExpressions(object node)
    {
        foreach (var property in node.GetType().GetProperties())
        {
            if (property.GetIndexParameters().Length > 0) continue;
            object? value;
            try { value = property.GetValue(node); }
            catch (Exception caughtException) when (caughtException is System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) { continue; }
            if (value is LangExpression expression)
            {
                yield return expression;
            }
            else if (value is System.Collections.IEnumerable enumerable and not string)
            {
                foreach (var item in enumerable)
                {
                    if (item is LangExpression itemExpr) yield return itemExpr;
                }
            }
        }
    }

    private StaticType InferUnknownExpression(LangExpression expression)
    {
        foreach (var child in SafeChildExpressions(expression))
            InferExpression(child);
        return Unknown;
    }

    internal StaticType ResolveTypeAnnotation(LangExpression? expression)
    {
        if (expression is null) return Unknown;
        if (expression is LangId id)
            return StaticType.Parse(id.IdName);
        if (expression is ScalarLiteralExpression { Kind: LiteralKind.String } scalar && scalar.LiteralValue is string s)
            return StaticType.Parse(s);
        var text = expression.ToString();
        return StaticType.Parse(text);
    }

    private FunctionDecl? FindCurrentDeclaredFunction()
    {
        var ctx = CurrentFunctionContext();
        if (ctx is null) return null;
        foreach (var list in Functions.Values)
        {
            foreach (var fn in list)
            {
                if (fn.Identity == ctx.Identity || fn.Name == ctx.Name) return fn;
            }
        }

        return null;
    }

    internal FunctionContext? CurrentFunctionContext() => _functionStack.Count > 0 ? _functionStack.Peek() : null;

    internal ClassDecl? ResolveClass(string? name) =>
        name is not null && Classes.TryGetValue(name, out var cls) ? cls : null;

    internal StaticType? LookupFlowType(string name)
    {
        if (_flow.Variables.TryGetValue(name, out var varInfo))
            return EffectiveFlowType(name, varInfo);
        return null;
    }

    internal VarInfo? LookupVariable(string name)
    {
        if (_flow.Variables.TryGetValue(name, out var flowVar)) return flowVar;
        foreach (var scope in _scopes)
        {
            if (scope.Variables.TryGetValue(name, out var scoped)) return scoped;
        }

        if (Globals.TryGetValue(name, out var global)) return global;
        return null;
    }

    private string ResolveCanonical(string name)
    {
        var guard = 0;
        var current = name;
        while (_flow.Aliases.TryGetValue(current, out var alias) && guard++ < 8)
            current = alias;
        return current;
    }

    internal StaticType EffectiveFlowType(string name, VarInfo variable)
    {
        var canonical = ResolveCanonical(name);
        var isFlowLocal = _flow.Variables.ContainsKey(canonical) && !variable.IsFieldOrProperty;
        if (isFlowLocal && _flow.ProvenNull.Contains(canonical)) return StaticType.Null;
        if (isFlowLocal && _flow.NarrowedTypes.TryGetValue(canonical, out var narrowed))
            return narrowed;
        var type = variable.Type;
        if (isFlowLocal && _flow.ProvenNonNull.Contains(canonical) && type.IsNullable)
            return type.NonNullable();
        return type;
    }

    internal void MarkAssigned(string canonicalName)
    {
        if (_flow.Variables.TryGetValue(canonicalName, out var varInfo))
            varInfo.IsMutable = true;
        _flow.ProvenNonNull.Remove(canonicalName);
        _flow.ProvenNull.Remove(canonicalName);
        _flow.NarrowedTypes.Remove(canonicalName);
        if (CurrentFunctionContext() is { } ctx)
        {
            ctx.AssignedNames.Add(canonicalName);
        }

        _flow.KnownScalars.Remove(canonicalName);
        foreach (var writeSet in _tryWriteStacks)
        {
            writeSet.Add(canonicalName);
        }
    }

    private void WithdrawClosureWrites(string canonicalName)
    {
        if (!_closureWritesByVariable.TryGetValue(canonicalName, out var writes)) return;
        foreach (var name in writes)
        {
            var canonical = ResolveCanonical(name);
            _flow.ProvenNonNull.Remove(canonical);
            _flow.ProvenNull.Remove(canonical);
            _flow.NarrowedTypes.Remove(canonical);
            _flow.KnownScalars.Remove(canonical);
        }
    }

    private void WithdrawProofsAfterAwait()
    {
        // Stable readonly locals may keep proofs; shared/mutable state proofs are withdrawn after await.
        foreach (var key in _flow.ProvenNonNull.ToList())
        {
            var variable = LookupVariableRaw(key);
            if (variable is null || variable.IsMutable || variable.Depth < _functionStack.Count || variable.IsFieldOrProperty)
                _flow.ProvenNonNull.Remove(key);
        }

        foreach (var key in _flow.ProvenNull.ToList())
        {
            var variable = LookupVariableRaw(key);
            if (variable is null || variable.IsMutable || variable.Depth < _functionStack.Count)
                _flow.ProvenNull.Remove(key);
        }

        foreach (var key in _flow.NarrowedTypes.Keys.ToList())
        {
            var variable = LookupVariableRaw(key);
            if (variable is null || variable.IsMutable || variable.Depth < _functionStack.Count)
                _flow.NarrowedTypes.Remove(key);
        }
    }

    private VarInfo? LookupVariableRaw(string name)
    {
        return _flow.Variables.TryGetValue(name, out var v) ? v : LookupVariable(name);
    }

    private VarInfo? LookupOuterVariable(string name, string currentScopeIdentity)
    {
        foreach (var scope in _scopes)
        {
            if (scope.Identity == currentScopeIdentity) continue;
            if (scope.Variables.TryGetValue(name, out var info)) return info;
        }

        return Globals.TryGetValue(name, out var global) ? global : null;
    }

    private static bool TryGetIdentifierName(LangExpression? expression, out string name)
    {
        name = string.Empty;
        if (expression is LangId id)
        {
            name = id.IdName;
            return true;
        }

        return false;
    }

    private static SourcePosition? GetPosition(LangExpression? expression) => expression?.Position;

    internal static StaticRelatedLocation MakeRelated(SourcePosition position, string message) =>
        new(string.Empty, Math.Max(1, position.Line), Math.Max(0, position.Column),
            Math.Max(1, position.Line), Math.Max(0, position.Column), message);

    private StaticCallCandidateInfo MakeCandidateInfo(
        FunctionDecl candidate,
        bool selected,
        SemanticCandidateStatus status,
        string reason,
        StaticType returnType)
    {
        return new StaticCallCandidateInfo(
            candidate.Name,
            candidate.Identity,
            candidate.MethodOwner is null ? "function" : "method",
            candidate.Uri,
            Math.Max(1, candidate.Position.Line),
            Math.Max(0, candidate.Position.Column),
            returnType.IsUnknown ? "unknown" : returnType.DisplayName,
            candidate.Parameters.Count,
            candidate.Parameters.Count(p => p.DefaultValue is null && !p.IsParams),
            selected,
            status.ToString(),
            reason,
            string.Join(", ", candidate.Parameters.Select(p =>
                $"{p.IdName}{(string.IsNullOrWhiteSpace(p.AssumptionType) ? string.Empty : ": " + p.AssumptionType)}")));
    }

    private StaticTextEdit? BuildMissingFieldFix(ClassDecl classDecl, RecordFieldSyntax field, LangExpression? node)
    {
        _ = classDecl;
        // Provide a fix only when the constructor call is on the current URI and we can find its closing parenthesis.
        if (node is null) return null;
        var source = _options.SourceText;
        if (string.IsNullOrEmpty(source)) return null;
        var pos = node.Position;
        if (pos.Line <= 0) return null;
        var lines = source.Replace("\r\n", "\n").Split('\n');
        if (pos.Line > lines.Length) return null;
        var line = pos.Line - 1;
        var searchText = string.Join("\n", lines.Skip(line));
        var openIndex = searchText.IndexOf('(');
        if (openIndex < 0) return null;
        var depth = 0;
        var closeIndex = -1;
        for (var i = openIndex; i < searchText.Length; i++)
        {
            if (searchText[i] == '(') depth++;
            else if (searchText[i] == ')')
            {
                depth--;
                if (depth == 0) { closeIndex = i; break; }
            }
        }

        if (closeIndex < 0) return null;
        var absoluteOffset = (line == 0 ? 0 : lines.Take(line).Sum(l => l.Length + 1)) + closeIndex;
        var (closeLine, closeCol) = OffsetToPosition(source, absoluteOffset);
        var hasArgs = closeIndex > openIndex + 1;
        var prefix = hasArgs ? ", " : string.Empty;
        return new StaticTextEdit(_uri, closeLine, closeCol, closeLine, closeCol,
            $"{prefix}{field.Name}: ");
    }

    internal (int Line, int Column) OffsetToPosition(string source, int offset)
    {
        var normalized = source.Replace("\r\n", "\n");
        var line = 1;
        var col = 0;
        for (var i = 0; i < Math.Min(offset, normalized.Length); i++)
        {
            if (normalized[i] == '\n') { line++; col = 0; }
            else col++;
        }

        return (line, col);
    }
} 
