using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 语句解析器 - 特殊语句
/// </summary>
public partial class StatementParser
{
    private EnumInit ParseEnumDeclaration()
    {
        var startToken = CurrentToken;
        var startPos = CreateSourcePosition(startToken);

        // 消费 "enum" 关键字
        Expect(LangTokenType.Enum);

        // 解析枚举名称
        if (CurrentToken.Type != LangTokenType.Identifier)
        {
            throw CreateSyntaxError($"枚举定义需要枚举名称，但得到 {CurrentToken.Type}");
        }

        var enumNamePos = CreateSourcePosition(CurrentToken);
        var enumName = CurrentToken.Value;
        if (enumName == "_")
        {
            throw CreateSyntaxError("'_' 是弃元，不能作为类型名");
        }

        CurrentIndex++;

        // 消费左花括号
        Expect(LangTokenType.LeftBrace);

        // 解析枚举成员
        var members = new List<(string name, LangExpression? value)>();

        // 处理空枚举
        if (CurrentToken.Type == LangTokenType.RightBrace)
        {
            CurrentIndex++;
            return new EnumInit(enumName, members, startPos, enumNamePos);
        }

        // 解析第一个成员
        while (true)
        {
            // 解析成员名称
            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError($"枚举成员需要标识符，但得到 {CurrentToken.Type}");
            }

            var memberName = CurrentToken.Value;
            if (memberName == "_")
            {
                throw CreateSyntaxError("'_' 是弃元，不能作为枚举成员名");
            }

            CurrentIndex++;

            // 检查是否有显式赋值
            LangExpression? memberValue = null;
            if (CurrentToken.Type == LangTokenType.Assignment)
            {
                CurrentIndex++;
                // 解析值表达式（必须是常量表达式，通常是整数字面量）
                memberValue = _expressionParser.ParseExpression();
            }

            members.Add((memberName, memberValue));

            // 检查是否有更多成员
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                CurrentIndex++;
                // 允许尾随逗号
                if (CurrentToken.Type == LangTokenType.RightBrace)
                {
                    break;
                }

                continue;
            }

