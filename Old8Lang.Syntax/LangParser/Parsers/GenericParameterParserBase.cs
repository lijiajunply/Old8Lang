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

            parameters.Add(new GenericParameter(paramName, structuredConstraints, position, isNullable));

            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                continue;
            }

            break;
        }

        Expect(LangTokenType.GreaterThan);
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
                genericParam.IsNullable);

            if (CurrentToken.Type != LangTokenType.Comma)
            {
                break;
            }

            Expect(LangTokenType.Comma);
        }
    }
}