using Old8Lang.AST.Expression;
using Old8Lang.LangParser.Core;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 泛型参数解析基类：类、接口、函数与扩展目标类型共用参数列表、约束列表与单个约束的解析规则。
/// where 子句入口保留在各自解析器中，因为适用对象与错误提示不同。
/// </summary>
public abstract class GenericParameterParserBase(ParserContext context) : ParserBase(context)
{
    /// <summary>
    /// 解析泛型参数列表
    /// 语法：&lt;T, U, V> 或 &lt;T: IComparable, U> 或 &lt;T?, U?> 或 &lt;T: new() &amp; class, U>
    /// </summary>
    /// <returns>泛型参数列表</returns>
    internal List<GenericParameter> ParseGenericParameters()
    {
        Expect(LangTokenType.LessThan);
        var parameters = new List<GenericParameter>();

        // 收集所有泛型参数名称（用于判断类型参数约束）
        var genericParamNames = new HashSet<string>();

        // 第一遍：收集所有参数名称（只收集参数名，不包括约束中的类型）
        var savedIndex = CurrentIndex;
        while (CurrentToken.Type is not LangTokenType.GreaterThan and not LangTokenType.EndOfFile)
        {
            if (CurrentToken.Type == LangTokenType.Identifier)
            {
                var paramName = CurrentToken.Value;
                genericParamNames.Add(paramName);

                // 跳过参数名后面的内容（可空标记、约束等）
                CurrentIndex++;

                // 跳过可空标记 ?
                if (CurrentToken.Type == LangTokenType.Question)
                {
                    CurrentIndex++;
                }

                // 跳过约束部分（: 后面的所有内容直到 , 或 >）
                if (CurrentToken.Type == LangTokenType.Colon)
                {
                    CurrentIndex++; // 跳过 :

                    // 跳过约束内容，直到遇到 , 或 >
                    int depth = 0;
                    while (CurrentToken.Type != LangTokenType.EndOfFile)
                    {
                        if (CurrentToken.Type == LangTokenType.LessThan)
                        {
                            depth++;
                        }
                        else if (CurrentToken.Type == LangTokenType.GreaterThan)
                        {
                            if (depth == 0)
                                break;
                            depth--;
                        }
                        else if (CurrentToken.Type == LangTokenType.Comma && depth == 0)
                        {
                            break;
                        }
                        CurrentIndex++;
                    }
                }

                // 跳过逗号
                if (CurrentToken.Type == LangTokenType.Comma)
                {
                    CurrentIndex++;
                }
            }
            else
            {
                CurrentIndex++;
            }
        }
        CurrentIndex = savedIndex;

        while (CurrentToken.Type != LangTokenType.GreaterThan)
        {
            if (CurrentToken.Type == LangTokenType.EndOfFile)
            {
                throw CreateSyntaxError("意外的文件结束符，期望 '>'");
            }

            var position = CreateSourcePosition(CurrentToken);
            var paramName = CurrentToken.Value;
            Expect(LangTokenType.Identifier);

            // 检查是否为可空类型参数 T?
            bool isNullable = false;
            if (CurrentToken.Type == LangTokenType.Question)
            {
                isNullable = true;
                Expect(LangTokenType.Question);
            }

            List<GenericConstraint>? structuredConstraints = null;
            if (CurrentToken.Type == LangTokenType.Colon)
            {
                Expect(LangTokenType.Colon);
                structuredConstraints = ParseGenericConstraintsStructured(genericParamNames);
            }

            string? defaultType = null;
            if (CurrentToken.Type == LangTokenType.Assignment)
            {
                var defaultStart = CurrentToken;
                CurrentIndex++;
                defaultType = ParseGenericDefaultType(defaultStart);
            }

            var genericParameter = new GenericParameter(paramName, structuredConstraints, position, isNullable)
            {
                DefaultType = defaultType
            };
            parameters.Add(genericParameter);

            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                continue;
            }

            break;
        }

