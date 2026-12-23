using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void WriteRequiredOverrides(CSharpSourceWriter writer, ClassDecl decl, ClassDecl? parent)
    {
        var markers = decl.Fields
            .Where(field => field.Name.StartsWith(PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            .ToList();
        if (markers.Count == 0) return;
        writer.WriteLine();
        writer.WriteLine("public override void MarkRequiredAssigned(string name)");
        writer.WriteLine("{");
        writer.Indent();
        if (parent is not null) writer.WriteLine("base.MarkRequiredAssigned(name);");
        writer.WriteLine("switch (name)");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var marker in markers)
        {
            var memberName = marker.Name[PropertyRuntime.RequiredMarkerPrefix.Length..];
            writer.WriteLine(
                $"case {CSharpLiteralEncoder.String(memberName)}: {marker.CSharpName} = false; break;");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine();
        writer.WriteLine("public override bool TryGetMissingRequired(out string name)");
        writer.WriteLine("{");
        writer.Indent();
        if (parent is not null && parent.Fields.Any(field =>
                field.Name.StartsWith(PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal)))
        {
            writer.WriteLine("if (base.TryGetMissingRequired(out name)) return true;");
        }

        foreach (var marker in markers)
        {
            var memberName = marker.Name[PropertyRuntime.RequiredMarkerPrefix.Length..];
            writer.WriteLine(
                $"if (global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({marker.CSharpName})) " +
                $"{{ name = {CSharpLiteralEncoder.String(memberName)}; return true; }}");
        }

        writer.WriteLine("name = string.Empty; return false;");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void WriteInvariantCheckMethod(CSharpSourceWriter writer, ClassDecl decl)
    {
        writer.WriteLine();
        writer.WriteLine("private void __checkInvariant()");
        writer.WriteLine("{");
        writer.Indent();
        EmitInvariantCheck(writer, decl, "this");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitInvariantCheck(CSharpSourceWriter writer, ClassDecl decl, string receiver)
    {
        if (decl.InvariantContract is not { HasInvariants: true } contract) return;
        foreach (var clause in contract.Invariants)
        {
            var condition = EmitContractPredicate(clause.Predicate, decl, receiver);
            var okName = $"__inv_ok_{_localCounter++}";
            var reasonName = $"__inv_reason_{_localCounter++}";
            writer.WriteLine($"bool {okName} = false;");
            writer.WriteLine($"string? {reasonName} = null;");
            writer.WriteLine("try");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"{okName} = ({condition});");
            writer.Dedent();
            writer.WriteLine("}");
            writer.WriteLine("catch (global::System.OverflowException)");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"{reasonName} = \"整数算术运算溢出\";");
            writer.Dedent();
            writer.WriteLine("}");
            writer.WriteLine($"if (!{okName})");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine(
                $"throw new global::Old8Lang.Error.InvariantError(" +
                $"{PositionExpression(clause.Position)}, {CSharpLiteralEncoder.String(decl.Name)}, " +
                $"{clause.OverallIndex}, {CSharpLiteralEncoder.String(clause.Text)}, null, {reasonName});");
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private string EmitContractPredicate(ContractPredicate predicate, ClassDecl decl, string receiver)
    {
        switch (predicate)
        {
            case ContractLiteralPredicate literal:
                return literal.Value.Kind == ContractScalarKind.Int
                    ? literal.Value.IntValue.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : literal.Value.BoolValue ? "true" : "false";
            case ContractFieldPredicate fieldPredicate:
            {
                var field = decl.Fields.FirstOrDefault(candidate => candidate.Name == fieldPredicate.FieldName);
                string access;
                if (field is not null && receiver == "this")
                {
                    access = $"{receiver}.{field.CSharpName}";
                }
                else if (field is not null && receiver == "__instance")
                {
                    access = $"{receiver}.GetField({CSharpLiteralEncoder.String(fieldPredicate.FieldName)}, " +
                             $"new global::Old8Lang.SourcePosition())";
                }
                else
                {
                    access = $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.GetMember({receiver}, " +
                             $"{CSharpLiteralEncoder.String(fieldPredicate.FieldName)}, new global::Old8Lang.SourcePosition())";
                }
                return fieldPredicate.ScalarKind == ContractScalarKind.Int
                    ? $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({access})"
                    : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToBool({access})";
            }
            case ContractNotPredicate not:
                return $"!({EmitContractPredicate(not.Operand, decl, receiver)})";
            case ContractAndPredicate and:
                return $"({EmitContractPredicate(and.Left, decl, receiver)}) && " +
                       $"({EmitContractPredicate(and.Right, decl, receiver)})";
            case ContractOrPredicate or:
                return $"({EmitContractPredicate(or.Left, decl, receiver)}) || " +
                       $"({EmitContractPredicate(or.Right, decl, receiver)})";
            case ContractComparisonPredicate comparison:
            {
                var left = EmitContractPredicate(comparison.Left, decl, receiver);
                var right = EmitContractPredicate(comparison.Right, decl, receiver);
                const string ops = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics";
                return comparison.Operator switch
                {
                    ContractComparisonOperator.Equal => $"{ops}.Equal({left}, {right})",
                    ContractComparisonOperator.NotEqual => $"{ops}.NotEqual({left}, {right})",
                    ContractComparisonOperator.Greater => $"{ops}.Greater({left}, {right})",
                    ContractComparisonOperator.Less => $"{ops}.Less({left}, {right})",
                    ContractComparisonOperator.GreaterEqual => $"{ops}.GreaterEqual({left}, {right})",
                    ContractComparisonOperator.LessEqual => $"{ops}.LessEqual({left}, {right})",
                    _ => "false"
                };
            }
            case ContractArithmeticPredicate arithmetic:
            {
                const string arithmeticOps = "global::Old8Lang.Runtime.IlSupport.IlContractArithmetic";
                var left = EmitContractPredicate(arithmetic.Left, decl, receiver);
                if (arithmetic.Operator == ContractArithmeticOperator.Negate)
                    return $"{arithmeticOps}.Negate({left})";
                var right = EmitContractPredicate(arithmetic.Right!, decl, receiver);
                var method = arithmetic.Operator switch
                {
                    ContractArithmeticOperator.Add => "Add",
                    ContractArithmeticOperator.Subtract => "Subtract",
                    _ => "Multiply"
                };
                return $"{arithmeticOps}.{method}({left}, {right})";
            }
            case ContractParameterPredicate or ContractResultPredicate or ContractOldFieldPredicate:
                return "true";
            default:
                return "true";
        }
    }
}
