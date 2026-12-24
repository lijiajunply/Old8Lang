using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void WriteConstrainedFieldOverride(CSharpSourceWriter writer, ClassDecl decl, ClassDecl? parent)
    {
        var fields = decl.Fields
            .Where(field => TypeSystem.TypeAliasRuntime.MayRequireValidation(field.Annotation) ||
                            LayoutOf(decl, field) is { Storage.IsNative: true })
            .ToList();
        if (fields.Count == 0) return;
        writer.WriteLine("public override string? GetConstrainedFieldAnnotation(string name) => name switch");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var field in fields)
            writer.WriteLine($"{CSharpLiteralEncoder.String(field.Name)} => {CSharpLiteralEncoder.String(field.Annotation!)},");
        writer.WriteLine(parent is null ? "_ => null" : "_ => base.GetConstrainedFieldAnnotation(name)");
        writer.Dedent();
        writer.WriteLine("};");
        writer.WriteLine();
    }

    private void WriteInstanceMethodMetadataOverrides(CSharpSourceWriter writer, ClassDecl decl, ClassDecl? parent)
    {
        WriteConstrainedFieldOverride(writer, decl, parent);
        writer.WriteLine("public override bool HasInstanceMethodWithParameterCount(string name, int parameterCount)");
        writer.WriteLine("{");
        writer.Indent();
        var instanceSignatures = decl.Methods
            .Where(static method => !method.IsStatic)
            .Select(static method => (method.Name, Arity: method.Syntax.Parameters.Count))
            .Distinct()
            .ToList();
        var signatureChecks = instanceSignatures
            .Select(static signature =>
                $"(name == {CSharpLiteralEncoder.String(signature.Name)} && parameterCount == {signature.Arity})")
            .ToList();
        if (signatureChecks.Count == 0)
        {
            writer.WriteLine(parent is null
                ? "return false;"
                : "return base.HasInstanceMethodWithParameterCount(name, parameterCount);");
        }
        else
        {
            var check = string.Join(" || ", signatureChecks);
            writer.WriteLine(parent is null
                ? $"return {check};"
                : $"return {check} || base.HasInstanceMethodWithParameterCount(name, parameterCount);");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine();
        writer.WriteLine("public override string? GetInstanceMethodReturnAnnotation(string name, int parameterCount)");
        writer.WriteLine("{");
        writer.Indent();
        var annotatedSignatures = decl.Methods
            .Where(static method => !method.IsStatic)
            .Select(static method => (method.Name, Arity: method.Syntax.Parameters.Count,
                Annotation: method.Syntax.Id?.AssumptionType))
            .Where(static signature => signature.Annotation is not null)
            .Distinct()
            .ToList();
        if (annotatedSignatures.Count == 0)
        {
            writer.WriteLine(parent is null
                ? "return null;"
                : "return base.GetInstanceMethodReturnAnnotation(name, parameterCount);");
        }
        else
        {
            writer.WriteLine("if (name == \"DisposeAsync\" && parameterCount == 0)");
            writer.WriteLine("{");
            writer.Indent();
            foreach (var signature in annotatedSignatures)
            {
                writer.WriteLine(
                    $"if (name == {CSharpLiteralEncoder.String(signature.Name)} && parameterCount == {signature.Arity}) " +
                    $"return {CSharpLiteralEncoder.String(signature.Annotation!)};");
            }

            writer.WriteLine(parent is null
                ? "return null;"
                : "return base.GetInstanceMethodReturnAnnotation(name, parameterCount);");
            writer.Dedent();
            writer.WriteLine("}");
            writer.WriteLine(parent is null
                ? "return null;"
                : "return base.GetInstanceMethodReturnAnnotation(name, parameterCount);");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine();
    }
}
