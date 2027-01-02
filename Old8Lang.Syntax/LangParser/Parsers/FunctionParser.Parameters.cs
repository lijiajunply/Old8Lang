using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;

namespace Old8Lang.LangParser.Parsers;

public partial class FunctionParser
{
    /// <summary>判断当前记号是否可以开始一个声明式形参（普通标识符或解构模式）。</summary>
    internal bool CanStartParameter(LangToken token) => token.Type is
        LangTokenType.Identifier or LangTokenType.Func or LangTokenType.Class
        or LangTokenType.If or LangTokenType.Else or LangTokenType.While or LangTokenType.For
        or LangTokenType.Return or LangTokenType.Import or LangTokenType.True or LangTokenType.False
        or LangTokenType.Params or LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.LeftBracket;

    /// <summary>解析完整形参列表（调用方已消费左括号，当前处于右括号或首个形参前）。</summary>
    internal ParsedParameterList ParseDeclarativeParameterList()
    {
        var result = new ParsedParameterList();
        if (!CanStartParameter(CurrentToken))
            return result;

        ParseParameterItem(result);
        while (CurrentToken.Type == LangTokenType.Comma)
        {
            Expect(LangTokenType.Comma);
            if (!CanStartParameter(CurrentToken))
                throw CreateSyntaxError("参数列表的逗号后缺少参数");
            ParseParameterItem(result);
        }

        return result;
    }

    /// <summary>解析一个形参并追加到结果：普通参数复用既有语法，元组/对象/数组模式降级为隐藏形参 + 解构语句。</summary>
    internal void ParseParameterItem(ParsedParameterList result)
    {
        if (CurrentToken.Type is not (LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.LeftBracket))
        {
            var parameter = ParseTypedIdentifier(true);
            // 与解构绑定重名必须在解析期拒绝；普通形参之间的重复留给
            // ParameterListValidator 在函数签名完成时校验，避免把 `(x, x * x)`
            // 这类元组表达式在 Lambda 试探解析中误判成语法错误。
            if (parameter.IdName != "_" && result.DestructuredNames.Contains(parameter.IdName))
            {
                throw CreateSyntaxError(parameter.Position, parameter.IdName,
                    $"函数参数解构中重复绑定变量 '{parameter.IdName}'");
            }

            result.Parameters.Add(parameter);
            result.DeclaredNames.Add(parameter.IdName);
            return;
        }

        var position = CreateSourcePosition(CurrentToken);
        var pattern = ParseParameterPatternAtom();
        var typeAnnotation = string.Empty;
        LangExpression? defaultValue = null;
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            Expect(LangTokenType.Colon);
            typeAnnotation = ParseComplexTypeAnnotation();
            if (string.IsNullOrEmpty(typeAnnotation))
                throw CreateSyntaxError("形参解构模式后的类型注解不能为空");
        }

        if (CurrentToken.Type == LangTokenType.Assignment)
        {
            Expect(LangTokenType.Assignment);
            defaultValue = expressionParserFactory().ParseExpression();
        }

        var bindings = new List<(string Name, SourcePosition Position)>();
        CollectParameterPatternBindings(pattern, bindings);
        var seen = new HashSet<string>(result.DeclaredNames, StringComparer.Ordinal);
        foreach (var (name, bindingPosition) in bindings)
        {
            if (!seen.Add(name))
                throw CreateSyntaxError(bindingPosition, name, $"函数参数解构中重复绑定变量 '{name}'");
        }

