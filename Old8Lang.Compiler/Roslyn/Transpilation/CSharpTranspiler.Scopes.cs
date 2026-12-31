using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void PushScope()
    {
        _scopes.Push(new Dictionary<string, LocalSlot>(StringComparer.Ordinal));
        _functionScopes.Push(new Dictionary<string, FunctionDecl>(StringComparer.Ordinal));
        _pendingFunctions.Push([]);
        _directLambdaScopes.Push(new Dictionary<string, DirectLambdaInfo>(StringComparer.Ordinal));
        _pendingDirectLambdas.Push([]);
    }

    private void PopScope()
    {
        _scopes.Pop();
        _functionScopes.Pop();
        _pendingFunctions.Pop();
        _directLambdaScopes.Pop();
        _pendingDirectLambdas.Pop();
    }

    private LocalSlot? FindLocal(string name)
    {
        foreach (var scope in _scopes)
        {
            if (scope.TryGetValue(name, out var slot))
            {
                return slot;
            }
        }

        return null;
    }

    private LocalSlot? FindLocalInCurrentFunction(string name)
    {
        var remaining = _scopes.Count - _currentFunctionScopeBaseDepth;
        foreach (var scope in _scopes)
        {
            if (remaining-- <= 0) break;
            if (scope.TryGetValue(name, out var slot))
            {
                return slot;
            }
        }

        return null;
    }

    private LocalSlot DeclareLocal(CSharpSourceWriter? writer, string name, string? annotation = null)
    {
        var id = _localCounter++;
        var normalizedAnnotation = NormalizeAnnotation(annotation);
        var isConst = annotation is not null &&
                      NormalizeAnnotation(annotation)?.Equals("const", StringComparison.OrdinalIgnoreCase) == true;
        var hasDeletion = _deletedNames.Contains(name);
        var clrType = hasDeletion || isConst || !IsPlainScalarAnnotation(normalizedAnnotation)
            ? null
            : TryScalarClrType(normalizedAnnotation);
        var classType = hasDeletion || isConst || clrType is not null || _lockedNames.Contains(name)
            ? null
            : NativeAnnotationType(normalizedAnnotation).ClassName;
        var isPrivateList = _privateLists.Contains(name);
        var runtimeAnnotation = RuntimeAnnotation(normalizedAnnotation);
        var annotationName = clrType is null && classType is null && !isPrivateList && runtimeAnnotation is not null ? $"__ann_l_{id}" : null;
        var slot = new LocalSlot(CSharpIdentifierEscaper.Escape($"__l_{id}_{name}"), hasDeletion,
            $"__alive_l_{id}", annotationName, isConst, normalizedAnnotation, clrType, classType, isPrivateList);
        _scopes.Peek()[name] = slot;
        if (writer is not null)
        {
            writer.WriteLine(clrType is null
                ? $"{(isPrivateList ? ListType + "?" : SlotType(slot).ClrText)} {slot.CSharpName} = null;"
                : $"{ClrTypeKeyword(clrType)} {slot.CSharpName} = {DefaultLiteral(clrType)};");
            if (slot.HasDeletion)
            {
                writer.WriteLine($"bool {slot.AliveName} = true;");
            }

            if (annotationName is not null)
            {
                writer.WriteLine($"string? {annotationName} = {CSharpLiteralEncoder.String(runtimeAnnotation)};");
            }
        }

        return slot;
    }

    private string FieldName(string name) => CSharpIdentifierEscaper.Escape(_modulePrefix + "__g_" + name);

    private string AliveName(string name) => CSharpIdentifierEscaper.Escape(_modulePrefix + "__alive_" + name);

    private string AnnotationFieldName(string name) => CSharpIdentifierEscaper.Escape(_modulePrefix + "__ann_" + name);

    private string PositionExpression(SourcePosition position)
    {
        var line = position.Line > 0 ? position.Line : 1;
        var column = Math.Max(0, position.Column);
        var file = !string.IsNullOrEmpty(position.FileName) ? position.FileName : _sourcePath;
        return $"new global::Old8Lang.SourcePosition({line}, {column}, {CSharpLiteralEncoder.String(file)})";
    }

    private string RuntimePositionExpression(SourcePosition position)
    {
        var line = position.Line > 0 ? position.Line : 1;
        var column = Math.Max(0, position.Column);
        return $"new global::Old8Lang.SourcePosition({line}, {column})";
    }

    private static bool HasRealDefaultValue(LangId parameter) =>
        parameter.DefaultValue is not null &&
        !(parameter.DefaultValue is LambdaExpression && string.IsNullOrWhiteSpace(parameter.AssumptionType));

    private static CompilerException Unsupported(string message, SourcePosition position) =>
        new($"ROSLYN_R1_UNSUPPORTED: {message}", position);
}