            break;
        }

        // 消费右花括号
        Expect(LangTokenType.RightBrace);

        return new EnumInit(enumName, members, startPos, enumNamePos);
    }


    private OldStatement ParseUsingStatement(bool isAwait = false)
    {
        var startToken = CurrentToken;
        var startPos = new SourcePosition(startToken.Line, startToken.Column);
        if (isAwait)
        {
            if (Context.IsInsideDeferBody)
            {
                throw CreateSyntaxError(
                    "语法错误：defer 块内不支持 await using（defer 在函数退出时执行，没有可恢复的挂起点）。");
            }

            if (Context.IsInsideMatchGuard)
            {
                throw CreateSyntaxError(
                    "语法错误：match 守卫内不支持 await using（守卫求值时 match 目标已在求值栈上，无法挂起）。");
            }

            if (Context.IsInsideCatchFilter)
            {
                throw CreateSyntaxError(
                    "语法错误：catch 过滤条件内不支持 await using；请先在过滤条件前完成资源清理，再用结果做过滤。");
            }

            // 第四阶段 4.3 按计划真实暂缓：VM/解释器尚无与 IL 一致的无阻塞异步状态机清理，
            // 因此不发布 await using 语法，也不保留会覆盖用户 exception 局部变量的降级形态。
            throw CreateSyntaxError(
                "语法错误：await using 语法尚未发布（第四阶段 4.3 已按计划暂缓）；请使用显式 try/finally，并在清理中 await 资源.DisposeAsync()。");
        }

        Expect(LangTokenType.Using);

        string? variableName = null;
        SourcePosition variablePosition = default;
        LangExpression resourceExpression;

        var previousSuppression = Context.EnterObjectInitializerSuppression();
        try
        {
            // 检查是否是变量声明形式: using varName <- expr
            if (CurrentToken.Type == LangTokenType.Identifier)
            {
                var nextToken = Peek();
                if (nextToken.Type == LangTokenType.Assignment)
                {
                    // using varName <- expr { ... }
                    variablePosition = CreateSourcePosition(CurrentToken);
                    variableName = CurrentToken.Value;
                    CurrentIndex++; // 消费标识符
                    Expect(LangTokenType.Assignment); // 消费 <-
                    resourceExpression = _expressionParser.ParseExpression();
                }
                else
                {
                    // using expr { ... }
                    resourceExpression = _expressionParser.ParseExpression();
                }
            }
            else
            {
                // using expr { ... }
                resourceExpression = _expressionParser.ParseExpression();
            }
        }
        finally
        {
            Context.ExitObjectInitializerSuppression(previousSuppression);
        }

        // 解析 using 块（ParseBlock 会自己处理花括号）
        var blockStatement = ParseBlock();

        return new UsingStatement(variableName, resourceExpression, blockStatement, startPos, variablePosition);
    }

    /// <summary>
    /// 解析 defer 语句
    /// 语法：
    ///   defer statement
    ///   defer { ... }
    /// </summary>

    private DeferStatement ParseDeferStatement()
    {
        // defer 是函数级作用域：只允许出现在函数/方法/lambda 的函数体内。
        // 顶层（或普通块）中的 defer 语义不成立，必须在解析期拒绝，而不是静默忽略。
        if (Context.FunctionScopeDepth == 0)
        {
            throw CreateSyntaxError(
                "语法错误：defer 只能出现在函数、方法或 lambda 的函数体内部（defer 是函数级作用域，在函数返回前执行）。");
        }

        var startPos = new SourcePosition(CurrentToken.Line, CurrentToken.Column);
        Expect(LangTokenType.Defer);

        OldStatement statement;

        // defer 体里出现 await 时三模式无法给出同一完成时序（IL 状态机没有可恢复的
        // defer 挂起点，解释器会在函数退出时截断剩余语句），因此在解析期统一拒绝。
        var savedDeferBodyDepth = Context.EnterDeferBody();
        var savedCatchDepth = Context.EnterCatchBoundary();
        try
        {
            // 检查是否是代码块形式
            if (CurrentToken.Type == LangTokenType.LeftBrace)
            {
                // defer { ... }
                statement = ParseBlock();
            }
            else
            {
                // defer statement
                statement = ParseStatement();
            }
        }
        finally
        {
            Context.ExitCatchBoundary(savedCatchDepth);
            Context.ExitDeferBody(savedDeferBodyDepth);
        }

        return new DeferStatement(statement, startPos);
    }

    /// <summary>
    /// 解析 del 语句：删除单个变量绑定。
    /// 首版只支持变量名，不支持成员、索引与多目标删除。
    /// </summary>
    private DelStatement ParseDelStatement()
    {
        var startPos = CreateSourcePosition(CurrentToken);
        Expect(LangTokenType.Del);

        if (CurrentToken.Type != LangTokenType.Identifier)
        {
            throw CreateSyntaxError("del 语句需要一个变量名");
        }

        var idPosition = CreateSourcePosition(CurrentToken);
        var id = new LangId(CurrentToken.Value, position: idPosition);
        Expect(LangTokenType.Identifier);

        // 明确拒绝首版不支持的形式，避免把剩余部分解析成另一条语句
        if (CurrentToken.Type == LangTokenType.QuestionDot)
        {
            throw CreateSyntaxError("del 不支持安全成员访问 '?.' 作为删除目标");
        }

        if (CurrentToken.Type is LangTokenType.Dot or LangTokenType.LeftBracket or LangTokenType.Comma)
        {
            throw CreateSyntaxError("del 首版只支持删除单个变量名，不支持成员、索引或逗号分隔的多目标");
        }

        return new DelStatement(id, startPos);
    }


    private SelectStatement ParseSelectStatement()
    {
        var startPos = new SourcePosition(CurrentToken.Line, CurrentToken.Column);
        Expect(LangTokenType.Select);
        Expect(LangTokenType.LeftBrace);

        var cases = new List<SelectCase>();
        BlockStatement? defaultCase = null;

        while (CurrentToken.Type != LangTokenType.RightBrace)
        {
            if (CurrentToken.Type == LangTokenType.Case)
            {
                Expect(LangTokenType.Case);

                // 解析第一个表达式
                var firstExpr = _expressionParser.ParseExpression();

                // 判断是接收还是发送操作
                if (CurrentToken.Type == LangTokenType.From)
                {
                    // 接收操作：case value from channel -> { ... }
                    Expect(LangTokenType.From);

                    // 解析 channel 表达式
                    var channelExpr = _expressionParser.ParseExpression();

                    Expect(LangTokenType.Arrow);

                    // 解析块
                    var block = ParseBlock();

                    // 提取变量名（如果第一个表达式是标识符）
                    string? variableName = null;
                    if (firstExpr is LangId id)
                    {
                        variableName = id.IdName;
                    }

                    cases.Add(new SelectCase(
                        channelExpression: channelExpr,
                        variableName: variableName,
                        blockStatement: block,
                        position: startPos
                    ));
                }
                else if (CurrentToken.Type == LangTokenType.Assignment)
                {
                    // 发送操作：case channel <- value -> { ... }
                    Expect(LangTokenType.Assignment);

                    // 解析发送值表达式
                    var sendValueExpr = _expressionParser.ParseExpression();

                    Expect(LangTokenType.Arrow);

                    // 解析块
                    var block = ParseBlock();

                    cases.Add(new SelectCase(
                        channelExpression: firstExpr,
                        sendValueExpression: sendValueExpr,
                        blockStatement: block,
                        position: startPos
                    ));
                }
                else
                {
                    throw CreateSyntaxError(
                        $"select case 中期望 'from'（接收操作）或 '<-'（发送操作），但得到 {CurrentToken.Type}");
                }
            }
            else if (CurrentToken.Type == LangTokenType.Default)
            {
                Expect(LangTokenType.Default);
                Expect(LangTokenType.Arrow);
                defaultCase = ParseBlock();
            }
            else
            {
                throw CreateSyntaxError(
                    $"select 语句中期望 'case' 或 'default'，但得到 {CurrentToken.Type}");
            }
        }

        Expect(LangTokenType.RightBrace);
        return new SelectStatement(cases, defaultCase, startPos);
    }

    /// <summary>
    /// externStatement = "native" "extern" STRING (callingConvention)? externBody
    /// callingConvention = "cdecl" | "stdcall" | "winapi"
    /// externBody = "func" funcDeclaration ("as" identifier)?
    ///            | "{" funcDeclaration ("," funcDeclaration)* "}"
    /// funcDeclaration = identifier "(" parameters ")" "->" type
    /// </summary>
    /// <returns>Extern 语句</returns>

    public ExternStatement ParseExternStatement()
    {
        var externPos = CreateSourcePosition(CurrentToken);
        Expect(LangTokenType.Extern);

        // 解析 DLL 名称
        var dllName = CurrentToken.Value;
        Expect(LangTokenType.String);

        // 解析可选的调用约定（默认为 Cdecl）
        var defaultCallingConvention = CallingConventionType.Cdecl;
        if (CurrentToken.Type == LangTokenType.Identifier)
        {
            if (ContextualKeywordRegistry.IsCallingConvention(CurrentToken))
            {
                defaultCallingConvention = ToCallingConvention(CurrentToken.ContextualKeyword!.Value);
                Expect(LangTokenType.Identifier);
            }
            // 检查是否是 C# 类名（用于 extern "C#:System" Math { ... } 或 extern "dotnetdll:MyLib.dll" MyClass { ... } 语法）
            else if (dllName.StartsWith("C#:", StringComparison.OrdinalIgnoreCase) ||
                     dllName.StartsWith("cs:", StringComparison.OrdinalIgnoreCase) ||
                     dllName.StartsWith("csharp:", StringComparison.OrdinalIgnoreCase) ||
                     dllName.StartsWith("dotnetdll:", StringComparison.OrdinalIgnoreCase))
            {
                // 解析类名并附加到 dllName
                var className = CurrentToken.Value;
                Expect(LangTokenType.Identifier);
                dllName = $"{dllName} {className}";
            }
        }

        var functions = new List<ExternFunctionDeclaration>();

        // 检查是否是函数块：{ func1, func2, ... }
        if (CurrentToken.Type == LangTokenType.LeftBrace)
        {
            Expect(LangTokenType.LeftBrace);

            while (CurrentToken.Type != LangTokenType.RightBrace)
            {
                // 解析单个函数声明
                var funcDecl = ParseExternFunctionDeclaration(defaultCallingConvention);
                functions.Add(funcDecl);

                // 跳过可选的逗号
                if (CurrentToken.Type == LangTokenType.Comma)
                {
                    Expect(LangTokenType.Comma);
                }
            }

            Expect(LangTokenType.RightBrace);
        }
        else
        {
            // 单个函数声明
            var funcDecl = ParseExternFunctionDeclaration(defaultCallingConvention);
            functions.Add(funcDecl);
        }

        // 自动检测 extern 类型
        var externType = ExternStatement.DetectExternType(dllName);

        return new ExternStatement(dllName, functions, defaultCallingConvention, externType, externPos);
    }

    /// <summary>
    /// 解析外部函数声明
    /// funcDeclaration = (callingConvention)? "func" identifier "(" parameters ")" "->" type ("as" identifier)?
    /// </summary>

    private ExternFunctionDeclaration ParseExternFunctionDeclaration(CallingConventionType defaultConvention)
    {
        // 解析可选的调用约定
        var callingConvention = defaultConvention;
        if (ContextualKeywordRegistry.IsCallingConvention(CurrentToken))
        {
            callingConvention = ToCallingConvention(CurrentToken.ContextualKeyword!.Value);
            Expect(LangTokenType.Identifier);
        }

        // 期望 func 关键字
        var funcStartPos = CreateSourcePosition(CurrentToken);
        Expect(LangTokenType.Func);

        // 解析函数名
        var funcNamePos = CreateSourcePosition(CurrentToken);
        var functionName = CurrentToken.Value;
        Expect(LangTokenType.Identifier);

        // 解析参数列表
        Expect(LangTokenType.LeftParen);
        var parameters = _functionParser.ParseIdList();
        Expect(LangTokenType.RightParen);

        // 解析返回类型：支持参数列表后的 :ReturnType 与旧写法 -> returnType
        var returnType = string.Empty;
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            var colonPosition = CreateSourcePosition(CurrentToken);
            Expect(LangTokenType.Colon);
            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError(colonPosition, ":", "请返回类型标识符");
            }

            // Extern 函数的返回类型保持简单标识符，避免跨行读取
            returnType = CurrentToken.Value;
            Expect(LangTokenType.Identifier);
        }

        if (CurrentToken.Type == LangTokenType.Identifier &&
            CurrentToken.ContextualKeyword is ContextualKeywordType.Requires or ContextualKeywordType.Ensures)
        {
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                "extern 函数暂不支持 requires/ensures 规约");
        }

        if (CurrentToken.Type == LangTokenType.Arrow)
        {
            if (!string.IsNullOrEmpty(returnType))
            {
                throw CreateSyntaxError("extern 函数返回类型不能重复声明");
            }

            Expect(LangTokenType.Arrow);
            if (CurrentToken.Type == LangTokenType.Identifier)
            {
                returnType = CurrentToken.Value;
                Expect(LangTokenType.Identifier);
            }
        }

        if (CurrentToken.Type == LangTokenType.Identifier &&
            CurrentToken.ContextualKeyword is ContextualKeywordType.Requires or ContextualKeywordType.Ensures)
        {
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                "extern 函数暂不支持 requires/ensures 规约");
        }

        // 创建函数签名（使用 FuncInit 来存储签名信息）
        var funcName = new LangId(functionName, returnType, position: funcNamePos);
        var funcSyntax = new FunctionSyntax(funcName, parameters, new BlockStatement(new List<IOldLangTree>()),
            null, null, null, isAsync: false, funcStartPos);
        var funcSignature = new FuncInit(funcSyntax, funcStartPos);

        // 解析可选的别名
        string? alias = null;
        var declNamePos = funcNamePos;
        if (CurrentToken.Type == LangTokenType.As)
        {
            Expect(LangTokenType.As);
            declNamePos = CreateSourcePosition(CurrentToken);
            alias = CurrentToken.Value;
            Expect(LangTokenType.Identifier);
        }

        return new ExternFunctionDeclaration(functionName, funcSignature, alias, callingConvention, declNamePos);
    }

    private static CallingConventionType ToCallingConvention(ContextualKeywordType identity) =>
        identity switch
        {
            ContextualKeywordType.Cdecl => CallingConventionType.Cdecl,
            ContextualKeywordType.StdCall => CallingConventionType.StdCall,
            ContextualKeywordType.WinApi => CallingConventionType.WinApi,
            _ => CallingConventionType.Cdecl
        };
}