        var hiddenName = Context.CreateTempName("param");
        while (seen.Contains(hiddenName) || result.DeclaredNames.Contains(hiddenName))
            hiddenName = Context.CreateTempName("param");
        // 未显式注解的隐藏形参用 any，避免 IL Lambda 的「形参必须标注类型」规则拒绝合成参数。
        var hiddenAnnotation = string.IsNullOrEmpty(typeAnnotation) ? "any" : typeAnnotation;
        var hidden = new LangId(hiddenName, hiddenAnnotation, defaultValue, false, position);
        result.Parameters.Add(hidden);
        ParameterPatternLowerer.Lower(pattern, hidden, Context, result.DestructuringStatements);
        foreach (var (name, _) in bindings)
        {
            result.DeclaredNames.Add(name);
            result.DestructuredNames.Add(name);
        }
    }

    private StructuralPattern ParseParameterPatternAtom()
    {
        var token = CurrentToken;
        var position = CreateSourcePosition(token);
        switch (token.Type)
        {
            case LangTokenType.LeftParen:
            {
                Expect(LangTokenType.LeftParen);
                var elements = new List<StructuralPattern>();
                while (CurrentToken.Type != LangTokenType.RightParen)
                {
                    if (CurrentToken.Type == LangTokenType.EndOfFile)
                        throw CreateSyntaxError("参数元组解构模式缺少右括号 ')'");
                    elements.Add(ParseParameterPatternAtom());
                    if (CurrentToken.Type == LangTokenType.Comma)
                    {
                        Expect(LangTokenType.Comma);
                        if (CurrentToken.Type == LangTokenType.RightParen) break;
                    }
                    else if (CurrentToken.Type != LangTokenType.RightParen)
                    {
                        throw CreateSyntaxError(
                            $"参数元组解构元素之间期望 ',' 或 ')'，但得到 {CurrentToken.Type}");
                    }
                }

                Expect(LangTokenType.RightParen);
                if (elements.Count == 0)
                    throw CreateSyntaxError(position, "()", "参数元组解构模式至少需要一个元素");
                return new StructuralTuplePattern(elements, position);
            }

            case LangTokenType.LeftBrace:
            {
                Expect(LangTokenType.LeftBrace);
                var fields = new List<StructuralObjectField>();
                while (CurrentToken.Type != LangTokenType.RightBrace)
                {
                    if (CurrentToken.Type == LangTokenType.EndOfFile)
                        throw CreateSyntaxError("参数对象解构模式缺少右大括号 '}'");
                    if (CurrentToken.Type != LangTokenType.Identifier)
                        throw CreateSyntaxError(
                            $"参数对象解构字段名必须是标识符，但得到 {CurrentToken.Type}");
                    var memberToken = CurrentToken;
                    var memberPosition = CreateSourcePosition(memberToken);
                    var memberName = memberToken.Value;
                    if (memberName == "_")
                        throw CreateSyntaxError(memberPosition, "_", "'_' 不能作为对象解构字段名");
                    Expect(LangTokenType.Identifier);

                    StructuralPattern target;
                    if (CurrentToken.Type == LangTokenType.Colon)
                    {
                        Expect(LangTokenType.Colon);
                        if (CurrentToken.Type == LangTokenType.Identifier &&
                            IsTypeLikeParameterTarget(CurrentToken.Value) &&
                            Peek().Type != LangTokenType.Colon)
                        {
                            var typeName = ParseComplexTypeAnnotation();
                            if (string.IsNullOrEmpty(typeName))
                                throw CreateSyntaxError("参数对象解构字段类型注解不能为空");
                            target = new StructuralTypePattern(typeName, memberName, memberPosition);
                        }
                        else
                        {
                            target = ParseParameterPatternAtom();
                        }
                    }
                    else
                    {
                        target = new StructuralBindingPattern(memberName, memberPosition);
                    }

                    fields.Add(new StructuralObjectField(memberName, target, memberPosition));
                    if (CurrentToken.Type == LangTokenType.Comma)
                    {
                        Expect(LangTokenType.Comma);
                        if (CurrentToken.Type == LangTokenType.RightBrace) break;
                    }
                    else if (CurrentToken.Type != LangTokenType.RightBrace)
                    {
                        throw CreateSyntaxError(
                            $"参数对象解构字段之间期望 ',' 或 '}}'，但得到 {CurrentToken.Type}");
                    }
                }

                Expect(LangTokenType.RightBrace);
                return new StructuralObjectPattern(fields, position);
            }

            case LangTokenType.LeftBracket:
            {
                Expect(LangTokenType.LeftBracket);
                var elements = new List<StructuralPattern>();
                StructuralRestPattern? rest = null;
                while (CurrentToken.Type != LangTokenType.RightBracket)
                {
                    if (CurrentToken.Type == LangTokenType.DotDot)
                    {
                        if (rest is not null)
                            throw CreateSyntaxError("参数数组解构最多只能有一个剩余捕获 '..rest'");
                        Expect(LangTokenType.DotDot);
                        if (CurrentToken.Type != LangTokenType.Identifier)
                            throw CreateSyntaxError("参数数组解构的剩余捕获 '..' 后必须是标识符或 '_'");
                        var restName = CurrentToken.Value;
                        var restPosition = CreateSourcePosition(CurrentToken);
                        Expect(LangTokenType.Identifier);
                        rest = new StructuralRestPattern(restName, restName == "_", restPosition);
                        if (CurrentToken.Type != LangTokenType.RightBracket)
                            throw CreateSyntaxError("参数数组解构的剩余捕获必须位于末尾");
                        break;
                    }

                    elements.Add(ParseParameterPatternAtom());
                    if (CurrentToken.Type == LangTokenType.Comma)
                    {
                        Expect(LangTokenType.Comma);
                        if (CurrentToken.Type == LangTokenType.RightBracket) break;
                    }
                    else if (CurrentToken.Type != LangTokenType.RightBracket)
                    {
                        throw CreateSyntaxError(
                            $"参数数组解构元素之间期望 ',' 或 ']'，但得到 {CurrentToken.Type}");
                    }
                }

                Expect(LangTokenType.RightBracket);
                return new StructuralListPattern(elements, rest, position);
            }

            case LangTokenType.Identifier:
            {
                var name = token.Value;
                Expect(LangTokenType.Identifier);
                if (CurrentToken.Type == LangTokenType.Colon)
                {
                    Expect(LangTokenType.Colon);
                    var typeName = ParseComplexTypeAnnotation();
                    if (string.IsNullOrEmpty(typeName))
                        throw CreateSyntaxError("参数解构元素类型注解不能为空");
                    return new StructuralTypePattern(typeName, name == "_" ? null : name, position);
                }

                return name == "_"
                    ? new StructuralWildcardPattern(position)
                    : new StructuralBindingPattern(name, position);
            }

            default:
                throw CreateSyntaxError(position, token.Value,
                    $"参数解构模式仅支持变量、'_'、嵌套元组/对象/数组与类型注解，但得到 {token.Type}");
        }
    }

    private static bool IsTypeLikeParameterTarget(string name)
    {
        if (name.Length == 0) return false;
        if (char.IsUpper(name[0])) return true;
        return name is "int" or "double" or "float" or "string" or "bool" or "char" or "void"
            or "list" or "array" or "dict" or "dictionary" or "object" or "any"
            or "function" or "tuple" or "range" or "dynamic" or "null";
    }

    private static void CollectParameterPatternBindings(StructuralPattern pattern,
        List<(string Name, SourcePosition Position)> bindings)
    {
        switch (pattern)
        {
            case StructuralBindingPattern binding:
                if (binding.Name != "_") bindings.Add((binding.Name, binding.Position));
                break;
            case StructuralTypePattern typed:
                if (!string.IsNullOrEmpty(typed.BindingName) && typed.BindingName != "_")
                    bindings.Add((typed.BindingName!, typed.Position));
                break;
            case StructuralTuplePattern tuple:
                foreach (var element in tuple.Elements)
                    CollectParameterPatternBindings(element, bindings);
                break;
            case StructuralObjectPattern obj:
                foreach (var field in obj.Fields)
                    CollectParameterPatternBindings(field.Target, bindings);
                break;
            case StructuralListPattern list:
                foreach (var element in list.Elements)
                    CollectParameterPatternBindings(element, bindings);
                if (list.Rest is { IsDiscard: false } rest)
                    bindings.Add((rest.Name, rest.Position));
                break;
            case StructuralOrPattern or:
                if (or.Alternatives.Count > 0)
                    CollectParameterPatternBindings(or.Alternatives[0], bindings);
                break;
        }
    }
}
