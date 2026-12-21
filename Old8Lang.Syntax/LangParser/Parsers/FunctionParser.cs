using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser.Core;
using Old8Lang.Error;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 函数解析器，负责解析函数声明、参数列表、Lambda
/// </summary>
public class FunctionParser(
    ParserContext context,
    Func<StatementParser> statementParserFactory,
    Func<ExpressionParser> expressionParserFactory)
    : GenericParameterParserBase(context)
{
    /// <summary>
    /// 解析函数声明
    /// funcDeclaration = decorators? ( "func" identifier | identifier ) "(" idList? ")" ( "->" )? block
    /// </summary>
    public FuncInit ParseFuncDeclaration(List<FunctionDecorator>? decorators = null)
    {
        decorators ??= ParseDecorators();
        var docComment = CollectPrecedingDocComments();
        var startPosition = decorators?.Count > 0
            ? decorators[0].Position
            : CreateSourcePosition(CurrentToken);

        var isUseFunc = CurrentToken.Type == LangTokenType.Func;
        if (isUseFunc)
        {
            Expect(LangTokenType.Func);
        }

        var (funcName, parameters, genericParameters, returnType, hasPostfixReturnType) =
            ParseFunctionSignature();

        var isExpressionBody = false;
        SourcePosition? arrowPosition = null;
        SourcePosition? expressionBodyPosition = null;
        SourcePosition? expressionBodyEndPosition = null;

        if (hasPostfixReturnType)
        {
            if (CurrentToken.Type == LangTokenType.Where)
            {
                ParseWhereClause(ref genericParameters);
            }

            if (CurrentToken.Type == LangTokenType.Arrow)
            {
                if (!isUseFunc)
                {
                    throw CreateSyntaxError("表达式函数体只能用于显式 func 声明");
                }

                if (funcName.IdName is "init" or "constructor")
                {
                    throw CreateSyntaxError("构造函数不支持表达式函数体，请改用块体 { ... }");
                }

                var arrowPos = CreateSourcePosition(CurrentToken);
                Expect(LangTokenType.Arrow);
                var (exprBlock, bodyArrow, bodyStart, bodyEnd) =
                    ParseExpressionFunctionBodyInParameterScope(arrowPos, parameters);
                arrowPosition = bodyArrow;
                expressionBodyPosition = bodyStart;
                expressionBodyEndPosition = bodyEnd;
                isExpressionBody = true;
                return BuildFuncInit(exprBlock, true, arrowPosition, expressionBodyPosition,
                    expressionBodyEndPosition);
            }
        }
        else if (CurrentToken.Type == LangTokenType.Arrow)
        {
            var arrowToken = CurrentToken;
            var arrowPos = CreateSourcePosition(arrowToken);

            // 旧写法：func f(...) -> ReturnType { ... } / where / 接口声明。
            // 无返回注解的表达式体（如 func Identity(x) -> x）与缺少块体的旧返回注解
            // 仅在箭头后是类型样式标识符时按旧注解处理，确保缺失函数体仍报语法错误。
            if (Peek().Type == LangTokenType.LeftBrace)
            {
                Expect(LangTokenType.Arrow);
                arrowPosition = arrowPos;
            }
            else if (TryParseLegacyArrowReturnType(arrowPos, ref returnType))
            {
                arrowPosition = arrowPos;
            }
            else if (IsLegacyReturnTypeWithoutBlock(parameters))
            {
                if (!string.IsNullOrEmpty(returnType))
                {
                    throw CreateSyntaxError("函数返回类型重复声明");
                }

                Expect(LangTokenType.Arrow);
                returnType = ParseComplexTypeAnnotation();
                arrowPosition = arrowPos;
            }
            else
            {
                if (IsLegacyArrowReturnWithContract(arrowPos))
                {
                    throw CreateSyntaxError(arrowPos, "->",
                        "旧式箭头返回函数暂不支持规约，请改用 `:返回类型` 写法");
                }

                if (!isUseFunc)
                {
                    throw CreateSyntaxError("表达式函数体只能用于显式 func 声明");
                }

                if (funcName.IdName is "init" or "constructor")
                {
                    throw CreateSyntaxError("构造函数不支持表达式函数体，请改用块体 { ... }");
                }

                Expect(LangTokenType.Arrow);
                var (exprBlock, bodyArrow, bodyStart, bodyEnd) =
                    ParseExpressionFunctionBodyInParameterScope(arrowPos, parameters);
                arrowPosition = bodyArrow;
                expressionBodyPosition = bodyStart;
                expressionBodyEndPosition = bodyEnd;
                isExpressionBody = true;
                return BuildFuncInit(exprBlock, true, arrowPosition, expressionBodyPosition,
                    expressionBodyEndPosition);
            }
        }

        var updatedFuncName = ParseFunctionSignatureTail(funcName, ref genericParameters, returnType);

        var contractClauses = ParseContractClauses(decorators, genericParameters, arrowPosition, isUseFunc);
        if (contractClauses is not null)
        {
            ValidateContractClauseShape(contractClauses);
        }

        BlockStatement block;
        var isDeclarationOnly = CurrentToken.Type == LangTokenType.RightBrace;
        if (isDeclarationOnly)
        {
            block = new BlockStatement(new List<IOldLangTree>());
        }
        else
        {
            var stmtParser = statementParserFactory();
            var savedFunctionScope = Context.EnterFunctionBody();
            Context.EnterDeclaredScope();
            foreach (var parameter in parameters)
                Context.RecordDeclaredName(parameter.IdName);
            try
            {
                block = ParseFunctionScopeBody(() => stmtParser.ParseBlock());
            }
            finally
            {
                Context.ExitDeclaredScope();
                Context.ExitFunctionBody(savedFunctionScope);
            }
        }

        var syntax = new FunctionSyntax(
            updatedFuncName,
            parameters,
            block,
            genericParameters,
            decorators,
            docComment,
            isAsync: false,
            startPosition,
            isDeclarationOnly: isDeclarationOnly,
            isExpressionBody: isExpressionBody,
            arrowPosition: arrowPosition,
            contractClauses: contractClauses);

        return new FuncInit(syntax, startPosition);

        FuncInit BuildFuncInit(BlockStatement exprBlock, bool expressionBody,
            SourcePosition? arrow, SourcePosition? bodyStart, SourcePosition? bodyEnd)
        {
            var updated = ParseFunctionSignatureTail(funcName, ref genericParameters, returnType);
            var exprSyntax = new FunctionSyntax(
                updated,
                parameters,
                exprBlock,
                genericParameters,
                decorators,
                docComment,
                isAsync: false,
                startPosition,
                isExpressionBody: expressionBody,
                arrowPosition: arrow,
                expressionBodyPosition: bodyStart,
                expressionBodyEndPosition: bodyEnd);
            return new FuncInit(exprSyntax, startPosition);
        }
    }

    /// <summary>
    /// 解析异步函数声明
    /// asyncFuncDeclaration = decorators? "async" "func" identifier "(" idList? ")" ( "->" returnType )? block
    /// </summary>
    /// <param name="providedDocComment">提供的文档注释（如果有）</param>
    /// <param name="decorators">装饰器列表（如果有）</param>
    /// <param name="asyncKeywordPosition">async 关键字的位置（用于准确的错误报告）</param>
    public AsyncFuncInit ParseAsyncFuncDeclaration(
        DocCommentInfo? providedDocComment = null,
        List<FunctionDecorator>? decorators = null,
        SourcePosition? asyncKeywordPosition = null)
    {
        // 如果提供了文档注释则使用提供的，否则收集前置的文档注释
        var docComment = providedDocComment ?? CollectPrecedingDocComments();

        // 确定起始位置：优先使用装饰器位置，其次是 async 关键字位置，最后是当前 token 位置
        var startPosition = decorators?.Count > 0
            ? decorators[0].Position
            : asyncKeywordPosition ?? CreateSourcePosition(CurrentToken);

        // 这里假设 async 和 func 关键字已经被消费了
        var (funcName, parameters, genericParameters, returnType, hasPostfixReturnType) =
            ParseFunctionSignature();

        if (CurrentToken.Type == LangTokenType.Where)
        {
            ParseWhereClause(ref genericParameters);
        }

        if (IsContractClauseKeyword(CurrentToken))
        {
            throw CreateSyntaxError(
                $"异步函数暂不支持 requires/ensures 规约：'{CurrentToken.Value}' 子句仅适用于同步函数");
        }

        // 检查是否有箭头语法用于返回类型注解；异步函数只支持块体，不接受表达式函数体
        if (CurrentToken.Type == LangTokenType.Arrow)
        {
            var arrowPos = CreateSourcePosition(CurrentToken);
            if (hasPostfixReturnType)
            {
                if (Peek().Type == LangTokenType.LeftBrace)
                {
                    throw CreateSyntaxError(arrowPos, "->", "函数返回类型重复声明");
                }

                throw CreateSyntaxError(arrowPos, "->", "异步函数不支持表达式函数体，请改用块体 { ... }");
            }

            if (Peek().Type == LangTokenType.LeftBrace)
            {
                Expect(LangTokenType.Arrow);
            }
            else if (!TryParseLegacyArrowReturnType(arrowPos, ref returnType))
            {
                throw CreateSyntaxError(arrowPos, "->", "异步函数不支持表达式函数体，请改用块体 { ... }");
            }
        }

        var updatedFuncName = ParseFunctionSignatureTail(funcName, ref genericParameters, returnType);

        var stmtParser = statementParserFactory();
        var savedAsyncFunctionScope = Context.EnterFunctionBody();
        Context.EnterDeclaredScope();
        foreach (var parameter in parameters)
            Context.RecordDeclaredName(parameter.IdName);
        BlockStatement block;
        try
        {
            block = ParseFunctionScopeBody(() => stmtParser.ParseBlock());
        }
        finally
        {
            Context.ExitDeclaredScope();
            Context.ExitFunctionBody(savedAsyncFunctionScope);
        }

        // 异步函数声明：只产出语法模型，运行时函数值由 Runtime 工厂按需创建
        var syntax = new FunctionSyntax(
            updatedFuncName,
            parameters,
            block,
            genericParameters,
            decorators,
            docComment,
            isAsync: true,
            startPosition);

        return new AsyncFuncInit(syntax, startPosition);
    }

    /// <summary>
    /// 解析 func 与 async func 共用的签名前缀：函数名、泛型参数、冒号返回类型、形参列表与形参校验。
    /// </summary>
    /// <remarks>箭头返回类型的解析方式两者不同，由各调用方自行处理。</remarks>
    private (LangId FuncName, List<LangId> Parameters, List<GenericParameter>? GenericParameters, string ReturnType, bool HasPostfixReturnType)
        ParseFunctionSignature()
    {
        var funcName = ParseIdentifier();
        if (funcName.IdName == "_")
        {
            throw CreateSyntaxError("'_' 是弃元，不能作为函数名");
        }

        var returnType = string.Empty;

        // 解析泛型参数（如果有）
        List<GenericParameter>? genericParameters = null;
        if (CurrentToken.Type == LangTokenType.LessThan)
        {
            genericParameters = ParseGenericParameters();
        }

        // 检查是否有类型注解语法：identifier:returnType
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            Expect(LangTokenType.Colon);
            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError("请返回类型标识符");
            }

            // 使用 ParseComplexTypeAnnotation 处理复杂类型注解（包括联合类型和交叉类型）
            returnType = ParseComplexTypeAnnotation();
        }

        Expect(LangTokenType.LeftParen);
        var parameters = ParseIdList();
        Expect(LangTokenType.RightParen);

        // 参数列表后的返回注解：func name(params):ReturnType
        var hasPostfixReturnType = false;
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            var colonPosition = CreateSourcePosition(CurrentToken);
            Expect(LangTokenType.Colon);
            if (!string.IsNullOrEmpty(returnType))
            {
                throw CreateSyntaxError(colonPosition, ":", "函数返回类型重复声明");
            }

            if (CurrentToken.Type is not (LangTokenType.Identifier or LangTokenType.Null))
            {
                throw CreateSyntaxError(colonPosition, ":", "请返回类型标识符");
            }

            returnType = ParseComplexTypeAnnotation();
            if (string.IsNullOrEmpty(returnType))
            {
                throw CreateSyntaxError(colonPosition, ":", "请返回类型标识符");
            }

            hasPostfixReturnType = true;
        }

        // 形参列表规则（重复形参名、params 位置 / 类型）在解析期统一校验，三模式同码
        ParameterListValidator.Validate(funcName.IdName, parameters);

        return (funcName, parameters, genericParameters, returnType, hasPostfixReturnType);
    }

    /// <summary>
    /// 判断箭头后的类型注解是否只是缺失了函数体的旧写法（如 <c>func f(x:int) -&gt; int</c>）。
    /// 需先试解析完整类型注解并确认其后到达语句/文件边界；表达式续接（调用、成员、运算等）
    /// 以及裸大写标识符（函数/构造/常量表达式）留给无返回注解的表达式体。
    /// </summary>
    private bool IsLegacyReturnTypeWithoutBlock(List<LangId> parameters)
    {
        if (CurrentToken.Type != LangTokenType.Arrow)
        {
            return false;
        }

        var savedIndex = CurrentIndex;
        try
        {
            Expect(LangTokenType.Arrow);
            if (CurrentToken.Type is not (LangTokenType.Identifier or LangTokenType.Null))
            {
                return false;
            }

            var firstToken = CurrentToken;
            if (parameters.Any(p => p.IdName == firstToken.Value))
            {
                return false;
            }

            string parsed;
            try
            {
                parsed = ParseComplexTypeAnnotation();
            }
            catch (Old8Exception)
            {
                return false;
            }

            if (string.IsNullOrEmpty(parsed))
            {
                return false;
            }

            var next = CurrentToken;
            var endToken = CurrentIndex > 0 ? Tokens[CurrentIndex - 1] : firstToken;
            var isBoundary = next.Type is LangTokenType.EndOfFile or LangTokenType.RightBrace
                or LangTokenType.Semicolon or LangTokenType.Where
                or LangTokenType.Func or LangTokenType.Async or LangTokenType.Class
                or LangTokenType.Interface or LangTokenType.Enum or LangTokenType.Mixin
                or LangTokenType.Extension or LangTokenType.Extern or LangTokenType.At
                or LangTokenType.DocComment or LangTokenType.Public or LangTokenType.Private
                or LangTokenType.Protected or LangTokenType.Abstract or LangTokenType.Static
                || next.Line > endToken.Line
                || (next.Type == LangTokenType.Identifier &&
                    Peek().Type is LangTokenType.Assignment or LangTokenType.Colon);
            var isUnambiguousType = IsBuiltInTypeName(firstToken.Value)
                || parsed.Contains('<') || parsed.Contains('?')
                || parsed.Contains('|') || parsed.Contains('&');
            return isUnambiguousType && isBoundary;
        }
        finally
        {
            CurrentIndex = savedIndex;
        }
    }

    private static bool IsBuiltInTypeName(string name) =>
        name is "int" or "double" or "float" or "string" or "bool" or "char" or "void"
            or "list" or "array" or "dict" or "dictionary" or "object" or "any"
            or "function" or "tuple" or "range" or "dynamic";

    /// <summary>
    /// 探测旧式箭头返回类型后紧跟 requires/ensures 子句的组合，用于给出明确的不支持诊断。
    /// </summary>
    private bool IsLegacyArrowReturnWithContract(SourcePosition arrowPosition)
    {
        if (CurrentToken.Type != LangTokenType.Arrow)
        {
            return false;
        }

        var savedIndex = CurrentIndex;
        try
        {
            Expect(LangTokenType.Arrow);
            if (CurrentToken.Type is not (LangTokenType.Identifier or LangTokenType.Null))
            {
                return false;
            }

            try
            {
                _ = ParseComplexTypeAnnotation();
            }
            catch (Old8Exception)
            {
                return false;
            }

            return IsContractClauseKeyword(CurrentToken);
        }
        finally
        {
            CurrentIndex = savedIndex;
        }
    }

    /// <summary>
    /// 兼容旧写法 <c>func f(...) -&gt; ReturnType { ... }</c>：仅当箭头后的类型注解一直延伸到
    /// 块体、where 或接口声明结尾时按旧返回类型处理；否则留给表达式函数体。
    /// </summary>
    private bool TryParseLegacyArrowReturnType(SourcePosition arrowPosition, ref string returnType)
    {
        var savedIndex = CurrentIndex;
        Expect(LangTokenType.Arrow);

        if (CurrentToken.Type is not (LangTokenType.Identifier or LangTokenType.Null))
        {
            CurrentIndex = savedIndex;
            return false;
        }

        string parsed;
        try
        {
            parsed = ParseComplexTypeAnnotation();
        }
        catch (Old8Exception)
        {
            CurrentIndex = savedIndex;
            return false;
        }

        var nextType = CurrentToken.Type;
        var isLegacyTerminator = nextType is LangTokenType.LeftBrace or LangTokenType.Where;
        var isInterfaceBoundary = Context.IsInsideInterfaceBody &&
                                  (nextType is LangTokenType.RightBrace or LangTokenType.Func
                                      or LangTokenType.Static or LangTokenType.Async
                                      or LangTokenType.Public or LangTokenType.Private or LangTokenType.Protected
                                      or LangTokenType.Abstract or LangTokenType.Class or LangTokenType.Interface
                                      or LangTokenType.Enum or LangTokenType.Mixin or LangTokenType.Extension
                                      or LangTokenType.Extern or LangTokenType.At or LangTokenType.DocComment
                                      || (nextType == LangTokenType.Identifier &&
                                          Peek().Type is LangTokenType.Assignment or LangTokenType.Colon));
        if (string.IsNullOrEmpty(parsed) || !(isLegacyTerminator || isInterfaceBoundary))
        {
            CurrentIndex = savedIndex;
            return false;
        }

        if (!string.IsNullOrEmpty(returnType))
        {
            throw CreateSyntaxError(arrowPosition, "->", "函数返回类型重复声明");
        }

        returnType = parsed;
        return true;
    }

    private (BlockStatement Block, SourcePosition ArrowPosition, SourcePosition BodyStart, SourcePosition BodyEnd)
        ParseExpressionFunctionBodyInParameterScope(SourcePosition arrowPosition, List<LangId> parameters)
    {
        Context.EnterDeclaredScope();
        foreach (var parameter in parameters)
            Context.RecordDeclaredName(parameter.IdName);
        try
        {
            return ParseExpressionFunctionBody(arrowPosition);
        }
        finally
        {
            Context.ExitDeclaredScope();
        }
    }

    private (BlockStatement Block, SourcePosition ArrowPosition, SourcePosition BodyStart, SourcePosition BodyEnd)
        ParseExpressionFunctionBody(SourcePosition arrowPosition)
    {
        if (CurrentToken.Line > arrowPosition.Line ||
            CurrentToken.Type is LangTokenType.EndOfFile or LangTokenType.RightBrace
                or LangTokenType.Semicolon or LangTokenType.Comma or LangTokenType.LeftBrace)
        {
            throw CreateSyntaxError(arrowPosition, "->", "函数表达式体不能为空，'->' 后需要一个表达式");
        }

        var savedFunctionScope = Context.EnterFunctionBody();
        var throwTracking = Context.EnterThrowExpressionScope(functionScope: true);
        BlockStatement block;
        try
        {
            var exprStartToken = CurrentToken;
            var bodyStart = CreateSourcePosition(exprStartToken);
            var expr = expressionParserFactory().ParseExpression();
            var endIndex = CurrentIndex - 1;
            var endToken = endIndex >= 0 ? Tokens[endIndex] : exprStartToken;
            var bodyEnd = new SourcePosition(endToken.Line,
                endToken.Column + Math.Max(1, endToken.Value.Length), Context.FileName, endToken.Value);

            if (CurrentToken.Line == endToken.Line &&
                CurrentToken.Type is not (LangTokenType.RightBrace or LangTokenType.EndOfFile
                    or LangTokenType.Semicolon))
            {
                throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                    "函数表达式体只能包含单个表达式，不能包含额外语句");
            }

            if (CurrentToken.Type == LangTokenType.Semicolon && CurrentIndex + 1 < Tokens.Count)
            {
                var next = Tokens[CurrentIndex + 1];
                if (next.Line == endToken.Line && next.Type is not (LangTokenType.RightBrace or LangTokenType.EndOfFile))
                {
                    throw CreateSyntaxError(CreateSourcePosition(next), next.Value,
                        "函数表达式体只能包含单个表达式，不能包含额外语句");
                }
            }

            var returnStmt = new ReturnStatement(
                ScalarLiteralExpression.RewriteBareVoidBody(expr, expr.Position), expr.Position);
            block = new BlockStatement([returnStmt], arrowPosition, bodyEnd)
            {
                HasThrowExpression = throwTracking.HasThrowExpression,
                HasExplicitCauseThrowExpression = throwTracking.HasExplicitCauseThrowExpression
            };

            return (block, arrowPosition, bodyStart, bodyEnd);
        }
        finally
        {
            Context.ExitThrowExpressionScope();
            Context.ExitFunctionBody(savedFunctionScope);
        }
    }

    /// <summary>
    /// 解析签名尾部：where 子句，并把返回类型注解并入函数名。
    /// </summary>
    private LangId ParseFunctionSignatureTail(
        LangId funcName,
        ref List<GenericParameter>? genericParameters,
        string returnType)
    {
        // 解析 where 子句（如果有）
        if (CurrentToken.Type == LangTokenType.Where)
        {
            ParseWhereClause(ref genericParameters);
        }

        // 如果有返回类型注解，创建新的LangId并设置AssumptionType
        return string.IsNullOrEmpty(returnType)
            ? funcName
            : new LangId(funcName.IdName, returnType, position: funcName.Position);
    }

    /// <summary>
    /// 判断当前词是否携带 requires/ensures 的统一上下文关键字身份。
    /// </summary>
    private static bool IsContractClauseKeyword(LangToken token) =>
        token.Type == LangTokenType.Identifier &&
        token.ContextualKeyword is ContextualKeywordType.Requires or ContextualKeywordType.Ensures;

    /// <summary>
    /// 解析函数签名尾部的有序规约子句（requires / ensures）。
    /// </summary>
    private List<ContractClauseSyntax>? ParseContractClauses(
        List<FunctionDecorator>? decorators,
        List<GenericParameter>? genericParameters,
        SourcePosition? legacyArrowPosition,
        bool isUseFunc)
    {
        List<ContractClauseSyntax>? clauses = null;
        var seenEnsures = false;

        while (IsContractClauseKeyword(CurrentToken))
        {
            var keywordToken = CurrentToken;
            var kind = keywordToken.ContextualKeyword == ContextualKeywordType.Requires
                ? ContractClauseKind.Requires
                : ContractClauseKind.Ensures;

            if (kind == ContractClauseKind.Requires && seenEnsures)
            {
                throw CreateSyntaxError(CreateSourcePosition(keywordToken), keywordToken.Value,
                    "requires 子句必须写在 ensures 子句之前");
            }

            if (kind == ContractClauseKind.Ensures)
            {
                seenEnsures = true;
            }

            CurrentIndex++;
            var clause = ParseContractClauseTail(kind, keywordToken);
            (clauses ??= []).Add(clause);
        }

        if (clauses is null)
        {
            return null;
        }

        if (Context.FunctionScopeDepth > 0)
        {
            throw CreateSyntaxError(clauses[0].Position, clauses[0].Position.TokenValue ?? "requires",
                "嵌套函数暂不支持 requires/ensures 规约");
        }

        if (decorators is { Count: > 0 })
        {
            throw CreateSyntaxError(clauses[0].Position, clauses[0].Position.TokenValue ?? "requires",
                "带装饰器的函数暂不支持 requires/ensures 规约");
        }

        if (genericParameters is not null)
        {
            throw CreateSyntaxError(clauses[0].Position, clauses[0].Position.TokenValue ?? "requires",
                "泛型函数暂不支持 requires/ensures 规约");
        }

        if (!isUseFunc)
        {
            throw CreateSyntaxError(clauses[0].Position, clauses[0].Position.TokenValue ?? "requires",
                "规约只能用于显式 func 函数声明");
        }

        if (legacyArrowPosition is not null)
        {
            throw CreateSyntaxError(clauses[0].Position, clauses[0].Position.TokenValue ?? "requires",
                "旧式箭头返回函数暂不支持规约，请改用 `:返回类型` 写法");
        }

        if (CurrentToken.Type == LangTokenType.Arrow)
        {
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                "表达式体函数暂不支持 requires/ensures 规约，请改用块体 { ... }");
        }

        if (Context.IsInsideInterfaceBody)
        {
            throw CreateSyntaxError(clauses[0].Position, clauses[0].Position.TokenValue ?? "requires",
                "接口方法声明暂不支持 requires/ensures 规约");
        }

        return clauses;
    }

    /// <summary>
    /// 规约函数必须显式声明 int/bool 返回类型（此处仅拦截缺失/明显不支持场景，类型绑定在 Runtime 完成）。
    /// </summary>
    private void ValidateContractClauseShape(List<ContractClauseSyntax> clauses)
    {
        // 规约子句中的 Predicate 类型、绑定名字与允许操作由 Runtime 绑定阶段统一校验。
    }

    /// <summary>
    /// 解析单个规约子句的 `{ 谓词 }` 部分；关键字本身已由调用方消费。
    /// </summary>
    public ContractClauseSyntax ParseContractClauseTail(ContractClauseKind kind, LangToken keywordToken)
    {
        var keywordPosition = new SourcePosition(keywordToken.Line, keywordToken.Column, Context.FileName, keywordToken.Value);
        if (CurrentToken.Type != LangTokenType.LeftBrace)
        {
            throw CreateSyntaxError(keywordPosition, keywordToken.Value,
                $"'{keywordToken.Value}' 子句后需要左花括号 '{{'");
        }

        Expect(LangTokenType.LeftBrace);

        if (CurrentToken.Type == LangTokenType.RightBrace)
        {
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), "}",
                $"'{keywordToken.Value}' 子句缺少布尔谓词表达式");
        }

        if (CurrentToken.Type == LangTokenType.EndOfFile)
        {
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), "<EOF>",
                $"'{keywordToken.Value}' 子句缺少谓词与右花括号 '}}'");
        }

        var predicateStartToken = CurrentToken;
        var predicate = expressionParserFactory().ParseExpression();
        var endIndex = CurrentIndex - 1;
        var predicateEndToken = endIndex >= 0 ? Tokens[endIndex] : predicateStartToken;

        if (CurrentToken.Type != LangTokenType.RightBrace)
        {
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                $"'{keywordToken.Value}' 子句谓词后需要右花括号 '}}'");
        }

        Expect(LangTokenType.RightBrace);
        var closeToken = Tokens[CurrentIndex - 1];
        var endPosition = new SourcePosition(closeToken.Line, closeToken.Column + closeToken.Value.Length,
            Context.FileName, closeToken.Value);
        var text = ExtractSourceSlice(predicateStartToken, predicateEndToken);

        return new ContractClauseSyntax(kind, predicate, keywordPosition, endPosition, text);
    }

    private string ExtractSourceSlice(LangToken startToken, LangToken endToken)
    {
        var code = Context.SourceCode;
        if (string.IsNullOrEmpty(code))
        {
            return string.Empty;
        }

        var startOffset = AbsoluteOffset(code, startToken.Line, startToken.Column);
        var endOffset = AbsoluteOffset(code, endToken.Line, endToken.Column) + endToken.Value.Length;
        if (startOffset < 0 || endOffset < startOffset || endOffset > code.Length)
        {
            return string.Empty;
        }

        return code[startOffset..endOffset].Trim();
    }

    private static int AbsoluteOffset(string code, int line, int column)
    {
        if (line < 1 || column < 0)
        {
            return -1;
        }

        var currentLine = 1;
        var index = 0;
        while (index < code.Length && currentLine < line)
        {
            if (code[index] == '\n')
            {
                currentLine++;
            }

            index++;
        }

        if (currentLine != line)
        {
            return -1;
        }

        var offset = index + column;
        return offset <= code.Length ? offset : -1;
    }

    /// <summary>
    /// 解析标识符列表（函数参数）
    /// </summary>
    public List<LangId> ParseIdList()
    {
        var ids = new List<LangId>();

        // 检查当前token是否是标识符或关键字
        if (CurrentToken.Type is LangTokenType.Identifier or LangTokenType.Func or LangTokenType.Class
            or LangTokenType.If or LangTokenType.Else or LangTokenType.While or LangTokenType.For
            or LangTokenType.Return or LangTokenType.Import or LangTokenType.True or LangTokenType.False
            or LangTokenType.Params) // 支持 params 关键字
        {
            // 解析第一个参数，允许类型注解和 params 修饰符
            ids.Add(ParseTypedIdentifier(true));

            // 跳过默认参数值（如果有）
            if (CurrentToken.Type == LangTokenType.Assignment)
            {
                // 跳过赋值符号和表达式
                while (CurrentToken.Type != LangTokenType.Comma && CurrentToken.Type != LangTokenType.RightParen)
                {
                    CurrentIndex++;
                }
            }

            // 解析更多参数，允许类型注解和 params 修饰符
            while (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                ids.Add(ParseTypedIdentifier(true));

                // 跳过默认参数值（如果有）
                if (CurrentToken.Type == LangTokenType.Assignment)
                {
                    // 跳过赋值符号和表达式
                    while (CurrentToken.Type != LangTokenType.Comma && CurrentToken.Type != LangTokenType.RightParen)
                    {
                        CurrentIndex++;
                    }
                }
            }
        }

        return ids;
    }

    /// <summary>
    /// 解析参数列表（函数调用），支持命名参数
    /// </summary>
    /// <param name="positionalArgs">输出的位置参数列表</param>
    /// <param name="namedArgs">输出的命名参数列表</param>
    public void ParseArgList(out List<LangExpression> positionalArgs, out List<NamedArgument> namedArgs)
    {
        positionalArgs = [];
        namedArgs = [];

        if (CurrentToken.Type == LangTokenType.RightParen)
        {
            return;
        }

        var exprParser = expressionParserFactory();
        bool hasSeenNamedArg = false;
        bool hasSeenSpread = false;

        while (true)
        {
            var startPosition = new SourcePosition(CurrentToken.Line, CurrentToken.Column);

            if (CurrentToken.Type == LangTokenType.Ellipsis)
            {
                if (hasSeenSpread)
                    throw new SyntaxError(startPosition, "调用实参展开只允许一个末尾展开");
                if (hasSeenNamedArg)
                    throw new SyntaxError(startPosition, "命名参数之后不能再使用实参展开");
                Expect(LangTokenType.Ellipsis);
                var spreadExpr = exprParser.ParseExpression();
                positionalArgs.Add(new SpreadElementExpression(spreadExpr, startPosition));
                hasSeenSpread = true;
            }
            // 检查是否是命名参数：identifier: expression
            // 我们需要预读来判断是否是命名参数
            else if (CurrentToken.Type == LangTokenType.Identifier)
            {
                var savedIndex = CurrentIndex;
                var identifierName = CurrentToken.Value;
                CurrentIndex++; // 移到下一个 token

                // 检查下一个 token 是否是冒号
                if (CurrentToken.Type == LangTokenType.Colon)
                {
                    // 这是一个命名参数
                    hasSeenNamedArg = true;
                    Expect(LangTokenType.Colon);
                    var valueExpr = exprParser.ParseExpression();
                    namedArgs.Add(new NamedArgument(identifierName, valueExpr, startPosition));
                }
                else
                {
                    // 不是命名参数，恢复位置并按普通表达式解析
                    CurrentIndex = savedIndex;

                    // 如果之前已经出现过命名参数，现在又出现位置参数，报错
                    if (hasSeenNamedArg)
                    {
                        throw new SyntaxError(startPosition,
                            "位置参数必须出现在所有命名参数之前");
                    }
                    if (hasSeenSpread)
                    {
                        throw new SyntaxError(startPosition,
                            "调用实参展开后不能再跟位置参数");
                    }

                    var expr = exprParser.ParseExpression();
                    positionalArgs.Add(expr);
                }
            }
            else
            {
                // 不是标识符开头，按普通表达式解析
                if (hasSeenNamedArg)
                {
                    throw new SyntaxError(startPosition,
                        "位置参数必须出现在所有命名参数之前");
                }
                if (hasSeenSpread)
                {
                    throw new SyntaxError(startPosition,
                        "调用实参展开后不能再跟位置参数");
                }

                var expr = exprParser.ParseExpression();
                positionalArgs.Add(expr);
            }

            // 检查是否还有更多参数
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
            }
            else
            {
                break;
            }
        }
    }

    /// <summary>
    /// 解析参数列表（函数调用）- 向后兼容的方法
    /// </summary>
    public List<LangExpression> ParseArgList()
    {
        ParseArgList(out var positionalArgs, out var namedArgs);

        // 如果有命名参数，抛出错误（这个方法不支持命名参数）
        if (namedArgs.Count > 0)
        {
            throw new SyntaxError(new SourcePosition(CurrentToken.Line, CurrentToken.Column),
                "此上下文不支持命名参数");
        }

        return positionalArgs;
    }

    /// <summary>
    /// 解析带有类型注解或默认参数的标识符，用于赋值语句、函数参数和lambda参数
    /// </summary>
    public LangId ParseTypedIdentifier(bool isNeedDefaultValue)
    {
        // 检查是否有 params 修饰符
        bool isParams = false;
        if (CurrentToken.Type == LangTokenType.Params)
        {
            isParams = true;
            Expect(LangTokenType.Params);
        }

        var identifierToken = CurrentToken;
        var position = new SourcePosition(identifierToken.Line, identifierToken.Column,
            tokenValue: identifierToken.Value);
        var value = identifierToken.Value;

        // 检查当前token是否是标识符或关键字
        if (CurrentToken.Type is LangTokenType.Identifier or LangTokenType.Func or LangTokenType.Class
            or LangTokenType.If or LangTokenType.Else or LangTokenType.While or LangTokenType.For
            or LangTokenType.Return or LangTokenType.Import or LangTokenType.True or LangTokenType.False)
        {
            CurrentIndex++;
        }
        else
        {
            Expect(LangTokenType.Identifier);
        }

        // 处理类型注解或默认参数：identifier:type 或 identifier:default_value
        var typeAnnotation = "";
        LangExpression? defaultValue = null;

        if (CurrentToken.Type == LangTokenType.Colon)
        {
            Expect(LangTokenType.Colon);

            // 检查下一个token类型，判断是类型注解还是默认参数
            if (CurrentToken.Type is LangTokenType.Identifier)
            {
                // 类型注解：支持联合类型 (A | B) 和交叉类型 (A & B)
                typeAnnotation = ParseComplexTypeAnnotation();
                if (typeAnnotation == "")
                {
                    throw CreateSyntaxError("类型注解不能为空");
                }

                // 带类型注解的默认参数：identifier:type <- default 或 identifier:type: default
                if (isNeedDefaultValue && CurrentToken.Type is LangTokenType.Assignment or LangTokenType.Colon)
                {
                    CurrentIndex++;
                    defaultValue = expressionParserFactory().ParseExpression();
                }
            }
            else if (isNeedDefaultValue)
            {
                // 默认参数：identifier:default_value
                var exprParser = expressionParserFactory();
                defaultValue = exprParser.ParseExpression();
            }
        }

        return new LangId(value, typeAnnotation, defaultValue, isParams, position)
        {
            ContextualKeyword = identifierToken.ContextualKeyword
        };
    }

    /// <summary>
    /// 解析标识符
    /// </summary>
    public LangId ParseIdentifier() => ParseIdentifierToken();

    /// <summary>
    /// 解析泛型类型注解
    /// 语法：&lt;int>, &lt;T>, &lt;List&lt;int>>
    /// </summary>
    /// <returns>泛型类型注解字符串（包括 &lt; 和 >）</returns>
    /// <summary>
    /// 解析复杂类型注解（支持联合类型 A | B 和交叉类型 A & B）
    /// 停止条件：遇到 &lt;-, ,, ), }, where, {, ; 等终止符
    /// </summary>
    public string ParseComplexTypeAnnotation()
    {
        var result = "";
        var justProcessedOperator = false; // 标记是否刚刚处理了 | 或 & 操作符

        // 持续读取类型注解，直到遇到终止符
        while (true)
        {
            // 签名尾部的 requires/ensures 与类体随后的 invariant 是上下文关键字子句，
            // 不能在已有类型名之后被当成相邻类型名继续吞入（`:int requires { ... }` / `count:int` + `invariant`）。
            if (result.Length > 0 && CurrentToken.Type == LangTokenType.Identifier &&
                CurrentToken.ContextualKeyword is ContextualKeywordType.Requires
                    or ContextualKeywordType.Ensures or ContextualKeywordType.Invariant)
            {
                break;
            }

            // 检查是否遇到终止符
            if (CurrentToken.Type is LangTokenType.Assignment      // <-
                or LangTokenType.Comma                             // ,
                or LangTokenType.RightParen                        // )
                or LangTokenType.RightBrace                        // }
                or LangTokenType.Where                             // where
                or LangTokenType.LeftBrace                         // {
                or LangTokenType.Semicolon                         // ;
                or LangTokenType.EndOfFile)                        // EOF
            {
                break;
            }

            // 检查是否是下一个语句的开始（标识符 + 赋值符号或冒号）
            // 这种情况表示当前类型注解已经结束
            // 注意：只有在已经读取了一些类型内容后才进行此检查，避免在类型注解刚开始时就误判
            // 同时，如果刚刚处理了联合类型或交叉类型操作符，不进行此检查，因为操作符后面的类型是当前类型注解的一部分
            if (result.Length > 0 && !justProcessedOperator && CurrentToken.Type == LangTokenType.Identifier)
            {
                var nextToken = Peek();
                if (nextToken.Type == LangTokenType.Colon ||
                    nextToken.Type == LangTokenType.Assignment)
                {
                    // 这是下一个字段声明或赋值语句的开始，停止当前类型注解的解析
                    break;
                }
            }

            // 读取标识符（类型名）或 null 关键字
            if (CurrentToken.Type == LangTokenType.Identifier || CurrentToken.Type == LangTokenType.Null)
            {
                result += CurrentToken.Value;
                CurrentIndex++; // 跳过当前 token
                justProcessedOperator = false; // 读取了标识符，重置操作符标记

                // 处理泛型类型（例如 List<int>）- 仅对标识符有效
                if (CurrentToken.Type == LangTokenType.LessThan)
                {
                    result += ParseGenericTypeAnnotation();
                }

                // 处理可空类型（例如 int?）- 仅对标识符有效
                if (CurrentToken.Type == LangTokenType.Question)
                {
                    result += "?";
                    Expect(LangTokenType.Question);
                }
            }
            // 读取联合类型分隔符 |
            else if (CurrentToken.Type == LangTokenType.Pipe)
            {
                result += "|";
                Expect(LangTokenType.Pipe);
                justProcessedOperator = true; // 标记刚刚处理了操作符

                // 验证 | 后面必须有类型标识符或 null 关键字
                if (CurrentToken.Type != LangTokenType.Identifier && CurrentToken.Type != LangTokenType.Null)
                {
                    throw CreateSyntaxError($"联合类型操作符 '|' 后必须跟随类型标识符或 null，但得到 {CurrentToken.Type}");
                }
            }
            // 读取交叉类型分隔符 &
            else if (CurrentToken.Type == LangTokenType.Ampersand)
            {
                result += "&";
                Expect(LangTokenType.Ampersand);
                justProcessedOperator = true; // 标记刚刚处理了操作符

                // 验证 & 后面必须有类型标识符
                if (CurrentToken.Type != LangTokenType.Identifier)
                {
                    throw CreateSyntaxError($"交叉类型操作符 '&' 后必须跟随类型标识符，但得到 {CurrentToken.Type}");
                }
            }
            else
            {
                // 遇到未知token，停止解析
                break;
            }
        }

        return result.Trim();
    }

    private string ParseGenericTypeAnnotation()
    {
        var result = "<";
        Expect(LangTokenType.LessThan);

        while (CurrentToken.Type != LangTokenType.GreaterThan)
        {
            if (CurrentToken.Type == LangTokenType.EndOfFile)
            {
                throw CreateSyntaxError("意外的文件结束符，期望 '>'");
            }

            // 读取一个完整的类型参数（可能包含 | 或 &）
            // 持续读取直到遇到 , 或 >
            while (CurrentToken.Type != LangTokenType.Comma && CurrentToken.Type != LangTokenType.GreaterThan)
            {
                if (CurrentToken.Type == LangTokenType.Identifier)
                {
                    result += CurrentToken.Value;
                    Expect(LangTokenType.Identifier);

                    // 递归处理嵌套泛型
                    if (CurrentToken.Type == LangTokenType.LessThan)
                    {
                        result += ParseGenericTypeAnnotation();
                    }

                    // 可空类型标记
                    if (CurrentToken.Type == LangTokenType.Question)
                    {
                        result += "?";
                        Expect(LangTokenType.Question);
                    }
                }
                // 处理联合类型 |
                else if (CurrentToken.Type == LangTokenType.Pipe)
                {
                    result += "|";
                    Expect(LangTokenType.Pipe);
                }
                // 处理交叉类型 &
                else if (CurrentToken.Type == LangTokenType.Ampersand)
                {
                    result += "&";
                    Expect(LangTokenType.Ampersand);
                }
                else
                {
                    break;
                }
            }

            // 处理参数分隔符
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                result += ", ";
                Expect(LangTokenType.Comma);
                continue;
            }

            break;
        }

        result += ">";
        Expect(LangTokenType.GreaterThan);
        return result;
    }

    /// <summary>
    /// 解析 where 子句
    /// 语法：where T: IComparable | where T: IComparable & ICloneable | where T: IComparable, U: ICloneable
    /// 支持：where T: new() & class & IComparable
    /// </summary>
    /// <param name="genericParameters">泛型参数列表的引用，将在其中更新约束</param>
    internal void ParseWhereClause(ref List<GenericParameter>? genericParameters) =>
        ParseWhereClauseCore(ref genericParameters, "函数", explicitColonMessage: true);

    /// <summary>
    /// 解析单个装饰器
    /// decorator = "@" identifier ( "(" argList? ")" )?
    /// </summary>
    public FunctionDecorator ParseDecorator()
    {
        var position = new SourcePosition(CurrentToken.Line, CurrentToken.Column);

        // 消费 @ 符号
        Expect(LangTokenType.At);

        // 解析装饰器名称
        var decoratorName = ParseIdentifier().IdName;

        // 检查是否有参数
        List<LangExpression>? arguments = null;
        if (CurrentToken.Type == LangTokenType.LeftParen)
        {
            Expect(LangTokenType.LeftParen);

            // 使用 ParseArgList 解析参数列表（支持命名参数）
            if (CurrentToken.Type != LangTokenType.RightParen)
            {
                ParseArgList(out var positionalArgs, out var namedArgs);

                // 合并位置参数和命名参数
                arguments = [];
                arguments.AddRange(positionalArgs);

                // 将命名参数的值添加到参数列表
                // 注意：装饰器调用时，命名参数会被转换为位置参数
                foreach (var namedArg in namedArgs)
                {
                    arguments.Add(namedArg.Value);
                }
            }

            Expect(LangTokenType.RightParen);
        }

        return new FunctionDecorator(decoratorName, arguments, position);
    }

    /// <summary>
    /// 解析装饰器列表
    /// decorators = decorator*
    /// </summary>
    public List<FunctionDecorator>? ParseDecorators()
    {
        List<FunctionDecorator>? decorators = null;

        while (CurrentToken.Type == LangTokenType.At)
        {
            decorators ??= [];
            decorators.Add(ParseDecorator());
        }

        return decorators;
    }
}
