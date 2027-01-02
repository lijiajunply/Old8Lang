using System.Globalization;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitMatchExpression(MatchExpression match)
    {
        var matchId = _localCounter++;
        var writer = new CSharpSourceWriter();
        var needsAsync = _inAsyncFunction && MatchNeedsAwait(match);
        writer.WriteRaw(needsAsync
            ? "await ((global::System.Func<global::System.Threading.Tasks.Task<object?>>)(async () =>\n{\n"
            : "((global::System.Func<object?>)(() =>\n{\n");
        writer.Indent();
        var subject = $"__match_{matchId}_value";
        writer.WriteLine($"object? {subject} = {EmitExpression(match.MatchValue)};");
        var caseIndex = 0;
        foreach (var matchCase in match.Cases)
        {
            EmitMatchCase(writer, matchCase, subject, matchId, caseIndex++);
        }

        writer.WriteLine(
            $"return global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.NoMatch({PositionExpression(match.Position)});");
        writer.Dedent();
        writer.WriteLine("}))()");
        return writer.ToSource();
    }

    private void EmitMatchCase(CSharpSourceWriter writer, MatchCase matchCase, string subject,
        int matchId, int caseIndex)
    {
        var okName = $"__match_{matchId}_ok_{caseIndex}";
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"bool {okName} = true;");
        PushScope();
        try
        {
            var slots = new Dictionary<string, LocalSlot>(StringComparer.Ordinal);
            foreach (var name in CollectMatchCaseBindings(matchCase))
            {
                if (slots.ContainsKey(name)) continue;
                var slot = DeclareLocal(null, name);
                slots[name] = slot;
                writer.WriteLine($"object? {slot.CSharpName} = null;");
                if (slot.HasDeletion)
                {
                    writer.WriteLine($"bool {slot.AliveName} = true;");
                }
            }

            EmitMatchCaseTest(writer, matchCase, subject, okName, slots, matchId, caseIndex);
            if (matchCase.GuardCondition is not null)
            {
                var guard = EmitExpression(matchCase.GuardCondition);
                writer.WriteLine(
                    $"if ({okName} && global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.GuardTrue({guard}))");
                writer.WriteLine("{");
                writer.WriteLine($"return {EmitExpression(matchCase.ResultExpression)};");
                writer.WriteLine("}");
            }
            else
            {
                writer.WriteLine($"if ({okName})");
                writer.WriteLine("{");
                writer.WriteLine($"return {EmitExpression(matchCase.ResultExpression)};");
                writer.WriteLine("}");
            }
        }
        finally
        {
            PopScope();
        }

        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitMatchCaseTest(CSharpSourceWriter writer, MatchCase matchCase, string subject,
        string okName, Dictionary<string, LocalSlot> slots, int matchId, int caseIndex)
    {
        switch (matchCase.Type)
        {
            case PatternType.Wildcard:
                break;

            case PatternType.VariableBinding:
                if (!string.IsNullOrEmpty(matchCase.BindingVariable) && matchCase.BindingVariable != "_")
                {
                    EmitBind(writer, slots, matchCase.BindingVariable!, subject, okName);
                }
                break;

            case PatternType.Value:
                EmitMatchValueCase(writer, matchCase, subject, okName, matchId, caseIndex);
                break;

            case PatternType.Tuple:
                EmitMatchTupleCase(writer, matchCase, subject, okName, slots);
                break;

            case PatternType.TypeMatch:
                EmitMatchTypeCase(writer, matchCase, subject, okName, slots);
                break;

            case PatternType.Range:
                EmitMatchRangeCase(writer, matchCase, subject, okName);
                break;

            case PatternType.Object:
                if (matchCase.ObjectPattern is null)
                {
                    writer.WriteLine($"{okName} = false;");
                    return;
                }
                EmitStructuralPattern(writer, matchCase.ObjectPattern, subject, okName, slots);
                break;

            case PatternType.List:
                if (matchCase.ListPattern is null)
                {
                    writer.WriteLine($"{okName} = false;");
                    return;
                }
                EmitStructuralPattern(writer, matchCase.ListPattern, subject, okName, slots);
                break;

            case PatternType.Union:
                if (matchCase.UnionPattern is null)
                {
                    writer.WriteLine($"{okName} = false;");
                    return;
                }
                EmitStructuralPattern(writer, matchCase.UnionPattern, subject, okName, slots);
                break;

            case PatternType.Or:
                if (matchCase.OrPattern is null)
                {
                    writer.WriteLine($"{okName} = false;");
                    return;
                }
                EmitStructuralPattern(writer, matchCase.OrPattern, subject, okName, slots);
                break;

            default:
                writer.WriteLine($"{okName} = false;");
                break;
        }
    }

    private void EmitMatchValueCase(CSharpSourceWriter writer, MatchCase matchCase, string subject,
        string okName, int matchId, int caseIndex)
    {
        if (matchCase.Pattern is null)
        {
            writer.WriteLine($"{okName} = false;");
            return;
        }

        var patternExpression = EmitExpression(matchCase.Pattern);
        if (matchCase.UnionPattern is null)
        {
            writer.WriteLine($"if ({okName})");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine(
                $"if (!global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Equal({subject}, {patternExpression}))");
            writer.WriteLine($"{okName} = false;");
            writer.Dedent();
            writer.WriteLine("}");
            return;
        }

        var unionOk = $"__match_{matchId}_union_{caseIndex}";
        var union = matchCase.UnionPattern;
        writer.WriteLine($"bool {unionOk} = false;");
        writer.WriteLine($"if ({okName})");
        writer.WriteLine("{");
        writer.Indent();
        var unionIdentity = EmitUnionPatternIdentity(union.TypeName) ?? "null";
        var unionTypeName = ResolveClassForUnionPattern(union.TypeName)?.Name ?? union.TypeName;
        writer.WriteLine(
            $"{unionOk} = global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.MatchesUnion(" +
            $"{subject}, {CSharpLiteralEncoder.String(unionTypeName)}, " +
            $"{CSharpLiteralEncoder.String(union.TagName)}, {EmitTypeArgumentArray(union.TypeArguments)}, 0, " +
            $"{unionIdentity});");
        writer.WriteLine($"if (!{unionOk})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"if (!global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Equal({subject}, {patternExpression}))");
        writer.WriteLine($"{okName} = false;");
        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitMatchTupleCase(CSharpSourceWriter writer, MatchCase matchCase, string subject,
        string okName, Dictionary<string, LocalSlot> slots)
    {
        if (matchCase.TuplePattern is null)
        {
            writer.WriteLine($"{okName} = false;");
            return;
        }

        var items = $"__match_tuple_{_localCounter++}";
        var elements = matchCase.TuplePattern.Elements;
        writer.WriteLine($"if ({okName})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"object?[]? {items} = global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.GetTupleItems({subject});");
        writer.WriteLine($"if ({items} is null || {items}.Length != {elements.Count})");
        writer.WriteLine($"{okName} = false;");
        writer.WriteLine("else");
        writer.WriteLine("{");
        writer.Indent();
        for (var index = 0; index < elements.Count; index++)
        {
            var element = elements[index];
            var elementValue = $"{items}[{index}]";
            if (element.IsWildcard)
            {
                continue;
            }

            if (element.Variable is not null)
            {
                if (element.Variable != "_")
                {
                    EmitBind(writer, slots, element.Variable, elementValue, okName);
                }
                continue;
            }

            if (element.Value is null) continue;
            var expected = EmitExpression(element.Value);
            writer.WriteLine($"if ({okName})");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine(
                $"if (!global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Equal({elementValue}, {expected}))");
            writer.WriteLine($"{okName} = false;");
            writer.Dedent();
            writer.WriteLine("}");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitMatchTypeCase(CSharpSourceWriter writer, MatchCase matchCase, string subject,
        string okName, Dictionary<string, LocalSlot> slots)
    {
        if (matchCase.TypeAnnotation is null)
        {
            writer.WriteLine($"{okName} = false;");
            return;
        }

        writer.WriteLine($"if ({okName})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"if (!global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.MatchType(" +
            $"{subject}, {CSharpLiteralEncoder.String(matchCase.TypeAnnotation)}))");
        writer.WriteLine($"{okName} = false;");
        if (!string.IsNullOrEmpty(matchCase.BindingVariable) && matchCase.BindingVariable != "_")
        {
            writer.WriteLine("else");
            writer.WriteLine("{");
            writer.Indent();
            EmitBind(writer, slots, matchCase.BindingVariable!, subject, okName, guard: false);
            writer.Dedent();
            writer.WriteLine("}");
        }

        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitMatchRangeCase(CSharpSourceWriter writer, MatchCase matchCase, string subject,
        string okName)
    {
        if (matchCase.RangePattern is null)
        {
            writer.WriteLine($"{okName} = false;");
            return;
        }

        var start = EmitExpression(matchCase.RangePattern.Start);
        var end = EmitExpression(matchCase.RangePattern.End);
        writer.WriteLine($"if ({okName})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"if (!global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.MatchRange(" +
            $"{subject}, {start}, {end}, " +
            $"{(matchCase.RangePattern.IncludeStart ? "true" : "false")}, " +
            $"{(matchCase.RangePattern.IncludeEnd ? "true" : "false")}))");
        writer.WriteLine($"{okName} = false;");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitStructuralPattern(CSharpSourceWriter writer, StructuralPattern pattern, string valueExpression,
        string okName, Dictionary<string, LocalSlot> slots)
    {
        switch (pattern)
        {
            case StructuralWildcardPattern:
                break;

            case StructuralBindingPattern binding:
                EmitBind(writer, slots, binding.Name, valueExpression, okName);
                break;

            case StructuralLiteralPattern literal:
                writer.WriteLine($"if ({okName})");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine(
                    $"if (!global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.LiteralEquals(" +
                    $"{EmitStructuralLiteral(literal.LiteralValue)}, {valueExpression}))");
                writer.WriteLine($"{okName} = false;");
                writer.Dedent();
                writer.WriteLine("}");
                break;

            case StructuralObjectPattern objectPattern:
                EmitStructuralObjectPattern(writer, objectPattern, valueExpression, okName, slots);
                break;

            case StructuralListPattern listPattern:
                EmitStructuralListPattern(writer, listPattern, valueExpression, okName, slots);
                break;

            case StructuralUnionPattern unionPattern:
                EmitStructuralUnionPattern(writer, unionPattern, valueExpression, okName, slots);
                break;

            case StructuralRestPattern:
                break;

            case StructuralTypePattern typePattern:
                writer.WriteLine($"if ({okName})");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine(
                    $"if (!global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.MatchType(" +
                    $"{valueExpression}, {CSharpLiteralEncoder.String(typePattern.TypeName)}))");
                writer.WriteLine($"{okName} = false;");
                if (!string.IsNullOrEmpty(typePattern.BindingName) && typePattern.BindingName != "_")
                {
                    writer.WriteLine("else");
                    writer.WriteLine("{");
                    writer.Indent();
                    EmitBind(writer, slots, typePattern.BindingName!, valueExpression, okName, guard: false);
                    writer.Dedent();
                    writer.WriteLine("}");
                }

                writer.Dedent();
                writer.WriteLine("}");
                break;

            case StructuralTuplePattern tuplePattern:
            {
                var tupleItems = $"__match_tuple_{_localCounter++}";
                writer.WriteLine($"if ({okName})");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine(
                    $"object?[]? {tupleItems} = global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics." +
                    $"GetTupleItems({valueExpression});");
                writer.WriteLine($"if ({tupleItems} is null || {tupleItems}.Length != {tuplePattern.Elements.Count})");
                writer.WriteLine($"{okName} = false;");
                writer.WriteLine("else");
                writer.WriteLine("{");
                writer.Indent();
                for (var index = 0; index < tuplePattern.Elements.Count; index++)
                {
                    EmitStructuralPattern(writer, tuplePattern.Elements[index],
                        $"{tupleItems}[{index}]", okName, slots);
                }

                writer.Dedent();
                writer.WriteLine("}");
                writer.Dedent();
                writer.WriteLine("}");
                break;
            }

            case StructuralRangePattern rangePattern:
                writer.WriteLine($"if ({okName})");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine(
                    $"if (!global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.MatchRange(" +
                    $"{valueExpression}, {EmitStructuralLiteral(rangePattern.Start)}, " +
                    $"{EmitStructuralLiteral(rangePattern.End)}, " +
                    $"{(rangePattern.IncludeStart ? "true" : "false")}, " +
                    $"{(rangePattern.IncludeEnd ? "true" : "false")}))");
                writer.WriteLine($"{okName} = false;");
                writer.Dedent();
                writer.WriteLine("}");
                break;

            case StructuralOrPattern orPattern:
                writer.WriteLine($"if ({okName})");
                writer.WriteLine("{");
                writer.Indent();
                var matchedName = $"__match_or_{_localCounter++}";
                writer.WriteLine($"bool {matchedName} = false;");
                foreach (var alternative in orPattern.Alternatives)
                {
                    var altOk = $"__match_or_{_localCounter++}_ok";
                    writer.WriteLine($"if (!{matchedName})");
                    writer.WriteLine("{");
                    writer.Indent();
                    writer.WriteLine($"bool {altOk} = true;");
                    EmitStructuralPattern(writer, alternative, valueExpression, altOk, slots);
                    writer.WriteLine($"if ({altOk}) {matchedName} = true;");
                    writer.Dedent();
                    writer.WriteLine("}");
                }

                writer.WriteLine($"if (!{matchedName})");
                writer.WriteLine($"{okName} = false;");
                writer.Dedent();
                writer.WriteLine("}");
                break;

            default:
                writer.WriteLine($"{okName} = false;");
                break;
        }
    }

    private void EmitStructuralObjectPattern(CSharpSourceWriter writer, StructuralObjectPattern pattern,
        string valueExpression, string okName, Dictionary<string, LocalSlot> slots)
    {
        var objectName = $"__match_obj_{_localCounter++}";
        writer.WriteLine($"if ({okName})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"object? {objectName} = {valueExpression};");
        writer.WriteLine(
            $"if (!global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.IsObjectLike({objectName}))");
        writer.WriteLine($"{okName} = false;");
        writer.WriteLine("else");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var field in pattern.Fields)
        {
            var memberName = $"__match_member_{_localCounter++}";
            writer.WriteLine($"if ({okName})");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"object? {memberName};");
            writer.WriteLine(
                $"if (!global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.TryGetMember(" +
                $"{objectName}, {CSharpLiteralEncoder.String(field.MemberName)}, out {memberName}))");
            writer.WriteLine($"{okName} = false;");
            writer.WriteLine("else");
            writer.WriteLine("{");
            writer.Indent();
            EmitStructuralPattern(writer, field.Target, memberName, okName, slots);
            writer.Dedent();
            writer.WriteLine("}");
            writer.Dedent();
            writer.WriteLine("}");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitStructuralListPattern(CSharpSourceWriter writer, StructuralListPattern pattern,
        string valueExpression, string okName, Dictionary<string, LocalSlot> slots)
    {
        var listName = $"__match_list_{_localCounter++}";
        var fixedCount = pattern.Elements.Count;
        writer.WriteLine($"if ({okName})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"object?[]? {listName} = global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.GetListItems({valueExpression});");
        var lengthCondition = pattern.Rest is null
            ? $"{listName} is null || {listName}.Length != {fixedCount}"
            : $"{listName} is null || {listName}.Length < {fixedCount}";
        writer.WriteLine($"if ({lengthCondition})");
        writer.WriteLine($"{okName} = false;");
        writer.WriteLine("else");
        writer.WriteLine("{");
        writer.Indent();
        for (var index = 0; index < pattern.Elements.Count; index++)
        {
            EmitStructuralPattern(writer, pattern.Elements[index], $"{listName}[{index}]", okName, slots);
        }

        if (pattern.Rest is { IsDiscard: false } rest)
        {
            EmitBind(writer, slots, rest.Name,
                $"global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.RestTail({listName}, {fixedCount})",
                okName);
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitStructuralUnionPattern(CSharpSourceWriter writer, StructuralUnionPattern pattern,
        string valueExpression, string okName, Dictionary<string, LocalSlot> slots)
    {
        var payloadName = $"__match_payload_{_localCounter++}";
        writer.WriteLine($"if ({okName})");
        writer.WriteLine("{");
        writer.Indent();
        var unionIdentity = EmitUnionPatternIdentity(pattern.TypeName) ?? "null";
        var unionTypeName = ResolveClassForUnionPattern(pattern.TypeName)?.Name ?? pattern.TypeName;
        writer.WriteLine(
            $"object?[]? {payloadName} = global::Old8Lang.Runtime.IlSupport.IlMatchIntrinsics.TryGetUnionPayload(" +
            $"{valueExpression}, {CSharpLiteralEncoder.String(unionTypeName)}, " +
            $"{CSharpLiteralEncoder.String(pattern.TagName)}, {EmitTypeArgumentArray(pattern.TypeArguments)}, " +
            $"{pattern.PayloadPatterns.Count}, {unionIdentity});");
        writer.WriteLine($"if ({payloadName} is null)");
        writer.WriteLine($"{okName} = false;");
        writer.WriteLine("else");
        writer.WriteLine("{");
        writer.Indent();
        for (var index = 0; index < pattern.PayloadPatterns.Count; index++)
        {
            EmitStructuralPattern(writer, pattern.PayloadPatterns[index], $"{payloadName}[{index}]", okName, slots);
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private static void EmitBind(CSharpSourceWriter writer, Dictionary<string, LocalSlot> slots,
        string name, string valueExpression, string okName, bool guard = true)
    {
        if (!slots.TryGetValue(name, out var slot))
        {
            return;
        }

        if (guard)
        {
            writer.WriteLine($"if ({okName})");
            writer.WriteLine("{");
            writer.Indent();
        }

        writer.WriteLine($"{slot.CSharpName} = {valueExpression};");
        if (slot.HasDeletion)
        {
            writer.WriteLine($"{slot.AliveName} = true;");
        }

        if (guard)
        {
            writer.Dedent();
            writer.WriteLine("}");
        }
    }
}
