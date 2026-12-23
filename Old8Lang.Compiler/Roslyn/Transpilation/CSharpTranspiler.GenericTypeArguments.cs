using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private readonly Dictionary<LocalSlot, IReadOnlyList<string>> _localClassTypeArguments =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalSlot, string> _localClassTypes =
        new(ReferenceEqualityComparer.Instance);

    private void RecordLocalClassType(LocalSlot slot, ClassDecl classDecl, LangExpression value)
    {
        if (!classDecl.IsClass) return;
        _localClassTypes[slot] = classDecl.Name;
        if (TryResolveConstructorTypeArguments(value, classDecl, out var typeArguments))
            _localClassTypeArguments[slot] = typeArguments;
    }

    private static bool TryResolveConstructorTypeArguments(
        LangExpression expression,
        ClassDecl classDecl,
        out IReadOnlyList<string> typeArguments)
    {
        typeArguments = [];
        var genericParameters = classDecl.Node.Syntax.GenericParameters;
        if (genericParameters is not { Count: > 0 }) return false;

        IReadOnlyList<string> provided = expression is GenericInstanceExpression { BaseExpression: LangId id } generic &&
                                         string.Equals(id.IdName, classDecl.Name, StringComparison.Ordinal)
            ? generic.TypeArguments
            : [];
        try
        {
            typeArguments = GenericDefaultResolver.Fill(genericParameters, provided, expression.Position);
            return typeArguments.Count == genericParameters.Count;
        }
        catch (Old8Exception)
        {
            return false;
        }
    }

    private bool IsBuiltinResultDeclaration()
    {
        if (!_classes.TryGetValue("Result", out var resultClass) &&
            !_externalClasses.TryGetValue("Result", out resultClass))
            return false;
        return string.Equals(resultClass.Node.Syntax.Position.FileName,
            Old8Lang.Execution.ResultPrelude.FileName, StringComparison.Ordinal);
    }

    private bool TryResolveReceiverClassTypeArguments(LangId receiverId,
        out IReadOnlyList<string> typeArguments)
    {
        if (_topLevelClassTypeArguments.TryGetValue(receiverId.IdName, out typeArguments!))
            return true;
        if (FindLocal(receiverId.IdName) is { } slot &&
            _localClassTypeArguments.TryGetValue(slot, out typeArguments!))
            return true;
        typeArguments = [];
        return false;
    }

    private static string ReplaceGenericTypeParameters(
        string annotation,
        IReadOnlyList<GenericParameter> genericParameters,
        IReadOnlyList<string> typeArguments)
    {
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var argIndex = 0; argIndex < genericParameters.Count && argIndex < typeArguments.Count; argIndex++)
            mapping[genericParameters[argIndex].Name] = typeArguments[argIndex];
        if (mapping.Count == 0) return annotation;

        var builder = new System.Text.StringBuilder(annotation.Length);
        var index = 0;
        while (index < annotation.Length)
        {
            var ch = annotation[index];
            if (ch == '"')
            {
                var quoteStart = index++;
                while (index < annotation.Length && annotation[index] != '"') index++;
                if (index < annotation.Length) index++;
                builder.Append(annotation, quoteStart, index - quoteStart);
                continue;
            }

            if (!(char.IsLetter(ch) || ch == '_'))
            {
                builder.Append(ch);
                index++;
                continue;
            }

            var start = index++;
            while (index < annotation.Length &&
                   (char.IsLetterOrDigit(annotation[index]) || annotation[index] == '_'))
            {
                index++;
            }

            var token = annotation[start..index];
            builder.Append(mapping.TryGetValue(token, out var replacement) ? replacement : token);
        }

        return builder.ToString();
    }
}
