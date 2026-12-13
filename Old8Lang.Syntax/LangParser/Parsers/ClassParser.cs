using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser.Core;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 类解析器，负责解析类声明、访问修饰符和类块
/// </summary>
public class ClassParser(
    ParserContext context,
    Func<StatementParser> statementParserFactory,
    Func<ExpressionParser> expressionParserFactory,
    Func<FunctionParser> functionParserFactory)
    : ParserBase(context)
{
    public ClassInit ParseClassDeclaration()
    {
        // 收集前置的文档注释
        var docComment = CollectPrecedingDocComments();

        // 保存起始位置（abstract、class 或 mixin 关键字）
        var startPosition = CreateSourcePosition(CurrentToken);

        bool isAbstract = false;
        bool isMixin = false;

        // 检查 abstract 修饰符
        if (CurrentToken.Type == LangTokenType.Abstract)
        {
            isAbstract = true;
            Expect(LangTokenType.Abstract);
        }

        // 检查是 class 还是 mixin
        if (CurrentToken.Type == LangTokenType.Class)
        {
            Expect(LangTokenType.Class);
        }
        else if (CurrentToken.Type == LangTokenType.Mixin)
        {
            isMixin = true;
            Expect(LangTokenType.Mixin);
        }
        else
        {
            throw new InvalidOperationException("Expected class or mixin keyword");
        }

        var classNamePosition = CreateSourcePosition(CurrentToken);
        var className = CurrentToken.Value;
        if (className == "_")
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

        // 类的泛型参数和函数、扩展方法一样可以通过 where 子句补充约束。
        // 这一子句必须在 extends / implements 之前解析，避免 where 被误当成
        // 类体的起始位置而报“缺少左大括号”。
        if (CurrentToken.Type == LangTokenType.Where)
        {
            ParseWhereClause(ref genericParameters);
        }

        string? parentClassName = null;
        List<string>? parentGenericTypeParameters = null;
        List<string> mixinNames = [];
        List<string> implementsNames = [];
        List<BaseTypeReference>? baseTypeReferences = null;
        var inheritanceSyntaxKind = ClassInheritanceSyntaxKind.Keyword;

        // 冒号继承列表：class Name : Base, Interface1, Mixin1 {
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            if (isMixin)
            {
                throw CreateSyntaxError("mixin 声明暂不支持冒号继承语法，请使用既有 extends / with 写法");
            }

            inheritanceSyntaxKind = ClassInheritanceSyntaxKind.Colon;
            baseTypeReferences = ParseColonBaseTypeReferences();

            if (CurrentToken.Type is LangTokenType.Extends or LangTokenType.Implements or LangTokenType.With)
            {
                throw CreateSyntaxError(
                    $"类 '{className}' 不能混写冒号继承与 '{CurrentToken.Value}' 子句；请统一使用冒号列表或既有关键字写法");
            }
        }
        else
        {
            var hasKeywordInheritance = false;

            // 处理继承语法：class Name extends ParentClass {
            if (CurrentToken is { Type: LangTokenType.Extends })
            {
                hasKeywordInheritance = true;
                // 跳过 extends 关键字
                Expect(LangTokenType.Extends);

                // 获取父类名称
                if (CurrentToken.Type == LangTokenType.Identifier)
                {
                    parentClassName = CurrentToken.Value;
                    CurrentIndex++;

                    // 处理父类的泛型参数（如果有）：extends List<T>
                    if (CurrentToken.Type == LangTokenType.LessThan)
                    {
                        parentGenericTypeParameters = ParseGenericTypeArgumentList();
                    }
                }
            }

            // 语法文档里 extends 只写父类名（extends identifier）。父类是泛型类而实参省略时，
            // 按位置把父类的类型参数绑定到子类声明的类型参数上（extends Base 等价 extends Base<T>），
            // 与 extends Base<T> 走同一套替换逻辑，避免三后端各自解析出父类失败（批次 44）。
            if (parentClassName != null &&
                parentGenericTypeParameters is null &&
                genericParameters is { Count: > 0 })
            {
                parentGenericTypeParameters = genericParameters.Select(parameter => parameter.Name).ToList();
            }

            // 非泛型子类直接继承泛型父类的显式特化（class IntBox extends Box<int>）：
            // 三个后端都无法一致地把 <int> 落到父类特化（IL/VM 会丢失父链，解释器也不会替换父类
            // 类型参数），批次 44 裁决为语法层拒绝，并提示让子类保留类型参数。
            if (parentGenericTypeParameters is { Count: > 0 } &&
                genericParameters is not { Count: > 0 })
            {
                throw CreateSyntaxError(
                    $"非泛型类不能直接继承泛型父类的特化形态（extends {parentClassName}<...>）；" +
                    $"请让子类声明类型参数（例如 class {className}<T> extends {parentClassName}<T>），" +
                    "或改为继承非泛型父类");
            }

            // 处理 implements 子句：class Name implements Interface1, Interface2 {
            if (CurrentToken is { Type: LangTokenType.Implements })
            {
                hasKeywordInheritance = true;
                // 跳过 implements 关键字
                Expect(LangTokenType.Implements);

                // 解析多个接口，用逗号分隔
                while (true)
                {
                    if (CurrentToken.Type == LangTokenType.Identifier)
                    {
                        implementsNames.Add(CurrentToken.Value);
                        CurrentIndex++;
                    }

                    // 检查是否还有更多接口
                    if (CurrentToken.Type == LangTokenType.Comma)
                    {
                        CurrentIndex++;
                        continue;
                    }

                    break;
                }
            }

            // 处理 with 子句：class Name extends ParentClass with Mixin1, Mixin2 {
            if (CurrentToken is { Type: LangTokenType.With })
            {
                hasKeywordInheritance = true;
                // 跳过 with 关键字
                Expect(LangTokenType.With);

                // 解析多个 mixin 类，用逗号分隔
                while (true)
                {
                    if (CurrentToken.Type == LangTokenType.Identifier)
                    {
                        mixinNames.Add(CurrentToken.Value);
                        CurrentIndex++;
                    }

                    // 检查是否还有更多 mixin
                    if (CurrentToken.Type == LangTokenType.Comma)
                    {
                        CurrentIndex++;
                        continue;
                    }

                    break;
                }
            }

            if (hasKeywordInheritance && CurrentToken.Type == LangTokenType.Colon)
            {
                throw CreateSyntaxError(
                    $"类 '{className}' 不能混写既有继承关键字与冒号继承 ':'；请统一使用冒号列表或既有关键字写法");
            }
        }

        var classBlock = ParseClassBlock();
        var classSyntax = new ClassSyntax(
            className,
            classBlock,
            parentClassName,
            isMixin,
            mixinNames,
            implementsNames,
            isInterface: false,
            isAbstract: isAbstract,
            genericParameters: genericParameters,
            parentGenericTypeParameters: parentGenericTypeParameters,
            docComment: docComment,
            position: startPosition,
            namePosition: classNamePosition,
            baseTypeReferences: baseTypeReferences,
            inheritanceSyntaxKind: inheritanceSyntaxKind);

        return new ClassInit(classSyntax, startPosition);
    }

    private List<BaseTypeReference> ParseColonBaseTypeReferences()
    {
        Expect(LangTokenType.Colon);
        var references = new List<BaseTypeReference>();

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
        var genericArgs = new List<string>();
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

        // 处理 extends 子句：interface Name extends Interface1, Interface2 {
        // 接口可以继承多个父接口
        if (CurrentToken is { Type: LangTokenType.Extends })
        {
            // 跳过 extends 关键字
            Expect(LangTokenType.Extends);

            // 解析多个父接口，用逗号分隔
            while (true)
            {
                if (CurrentToken.Type == LangTokenType.Identifier)
                {
                    extendsNames.Add(CurrentToken.Value);
                    CurrentIndex++;
                }

                // 检查是否还有更多父接口
                if (CurrentToken.Type == LangTokenType.Comma)
                {
                    CurrentIndex++;
                    continue;
                }

                break;
            }
        }

        // 解析接口块
        var interfaceBlock = ParseClassBlock();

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
            namePosition: interfaceNamePosition);

        return new ClassInit(classSyntax, startPosition);
    }

    /// <summary>
    /// 解析访问修饰符
    /// </summary>
    /// <returns>访问修饰符列表</returns>
    public List<AccessModifierType> ParseAccessModifiers()
    {
        var modifiers = new List<AccessModifierType>();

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
    public BlockStatement ParseClassBlock()
    {
        var openBracePos = CreateSourcePosition(CurrentToken);
        Expect(LangTokenType.LeftBrace);
        var statements = new List<IOldLangTree>();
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

            // 尝试解析类成员，先解析修饰符，再解析语句
            try
            {
                // 保存当前位置，用于回滚
                // var savedIndex = CurrentIndex;

                // 尝试解析修饰符
                List<AccessModifierType> modifiers = [];
                if (CurrentToken.Type is LangTokenType.Public or LangTokenType.Private or LangTokenType.Protected
                    or LangTokenType.Static or LangTokenType.Abstract)
                {
                    modifiers = ParseAccessModifiers();
                }

                // 检查是否是抽象方法声明：[modifiers] abstract func identifier(...) -> returnType
                if (modifiers.Any(m => m == AccessModifierType.Abstract) && CurrentToken.Type == LangTokenType.Func)
                {
                    var abstractMethodDeclaration = ParseAbstractMethodDeclaration(modifiers);
                    statements.Add(abstractMethodDeclaration);
                    continue;
                }

                // 检查是否是字段声明（带类型假注或多字段）：[modifiers] identifier[:type] [, identifier[:type]]* [<- value]
                if (CurrentToken.Type == LangTokenType.Identifier)
                {
                    if (CurrentToken.Value == "_")
                    {
                        throw CreateSyntaxError("'_' 是弃元，不能作为类成员名");
                    }

                    // `function` 不是关键字（EBNF 只有 func 或省略）。带修饰符时它会被
                    // 当成未初始化字段、后面的标识符再按省略 func 的形式解析成实例方法，
                    // 造成「静态方法静默退化为实例方法」。这里直接拒绝这种声明形态。
                    if (CurrentToken.Value == "function" && Peek().Type == LangTokenType.Identifier)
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
                        if (tokenAfterColon.Type == LangTokenType.Identifier ||
                            tokenAfterColon.Type == LangTokenType.LeftBracket ||
                            tokenAfterColon.Type == LangTokenType.LeftBrace ||
                            tokenAfterColon.Type == LangTokenType.Question)  // 支持可空泛型类型参数（如 K?）
                        {
                            // 这是类型假注，解析字段声明列表
                            var fieldDeclarations = ParseFieldDeclarationList(modifiers);
                            statements.AddRange(fieldDeclarations);
                            continue;
                        }
                    }
                    // 3. 带修饰符但后面既没有赋值也没有函数调用，说明是未初始化字段
                    // 检查：有修饰符 && 后面不是赋值、冒号、左括号、逗号
                    else if (modifiers.Count > 0 &&
                             nextToken.Type != LangTokenType.Assignment &&
                             nextToken.Type != LangTokenType.Colon &&
                             nextToken.Type != LangTokenType.LeftParen &&
                             nextToken.Type != LangTokenType.Comma)
                    {
                        // 带修饰符的未初始化字段
                        var fieldName = CurrentToken.Value;
                        var position = CreateSourcePosition(CurrentToken);
                        CurrentIndex++;

                        var memberId = new ClassMemberId(fieldName, "", modifiers, position);
                        var defaultExpr = new ScalarLiteralExpression(LiteralSyntax.Null(position));
                        var classMemberStatement = new ClassFieldSetStatement(memberId, defaultExpr, position);
                        statements.Add(classMemberStatement);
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
                        var defaultExpr = new ScalarLiteralExpression(LiteralSyntax.Null(position));
                        var classMemberStatement = new ClassFieldSetStatement(memberId, defaultExpr, position);
                        statements.Add(classMemberStatement);
                        continue;
                    }
                }

                // 解析语句，传递修饰符
                var statement = statementParserFactory().ParseStatement(modifiers);

                // 根据语句类型和修饰符生成相应的类成员节点
                if (modifiers.Count != 0)
                {
                    OldStatement classMemberStatement;

                    switch (statement)
                    {
                        case SetStatement { Id: not null } setStmt:
                            // 带有修饰符的类字段声明
                            var memberId = new ClassMemberId(setStmt.Id.IdName, setStmt.Id.AssumptionType, modifiers,
                                setStmt.Position);
                            classMemberStatement =
                                new ClassFieldSetStatement(memberId, setStmt.Value, setStmt.Position);
                            break;
                        case FuncInit funcInit when funcInit.Syntax.Id is not null:
                            // 带有修饰符的类函数声明
                            var memberId2 = new ClassMemberId(funcInit.Syntax.Id!.IdName,
                                funcInit.Syntax.Id.AssumptionType, modifiers, funcInit.Syntax.Id.Position);
                            classMemberStatement =
                                new ClassFuncInitStatement(memberId2, funcInit.Syntax, funcInit.Position);
                            break;
                        default:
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

    /// <summary>
    /// 解析字段声明列表
    /// 支持的语法：
    /// - identifier:type <- value
    /// - identifier:type
    /// - identifier
    /// - identifier:type, identifier:type, identifier:type <- value
    /// </summary>
    /// <param name="modifiers">访问修饰符列表</param>
    /// <returns>字段语句列表</returns>
    private List<IOldLangTree> ParseFieldDeclarationList(List<AccessModifierType> modifiers)
    {
        var fields = new List<IOldLangTree>();
        var fieldInfos = new List<(string name, string type, SourcePosition position)>();

        // 解析第一个字段及后续用逗号分隔的字段
        while (true)
        {
            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError($"期望标识符，但得到 {CurrentToken.Type}");
            }

            var fieldName = CurrentToken.Value;
            if (fieldName == "_")
            {
                throw CreateSyntaxError("'_' 是弃元，不能作为类成员名");
            }

            var position = CreateSourcePosition(CurrentToken);
            CurrentIndex++;

            string typeAnnotation = "";

            // 检查类型假注
            if (CurrentToken.Type == LangTokenType.Colon)
            {
                CurrentIndex++; // 跳过冒号

                // 使用 FunctionParser 的 ParseComplexTypeAnnotation 处理复杂类型注解（包括联合类型和交叉类型）
                var funcParser = functionParserFactory();
                typeAnnotation = funcParser.ParseComplexTypeAnnotation();

                if (string.IsNullOrEmpty(typeAnnotation))
                {
                    throw CreateSyntaxError("类型注解不能为空");
                }
            }

            // 记录字段信息
            fieldInfos.Add((fieldName, typeAnnotation, position));

            // 检查是否有更多字段（逗号分隔）
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                CurrentIndex++; // 跳过逗号
                continue;
            }

            // 没有更多字段，跳出循环
            break;
        }

        // 检查是否有初始化值
        LangExpression? initValue = null;
        if (CurrentToken.Type == LangTokenType.Assignment)
        {
            CurrentIndex++; // 跳过 <-

            // 解析初始化表达式
            var exprParser = expressionParserFactory();
            initValue = exprParser.ParseExpression();
        }

        // 为每个字段创建 ClassFieldSetStatement
        foreach (var (name, type, position) in fieldInfos)
        {
            var memberId = new ClassMemberId(name, type, modifiers, position);
            var fieldValue = initValue ?? new ScalarLiteralExpression(LiteralSyntax.Null(position));
            var fieldStatement = new ClassFieldSetStatement(memberId, fieldValue, position);
            fields.Add(fieldStatement);
        }

        return fields;
    }

    /// <summary>
    /// 解析抽象方法声明
    /// 语法：[modifiers] abstract func identifier(...) -> returnType
    /// </summary>
    /// <param name="modifiers">修饰符列表</param>
    /// <returns>抽象方法声明语句</returns>
    private OldStatement ParseAbstractMethodDeclaration(List<AccessModifierType> modifiers)
    {
        var position = CreateSourcePosition(CurrentToken);

        // 跳过 func 关键字
        Expect(LangTokenType.Func);

        // 解析方法名
        if (CurrentToken.Type != LangTokenType.Identifier)
        {
            throw CreateSyntaxError($"期望方法名，但得到 {CurrentToken.Type}");
        }

        var methodNamePosition = CreateSourcePosition(CurrentToken);
        var methodName = CurrentToken.Value;
        if (methodName == "_")
        {
            throw CreateSyntaxError("'_' 是弃元，不能作为类成员名");
        }

        Expect(LangTokenType.Identifier);

        // 解析参数列表
        Expect(LangTokenType.LeftParen);
        var parameters = new List<LangId>();

        while (CurrentToken.Type != LangTokenType.RightParen)
        {
            if (CurrentToken.Type == LangTokenType.EndOfFile)
            {
                throw CreateSyntaxError("意外的文件结束符，期望 ')'");
            }

            // 解析参数：[name]:type 或 name
            var paramPosition = CreateSourcePosition(CurrentToken);
            var paramName = CurrentToken.Value;
            Expect(LangTokenType.Identifier);

            string paramType = "";

            // 检查是否有类型注解
            if (CurrentToken.Type == LangTokenType.Colon)
            {
                Expect(LangTokenType.Colon);
                if (CurrentToken.Type == LangTokenType.Identifier)
                {
                    paramType = CurrentToken.Value;
                    Expect(LangTokenType.Identifier);
                }
                else
                {
                    throw CreateSyntaxError($"期望参数类型，但得到 {CurrentToken.Type}");
                }
            }

            // 检查是否有默认值
            LangExpression? defaultValue = null;
            if (CurrentToken.Type == LangTokenType.Assignment)
            {
                Expect(LangTokenType.Assignment);
                var exprParser = expressionParserFactory();
                defaultValue = exprParser.ParseExpression();
            }

            var paramId = new LangId(paramName, paramType, defaultValue, position: paramPosition);
            parameters.Add(paramId);

            // 检查是否有更多参数
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                Expect(LangTokenType.Comma);
                continue;
            }

            break;
        }

        Expect(LangTokenType.RightParen);

        // 解析返回类型
        string returnType = "";
        if (CurrentToken.Type == LangTokenType.Arrow)
        {
            Expect(LangTokenType.Arrow);
            if (CurrentToken.Type == LangTokenType.Identifier)
            {
                returnType = CurrentToken.Value;
                Expect(LangTokenType.Identifier);
            }
            else
            {
                throw CreateSyntaxError($"期望返回类型，但得到 {CurrentToken.Type}");
            }
        }

        // 抽象方法不能有方法体
        if (CurrentToken.Type == LangTokenType.LeftBrace)
        {
            throw CreateSyntaxError("抽象方法不能有方法体");
        }

        // 创建抽象方法的语法模型（没有方法体）
        var methodId = new LangId(methodName, returnType, position: methodNamePosition);
        var functionSyntax = new FunctionSyntax(
            methodId,
            parameters,
            new BlockStatement([]),
            null,
            null,
            null,
            isAsync: false,
            position);

        // 创建类成员ID
        var memberId = new ClassMemberId(methodName, returnType, modifiers, methodNamePosition);

        // 创建抽象方法声明
        return new ClassFuncInitStatement(memberId, functionSyntax, position);
    }

    /// <summary>
    /// 解析泛型参数列表
    /// 语法：<T, U, V> 或 <T: IComparable, U> 或 <T?, U?> 或 <T: new() & class, U>
    /// </summary>
    /// <returns>泛型参数列表</returns>
    private List<GenericParameter> ParseGenericParameters()
    {
        Expect(LangTokenType.LessThan);
        var parameters = new List<GenericParameter>();

        // 收集所有泛型参数名称（用于判断类型参数约束）
        var genericParamNames = new HashSet<string>();

        // 第一遍：收集所有参数名称（只收集参数名，不包括约束中的类型）
        var savedIndex = CurrentIndex;
        while (CurrentToken.Type != LangTokenType.GreaterThan && CurrentToken.Type != LangTokenType.EndOfFile)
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
    /// 支持使用 | 或 & 作为分隔符
    /// </summary>
    /// <param name="genericParamNames">当前泛型参数名称集合（用于判断类型参数约束）</param>
    /// <returns>结构化约束列表</returns>
    private List<GenericConstraint> ParseGenericConstraintsStructured(HashSet<string>? genericParamNames)
    {
        var constraints = new List<GenericConstraint>();
        var position = CreateSourcePosition(CurrentToken);

        // 解析第一个约束
        var firstConstraint = ParseSingleConstraint(genericParamNames, position);
        constraints.Add(firstConstraint);

        // 支持 | 或 & 作为分隔符
        while (CurrentToken.Type == LangTokenType.Pipe || CurrentToken.Type == LangTokenType.Ampersand)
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
    /// 解析类声明上的 where 子句，并把约束合并到对应的泛型参数。
    /// 语法：where T: IComparable, U: ICloneable
    /// </summary>
    private void ParseWhereClause(ref List<GenericParameter>? genericParameters)
    {
        if (genericParameters is null || genericParameters.Count == 0)
        {
            throw CreateSyntaxError("where 子句只能用于泛型类");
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
            Expect(LangTokenType.New);
            // 检查是否有括号 new()
            if (CurrentToken.Type == LangTokenType.LeftParen)
            {
                Expect(LangTokenType.LeftParen);
                Expect(LangTokenType.RightParen);
            }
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
    /// 解析泛型类型注解
    /// 语法：<int>, <T>, <List<int>>
    /// </summary>
    /// <returns>泛型类型注解字符串（包括 < 和 >）</returns>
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
