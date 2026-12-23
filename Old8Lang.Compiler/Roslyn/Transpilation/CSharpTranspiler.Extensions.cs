using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private sealed record ExtensionMethodDecl(
        string TargetTypeName,
        string MethodName,
        string CSharpName,
        FunctionSyntax Syntax,
        SourcePosition Position,
        IReadOnlyList<GenericParameter>? TargetGenericParameters);

    private readonly List<ExtensionMethodDecl> _extensionMethods = [];

    private void InitializeExtensions()
    {
        _extensionMethods.Clear();
        var index = 0;
        foreach (var statement in _program.ImportStatements.Concat(_program.OtherStatements))
        {
            if (statement is not ExtensionDeclaration declaration) continue;
            foreach (var method in declaration.ExtensionMethods)
            {
                if (method.Id is null) continue;
                var methodName = method.Id.IdName;
                var csharpName = CSharpIdentifierEscaper.Escape(
                    $"{_modulePrefix}__ext_{index++}_{declaration.TargetTypeName}_{methodName}");
                _extensionMethods.Add(new ExtensionMethodDecl(
                    declaration.TargetTypeName,
                    methodName,
                    csharpName,
                    method,
                    method.Position,
                    declaration.TargetGenericParameters));
            }
        }
    }

    private bool HasExtensionMethod(string methodName)
    {
        if (_extensionMethods.Any(extension => extension.MethodName == methodName)) return true;
        foreach (var imported in _imports.ImportedModules.Values)
        {
            foreach (var statement in imported.Program.ImportStatements.Concat(imported.Program.OtherStatements))
            {
                if (statement is not ExtensionDeclaration declaration) continue;
                if (declaration.ExtensionMethods.Any(method =>
                        string.Equals(method.Id?.IdName, methodName, StringComparison.Ordinal)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private FunctionDecl ToExtensionFunctionDecl(ExtensionMethodDecl extension)
    {
        var parameters = new List<LangId>
        {
            new("__receiver", "object", position: extension.Position)
        };
        parameters.AddRange(extension.Syntax.Parameters);
        return new FunctionDecl(
            extension.MethodName,
            extension.CSharpName,
            parameters,
            extension.Syntax.Body,
            false,
            false,
            false,
            extension.Position,
            extension.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToArray(),
            null,
            null,
            extension.Syntax.GenericParameters,
            extension.Syntax.Id?.AssumptionType);
    }

    private void WriteExtensionMethods(CSharpSourceWriter writer)
    {
        foreach (var extension in _extensionMethods)
        {
            var decl = ToExtensionFunctionDecl(extension);
            writer.WriteLine();
            writer.WriteLine(
                $"private object? {decl.CSharpName}(global::Old8Lang.Runtime.IlSupport.IlCallArguments __call)");
            writer.WriteLine("{");
            writer.Indent();
            var savedPrefix = _globalPrefix;
            var savedManager = _managerExpression;
            var savedThis = _thisExpression;
            ResetScopes();
            _functionDepth = 0;
            _globalPrefix = string.Empty;
            _managerExpression = "__manager";
            _thisExpression = "this";
            _bindThisToFirstParameter = true;
            try
            {
                EmitFunctionBody(writer, decl);
            }
            finally
            {
                _globalPrefix = savedPrefix;
                _managerExpression = savedManager;
                _thisExpression = savedThis;
                _bindThisToFirstParameter = false;
            }

            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private void EmitExtensionRegistrations(CSharpSourceWriter writer)
    {
        foreach (var extension in _extensionMethods)
        {
            var decl = ToExtensionFunctionDecl(extension);
            var genericNames = extension.TargetGenericParameters?
                .Select(static parameter => parameter.Name).ToArray() ?? [];
            var constraints = EmitGenericConstraintArray(extension.TargetGenericParameters);
            var parameters = extension.Syntax.Parameters;
            var parameterNames = string.Join(", ", parameters.Select(parameter =>
                CSharpLiteralEncoder.String(parameter.IdName)));
            var parameterTypes = string.Join(", ", parameters.Select(parameter =>
            {
                var annotation = GenericParameterAnnotation(parameter.AssumptionType);
                return annotation is null ? "null" : CSharpLiteralEncoder.String(annotation);
            }));
            var optional = string.Join(", ", parameters.Select(parameter =>
                HasRealDefaultValue(parameter) ? "true" : "false"));
            var hasParams = parameters.Any(static parameter => parameter.IsParams);
            var returnAnnotation = extension.Syntax.Id?.AssumptionType;
            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.IlExtensionBridge.Register(__manager, " +
                $"{CSharpLiteralEncoder.String(extension.TargetTypeName)}, " +
                $"{CSharpLiteralEncoder.String(extension.MethodName)}, " +
                $"{EmitRawFunctionValueReference(decl)}, " +
                $"{EmitGenericParameterNameArray(genericNames)}, {constraints}, " +
                $"new string[] {{ {parameterNames} }}, new string?[] {{ {parameterTypes} }}, " +
                $"new bool[] {{ {optional} }}, {(hasParams ? "true" : "false")}, " +
                $"{(string.IsNullOrWhiteSpace(returnAnnotation) ? "null" : CSharpLiteralEncoder.String(returnAnnotation))});");
        }
    }
}
