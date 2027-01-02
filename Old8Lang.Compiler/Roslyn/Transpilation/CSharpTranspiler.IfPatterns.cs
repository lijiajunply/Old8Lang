using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void EmitIf(CSharpSourceWriter writer, IfStatement ifStatement)
    {
        var children = ifStatement.Children.ToList();
        EmitIfBranch(writer, children, 0, ifStatement.ElseBlock);
    }

    private void EmitIfBranch(CSharpSourceWriter writer, IReadOnlyList<IfChild> children, int index,
        BlockStatement? elseBlock)
    {
        if (index >= children.Count)
        {
            if (elseBlock is not null)
            {
                writer.WriteLine("else");
                EmitBlock(writer, elseBlock);
            }

            return;
        }

        var child = children[index];
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            DeclarePatternBindings(writer, child.Condition);
            var condition = EmitConditionExpression(child.Condition);
            writer.WriteLine($"if ({condition})");
            EmitBlock(writer, child.Block);
            if (index + 1 < children.Count || elseBlock is not null)
            {
                writer.WriteLine("else");
                writer.WriteLine("{");
                writer.Indent();
                PushScope();
                try
                {
                    EmitIfBranchBody(writer, children, index + 1, elseBlock);
                    EmitPendingFunctions(writer);
                }
                finally
                {
                    PopScope();
                    writer.Dedent();
                    writer.WriteLine("}");
                }
            }
            EmitPendingFunctions(writer);
        }
        finally
        {
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private void EmitIfBranchBody(CSharpSourceWriter writer, IReadOnlyList<IfChild> children, int index,
        BlockStatement? elseBlock)
    {
        if (index >= children.Count)
        {
            if (elseBlock is not null) EmitBlock(writer, elseBlock);
            return;
        }

        var child = children[index];
        DeclarePatternBindings(writer, child.Condition);
        var condition = EmitConditionExpression(child.Condition);
        writer.WriteLine($"if ({condition})");
        EmitBlock(writer, child.Block);
        if (index + 1 < children.Count || elseBlock is not null)
        {
            writer.WriteLine("else");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                EmitIfBranchBody(writer, children, index + 1, elseBlock);
                EmitPendingFunctions(writer);
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }
        }
    }

    private void DeclarePatternBindings(CSharpSourceWriter writer, LangExpression condition,
        bool forceShadow = false)
    {
        var patterns = new List<PatternConditionExpression>();
        CollectPatternConditions(condition, patterns);
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pattern in patterns)
        {
            foreach (var name in pattern.BindingNames)
            {
                if (name == "_" || !declared.Add(name)) continue;
                if (!forceShadow && FindLocal(name) is not null) continue;
                DeclareLocal(writer, name, null);
            }
        }
    }

    private static void CollectPatternConditions(LangExpression? expression, List<PatternConditionExpression> output)
    {
        switch (expression)
        {
            case null:
                return;
            case PatternConditionExpression pattern:
                output.Add(pattern);
                CollectPatternConditions(pattern.MatchedValue, output);
                return;
            case Operation operation:
                CollectPatternConditions(operation.Left, output);
                CollectPatternConditions(operation.Right, output);
                return;
            case AwaitExpression awaitExpression:
                CollectPatternConditions(awaitExpression.Expression, output);
                return;
            case TernaryExpression ternary:
                CollectPatternConditions(ternary.Condition, output);
                CollectPatternConditions(ternary.TrueExpression, output);
                CollectPatternConditions(ternary.FalseExpression, output);
                return;
        }
    }

    private string EmitPatternCondition(PatternConditionExpression pattern)
    {
        var descriptor = EmitPatternDescriptor(pattern);
        var value = EmitExpression(pattern.MatchedValue);
        var bindings = "__pb_" + _localCounter++;
        var parts = new List<string>
        {
            $"global::Old8Lang.Runtime.IlSupport.IlPatternIntrinsics.Match(" +
            $"{descriptor}, {value}, {_managerExpression}, out var {bindings})"
        };
        var names = pattern.BindingNames;
        for (var index = 0; index < names.Count; index++)
        {
            var slot = FindLocal(names[index]);
            if (slot is null)
            {
                throw new CompilerException(
                    $"条件模式绑定变量 '{names[index]}' 未在当前作用域声明", pattern.Position);
            }

            parts.Add(
                $"global::Old8Lang.Runtime.IlSupport.IlPatternIntrinsics.Bind(" +
                $"out {slot.CSharpName}, {bindings}, {index})");
        }

        return string.Join(" && ", parts);
    }

    private string EmitPatternDescriptor(PatternConditionExpression pattern)
    {
        if (pattern.Structure is not null)
        {
            return $"new object?[] {{ \"s\", {EmitStructuralPatternDescriptor(pattern.Structure)} }}";
        }

        var typeName = pattern.TypeName ?? string.Empty;
        var binding = string.IsNullOrEmpty(pattern.BindingName) ? "null" : CSharpLiteralEncoder.String(pattern.BindingName);
        return $"new object?[] {{ \"t\", {CSharpLiteralEncoder.String(typeName)}, {binding} }}";
    }

    private string EmitStructuralPatternDescriptor(StructuralPattern pattern)
    {
        return pattern switch
        {
            StructuralWildcardPattern => "new object?[] { \"w\" }",
            StructuralBindingPattern binding =>
                $"new object?[] {{ \"b\", {CSharpLiteralEncoder.String(binding.Name)} }}",
            StructuralObjectPattern objectPattern =>
                "new object?[] { \"o\", new object?[] { " +
                string.Join(", ", objectPattern.Fields.Select(field =>
                    $"new object?[] {{ {CSharpLiteralEncoder.String(field.MemberName)}, {EmitStructuralPatternDescriptor(field.Target)} }}")) +
                " } }",
            StructuralListPattern listPattern =>
                "new object?[] { \"l\", new object?[] { " +
                string.Join(", ", listPattern.Elements.Select(EmitStructuralPatternDescriptor)) +
                $" }}, {(listPattern.Rest is null ? "null" : EmitStructuralPatternDescriptor(listPattern.Rest))} }}",
            StructuralRestPattern rest =>
                $"new object?[] {{ \"r\", {CSharpLiteralEncoder.String(rest.Name)}, {(rest.IsDiscard ? "true" : "false")} }}",
            StructuralLiteralPattern literal =>
                $"new object?[] {{ \"v\", {EmitStructuralLiteralDescriptor(literal.LiteralValue)} }}",
            StructuralUnionPattern unionPattern =>
                "new object?[] { \"u\", " +
                $"{CSharpLiteralEncoder.String(unionPattern.TypeName)}, " +
                $"{CSharpLiteralEncoder.String(unionPattern.TagName)}, " +
                "new object?[] { " +
                string.Join(", ", unionPattern.PayloadPatterns.Select(EmitStructuralPatternDescriptor)) +
                " }, new object?[] { " +
                string.Join(", ", unionPattern.TypeArguments.Select(CSharpLiteralEncoder.String)) +
                $" }}, {(EmitUnionPatternIdentity(unionPattern.TypeName) ?? "null")} }}",
            StructuralTypePattern typePattern =>
                "new object?[] { \"t\", " +
                $"{CSharpLiteralEncoder.String(typePattern.TypeName)}, " +
                $"{(typePattern.BindingName is null ? "null" : CSharpLiteralEncoder.String(typePattern.BindingName))} }}",
            StructuralTuplePattern tuplePattern =>
                "new object?[] { \"p\", new object?[] { " +
                string.Join(", ", tuplePattern.Elements.Select(EmitStructuralPatternDescriptor)) +
                " } }",
            StructuralRangePattern rangePattern =>
                "new object?[] { \"g\", " +
                $"{EmitStructuralLiteralDescriptor(rangePattern.Start)}, " +
                $"{EmitStructuralLiteralDescriptor(rangePattern.End)}, " +
                $"{(rangePattern.IncludeStart ? "true" : "false")}, " +
                $"{(rangePattern.IncludeEnd ? "true" : "false")} }}",
            StructuralOrPattern orPattern =>
                "new object?[] { \"|\", new object?[] { " +
                string.Join(", ", orPattern.Alternatives.Select(EmitStructuralPatternDescriptor)) +
                " } }",
            _ => "new object?[] { \"w\" }"
        };
    }

    private static string EmitStructuralLiteralDescriptor(object? value)
    {
        return value switch
        {
            null => "null",
            string text => CSharpLiteralEncoder.String(text),
            bool boolean => boolean ? "true" : "false",
            char character => CSharpLiteralEncoder.Char(character),
            int integer => integer.ToString(System.Globalization.CultureInfo.InvariantCulture),
            long longValue => longValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
            double doubleValue => CSharpLiteralEncoder.Double(doubleValue),
            float floatValue => CSharpLiteralEncoder.Float(floatValue),
            _ => CSharpLiteralEncoder.String(value.ToString())
        };
    }
}
