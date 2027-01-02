using Old8Lang.AST;
using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void WriteConstrainedFieldOverride(CSharpSourceWriter writer, ClassDecl decl, ClassDecl? parent)
    {
        var genericMark = PushGenericParameters(ClassGenericParameters(decl));
        try
        {
            var entries = new List<(string Name, string Annotation)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in decl.Fields)
            {
                var annotation = RuntimeAnnotation(field.Annotation);
                if (string.IsNullOrWhiteSpace(annotation)) continue;
                if (!seen.Add(field.Name)) continue;
                entries.Add((field.Name, annotation));
            }

            // 属性写入同样走 SetProperty -> GetConstrainedFieldAnnotation 的统一校验入口，
            // 以访问器形参注解为准，错误位置取赋值语句。
            foreach (var method in decl.Methods)
            {
                if (method.IsStatic) continue;
                if (!method.Name.StartsWith(PropertyRuntime.SetterPrefix, StringComparison.Ordinal) &&
                    !method.Name.StartsWith(PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal)) continue;
                var propertyName = PropertyNameFromAccessor(method.Name);
                if (seen.Contains(propertyName)) continue;
                var annotation = RuntimeAnnotation(method.Syntax.Parameters.LastOrDefault()?.AssumptionType);
                if (string.IsNullOrWhiteSpace(annotation)) continue;
                seen.Add(propertyName);
                entries.Add((propertyName, annotation));
            }

            if (entries.Count == 0) return;
            writer.WriteLine("public override string? GetConstrainedFieldAnnotation(string name) => name switch");
            writer.WriteLine("{");
            writer.Indent();
            foreach (var (name, annotation) in entries)
                writer.WriteLine($"{CSharpLiteralEncoder.String(name)} => {CSharpLiteralEncoder.String(annotation)},");
            writer.WriteLine(parent is null ? "_ => null" : "_ => base.GetConstrainedFieldAnnotation(name)");
            writer.Dedent();
            writer.WriteLine("};");
            writer.WriteLine();
        }
        finally
        {
            PopGenericParameters(genericMark);
        }
    }

    private static string PropertyNameFromAccessor(string methodName)
    {
        if (methodName.StartsWith(PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal))
            return methodName[PropertyRuntime.InitSetterPrefix.Length..];
        return methodName[PropertyRuntime.SetterPrefix.Length..];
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
            .Select(method => (method.Name, Arity: method.Syntax.Parameters.Count,
                Annotation: method.IsAsync && !ContainsYield(method.Syntax.Body)
                    ? "Task"
                    : method.Syntax.Id?.AssumptionType))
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
