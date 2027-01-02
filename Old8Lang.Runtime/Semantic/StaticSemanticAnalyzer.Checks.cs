using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Execution;
using Old8Lang.LangParser;
using Old8Lang.TypeSystem;
using Old8Lang.Syntax;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private sealed class CasePatternInfo
    {
        public string? Label;
        public bool CoversAll;
        public bool IsDefault;
        public bool HasGuard;
        public PatternType PatternType;
        public LangExpression? PatternExpression;
        public MatchCase? MatchCase;
        public CaseStatement? SwitchCase;
        public SourcePosition Position;
    }

    // ------------------------------------------------------------------
    // match / switch expression and statement analysis
    // ------------------------------------------------------------------
    internal StaticType AnalyzeMatchExpression(MatchExpression match)
    {
        var valueType = InferExpression(match.MatchValue);
        var resultType = AnalyzePatternCases(
            match.MatchValue,
            valueType,
            [.. match.Cases.Select(c => new CasePatternInfo
            {
                Label = c.Type == PatternType.Value ? LabelForExpression(c.Pattern) : null,
                CoversAll = !HasGuard(c) && (c.IsWildcard || c.IsVariableBinding || OrPatternCoversAll(c.OrPattern)),
                IsDefault = !HasGuard(c) && (c.IsWildcard || c.IsVariableBinding || OrPatternCoversAll(c.OrPattern)),
                HasGuard = HasGuard(c),
                PatternType = c.Type,
                PatternExpression = c.Pattern,
                MatchCase = c,
                Position = CasePosition(c)
            })],
            resultExpr: c => c.MatchCase!.ResultExpression,
            match.Position,
            isStatement: false);
        return resultType;
    }

    private void AnalyzeSwitch(SwitchStatement switchStmt)
    {
        var valueType = InferExpression(switchStmt.SwitchExpression);
        AnalyzePatternCases(
            switchStmt.SwitchExpression,
            valueType,
            [.. switchStmt.SwitchCaseList.Select(c => new CasePatternInfo
            {
                Label = LabelForExpression(c.Expression),
                CoversAll = false,
                IsDefault = false,
                HasGuard = false,
                PatternType = PatternType.Value,
                PatternExpression = c.Expression,
                SwitchCase = c,
                Position = c.Position
            })],
            resultExpr: null,
            switchStmt.Position,
            isStatement: true,
            defaultBlock: switchStmt.DefaultBlockStatement);
    }

    private static bool HasGuard(MatchCase c) => c.GuardCondition is not null;

    private static SourcePosition CasePosition(MatchCase c) =>
        c.GuardCondition?.Position ?? c.Pattern?.Position ?? c.OrPattern?.Position ?? c.ResultExpression.Position;

    private static bool OrPatternCoversAll(StructuralOrPattern? orPattern) =>
        orPattern is not null && orPattern.Alternatives.Any(static alternative =>
            alternative is StructuralWildcardPattern or StructuralBindingPattern);

    private StaticType AnalyzePatternCases(
        LangExpression matchValue,
        StaticType valueType,
        List<CasePatternInfo> patterns,
        Func<CasePatternInfo, LangExpression>? resultExpr,
        SourcePosition constructPosition,
        bool isStatement,
        BlockStatement? defaultBlock = null)
    {
        _ = matchValue;
        var baseFlow = _flow.Clone();
        var liveFlows = new List<FlowState> { baseFlow.Clone() };
        var resultTypes = new List<StaticType>();
        var covered = new List<string>();
        var unionCoveredTags = new List<string>();
        var unreachableBranches = new List<string>();
        var fullCovered = false;
        var normalizedValueType = valueType.IsNullable ? valueType.NonNullable() : valueType;
        var valueUnionDecl = normalizedValueType.IsUnknown || normalizedValueType.IsDynamic
            ? null
            : ResolveUnion(normalizedValueType.Name);

        foreach (var info in patterns)
        {
            _flow.CopyFrom(baseFlow);

            if (info.PatternExpression is not null && info.PatternType == PatternType.Value)
            {
                InferExpression(info.PatternExpression, valueType);
            }

            // Unreachable detection before analysis.
            var casePos = info.Position;
            string? displayLabel = info.Label ?? (info.IsDefault ? "_" : null);
            var unionPattern = info.MatchCase?.UnionPattern;
            var unionPatterns = CollectUnionPatterns(info.MatchCase);
            var coveredUnionPatterns = unionPatterns
                .Where(pattern => UnionPatternCoversFullTag(pattern, valueType, valueUnionDecl))
                .ToList();
            var unionTagCovered = !info.HasGuard && coveredUnionPatterns.Count > 0;
            if (fullCovered)
            {
                unreachableBranches.Add(displayLabel ?? $"case@{casePos.Line}:{casePos.Column}");
                Report(StaticDiagnosticCodes.Unreachable,
                    "此分支位于已经覆盖全部取值的无守卫分支之后，不可达",
                    casePos, "exhaustiveness", proofError: true);
            }
            else if (info.Label is not null && covered.Contains(info.Label))
            {
                unreachableBranches.Add(info.Label);
                Report(StaticDiagnosticCodes.Unreachable,
                    $"重复的分支取值 '{info.Label}'，不可达",
                    casePos, "exhaustiveness", proofError: true);
            }
            else if (unionPatterns.Count > 0 &&
                     unionPatterns.All(pattern =>
                         UnionPatternMatchesDeclaration(pattern, valueType, valueUnionDecl) &&
                         unionCoveredTags.Contains(pattern.TagName, StringComparer.Ordinal)))
            {
                // 前序无守卫分支已覆盖该标签全部取值后，任何同标签后续分支
                // （带守卫、字面量或部分负载）都无法到达，与枚举同标签不可达规则一致。
                var tags = string.Join(", ",
                    unionPatterns.Select(pattern => $"{valueUnionDecl!.Name}.{pattern.TagName}"));
                unreachableBranches.Add(tags);
                Report(StaticDiagnosticCodes.Unreachable,
                    $"重复的 union 标签分支 '{tags}'，不可达",
                    casePos, "exhaustiveness", proofError: true);
            }

            BeginScope();
            var scopeIdentity = CurrentScope?.Identity;
            if (info.MatchCase is not null)
            {
                BindPatternVariables(info.MatchCase, valueType);
                if (info.MatchCase.GuardCondition is not null)
                {
                    InferExpression(info.MatchCase.GuardCondition);
                    AddEvidence("guard", $"case@{casePos.Line}:{casePos.Column}", casePos, StaticType.Bool,
                        TypeEvidenceKind.Inferred, SemanticUnknownReason.None,
                        "守卫条件不构成穷尽性覆盖证明", null, null, scopeIdentity);
                }
            }

            if (isStatement && info.SwitchCase is not null)
            {
                AnalyzeBlockBody(info.SwitchCase.BlockStatement, createScope: true);
            }
            else if (resultExpr is not null)
            {
                var result = InferExpression(resultExpr(info));
                resultTypes.Add(result);
            }

            var branchFlow = _flow.Clone();
            branchFlow.Terminated = false;
            branchFlow.Breaks = false;
            branchFlow.Continues = false;
            liveFlows.Add(branchFlow);

            EndScope();
            foreach (var key in _flow.Variables.Keys.ToList())
            {
                if (_flow.Variables[key].ScopeIdentity == scopeIdentity) _flow.Variables.Remove(key);
            }

            if (!info.HasGuard)
            {
                if (info.CoversAll || info.IsDefault)
                {
                    fullCovered = true;
                }
                else if (info.Label is not null && !covered.Contains(info.Label))
                {
                    covered.Add(info.Label);
                }
                if (unionTagCovered && !info.HasGuard)
                {
                    foreach (var pattern in coveredUnionPatterns)
                    {
                        if (!unionCoveredTags.Contains(pattern.TagName, StringComparer.Ordinal))
                            unionCoveredTags.Add(pattern.TagName);
                    }
                }
                if (valueUnionDecl is not null && !fullCovered &&
                    valueUnionDecl.Syntax.UnionTags.All(tag =>
                        unionCoveredTags.Contains(tag.Name, StringComparer.Ordinal)) &&
                    (!(valueType.IsNullable || valueType.IsNull) || covered.Contains("null")))
                {
                    fullCovered = true;
                }
            }
        }

        if (defaultBlock is not null)
        {
            _flow.CopyFrom(baseFlow);
            AnalyzeBlockBody(defaultBlock, createScope: true);
            var defaultFlow = _flow.Clone();
            defaultFlow.Terminated = false;
            defaultFlow.Breaks = false;
            defaultFlow.Continues = false;
            liveFlows.Add(defaultFlow);
        }

        var merged = liveFlows[0];
        for (var i = 1; i < liveFlows.Count; i++) merged = FlowState.Merge(merged, liveFlows[i]);
        merged.Terminated = false;
        merged.Breaks = false;
        merged.Continues = false;
        _flow.CopyFrom(merged);

        var hasDefault = fullCovered || defaultBlock is not null;
        EvaluateExhaustiveness(valueType, covered, hasDefault, unreachableBranches, constructPosition, isStatement,
            unionCoveredTags);

        return isStatement ? StaticType.Void : MergeReturnTypes(resultTypes);
    }

    private void BindPatternVariables(MatchCase matchCase, StaticType valueType)
    {
        if (matchCase.UnionPattern is { } unionPattern)
        {
            var names = new List<string>();
            CollectUnionBindingNames(unionPattern, names);
            foreach (var name in names)
                AddBinding(name, Unknown, explicitType: false, matchCase.ResultExpression.Position, false);
        }
        if (matchCase.OrPattern is { } orPattern)
        {
            foreach (var name in StructuralPatternRuntime.CollectBindingNames(orPattern))
                AddBinding(name, Unknown, explicitType: false, matchCase.ResultExpression.Position, false);
        }
        else if (matchCase.ObjectPattern is { } objectPattern)
        {
            foreach (var name in StructuralPatternRuntime.CollectBindingNames(objectPattern))
                AddBinding(name, Unknown, explicitType: false, matchCase.ResultExpression.Position, false);
        }
        else if (matchCase.ListPattern is { } listPattern)
        {
            foreach (var name in StructuralPatternRuntime.CollectBindingNames(listPattern))
                AddBinding(name, Unknown, explicitType: false, matchCase.ResultExpression.Position, false);
        }
        if (matchCase.Type == PatternType.TypeMatch)
        {
            var boundType = ResolveTypeAnnotationName(matchCase.TypeAnnotation);
            if (!string.IsNullOrWhiteSpace(matchCase.BindingVariable) && matchCase.BindingVariable != "_")
            {
                AddBinding(matchCase.BindingVariable!, boundType, explicitType: true,
                    matchCase.ResultExpression.Position, false);
                if (matchCase.GuardCondition is not null)
                {
                    ApplyConditionPremise(matchCase.GuardCondition, true, _flow);
                }
            }
        }
        else if (matchCase.Type == PatternType.VariableBinding)
        {
            if (!string.IsNullOrWhiteSpace(matchCase.BindingVariable) && matchCase.BindingVariable != "_")
            {
                AddBinding(matchCase.BindingVariable!, valueType, explicitType: false,
                    matchCase.ResultExpression.Position, false);
            }
        }
        else if (matchCase.Type == PatternType.Tuple && matchCase.TuplePattern is not null)
        {
            var index = 0;
            foreach (var element in matchCase.TuplePattern.Elements)
            {
                var name = element.Variable;
                if (!string.IsNullOrWhiteSpace(name) && name != "_" && !element.IsWildcard)
                {
                    var elem = valueType.IsTuple && index < valueType.Arguments.Count
                        ? valueType.Arguments[index] : Unknown;
                    AddBinding(name, elem, false, matchCase.ResultExpression.Position, false);
                }

                index++;
            }
        }
    }

    private static bool IsFullUnionPayloadCoverage(StructuralUnionPattern pattern)
    {
        foreach (var payload in pattern.PayloadPatterns)
        {
            if (payload is StructuralWildcardPattern or StructuralBindingPattern)
                continue;
            return false;
        }
        return true;
    }

    private static List<StructuralUnionPattern> CollectUnionPatterns(MatchCase? matchCase)
    {
        var result = new List<StructuralUnionPattern>();
        if (matchCase is null) return result;

        void Visit(StructuralPattern? pattern)
        {
            switch (pattern)
            {
                case StructuralUnionPattern union:
                    result.Add(union);
                    break;
                case StructuralOrPattern or:
                    foreach (var alternative in or.Alternatives)
                        Visit(alternative);
                    break;
            }
        }

        Visit(matchCase.UnionPattern);
        Visit(matchCase.OrPattern);
        return result;
    }

    private bool UnionPatternMatchesDeclaration(
        StructuralUnionPattern pattern,
        StaticType receiverType,
        ClassDecl? unionDecl)
    {
        if (unionDecl is null) return false;
        var patternDecl = ResolveUnion(pattern.TypeName);
        if (patternDecl is null || !SameUnionDeclaration(patternDecl, unionDecl)) return false;
        var receiverArguments = receiverType.Arguments.Select(a => a.DisplayName).ToList();
        if (!UnionRuntime.TypeArgumentsMatch(pattern.TypeArguments, receiverArguments)) return false;
        return unionDecl.Syntax.UnionTags.Any(t =>
            string.Equals(t.Name, pattern.TagName, StringComparison.Ordinal));
    }

    private bool UnionPatternCoversFullTag(
        StructuralUnionPattern pattern,
        StaticType receiverType,
        ClassDecl? unionDecl)
    {
        if (!UnionPatternMatchesDeclaration(pattern, receiverType, unionDecl)) return false;
        var tag = unionDecl!.Syntax.UnionTags.FirstOrDefault(t =>
            string.Equals(t.Name, pattern.TagName, StringComparison.Ordinal));
        if (tag is null) return false;
        return pattern.PayloadPatterns.Count == tag.Fields.Count && IsFullUnionPayloadCoverage(pattern);
    }

    private static bool SameUnionDeclaration(ClassDecl left, ClassDecl right) =>
        ReferenceEquals(left, right) ||
        (string.Equals(left.Uri, right.Uri, StringComparison.Ordinal) &&
         string.Equals(left.Name, right.Name, StringComparison.Ordinal));

    private static void CollectUnionBindingNames(StructuralPattern pattern, List<string> names)
    {
        switch (pattern)
        {
            case StructuralBindingPattern binding:
                names.Add(binding.Name);
                break;
            case StructuralUnionPattern union:
                foreach (var child in union.PayloadPatterns)
                    CollectUnionBindingNames(child, names);
                break;
            case StructuralListPattern list:
                foreach (var child in list.Elements)
                    CollectUnionBindingNames(child, names);
                if (list.Rest is { IsDiscard: false } rest)
                    names.Add(rest.Name);
                break;
            case StructuralObjectPattern obj:
                foreach (var field in obj.Fields)
                    CollectUnionBindingNames(field.Target, names);
                break;
            case StructuralOrPattern or:
                if (or.Alternatives.Count > 0)
                    CollectUnionBindingNames(or.Alternatives[0], names);
                break;
        }
    }

    private ClassDecl? ResolveUnion(string name)
    {
        var normalized = name.Trim();
        if (Classes.TryGetValue(normalized, out var direct) && direct.Syntax.IsUnion) return direct;
        return null;
    }

    private static List<string> UnionPayloadTypeNames(UnionTagSyntax tag) =>
        [.. tag.Fields.Select(f => f.Type)];

    private StaticType ResolveTypeAnnotationName(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return Unknown;
        var parsed = StaticType.Parse(annotation);
        if (!parsed.IsUnknown) return parsed;
        return new StaticType(annotation.Trim());
    }

    private void EvaluateExhaustiveness(
        StaticType valueType,
        List<string> covered,
        bool hasDefault,
        List<string> unreachableBranches,
        SourcePosition position,
        bool isStatement,
        List<string>? unionCoveredTags = null)
    {
        if (valueType.IsUnknown || valueType.IsDynamic)
        {
            RecordCoverage(new StaticBranchCoverage(_uri, Math.Max(1, position.Line), Math.Max(0, position.Column),
                "unknown", valueType.DisplayName, [], covered, [], unreachableBranches, hasDefault,
                false, true, false, "值类型证据不足，无法证明穷尽性"));
            return;
        }

        var isNullable = valueType.IsNullable || valueType.IsNull;
        var baseType = valueType.IsNullable ? valueType.NonNullable() : valueType;

        // Union domain (closed tag set declared by the nominal union type).
        var unionDecl = ResolveUnion(baseType.Name);
        if (unionDecl is not null)
        {
            var declared = unionDecl.Syntax.UnionTags
                .Select(tag => $"{unionDecl.Name}.{tag.Name}")
                .ToList();
            var coveredTags = unionCoveredTags ?? [];
            var missing = unionDecl.Syntax.UnionTags
                .Where(tag => !coveredTags.Contains(tag.Name, StringComparer.Ordinal))
                .Select(tag => $"{unionDecl.Name}.{tag.Name}")
                .ToList();
            if (isNullable && !covered.Contains("null", StringComparer.Ordinal))
                missing.Add("null");
            var exhaustive = hasDefault || missing.Count == 0;
            RecordCoverage(new StaticBranchCoverage(_uri, Math.Max(1, position.Line), Math.Max(0, position.Column),
                "union-closed", unionDecl.Name, declared, [.. covered, .. coveredTags.Select(t => $"{unionDecl.Name}.{t}")],
                missing, unreachableBranches, hasDefault, true, exhaustive, true,
                exhaustive
                    ? "union 声明标签集合已完全覆盖"
                    : "union 声明标签集合缺少分支；只有覆盖标签全部负载的模式才计入覆盖"));
            if (!exhaustive)
            {
                EmitNonExhaustive(missing, new StaticType(unionDecl.Name, baseType.Arguments, isNullable),
                    position, isStatement, openDomain: false);
            }
            return;
        }

        // Literal domains (closed finite sets) and aliases whose literal set is finite.
        if (TryResolveLiteralDomain(baseType.Name, out var literalDomain, out var literalOpen))
        {
            if (!literalOpen)
            {
                var missing = literalDomain.Where(d => !covered.Select(NormalizeLabel)
                    .Contains(d, StringComparer.Ordinal)).ToList();
                if (isNullable && !covered.Select(NormalizeLabel).Contains("null", StringComparer.Ordinal))
                    missing.Add("null");
                var exhaustive = hasDefault || missing.Count == 0;
                var display = baseType.Name;
                RecordCoverage(new StaticBranchCoverage(_uri, Math.Max(1, position.Line),
                    Math.Max(0, position.Column), "literal-closed", display, literalDomain,
                    covered, missing, unreachableBranches, hasDefault, true, exhaustive, true,
                    exhaustive ? "字面量取值域已完全覆盖" : "字面量取值域缺少分支"));
                if (!exhaustive)
                {
                    EmitNonExhaustive(missing, baseType, position, isStatement, openDomain: false);
                }

                return;
            }
        }

        // Boolean domain (closed).
        if (baseType.Name.Equals("bool", StringComparison.OrdinalIgnoreCase))
        {
            var declared = new List<string> { "true", "false" };
            if (isNullable) declared.Add("null");
            var missing = declared.Where(d => !covered.Contains(d)).ToList();
            var exhaustive = hasDefault || missing.Count == 0;
            RecordCoverage(new StaticBranchCoverage(_uri, Math.Max(1, position.Line), Math.Max(0, position.Column),
                "bool", valueType.DisplayName, declared, covered, missing, unreachableBranches, hasDefault,
                true, exhaustive, true,
                exhaustive ? "布尔取值域已完全覆盖" : "布尔取值域缺少分支"));
            if (!exhaustive)
            {
                EmitNonExhaustive(missing, baseType, position, isStatement, openDomain: false);
            }

            return;
        }

        // Enum domain: open by language design (undeclared numeric values are constructible),
        // so even complete named member coverage still requires an explicit default.
        var enumDecl = ResolveEnum(baseType.Name);
        if (enumDecl is not null)
        {
            var normalizedCovered = covered.Select(NormalizeLabel).ToList();
            var declared = enumDecl.Members.Select(m => $"{enumDecl.Name}.{m.Name}").ToList();
            var coveredEnumValues = enumDecl.Members
                .Where(m => normalizedCovered.Any(label => LabelMatchesEnumMember(enumDecl.Name, label, m.Name)))
                .Select(m => m.Value)
                .ToHashSet();
            var missing = enumDecl.Members
                .Where(m => !normalizedCovered.Any(label => LabelMatchesEnumMember(enumDecl.Name, label, m.Name)) &&
                            !coveredEnumValues.Contains(m.Value))
                .Select(m => $"{enumDecl.Name}.{m.Name}")
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (isNullable && !normalizedCovered.Contains("null"))
                missing.Add("null");
            var exhaustive = hasDefault;
            RecordCoverage(new StaticBranchCoverage(_uri, Math.Max(1, position.Line), Math.Max(0, position.Column),
                "enum-open", enumDecl.Name, declared, covered, missing,
                unreachableBranches, hasDefault, false, exhaustive,
                true,
                hasDefault
                    ? "枚举为开放取值域：默认分支保证兜底"
                    : missing.Count > 0
                        ? "枚举缺少成员分支且缺少默认分支；枚举可构造未声明值"
                        : "枚举为开放取值域：即使已覆盖声明成员，缺少默认分支仍不穷尽"));
            if (!exhaustive)
            {
                EmitNonExhaustive(missing, new StaticType(enumDecl.Name, [], isNullable), position, isStatement,
                    openDomain: true);
            }

            return;
        }

        // Nullable non-finite types cannot have membership exhaustively checked without a default.
        RecordCoverage(new StaticBranchCoverage(_uri, Math.Max(1, position.Line), Math.Max(0, position.Column),
            "open", valueType.DisplayName, [], covered, [], unreachableBranches, hasDefault,
            false, true, false, "取值域开放，穷尽性不可静态证明"));
    }

    private bool TryResolveLiteralDomain(string typeName, out List<string> literals, out bool openDomain)
    {
        literals = [];
        openDomain = false;
        var trimmed = typeName.Trim();
        var nullable = trimmed.EndsWith('?') && trimmed.Length > 1;
        if (nullable) trimmed = trimmed[..^1].Trim();
        if (TypeAliases.TryGetValue(trimmed, out var declaration) && !declaration.IsDistinct &&
            (declaration.Literals.Count > 0 || declaration.BroadTypes.Count > 0))
        {
            foreach (var literal in declaration.Literals)
            {
                literals.Add(literal.Kind switch
                {
                    LiteralKind.String => (literal.Value?.ToString() ?? string.Empty),
                    LiteralKind.Int => Convert.ToString(literal.Value, System.Globalization.CultureInfo.InvariantCulture) ?? "",
                    LiteralKind.Bool => literal.Value is true ? "true" : "false",
                    _ => literal.Value?.ToString() ?? string.Empty
                });
            }

            openDomain = declaration.BroadTypes.Count > 0;
            if (nullable) literals.Add("null");
            return literals.Count > 0 || openDomain;
        }

        var parts = TypeAliasRuntime.SplitTopLevel(trimmed, '|');
        var hasLiteral = false;
        var hasUnknownPart = false;
        foreach (var rawPart in parts)
        {
            var part = rawPart.Trim();
            var partNullable = part.EndsWith('?') && part.Length > 1;
            if (partNullable) part = part[..^1].Trim();
            if (part.Length >= 2 && part[0] == '"' && part[^1] == '"')
            {
                literals.Add(part[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\"));
                hasLiteral = true;
                if (partNullable) literals.Add("null");
                continue;
            }

            if (part is "true" or "false" ||
                int.TryParse(part, System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out _))
            {
                literals.Add(part);
                hasLiteral = true;
                if (partNullable) literals.Add("null");
                continue;
            }

            hasUnknownPart = true;
        }

        if (!hasLiteral) return false;
        openDomain = hasUnknownPart;
        if (nullable && !literals.Contains("null")) literals.Add("null");
        return true;
    }

    private void EmitNonExhaustive(
        List<string> missing,
        StaticType domainType,
        SourcePosition position,
        bool isStatement,
        bool openDomain)
    {
        var missingText = missing.Count > 0
            ? $"缺少分支: {string.Join(", ", missing)}"
            : "缺少默认分支（枚举可构造未声明的开放取值）";
        var labels = new List<string>(missing);
        if (openDomain && !labels.Contains("_")) labels.Add("_");
        var edits = BuildConstructInsertionFix(position, labels, isStatement);
        Report(StaticDiagnosticCodes.NonExhaustive,
            $"{domainType.DisplayName} 的匹配不穷尽：{missingText}",
            position, "exhaustiveness", proofError: true,
            fixTitle: missing.Count > 0
                ? $"补充缺失分支: {string.Join(", ", missing)}"
                : "补充默认分支",
            fixKind: StaticQuickFixKinds.AddMatchBranch,
            edits: edits);
    }

    private static string? LabelForExpression(LangExpression? expression)
    {
        if (expression is null) return null;
        switch (expression)
        {
            case ScalarLiteralExpression literal:
                return literal.Kind switch
                {
                    LiteralKind.Bool => literal.LiteralValue is true ? "true" : "false",
                    LiteralKind.Null => "null",
                    LiteralKind.Int or LiteralKind.Double or LiteralKind.Char or LiteralKind.String or LiteralKind.RawString
                        => NormalizeLabel((literal.LiteralValue?.ToString() ?? expression.ToString())!),
                    _ => expression.ToString()
                };
            case LangId id:
                if (id.IdName.Equals("null", StringComparison.OrdinalIgnoreCase)) return "null";
                if (id.IdName.Equals("true", StringComparison.OrdinalIgnoreCase)) return "true";
                if (id.IdName.Equals("false", StringComparison.OrdinalIgnoreCase)) return "false";
                return id.IdName;
            case Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } dot:
                var left = LabelForExpression(dot.Left);
                var right = LabelForExpression(dot.Right);
                if (!string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right))
                    return left + "." + right;
                return right ?? dot.Right?.ToString();
            default:
                return null;
        }
    }

    private static string NormalizeLabel(string label)
    {
        var trimmed = label.Trim();
        if (trimmed.Length >= 2 && ((trimmed[0] == '"' && trimmed[^1] == '"') ||
                                    (trimmed[0] == '\'' && trimmed[^1] == '\'')))
            return trimmed[1..^1];
        return trimmed;
    }

    private EnumDecl? ResolveEnum(string name)
    {
        var normalized = name;
        foreach (var pair in Enums)
        {
            if (pair.Key.Equals(normalized, StringComparison.OrdinalIgnoreCase)) return pair.Value;
            if (pair.Value.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase)) return pair.Value;
        }

        var dot = normalized.LastIndexOf('.');
        if (dot >= 0)
        {
            var tail = normalized[(dot + 1)..];
            foreach (var pair in Enums)
            {
                if (pair.Key.Equals(tail, StringComparison.OrdinalIgnoreCase)) return pair.Value;
                if (pair.Value.Name.Equals(tail, StringComparison.OrdinalIgnoreCase)) return pair.Value;
            }
        }

        return null;
    }

    private static bool LabelMatchesEnumMember(string enumName, string label, string member)
    {
        var trimmed = NormalizeLabel(label);
        if (trimmed.Equals(member, StringComparison.Ordinal)) return true;
        var dot = trimmed.LastIndexOf('.');
        if (dot < 0) return false;
        var qualifier = trimmed[..dot];
        var name = trimmed[(dot + 1)..];
        if (!name.Equals(member, StringComparison.Ordinal)) return false;
        if (qualifier.Equals(enumName, StringComparison.OrdinalIgnoreCase)) return true;
        var qdot = qualifier.LastIndexOf('.');
        return qdot >= 0 && qualifier[(qdot + 1)..].Equals(enumName, StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> BuildBranchInsertionLines(List<string> labels, bool isStatement, string indent)
    {
        var bodyIndent = indent + "    ";
        var lines = new List<string>();
        foreach (var label in labels)
        {
            if (isStatement)
            {
                if (label == "_")
                    lines.Add($"{indent}default:");
                else
                    lines.Add($"{indent}case {label}:");
                lines.Add($"{bodyIndent}break");
            }
            else
            {
                if (label == "_")
                    lines.Add($"{indent}default -> throw \"unhandled case\"");
                else
                    lines.Add($"{indent}case {label} -> throw \"unhandled case\"");
            }
        }

        return lines;
    }
}