        Expect(LangTokenType.GreaterThan);
        if (parameters.Count == 0)
            throw CreateSyntaxError("语法错误：泛型参数列表不能为空。");
        ValidateGenericDefaults(parameters);
        return parameters;
    }

    /// <summary>
    /// 解析泛型约束列表（结构化版本）
    /// 语法：new() | class | struct | IComparable | T
    /// 支持使用 | 或 &amp; 作为分隔符
    /// </summary>
    /// <param name="genericParamNames">当前泛型参数名称集合（用于判断类型参数约束）</param>
    /// <returns>结构化约束列表</returns>
    protected List<GenericConstraint> ParseGenericConstraintsStructured(HashSet<string>? genericParamNames)
    {
        var constraints = new List<GenericConstraint>();
        var position = CreateSourcePosition(CurrentToken);

        // 解析第一个约束
        var firstConstraint = ParseSingleConstraint(genericParamNames, position);
        constraints.Add(firstConstraint);

        // 支持 | 或 & 作为分隔符
        while (CurrentToken.Type is LangTokenType.Pipe or LangTokenType.Ampersand)
        {
            if (CurrentToken.Type == LangTokenType.Pipe)
            {
                Expect(LangTokenType.Pipe);
            }
            else
            {
                Expect(LangTokenType.Ampersand);
            }

            position = CreateSourcePosition(CurrentToken);
            var constraint = ParseSingleConstraint(genericParamNames, position);
            constraints.Add(constraint);
        }

        return constraints;
    }

    /// <summary>
    /// 解析单个泛型约束
    /// </summary>
    /// <param name="genericParamNames">当前泛型参数名称集合</param>
    /// <param name="position">源代码位置</param>
    /// <returns>单个约束</returns>
    private GenericConstraint ParseSingleConstraint(HashSet<string>? genericParamNames, SourcePosition position)
    {
        // 检查 new() 约束
        if (CurrentToken.Type == LangTokenType.New)
        {
            var newToken = CurrentToken;
            Expect(LangTokenType.New);
            if (CurrentToken.Type != LangTokenType.LeftParen)
            {
                throw CreateSyntaxError(CreateSourcePosition(newToken), newToken.Value,
                    "无参构造约束请写 'new()'，不再支持裸 'new'");
            }
            Expect(LangTokenType.LeftParen);
            Expect(LangTokenType.RightParen);
            return GenericConstraint.CreateNew(position);
        }

        // 检查 class 约束
        if (CurrentToken.Type == LangTokenType.Class)
        {
            Expect(LangTokenType.Class);
            return GenericConstraint.CreateClass(position);
        }

        // 检查 struct 约束
        if (CurrentToken.Type == LangTokenType.Struct)
        {
            Expect(LangTokenType.Struct);
            return GenericConstraint.CreateStruct(position);
        }

        // 检查标识符（类型名称或类型参数约束）
        if (CurrentToken.Type == LangTokenType.Identifier)
        {
            var typeName = CurrentToken.Value;
            Expect(LangTokenType.Identifier);

            // 检查是否为类型参数约束（T: U）
            if (genericParamNames != null && genericParamNames.Contains(typeName))
            {
                return GenericConstraint.CreateTypeParameter(typeName, position);
            }

            // 否则为类型名称约束（接口或基类）
            return GenericConstraint.CreateTypeName(typeName, position);
        }

        throw CreateSyntaxError($"期望约束类型（new()、class、struct 或类型名称），但得到 {CurrentToken.Type}");
    }

    /// <summary>
    /// 解析 where 子句，并把约束合并进对应的泛型参数（类与函数共用）。
    /// 语法：where T: IComparable, U: ICloneable，约束之间可用 | 或 &amp; 分隔。
    /// </summary>
    /// <param name="genericParameters">泛型参数列表的引用，将在其中更新约束</param>
    /// <param name="targetName">适用对象的名称，用于错误提示（如“类”“函数”）</param>
    /// <param name="explicitColonMessage">缺冒号时是否先给出显式错误，而非通用的 Expect 提示</param>
    internal void ParseWhereClauseCore(
        ref List<GenericParameter>? genericParameters,
        string targetName,
        bool explicitColonMessage)
    {
        if (genericParameters is null || genericParameters.Count == 0)
        {
            throw CreateSyntaxError($"where 子句只能用于泛型{targetName}");
        }

        Expect(LangTokenType.Where);
        var genericParamNames = new HashSet<string>(genericParameters.Select(p => p.Name));

        while (true)
        {
            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError($"期望类型参数名称，但得到 {CurrentToken.Type}");
            }

            var typeParamName = CurrentToken.Value;
            Expect(LangTokenType.Identifier);

            var genericParam = genericParameters.FirstOrDefault(p => p.Name == typeParamName);
            if (genericParam is null)
            {
                throw CreateSyntaxError($"未定义的类型参数 '{typeParamName}'");
            }

            if (explicitColonMessage && CurrentToken.Type != LangTokenType.Colon)
            {
                throw CreateSyntaxError($"期望 ':', 但得到 {CurrentToken.Type}");
            }
            Expect(LangTokenType.Colon);

            var constraints = ParseGenericConstraintsStructured(genericParamNames);
            var mergedConstraints = genericParam.StructuredConstraints ?? [];
            mergedConstraints.AddRange(constraints);

            var index = genericParameters.IndexOf(genericParam);
            genericParameters[index] = new GenericParameter(
                genericParam.Name,
                mergedConstraints,
                genericParam.Position,
                genericParam.IsNullable)
            {
                DefaultType = genericParam.DefaultType
            };

            if (CurrentToken.Type != LangTokenType.Comma)
            {
                break;
            }

            Expect(LangTokenType.Comma);
        }
    }

    private string ParseGenericDefaultType(LangToken defaultStart)
    {
        if (CurrentToken.Type is not (LangTokenType.Identifier or LangTokenType.LeftParen
            or LangTokenType.LeftBracket or LangTokenType.Null or LangTokenType.Minus
            or LangTokenType.Number))
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                "泛型默认类型必须是类型表达式");

        var parts = new List<string>();
        var angleDepth = 0;
        var parenDepth = 0;
        var bracketDepth = 0;
        while (CurrentToken.Type != LangTokenType.EndOfFile)
        {
            if (angleDepth == 0 && parenDepth == 0 && bracketDepth == 0 &&
                CurrentToken.Type is LangTokenType.Comma or LangTokenType.GreaterThan)
                break;
            if (CurrentToken.Type is LangTokenType.Identifier or LangTokenType.Null
                or LangTokenType.LessThan or LangTokenType.GreaterThan
                or LangTokenType.Comma or LangTokenType.Arrow
                or LangTokenType.Pipe or LangTokenType.Ampersand
                or LangTokenType.Question or LangTokenType.LeftParen
                or LangTokenType.RightParen or LangTokenType.LeftBracket
                or LangTokenType.RightBracket or LangTokenType.Minus
                or LangTokenType.Number or LangTokenType.True or LangTokenType.False)
            {
                parts.Add(CurrentToken.Value);
                if (CurrentToken.Type == LangTokenType.LessThan) angleDepth++;
                else if (CurrentToken.Type == LangTokenType.GreaterThan) angleDepth--;
                else if (CurrentToken.Type == LangTokenType.LeftParen) parenDepth++;
                else if (CurrentToken.Type == LangTokenType.RightParen) parenDepth--;
                else if (CurrentToken.Type == LangTokenType.LeftBracket) bracketDepth++;
                else if (CurrentToken.Type == LangTokenType.RightBracket) bracketDepth--;
                CurrentIndex++;
                continue;
            }
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                "泛型默认类型包含不支持的记号");
        }

        if (parts.Count == 0)
            throw CreateSyntaxError(CreateSourcePosition(defaultStart), defaultStart.Value,
                "泛型默认类型不能为空");
        return string.Concat(parts);
    }

    private void ValidateGenericDefaults(List<GenericParameter> parameters)
    {
        var seenDefault = false;
        var names = new HashSet<string>(parameters.Select(parameter => parameter.Name), StringComparer.Ordinal);
        for (var index = 0; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            if (parameter.DefaultType is null)
            {
                if (seenDefault)
                    throw CreateSyntaxError(parameter.Position, parameter.Name,
                        $"带默认类型的泛型参数必须连续位于末尾；'{parameter.Name}' 缺少默认类型");
                continue;
            }

            seenDefault = true;
            foreach (var token in parameter.DefaultType.Split(['<', '>', ',', '|', '&', '?', '-',
                         '(', ')', '[', ']', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                if (!names.Contains(token))
                    continue;
                var refIndex = parameters.FindIndex(candidate => candidate.Name == token);
                if (refIndex >= index)
                    throw CreateSyntaxError(parameter.Position, parameter.Name,
                        $"泛型参数 '{parameter.Name}' 的默认类型不能引用自身或后续类型参数 '{token}'");
            }
        }
    }
}