using Old8Lang.AST;
using Old8Lang.AST.Expression;

namespace Old8Lang.LangParser.Parsers;

public partial class PrimaryParser
{
    internal bool TryParseIfPatternRhs(LangExpression value, SourcePosition position, out LangExpression? result)
    {
        result = null;
        if (HasTopLevelIfPatternPipe())
        {
            var bindings = new List<(string Name, SourcePosition Position)>();
            var pattern = ParseIfOrPattern(bindings);
            EnsureUniqueStructuralBindings(bindings);
            result = new PatternConditionExpression(value, null, null, pattern, position);
            RegisterConditionBindings((PatternConditionExpression)result);
            return true;
        }

        if (CurrentToken.Type == LangTokenType.Identifier &&
            Peek().Type == LangTokenType.Colon)
        {
            var bindingToken = CurrentToken;
            var bindingName = bindingToken.Value;
            Expect(LangTokenType.Identifier);
            Expect(LangTokenType.Colon);
            if (CurrentToken.Type != LangTokenType.Identifier)
                throw CreateSyntaxError($"条件类型模式期望类型名，但得到 {CurrentToken.Type}");
            var typeName = CurrentToken.Value;
            Expect(LangTokenType.Identifier);
            result = new PatternConditionExpression(value, typeName, bindingName, null, position);
            RegisterConditionBindings((PatternConditionExpression)result);
            return true;
        }

        if (CurrentToken.Type == LangTokenType.LeftBrace && LooksLikeObjectPattern())
        {
            var bindings = new List<(string Name, SourcePosition Position)>();
            var pattern = ParseStructuralPatternElement(bindings);
            EnsureUniqueStructuralBindings(bindings);
            result = new PatternConditionExpression(value, null, null, pattern, position);
            RegisterConditionBindings((PatternConditionExpression)result);
            return true;
        }

        if (CurrentToken.Type == LangTokenType.LeftBracket && LooksLikeListPattern())
        {
            var bindings = new List<(string Name, SourcePosition Position)>();
            var pattern = ParseStructuralPatternElement(bindings);
            EnsureUniqueStructuralBindings(bindings);
            result = new PatternConditionExpression(value, null, null, pattern, position);
            RegisterConditionBindings((PatternConditionExpression)result);
            return true;
        }

        return false;
    }

    private void RegisterConditionBindings(PatternConditionExpression pattern)
    {
        foreach (var name in pattern.BindingNames)
            Context.AllowIfConditionBinding(name);
    }
}
