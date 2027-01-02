using Old8Lang.AST;
using Old8Lang.Error;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser.Core;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 类解析器：继承/接口解析与类块（partial）。
/// </summary>
public partial class ClassParser
{

    private List<BaseTypeReference> ParseColonBaseTypeReferences()
    {
        Expect(LangTokenType.Colon);
        List<BaseTypeReference> references = [];

        if (CurrentToken.Type == LangTokenType.LeftBrace)
        {
            throw CreateSyntaxError("冒号继承列表不能为空，期望至少一个基类、接口或 mixin 名称");
        }

        while (true)
        {
            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError($"冒号继承列表期望类型名称，但得到 '{CurrentToken.Value}' ({CurrentToken.Type})");
            }

            var refPosition = CreateSourcePosition(CurrentToken);
            var typeName = CurrentToken.Value;
            if (typeName == "_")
            {
                throw CreateSyntaxError("'_' 是弃元，不能作为继承目标类型名");
            }

            Expect(LangTokenType.Identifier);

            List<string>? genericArgs = null;
            if (CurrentToken.Type == LangTokenType.LessThan)
            {
                genericArgs = ParseGenericTypeArgumentList();
            }

            references.Add(new BaseTypeReference(typeName, genericArgs, refPosition));

            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                if (CurrentToken.Type is LangTokenType.LeftBrace or LangTokenType.Extends or LangTokenType.Implements or LangTokenType.With)
                {
                    throw CreateSyntaxError("冒号继承列表不允许尾随逗号，期望类型名称");
                }
                continue;
            }

