using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void WriteReflectionMetadataRegistrations(CSharpSourceWriter writer)
    {
        var declarations = _classOrder.Where(decl => !decl.IsExternal &&
            string.Equals(decl.ModulePrefix, _modulePrefix, StringComparison.Ordinal)).ToList();
        if (declarations.Count == 0) return;
        writer.WriteLine("if (global::Old8Lang.Runtime.IlSupport.IlReflectionRegistry.BeginRegistration(" +
                         $"{_managerExpression}, this, {CSharpLiteralEncoder.String(_moduleId)}))");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var decl in declarations)
        {
            var interfaces = string.Join(", ", decl.Interfaces.Select(CSharpLiteralEncoder.String));
            var mixins = string.Join(", ", decl.Mixins.Select(CSharpLiteralEncoder.String));
            var instanceFields = decl.Fields.Where(static field => !field.IsStatic)
                .Select(FieldDescriptor).ToArray();
            var staticFields = decl.Fields.Where(static field => field.IsStatic)
                .Select(FieldDescriptor).ToArray();
            var instanceMethods = decl.Methods.Where(static method => !method.IsStatic)
                .Select(MethodDescriptor).ToArray();
            var staticMethods = decl.Methods.Where(static method => method.IsStatic)
                .Select(MethodDescriptor).ToArray();
            var parentName = decl.ParentName is not null &&
                             _classes.TryGetValue(decl.ParentName, out var parentDecl)
                ? parentDecl.Name
                : decl.ParentName;
            var parent = parentName is null
                ? "null"
                : CSharpLiteralEncoder.String(parentName);
            writer.WriteLine(
                "global::Old8Lang.Runtime.IlSupport.IlReflectionRegistry.RegisterClass(" +
                $"{_managerExpression}, {CSharpLiteralEncoder.String(decl.Name)}, {parent}, " +
                $"{(decl.IsInterface ? "true" : "false")}, false, {(decl.IsMixin ? "true" : "false")}, " +
                $"new string[] {{ {interfaces} }}, new string[] {{ {mixins} }}, " +
                $"new string[] {{ {string.Join(", ", instanceFields.Select(CSharpLiteralEncoder.String))} }}, " +
                $"new string[] {{ {string.Join(", ", staticFields.Select(CSharpLiteralEncoder.String))} }}, " +
                $"new string[] {{ {string.Join(", ", instanceMethods.Select(CSharpLiteralEncoder.String))} }}, " +
                $"new string[] {{ {string.Join(", ", staticMethods.Select(CSharpLiteralEncoder.String))} }});");
            if (decl.IsClass)
            {
                writer.WriteLine(
                    "global::Old8Lang.Runtime.IlSupport.IlReflectionRegistry.RegisterFactory(" +
                    $"{_managerExpression}, {CSharpLiteralEncoder.String(decl.Name)}, " +
                    $"__call => {_globalPrefix}{decl.FactoryName}(__call));");
            }
        }

        writer.Dedent();
        writer.WriteLine("}");
    }

    private static string FieldDescriptor(ClassFieldDecl field)
    {
        var isPublic = !field.IsPrivate && !field.IsProtected;
        var typeName = field.Annotation ?? string.Empty;
        return string.Join('\u001f', field.Name, typeName, field.IsStatic ? "1" : "0",
            isPublic ? "1" : "0", "0");
    }

    private static string MethodDescriptor(ClassMethodDecl method)
    {
        var isPublic = !method.IsPrivate && !method.IsProtected;
        var parameterCount = method.Syntax.Parameters.Count;
        var isAbstract = method.Syntax.IsDeclarationOnly ? "1" : "0";
        return string.Join('\u001f', method.Name, method.IsStatic ? "1" : "0",
            isPublic ? "1" : "0", isAbstract, parameterCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "0", method.Syntax.Id?.AssumptionType ?? string.Empty);
    }
}