            break;
        }

        return references;
    }

    private List<string> ParseGenericTypeArgumentList()
    {
        List<string> genericArgs = [];
        Expect(LangTokenType.LessThan);

        while (CurrentToken.Type != LangTokenType.GreaterThan)
        {
            var funcParser = functionParserFactory();
            var typeArg = funcParser.ParseComplexTypeAnnotation();
            if (string.IsNullOrEmpty(typeArg))
            {
                throw CreateSyntaxError("泛型参数不能为空");
            }
            genericArgs.Add(typeArg);

            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                continue;
            }

            break;
        }

        Expect(LangTokenType.GreaterThan);
        if (genericArgs.Count == 0)
        {
            throw CreateSyntaxError("泛型实参列表不能为空");
        }
        return genericArgs;
    }

    public ClassInit ParseInterfaceDeclaration()
    {
        // 收集前置的文档注释
        var docComment = CollectPrecedingDocComments();

        // 保存起始位置（interface 关键字）
        var startPosition = CreateSourcePosition(CurrentToken);

        // 检查是 interface
        if (CurrentToken.Type == LangTokenType.Interface)
        {
            Expect(LangTokenType.Interface);
        }
        else
        {
            throw new InvalidOperationException("Expected interface keyword");
        }

        var interfaceNamePosition = CreateSourcePosition(CurrentToken);
        var interfaceName = CurrentToken.Value;
        if (interfaceName == "_")
        {
            throw CreateSyntaxError("'_' 是弃元，不能作为类型名");
        }

        Expect(LangTokenType.Identifier);

        // 解析泛型参数（如果有）
        List<GenericParameter>? genericParameters = null;
        if (CurrentToken.Type == LangTokenType.LessThan)
        {
            genericParameters = ParseGenericParameters();
        }

        List<string> extendsNames = [];
        List<BaseTypeReference>? interfaceBaseReferences = null;
        var interfaceInheritanceKind = ClassInheritanceSyntaxKind.Keyword;

        if (CurrentToken.Type is LangTokenType.Extends or LangTokenType.Implements or LangTokenType.With)
        {
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                $"接口继承不再使用 '{CurrentToken.Value}'，请统一改用冒号列表（: Interface1, Interface2）");
        }

        if (CurrentToken.Type == LangTokenType.Colon)
        {
            interfaceInheritanceKind = ClassInheritanceSyntaxKind.Colon;
            interfaceBaseReferences = ParseColonBaseTypeReferences();
        }

        if (CurrentToken.Type == LangTokenType.Where)
        {
            ParseWhereClause(ref genericParameters);
        }

        // 解析接口块
        Context.EnterInterfaceBody();
        BlockStatement interfaceBlock;
        List<ContractClauseSyntax> interfaceInvariants;
        try
        {
            interfaceBlock = ParseClassBlock(out interfaceInvariants);
        }
        finally
        {
            Context.ExitInterfaceBody();
        }

        if (interfaceInvariants.Count > 0)
        {
            throw CreateSyntaxError(interfaceInvariants[0].Position, "invariant",
                "接口声明暂不支持 invariant 子句");
        }

        // 接口作为特殊的类处理，isInterface 标志为 true
        // 接口的父接口通过 implementsNames 参数传递（复用 implements 机制）
        var classSyntax = new ClassSyntax(
            interfaceName,
            interfaceBlock,
            parentClassName: null,
            isMixin: false,
            mixinNames: [],
            implementsNames: extendsNames,
            isInterface: true,
            isAbstract: false,
            genericParameters: genericParameters,
            docComment: docComment,
            position: startPosition,
            namePosition: interfaceNamePosition,
            baseTypeReferences: interfaceBaseReferences,
            inheritanceSyntaxKind: interfaceInheritanceKind);

        return new ClassInit(classSyntax, startPosition);
    }

    /// <summary>
    /// 解析访问修饰符
    /// </summary>
    /// <returns>访问修饰符列表</returns>
    public List<AccessModifierType> ParseAccessModifiers()
    {
        List<AccessModifierType> modifiers = [];

        while (true)
        {
            switch (CurrentToken.Type)
            {
                case LangTokenType.Public:
                    modifiers.Add(AccessModifierType.Public);
                    Expect(LangTokenType.Public);
                    break;
                case LangTokenType.Private:
                    modifiers.Add(AccessModifierType.Private);
                    Expect(LangTokenType.Private);
                    break;
                case LangTokenType.Protected:
                    modifiers.Add(AccessModifierType.Protected);
                    Expect(LangTokenType.Protected);
                    break;
                case LangTokenType.Static:
                    modifiers.Add(AccessModifierType.Static);
                    Expect(LangTokenType.Static);
                    break;
                case LangTokenType.Abstract:
                    modifiers.Add(AccessModifierType.Abstract);
                    Expect(LangTokenType.Abstract);
                    break;
                default:
                    return modifiers;
            }
        }
    }

    /// <summary>
    /// classBlock = "{" [set | funcDeclaration | importStatement]* "}" ;
    /// </summary>
    /// <returns>类块</returns>
    /// <exception cref="Exception">期望声明或函数声明</exception>
    public BlockStatement ParseClassBlock() => ParseClassBlock(out _);

    /// <summary>
    /// 解析类块，并按源码顺序收集成员位置的 invariant 子句。
    /// </summary>
    /// <param name="invariants">收集到的类型不变量子句</param>
    /// <returns>类块</returns>
    public BlockStatement ParseClassBlock(out List<ContractClauseSyntax> invariants)
    {
        invariants = [];
        var openBracePos = CreateSourcePosition(CurrentToken);
        Expect(LangTokenType.LeftBrace);
        Context.EnterClassBody();
        try
        {
        List<IOldLangTree> statements = [];
        while (CurrentToken.Type != LangTokenType.RightBrace)
        {
            // 文件在类体里结束：必须报语法错误。此前这里是 CurrentIndex++ 后 continue，
            // 但词法器的 EOF 位置不会前进，`class A {` 这类截断文件会让解析器死循环。
            if (CurrentToken.Type == LangTokenType.EndOfFile)
            {
                throw CreateSyntaxError("类定义缺少右花括号 '}'：文件在类体内结束");
            }

            // 跳过文档注释（文档注释会在后续解析时通过 CollectPrecedingDocComments 收集）
            if (CurrentToken.Type == LangTokenType.DocComment)
            {
                CurrentIndex++;
                continue;
            }

            // invariant 仅在类成员位置且紧跟左花括号时作为子句引导；否则保留普通成员名字。
            if (ContextualKeywordRegistry.HasIdentity(CurrentToken, ContextualKeywordType.Invariant) &&
                Peek().Type == LangTokenType.LeftBrace)
            {
                var keywordToken = CurrentToken;
                CurrentIndex++;
                invariants.Add(functionParserFactory().ParseContractClauseTail(
                    ContractClauseKind.Invariant, keywordToken));
                continue;
            }

            // 尝试解析类成员，先解析修饰符，再解析语句
            try
            {
                // 保存当前位置，用于回滚
                // var savedIndex = CurrentIndex;

                // 尝试解析修饰符（required 为正式保留关键字，只按专用 Token 作为成员修饰符）
                List<AccessModifierType> modifiers = [];
                bool isRequired = false;
                while (CurrentToken.Type is LangTokenType.Public or LangTokenType.Private or LangTokenType.Protected
                           or LangTokenType.Static or LangTokenType.Abstract or LangTokenType.Required)
                {
                    if (CurrentToken.Type == LangTokenType.Required)
                    {
                        if (isRequired)
                            throw CreateSyntaxError("重复的 required 修饰符");
                        isRequired = true;
                        CurrentIndex++;
                    }
                    else
                    {
                        modifiers.AddRange(ParseAccessModifiers());
                    }
                }

                // 检查是否是抽象方法声明：[modifiers] abstract func identifier(...) -> returnType
                if (modifiers.Any(m => m == AccessModifierType.Abstract) && CurrentToken.Type == LangTokenType.Func)
                {
                    if (isRequired)
                        throw CreateSyntaxError("required 只能用于字段或属性");
                    var abstractMethodDeclaration = ParseAbstractMethodDeclaration(modifiers);
                    statements.Add(abstractMethodDeclaration);
                    continue;
                }

                // 抽象异步方法声明：[modifiers] abstract async func identifier(...): returnType
                if (modifiers.Any(m => m == AccessModifierType.Abstract) && CurrentToken.Type == LangTokenType.Async)
                {
                    if (isRequired)
                        throw CreateSyntaxError("required 只能用于字段或属性");
                    var asyncKeywordPosition = CreateSourcePosition(CurrentToken);
                    Expect(LangTokenType.Async);
                    Expect(LangTokenType.Func);
                    var abstractAsync = functionParserFactory().ParseAsyncFuncDeclaration(
                        null, null, asyncKeywordPosition, allowDeclarationOnly: true);
                    if (abstractAsync.Syntax.Id is null)
                        throw CreateSyntaxError("抽象异步方法缺少方法名");
                    var abstractAsyncId = new ClassMemberId(abstractAsync.Syntax.Id.IdName,
                        abstractAsync.Syntax.Id.AssumptionType, modifiers, abstractAsync.Syntax.Id.Position);
                    statements.Add(new ClassFuncInitStatement(abstractAsyncId, abstractAsync.Syntax,
                        abstractAsync.Position));
                    continue;
                }

                // 检查是否是字段声明（带类型假注或多字段）：[modifiers] identifier[:type] [, identifier[:type]]* [<- value]
                if (CurrentToken.Type == LangTokenType.Identifier)
                {
                    if (CurrentToken.Value == "_")
                    {
                        throw CreateSyntaxError("'_' 是弃元，不能作为类成员名");
                    }

                    // `function` 不是语法关键字（EBNF 只有 func 或省略），这里仅对非法拼写做
                    // 诊断提示；带修饰符时若不拦截会被当成未初始化字段加省略 func 的实例方法。
                    if (CurrentToken.Value == "function" &&
                        Peek().Type == LangTokenType.Identifier)
                    {
                        throw CreateSyntaxError("类成员声明不支持 'function'，请改用 'func'");
                    }

                    var nextToken = Peek();
                    // 字段声明的特征：
                    // 1. 后面是冒号（类型假注）：identifier:type
                    // 2. 标识符后面有冒号然后是逗号：identifier:type, ...
                    if (nextToken.Type == LangTokenType.Colon)
                    {
                        // 检查是否是类型假注（identifier:type）而非函数调用（identifier:default_value）
                        // 继续查看冒号后面的token
                        var tokenAfterColon = Peek(2);
                        if (tokenAfterColon.Type is LangTokenType.Identifier or
                            LangTokenType.LeftBracket or
                            LangTokenType.LeftBrace or
                            LangTokenType.Question)  // 支持可空泛型类型参数（如 K?）
                        {
                            // 这是类型假注，解析字段声明列表
                            var fieldDeclarations = ParseFieldDeclarationList(modifiers, isRequired);
                            statements.AddRange(fieldDeclarations);
                            continue;
                        }
                    }
                    // 3. 带修饰符但后面既没有赋值也没有函数调用，说明是未初始化字段
                    // 检查：有修饰符 && 后面不是赋值、冒号、左括号、逗号
                    else if ((modifiers.Count > 0 || isRequired) &&
                             nextToken.Type != LangTokenType.Assignment &&
                             nextToken.Type != LangTokenType.Colon &&
                             nextToken.Type != LangTokenType.LeftParen &&
                             nextToken.Type != LangTokenType.Comma)
                    {
                        // 带修饰符的未初始化字段
                        var fieldName = CurrentToken.Value;
                        var position = CreateSourcePosition(CurrentToken);
                        if (isRequired)
                            ValidateRequiredMember(modifiers);
                        CurrentIndex++;

                        var memberId = new ClassMemberId(fieldName, "", modifiers, position);
                        var defaultExpr = new ScalarLiteralExpression(LiteralSyntax.Null(position)) { IsImplicitFieldDefault = true };
                        var classMemberStatement = new ClassFieldSetStatement(memberId, defaultExpr, position);
                        statements.Add(classMemberStatement);
                        if (isRequired)
                            statements.Add(CreateRequiredMarker(fieldName, true, position));
                        continue;
                    }
                    // 4. 无修饰符且后面不是赋值或函数调用，很可能是未初始化字段（但这种情况较少见）
                    else if (modifiers.Count == 0 && nextToken.Type != LangTokenType.Assignment &&
                             nextToken.Type != LangTokenType.LeftParen)
                    {
                        // 未初始化的字段（无修饰符、无类型假注）
                        var fieldName = CurrentToken.Value;
                        var position = CreateSourcePosition(CurrentToken);
                        CurrentIndex++;

                        var memberId = new ClassMemberId(fieldName, "", modifiers, position);
                        var defaultExpr = new ScalarLiteralExpression(LiteralSyntax.Null(position)) { IsImplicitFieldDefault = true };
                        var classMemberStatement = new ClassFieldSetStatement(memberId, defaultExpr, position);
                        statements.Add(classMemberStatement);
                        continue;
                    }
                }

                // 解析语句，传递修饰符
                var statement = statementParserFactory().ParseStatement(modifiers);

                // 根据语句类型和修饰符生成相应的类成员节点
                if (modifiers.Count != 0 || isRequired)
                {
                    OldStatement classMemberStatement;

                    switch (statement)
                    {
                        case SetStatement { Id: not null } setStmt:
                            // 带有修饰符的类字段声明
                            if (isRequired)
                                ValidateRequiredMember(modifiers);
                            var memberId = new ClassMemberId(setStmt.Id.IdName, setStmt.Id.AssumptionType, modifiers,
                                setStmt.Position);
                            classMemberStatement =
                                new ClassFieldSetStatement(memberId, setStmt.Value, setStmt.Position);
                            statements.Add(classMemberStatement);
                            if (isRequired)
                                statements.Add(CreateRequiredMarker(setStmt.Id.IdName, false, setStmt.Position));
                            continue;
                        case FuncInit funcInit when funcInit.Syntax.Id is not null:
                            if (isRequired)
                                throw CreateSyntaxError("required 只能用于字段或属性");
                            // 带有修饰符的类函数声明
                            var memberId2 = new ClassMemberId(funcInit.Syntax.Id!.IdName,
                                funcInit.Syntax.Id.AssumptionType, modifiers, funcInit.Syntax.Id.Position);
                            classMemberStatement =
                                new ClassFuncInitStatement(memberId2, funcInit.Syntax, funcInit.Position);
                            break;
                        case AsyncFuncInit asyncInit when asyncInit.Syntax.Id is not null:
                            if (isRequired)
                                throw CreateSyntaxError("required 只能用于字段或属性");
                            var asyncMemberId = new ClassMemberId(asyncInit.Syntax.Id!.IdName,
                                asyncInit.Syntax.Id.AssumptionType, modifiers, asyncInit.Syntax.Id.Position);
                            classMemberStatement =
                                new ClassFuncInitStatement(asyncMemberId, asyncInit.Syntax, asyncInit.Position);
                            break;
                        default:
                            if (isRequired)
                                throw CreateSyntaxError("required 只能用于字段或属性");
                            classMemberStatement = statement;
                            break;
                    }

                    statements.Add(classMemberStatement);
                }
                else
                {
                    // 直接添加原始语句
                    statements.Add(statement);
                }
            }
            catch (Exception ex)
            {
                // 如果是块结束异常，跳出循环
                if (ex.Message == "EndOfBlock")
                {
                    break;
                }

                // 否则重新抛出异常
                throw;
            }
        }

        var closeBracePos = CreateSourcePosition(CurrentToken);
        Expect(LangTokenType.RightBrace);
        return new BlockStatement(statements, openBracePos, closeBracePos);
        }
        finally
        {
            Context.ExitClassBody();
        }
    }

    /// <summary>
    /// 解析逗号分隔的名称列表（implements 与 with 子句共用）。
    /// </summary>
    private List<string> ParseCommaSeparatedNames()
    {
        List<string> names = [];
        while (true)
        {
            if (CurrentToken.Type == LangTokenType.Identifier)
            {
                names.Add(CurrentToken.Value);
                CurrentIndex++;
            }

            if (CurrentToken.Type == LangTokenType.Comma)
            {
                CurrentIndex++;
                continue;
            }

            break;
        }

        return names;
    }

    /// <summary>
    /// 解析类声明上的 where 子句，并把约束合并到对应的泛型参数。
    /// 语法：where T: IComparable, U: ICloneable
    /// </summary>
    private void ParseWhereClause(ref List<GenericParameter>? genericParameters) =>
        ParseWhereClauseCore(ref genericParameters, "类", explicitColonMessage: false);


    /// <summary>
    /// 解析泛型类型注解
    /// 语法：&lt;int>, &lt;T>, &lt;List&lt;int>>
    /// </summary>
    /// <returns>泛型类型注解字符串（包括 &lt; 和 >）</returns>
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

            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError($"期望类型参数名称，但得到 {CurrentToken.Type}");
            }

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
}
