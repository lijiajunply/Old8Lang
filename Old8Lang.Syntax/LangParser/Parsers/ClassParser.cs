using Old8Lang.AST;
using Old8Lang.Error;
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
    : GenericParameterParserBase(context)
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
                Expect(LangTokenType.Implements);
                implementsNames.AddRange(ParseCommaSeparatedNames());
            }

            // 处理 with 子句：class Name extends ParentClass with Mixin1, Mixin2 {
            if (CurrentToken is { Type: LangTokenType.With })
            {
                hasKeywordInheritance = true;
                Expect(LangTokenType.With);
                mixinNames.AddRange(ParseCommaSeparatedNames());
            }

            if (hasKeywordInheritance && CurrentToken.Type == LangTokenType.Colon)
            {
                throw CreateSyntaxError(
                    $"类 '{className}' 不能混写既有继承关键字与冒号继承 ':'；请统一使用冒号列表或既有关键字写法");
            }
        }

        var classBlock = ParseClassBlock(out var classInvariants);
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
            inheritanceSyntaxKind: inheritanceSyntaxKind,
            invariants: classInvariants.Count > 0 ? classInvariants : null);

        return new ClassInit(classSyntax, startPosition);
    }

    /// <summary>
    /// 解析 record 声明：
    /// record Name[(fields)] [generic] (name:type, ...) { methods / computed properties }
    /// 主字段生成隐藏存储、公开只读 getter 和按声明顺序的 init 构造器。
    /// 首版限制：不支持可变实例字段、record 继承、自定义相等重载和用户复制钩子。
    /// </summary>
    public ClassInit ParseRecordDeclaration()
    {
        var docComment = CollectPrecedingDocComments();
        var startPosition = CreateSourcePosition(CurrentToken);
        if (CurrentToken.Type != LangTokenType.Record)
            throw CreateSyntaxError("期望 record 声明");
        CurrentIndex++;

        if (CurrentToken.Type != LangTokenType.Identifier)
            throw CreateSyntaxError($"record 声明期望类型名称，但得到 {CurrentToken.Type}");
        var classNamePosition = CreateSourcePosition(CurrentToken);
        var className = CurrentToken.Value;
        if (className == "_")
            throw CreateSyntaxError("'_' 是弃元，不能作为类型名");
        CurrentIndex++;

        List<GenericParameter>? genericParameters = null;
        if (CurrentToken.Type == LangTokenType.LessThan)
            genericParameters = ParseGenericParameters();
        if (CurrentToken.Type == LangTokenType.Where)
            ParseWhereClause(ref genericParameters);

        if (CurrentToken.Type == LangTokenType.Colon ||
            CurrentToken.Type is LangTokenType.Extends or LangTokenType.Implements or LangTokenType.With)
        {
            throw CreateSyntaxError($"record 声明暂不支持继承或 mixin（'{className}'）");
        }

        Expect(LangTokenType.LeftParen);
        var recordFields = new List<RecordFieldSyntax>();
        var fieldNames = new HashSet<string>(StringComparer.Ordinal);
        while (CurrentToken.Type != LangTokenType.RightParen)
        {
            if (CurrentToken.Type == LangTokenType.EndOfFile)
                throw CreateSyntaxError("record 参数列表缺少右括号 ')'");
            if (CurrentToken.Type != LangTokenType.Identifier)
                throw CreateSyntaxError($"record 参数期望标识符，但得到 {CurrentToken.Type}");
            var fieldPosition = CreateSourcePosition(CurrentToken);
            var fieldName = CurrentToken.Value;
            if (fieldName == "_")
                throw CreateSyntaxError("'_' 不能作为 record 主字段名");
            if (!fieldNames.Add(fieldName))
                throw CreateSyntaxError($"record 主字段 '{fieldName}' 重复声明");
            CurrentIndex++;

            var fieldType = "Dynamic";
            if (CurrentToken.Type == LangTokenType.Colon)
            {
                CurrentIndex++;
                fieldType = functionParserFactory().ParseComplexTypeAnnotation();
                if (string.IsNullOrEmpty(fieldType))
                    throw CreateSyntaxError($"record 字段 '{fieldName}' 的类型注解不能为空");
            }

            LangExpression? defaultValue = null;
            if (CurrentToken.Type == LangTokenType.Assignment)
            {
                CurrentIndex++;
                defaultValue = expressionParserFactory().ParseExpression();
            }

            recordFields.Add(new RecordFieldSyntax(fieldName, fieldType, fieldPosition, defaultValue));
            if (CurrentToken.Type == LangTokenType.Comma)
            {
                CurrentIndex++;
                if (CurrentToken.Type == LangTokenType.RightParen)
                    throw CreateSyntaxError("record 参数列表不允许尾随逗号");
                continue;
            }
            break;
        }
        Expect(LangTokenType.RightParen);

        var bodyBlock = ParseClassBlock(out var recordInvariants);
        if (recordInvariants.Count > 0)
        {
            throw CreateSyntaxError(recordInvariants[0].Position, "invariant",
                "record 声明暂不支持 invariant 子句");
        }
        var memberNames = new HashSet<string>(StringComparer.Ordinal);
        ValidateRecordBody(bodyBlock, memberNames);
        foreach (var field in recordFields)
        {
            if (memberNames.Contains(field.Name))
                throw CreateSyntaxError($"record 成员 '{field.Name}' 与主字段重名");
        }

        var generated = new List<IOldLangTree>();
        var initBodyStatements = new List<IOldLangTree>();
        var initParams = new List<LangId>();
        foreach (var field in recordFields)
        {
            var backingName = Old8Lang.AST.PropertyRuntime.BackingFieldName(field.Name);
            var getterName = Old8Lang.AST.PropertyRuntime.GetterName(field.Name);
            var backingId = new ClassMemberId(backingName, "", [AccessModifierType.Private], field.Position);
            generated.Add(new ClassFieldSetStatement(backingId,
                new ScalarLiteralExpression(LiteralSyntax.Null(field.Position)), field.Position));

            var thisField = new Operation(new ThisExpression(field.Position), LangTokenType.Dot,
                new LangId(backingName, position: field.Position), field.Position);
            var getterFn = new FunctionSyntax(
                new LangId(getterName, field.Type, position: field.Position),
                [],
                new BlockStatement([new ReturnStatement(thisField, field.Position)], field.Position),
                null, null, null, false, field.Position);
            generated.Add(new ClassFuncInitStatement(
                new ClassMemberId(getterName, field.Type, [AccessModifierType.Public], field.Position),
                getterFn, field.Position));

            var paramId = new LangId(field.Name, field.Type, field.DefaultValue, position: field.Position);
            initParams.Add(paramId);
            initBodyStatements.Add(new SetStatement(
                new Operation(new ThisExpression(field.Position), LangTokenType.Dot,
                    new LangId(backingName, position: field.Position), field.Position),
                new LangId(field.Name, field.Type, position: field.Position),
                field.Position));
        }

        var initFn = new FunctionSyntax(
            new LangId("init", "", position: classNamePosition),
            initParams,
            new BlockStatement(initBodyStatements, classNamePosition),
            null, null, null, false, classNamePosition);
        generated.Add(new ClassFuncInitStatement(
            new ClassMemberId("init", "", [], classNamePosition), initFn, classNamePosition));

        var allStatements = new List<IOldLangTree>(generated);
        allStatements.AddRange(bodyBlock.ImportStatements);
        allStatements.AddRange(bodyBlock.OtherStatements);
        var mergedBody = new BlockStatement(allStatements, bodyBlock.Position, bodyBlock.EndPosition);

        var syntax = new ClassSyntax(
            className,
            mergedBody,
            parentClassName: null,
            isMixin: false,
            mixinNames: [],
            implementsNames: [],
            isInterface: false,
            isAbstract: false,
            genericParameters: genericParameters,
            parentGenericTypeParameters: null,
            docComment: docComment,
            position: startPosition,
            namePosition: classNamePosition,
            baseTypeReferences: null,
            inheritanceSyntaxKind: ClassInheritanceSyntaxKind.Keyword,
            recordFields: recordFields,
            isRecord: true);
        return new ClassInit(syntax, startPosition);
    }

    /// <summary>
    /// 解析闭合可辨识联合声明：
    /// union Name[&lt;T...&gt;] { Tag | Tag(field:Type, ...) ... }
    /// 标签集合只在此声明一次，生成 record 形态的值表示与静态标签工厂。
    /// </summary>
    public ClassInit ParseUnionDeclaration()
    {
        var docComment = CollectPrecedingDocComments();
        var startPosition = CreateSourcePosition(CurrentToken);
        if (!ContextualKeywordRegistry.HasIdentity(CurrentToken, ContextualKeywordType.Union))
            throw CreateSyntaxError("期望 union 声明");
        CurrentIndex++;

        if (CurrentToken.Type != LangTokenType.Identifier)
            throw CreateSyntaxError($"union 声明期望类型名称，但得到 {CurrentToken.Type}");
        var classNamePosition = CreateSourcePosition(CurrentToken);
        var className = CurrentToken.Value;
        if (className == "_")
            throw CreateSyntaxError("'_' 是弃元，不能作为类型名");
        CurrentIndex++;

        List<GenericParameter>? genericParameters = null;
        if (CurrentToken.Type == LangTokenType.LessThan)
            genericParameters = ParseGenericParameters();
        if (CurrentToken.Type == LangTokenType.Where)
            ParseWhereClause(ref genericParameters);

        if (CurrentToken.Type == LangTokenType.Colon ||
            CurrentToken.Type is LangTokenType.Extends or LangTokenType.Implements or LangTokenType.With)
        {
            throw CreateSyntaxError($"union 声明不支持继承或 mixin（'{className}'）");
        }

        Expect(LangTokenType.LeftBrace);
        var unionTags = new List<UnionTagSyntax>();
        var tagNames = new HashSet<string>(StringComparer.Ordinal);
        while (CurrentToken.Type != LangTokenType.RightBrace)
        {
            if (CurrentToken.Type == LangTokenType.EndOfFile)
                throw CreateSyntaxError("union 声明缺少右花括号 '}'：文件在 union 体内结束");
            if (CurrentToken.Type is LangTokenType.Comma or LangTokenType.Semicolon)
            {
                CurrentIndex++;
                continue;
            }
            if (CurrentToken.Type == LangTokenType.DocComment)
            {
                CurrentIndex++;
                continue;
            }
            if (ContextualKeywordRegistry.HasIdentity(CurrentToken, ContextualKeywordType.Invariant) &&
                Peek().Type == LangTokenType.LeftBrace)
            {
                throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                    "union 声明暂不支持 invariant 子句");
            }
            if (CurrentToken.Type != LangTokenType.Identifier)
                throw CreateSyntaxError($"union 标签期望标识符，但得到 {CurrentToken.Type}");

            var tagPosition = CreateSourcePosition(CurrentToken);
            var tagName = CurrentToken.Value;
            if (tagName == "_")
                throw CreateSyntaxError("'_' 不能作为 union 标签名");
            if (tagName.StartsWith("__union_", StringComparison.Ordinal))
                throw CreateSyntaxError($"union 标签名 '{tagName}' 使用保留内部前缀");
            if (!tagNames.Add(tagName))
                throw CreateSyntaxError($"union 标签 '{tagName}' 重复声明");
            CurrentIndex++;

            var fields = new List<UnionTagFieldSyntax>();
            if (CurrentToken.Type == LangTokenType.LeftParen)
            {
                CurrentIndex++;
                var fieldNames = new HashSet<string>(StringComparer.Ordinal);
                while (CurrentToken.Type != LangTokenType.RightParen)
                {
                    if (CurrentToken.Type == LangTokenType.EndOfFile)
                        throw CreateSyntaxError("union 标签负载缺少右括号 ')'");
                    if (CurrentToken.Type != LangTokenType.Identifier)
                        throw CreateSyntaxError($"union 标签负载期望字段名，但得到 {CurrentToken.Type}");
                    var fieldPosition = CreateSourcePosition(CurrentToken);
                    var fieldName = CurrentToken.Value;
                    if (fieldName == "_")
                        throw CreateSyntaxError("'_' 不能作为 union 负载字段名");
                    if (!fieldNames.Add(fieldName))
                        throw CreateSyntaxError($"union 标签 '{tagName}' 的负载字段 '{fieldName}' 重复声明");
                    CurrentIndex++;
                    Expect(LangTokenType.Colon);
                    var fieldType = functionParserFactory().ParseComplexTypeAnnotation();
                    if (string.IsNullOrEmpty(fieldType))
                        throw CreateSyntaxError($"union 标签字段 '{fieldName}' 的类型注解不能为空");
                    fields.Add(new UnionTagFieldSyntax(fieldName, fieldType, fieldPosition));
                    if (CurrentToken.Type == LangTokenType.Comma)
                    {
                        CurrentIndex++;
                        if (CurrentToken.Type == LangTokenType.RightParen)
                            throw CreateSyntaxError("union 标签负载列表不允许尾随逗号");
                        continue;
                    }
                    break;
                }
                Expect(LangTokenType.RightParen);
            }

            unionTags.Add(new UnionTagSyntax(tagName, fields, tagPosition));
        }
        Expect(LangTokenType.RightBrace);

        if (unionTags.Count == 0)
            throw CreateSyntaxError($"union '{className}' 至少需要声明一个标签");

        var maxArity = unionTags.Max(t => t.Fields.Count);
        var recordFields = new List<RecordFieldSyntax>();
        var tagFieldName = UnionRuntimeSyntax.TagFieldName;
        recordFields.Add(new RecordFieldSyntax(tagFieldName, "string",
            unionTags[0].Position));
        for (var i = 0; i < maxArity; i++)
        {
            // 负载槽类型放宽为 Dynamic；各标签的声明类型由 UnionTagSyntax 保留供匹配/穷尽使用。
            recordFields.Add(new RecordFieldSyntax(UnionRuntimeSyntax.ArgFieldName(i), "any",
                unionTags[0].Position));
        }

        // 内部构造器的参数校验入口：由运行时按声明标签/负载类型校验并阻止重复 init。
        var guardArgs = new List<LangExpression>
        {
            new ThisExpression(classNamePosition),
            new LangId(tagFieldName, "string", position: classNamePosition)
        };
        for (var i = 0; i < maxArity; i++)
            guardArgs.Add(new LangId(UnionRuntimeSyntax.ArgFieldName(i), "any", position: classNamePosition));

        var generated = new List<IOldLangTree>();
        var initBodyStatements = new List<IOldLangTree>();
        var initParams = new List<LangId>();
        initBodyStatements.Add(new FuncRunStatement(
            new CallExpression(
                new LangId(UnionRuntimeSyntax.InitGuardFunctionName, position: classNamePosition),
                guardArgs,
                position: classNamePosition),
            classNamePosition));
        foreach (var field in recordFields)
        {
            var backingName = Old8Lang.AST.PropertyRuntime.BackingFieldName(field.Name);
            var getterName = Old8Lang.AST.PropertyRuntime.GetterName(field.Name);
            var backingId = new ClassMemberId(backingName, "", [AccessModifierType.Private], field.Position);
            generated.Add(new ClassFieldSetStatement(backingId,
                new ScalarLiteralExpression(LiteralSyntax.Null(field.Position)), field.Position));

            var thisField = new Operation(new ThisExpression(field.Position), LangTokenType.Dot,
                new LangId(backingName, position: field.Position), field.Position);
            var getterFn = new FunctionSyntax(
                new LangId(getterName, field.Type, position: field.Position),
                [],
                new BlockStatement([new ReturnStatement(thisField, field.Position)], field.Position),
                null, null, null, false, field.Position);
            generated.Add(new ClassFuncInitStatement(
                new ClassMemberId(getterName, field.Type, [AccessModifierType.Public], field.Position),
                getterFn, field.Position));

            var paramId = new LangId(field.Name, field.Type, null, position: field.Position);
            initParams.Add(paramId);
            initBodyStatements.Add(new SetStatement(
                new Operation(new ThisExpression(field.Position), LangTokenType.Dot,
                    new LangId(backingName, position: field.Position), field.Position),
                new LangId(field.Name, field.Type, position: field.Position),
                field.Position));
        }

        var initFn = new FunctionSyntax(
            new LangId("init", "", position: classNamePosition),
            initParams,
            new BlockStatement(initBodyStatements, classNamePosition),
            null, null, null, false, classNamePosition);
        generated.Add(new ClassFuncInitStatement(
            new ClassMemberId("init", "", [], classNamePosition), initFn, classNamePosition));

        var genericTypeArgs = genericParameters?.Select(p => p.Name).ToList() ?? [];
        foreach (var tag in unionTags)
        {
            var factoryParams = new List<LangId>();
            foreach (var field in tag.Fields)
            {
                factoryParams.Add(new LangId(field.Name, field.Type, null, position: field.Position));
            }

            var ctorArgs = new List<LangExpression>
            {
                new ScalarLiteralExpression(LiteralSyntax.String(tag.Name, tag.Position))
            };
            for (var i = 0; i < maxArity; i++)
            {
                if (i < tag.Fields.Count)
                {
                    var field = tag.Fields[i];
                    ctorArgs.Add(new LangId(field.Name, field.Type, position: field.Position));
                }
                else
                {
                    ctorArgs.Add(new ScalarLiteralExpression(LiteralSyntax.Null(tag.Position)));
                }
            }

            LangExpression ctorCall = genericParameters is { Count: > 0 }
                ? new GenericInstanceExpression(
                    new LangId(className, position: classNamePosition),
                    genericTypeArgs,
                    ctorArgs,
                    classNamePosition)
                : new CallExpression(
                    new LangId(className, position: classNamePosition),
                    ctorArgs,
                    position: classNamePosition);

            var factoryReturnType = genericTypeArgs.Count > 0
                ? $"{className}<{string.Join(", ", genericTypeArgs)}>"
                : className;
            var factoryBody = new BlockStatement([new ReturnStatement(ctorCall, tag.Position)], tag.Position);
            var factoryFn = new FunctionSyntax(
                new LangId(tag.Name, factoryReturnType, position: tag.Position),
                factoryParams,
                factoryBody,
                null, null, null, false, tag.Position);
            generated.Add(new ClassFuncInitStatement(
                new ClassMemberId(tag.Name, className, [AccessModifierType.Public, AccessModifierType.Static], tag.Position),
                factoryFn, tag.Position));
        }

        var mergedBody = new BlockStatement(generated, classNamePosition);
        var syntax = new ClassSyntax(
            className,
            mergedBody,
            parentClassName: null,
            isMixin: false,
            mixinNames: [],
            implementsNames: [],
            isInterface: false,
            isAbstract: false,
            genericParameters: genericParameters,
            parentGenericTypeParameters: null,
            docComment: docComment,
            position: startPosition,
            namePosition: classNamePosition,
            baseTypeReferences: null,
            inheritanceSyntaxKind: ClassInheritanceSyntaxKind.Keyword,
            recordFields: recordFields,
            isRecord: true,
            unionTags: unionTags,
            isUnion: true);
        return new ClassInit(syntax, startPosition);
    }

    private void ValidateRecordBody(BlockStatement body, HashSet<string> memberNames)
    {
        foreach (var stmt in body.ImportStatements.Concat(body.OtherStatements))
        {
            switch (stmt)
            {
                case ClassFieldSetStatement field:
                    throw CreateSyntaxError(
                        $"record 首版不支持可变实例字段或存储属性（'{field.Id.IdName}'）；请使用主字段或计算属性");
                case ClassFuncInitStatement method:
                    var propertyName = RecordComputedPropertyName(method.Id.IdName);
                    if (propertyName is not null)
                    {
                        if (!memberNames.Add(propertyName))
                            throw CreateSyntaxError($"record 成员 '{propertyName}' 重复声明");
                        break;
                    }
                    ValidateRecordMethodName(method.Id.IdName, method.Position);
                    if (!memberNames.Add(method.Id.IdName))
                        throw CreateSyntaxError($"record 成员 '{method.Id.IdName}' 重复声明");
                    break;
                case FuncInit func:
                    var funcName = func.Syntax.Id?.IdName;
                    if (!string.IsNullOrEmpty(funcName))
                    {
                        ValidateRecordMethodName(funcName, func.Position);
                        if (!memberNames.Add(funcName!))
                            throw CreateSyntaxError($"record 成员 '{funcName}' 重复声明");
                    }
                    break;
                case ClassInit nested:
                    throw CreateSyntaxError($"record 首版不支持嵌套类型（'{nested.Syntax.ClassName}'）");
                default:
                    throw CreateSyntaxError("record 体首版只允许方法声明和计算属性");
            }
        }
    }

    private static string? RecordComputedPropertyName(string name) =>
        name.StartsWith(Old8Lang.AST.PropertyRuntime.GetterPrefix, StringComparison.Ordinal)
            ? name[Old8Lang.AST.PropertyRuntime.GetterPrefix.Length..]
            : null;

    private void ValidateRecordMethodName(string name, SourcePosition position)
    {
        if (name == "init")
            throw CreateSyntaxError(position, name, "record 首版不支持自定义 init 构造器");
        if (name == "_eq")
            throw CreateSyntaxError(position, name, "record 首版不支持自定义相等重载 '_eq'");
        if (name.StartsWith("__o8prop_", StringComparison.Ordinal))
            throw CreateSyntaxError(position, name, $"record 成员名 '{name}' 为保留内部名称");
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
                        if (tokenAfterColon.Type == LangTokenType.Identifier ||
                            tokenAfterColon.Type == LangTokenType.LeftBracket ||
                            tokenAfterColon.Type == LangTokenType.LeftBrace ||
                            tokenAfterColon.Type == LangTokenType.Question)  // 支持可空泛型类型参数（如 K?）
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
                        var defaultExpr = new ScalarLiteralExpression(LiteralSyntax.Null(position));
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
                        var defaultExpr = new ScalarLiteralExpression(LiteralSyntax.Null(position));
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
    private List<IOldLangTree> ParseFieldDeclarationList(List<AccessModifierType> modifiers, bool isRequired = false)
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

            // 属性声明：name:type { accessors } | name:type => expr
            if (CurrentToken.Type is LangTokenType.LeftBrace or LangTokenType.FatArrow)
            {
                if (fieldInfos.Count != 0)
                {
                    throw CreateSyntaxError("属性声明不能与其他字段写在同一个逗号列表里");
                }

                return ParsePropertyDeclaration(fieldName, typeAnnotation, position, modifiers, isRequired);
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

        if (isRequired)
            ValidateRequiredMember(modifiers);

        // 为每个字段创建 ClassFieldSetStatement
        foreach (var (name, type, position) in fieldInfos)
        {
            var memberId = new ClassMemberId(name, type, modifiers, position);
            var fieldValue = initValue ?? new ScalarLiteralExpression(LiteralSyntax.Null(position));
            var fieldStatement = new ClassFieldSetStatement(memberId, fieldValue, position);
            fields.Add(fieldStatement);
            if (isRequired)
                fields.Add(CreateRequiredMarker(name, initValue is null, position));
        }

        return fields;
    }

    private void ValidateRequiredMember(List<AccessModifierType> modifiers)
    {
        if (!modifiers.Contains(AccessModifierType.Public))
            throw CreateSyntaxError("required 只能用于 public 实例成员");
        if (modifiers.Contains(AccessModifierType.Static))
            throw CreateSyntaxError("required 不能用于 static 成员");
    }

    private static ClassFieldSetStatement CreateRequiredMarker(string name, bool isMissing, SourcePosition position)
    {
        var markerId = new ClassMemberId(Old8Lang.AST.PropertyRuntime.RequiredMarkerName(name), "",
            [AccessModifierType.Private], position);
        return new ClassFieldSetStatement(markerId,
            new ScalarLiteralExpression(LiteralSyntax.Bool(isMissing, position)), position);
    }

    private static List<AccessModifierType> MergeAccessorModifiers(
        List<AccessModifierType> propertyModifiers,
        List<AccessModifierType> accessorModifiers,
        SourcePosition position)
    {
        var hasAccessorVisibility = accessorModifiers.Any(m => m is AccessModifierType.Public or AccessModifierType.Private or AccessModifierType.Protected);
        var visibility = propertyModifiers.FirstOrDefault(m => m is AccessModifierType.Public or AccessModifierType.Private or AccessModifierType.Protected);
        var accessorVisibility = accessorModifiers.FirstOrDefault(m => m is AccessModifierType.Public or AccessModifierType.Private or AccessModifierType.Protected);
        var hasPropertyVisibility = propertyModifiers.Any(m => m is AccessModifierType.Public or AccessModifierType.Private or AccessModifierType.Protected);
        var result = new List<AccessModifierType>();
        if (hasAccessorVisibility)
        {
            if (propertyModifiers.Contains(AccessModifierType.Private) &&
                accessorVisibility is AccessModifierType.Public or AccessModifierType.Protected)
                throw new SyntaxError(position, "访问器权限不得高于属性");
            if (propertyModifiers.Contains(AccessModifierType.Protected) && accessorVisibility == AccessModifierType.Public)
                throw new SyntaxError(position, "访问器权限不得高于属性");
            result.Add(accessorVisibility);
        }
        else if (hasPropertyVisibility)
        {
            result.Add(visibility);
        }

        foreach (var modifier in propertyModifiers.Concat(accessorModifiers))
        {
            if (modifier is AccessModifierType.Static && !result.Contains(modifier))
                result.Add(modifier);
        }

        return result;
    }

    private BlockStatement ParseAccessorBlock(SourcePosition start, LangExpression? returnExpression)
    {
        if (returnExpression is not null)
        {
            return new BlockStatement([new ReturnStatement(returnExpression, returnExpression.Position)], start);
        }

        var statements = new List<IOldLangTree>();
        Expect(LangTokenType.LeftBrace);
        while (CurrentToken.Type != LangTokenType.RightBrace)
        {
            if (CurrentToken.Type == LangTokenType.EndOfFile)
                throw CreateSyntaxError("属性访问器缺少右花括号 '}'");
            statements.Add(statementParserFactory().ParseStatement([]));
        }
        Expect(LangTokenType.RightBrace);
        return new BlockStatement(statements, start, CreateSourcePosition(CurrentToken));
    }

    private List<IOldLangTree> ParsePropertyDeclaration(
        string name, string type, SourcePosition position,
        List<AccessModifierType> modifiers, bool isRequired)
    {
        var result = new List<IOldLangTree>();
        var backingName = Old8Lang.AST.PropertyRuntime.BackingFieldName(name);
        var getterName = Old8Lang.AST.PropertyRuntime.GetterName(name);
        var setterName = Old8Lang.AST.PropertyRuntime.SetterName(name);
        var initSetterName = Old8Lang.AST.PropertyRuntime.InitSetterName(name);
        var backingId = new ClassMemberId(backingName, "", [AccessModifierType.Private], position);
        var fieldAccess = new Operation(new ThisExpression(position), LangTokenType.Dot, new LangId(backingName, position: position), position);
        var valueId = new LangId("value", type, position: position);

        if (isRequired)
        {
            if (!modifiers.Contains(AccessModifierType.Public))
                throw CreateSyntaxError("required 只能用于 public 实例成员");
            if (modifiers.Contains(AccessModifierType.Static))
                throw CreateSyntaxError("required 不能用于 static 成员");
        }

        bool hasGetter = false, hasSetter = false, hasInit = false, computed = false;
        BlockStatement? getterBody = null;
        SourcePosition getterPos = position, setterPos = position;
        var getterModifiers = new List<AccessModifierType>();
        var effectiveSetterModifiers = new List<AccessModifierType>();

        if (CurrentToken.Type == LangTokenType.FatArrow)
        {
            if (isRequired) throw CreateSyntaxError("required 不能用于计算属性");
            CurrentIndex++;
            var expr = expressionParserFactory().ParseExpression();
            computed = true;
            hasGetter = true;
            getterBody = ParseAccessorBlock(position, expr);
        }
        else
        {
            Expect(LangTokenType.LeftBrace);
            while (CurrentToken.Type != LangTokenType.RightBrace)
            {
                if (CurrentToken.Type == LangTokenType.EndOfFile)
                    throw CreateSyntaxError("属性声明缺少右花括号 '}'");
                if (CurrentToken.Type == LangTokenType.Semicolon) { CurrentIndex++; continue; }
                var accessorPosition = CreateSourcePosition(CurrentToken);
                var accessorModifiers = new List<AccessModifierType>();
                while (CurrentToken.Type is LangTokenType.Public or LangTokenType.Private or LangTokenType.Protected)
                {
                    accessorModifiers.AddRange(ParseAccessModifiers());
                }
                var accessorIdentity = CurrentToken.ContextualKeyword;
                if (CurrentToken.Type != LangTokenType.Identifier ||
                    accessorIdentity is not (ContextualKeywordType.Get or ContextualKeywordType.Set or
                        ContextualKeywordType.Init))
                    throw CreateSyntaxError("属性访问器只能是 get、set 或 init");
                var accessorKind = ContextualKeywordRegistry.GetSpelling(accessorIdentity.Value);
                CurrentIndex++;
                LangExpression? arrowExpr = null;
                OldStatement? setterArrowStatement = null;
                bool autoAccessor = false;
                if (CurrentToken.Type == LangTokenType.FatArrow)
                {
                    CurrentIndex++;
                    if (accessorIdentity == ContextualKeywordType.Get)
                        arrowExpr = expressionParserFactory().ParseExpression();
                    else
                        setterArrowStatement = statementParserFactory().ParseStatement([]);
                }
                else if (CurrentToken.Type == LangTokenType.LeftBrace)
                {
                    // 手动访问器块：由下面分支解析
                }
                else if (CurrentToken.Type == LangTokenType.Semicolon)
                {
                    CurrentIndex++;
                    autoAccessor = true;
                }
                else
                {
                    throw CreateSyntaxError($"访问器 '{accessorKind}' 缺少访问器体或 ';'");
                }

                if (accessorIdentity == ContextualKeywordType.Get)
                {
                    if (hasGetter) throw CreateSyntaxError("属性 getter 重复声明");
                    hasGetter = true;
                    getterPos = accessorPosition;
                    getterModifiers = [..accessorModifiers];
                    if (arrowExpr is not null)
                        getterBody = ParseAccessorBlock(accessorPosition, arrowExpr);
                    else if (autoAccessor)
                        getterBody = ParseAccessorBlock(accessorPosition, fieldAccess);
                    else
                        getterBody = ParseAccessorBlock(accessorPosition, null);
                }
                else
                {
                    var isInit = accessorIdentity == ContextualKeywordType.Init;
                    if ((isInit && hasInit) || (isInit && hasSetter && autoAccessor) || (!isInit && hasSetter) || (isInit && hasSetter))
                    {
                        if (!(isInit && hasInit)) throw CreateSyntaxError("属性 setter/init 重复声明");
                        throw CreateSyntaxError("属性 init 访问器重复声明");
                    }
                    if (isInit) hasInit = true; else hasSetter = true;
                    setterPos = accessorPosition;
                    var effective = MergeAccessorModifiers(modifiers, accessorModifiers, accessorPosition);
                    effectiveSetterModifiers = [..effective];
                    var assignment = new SetStatement(new Operation(new ThisExpression(accessorPosition), LangTokenType.Dot,
                        new LangId(backingName, position: accessorPosition), accessorPosition), valueId, accessorPosition);
                    BlockStatement body;
                    if (setterArrowStatement is not null)
                        body = new BlockStatement([setterArrowStatement], accessorPosition);
                    else if (autoAccessor)
                        body = new BlockStatement([assignment], accessorPosition);
                    else
                        body = ParseAccessorBlock(accessorPosition, null);

                    if (isRequired)
                    {
                        var markerClear = new SetStatement(new Operation(new ThisExpression(accessorPosition), LangTokenType.Dot,
                            new LangId(Old8Lang.AST.PropertyRuntime.RequiredMarkerName(name), position: accessorPosition), accessorPosition),
                            new ScalarLiteralExpression(LiteralSyntax.Bool(false, accessorPosition)), accessorPosition);
                        body = new BlockStatement(body.OtherStatements.Cast<IOldLangTree>().Append(markerClear), accessorPosition);
                    }
                    var fn = new FunctionSyntax(
                        new LangId(isInit ? initSetterName : setterName, "", position: accessorPosition),
                        [valueId], body, null, null, null, false, accessorPosition);
                    result.Add(new ClassFuncInitStatement(
                        new ClassMemberId(isInit ? initSetterName : setterName, "", effective, accessorPosition),
                        fn, accessorPosition));
                    if (CurrentToken.Type == LangTokenType.Semicolon) CurrentIndex++;
                }

                if (CurrentToken.Type == LangTokenType.Semicolon) CurrentIndex++;
            }
            Expect(LangTokenType.RightBrace);
        }

        if (!hasGetter) throw CreateSyntaxError("属性必须声明可读的 get 访问器");
        if (hasSetter && hasInit) throw CreateSyntaxError("属性不能同时声明 set 和 init");
        if (isRequired)
        {
            if (!hasSetter && !hasInit)
                throw CreateSyntaxError("required 属性必须声明 set 或 init 访问器");
            if (!effectiveSetterModifiers.Contains(AccessModifierType.Public))
                throw CreateSyntaxError("required 属性的 set/init 访问器必须为 public");
        }

        var hasExplicitInitial = false;
        // 计算属性不生成存储；自动属性和手写访问器共用隐藏存储。
        if (!computed)
        {
            LangExpression initial = new ScalarLiteralExpression(LiteralSyntax.Null(position));
            if (CurrentToken.Type == LangTokenType.Assignment)
            {
                CurrentIndex++;
                initial = expressionParserFactory().ParseExpression();
                hasExplicitInitial = true;
            }
            result.Insert(0, new ClassFieldSetStatement(backingId, initial, position));
        }
        if (isRequired)
        {
            var markerId = new ClassMemberId(Old8Lang.AST.PropertyRuntime.RequiredMarkerName(name), "", [AccessModifierType.Private], position);
            result.Add(new ClassFieldSetStatement(markerId,
                new ScalarLiteralExpression(LiteralSyntax.Bool(!hasExplicitInitial, position)), position));
        }

        var getterFn = new FunctionSyntax(
            new LangId(getterName, type, position: getterPos),
            [], getterBody!, null, null, null, false, getterPos);
        var effectiveGetterModifiers = MergeAccessorModifiers(modifiers, getterModifiers, getterPos);
        // 自动属性和非计算属性需要能读取隐藏存储；private 字段访问由生成方法内部完成。
        result.Add(new ClassFuncInitStatement(
            new ClassMemberId(getterName, type, effectiveGetterModifiers, getterPos),
            getterFn, getterPos));
        return result;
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

        // 解析返回类型：新推荐写法在参数列表后写 :ReturnType，旧写法 -> ReturnType 继续兼容
        string returnType = "";
        if (CurrentToken.Type == LangTokenType.Colon)
        {
            var colonPosition = CreateSourcePosition(CurrentToken);
            Expect(LangTokenType.Colon);
            if (CurrentToken.Type != LangTokenType.Identifier)
            {
                throw CreateSyntaxError(colonPosition, ":", "期望返回类型，但得到 " + CurrentToken.Type);
            }

            returnType = functionParserFactory().ParseComplexTypeAnnotation();
            if (string.IsNullOrEmpty(returnType))
            {
                throw CreateSyntaxError(colonPosition, ":", "期望返回类型，但得到 " + CurrentToken.Type);
            }
        }

        if (CurrentToken.Type == LangTokenType.FatArrow)
        {
            throw CreateSyntaxError("抽象方法返回类型请使用 '->'，不支持 '=>'");
        }

        if (CurrentToken.Type == LangTokenType.Arrow)
        {
            if (!string.IsNullOrEmpty(returnType))
                throw CreateSyntaxError("抽象方法不能重复声明返回类型");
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
    /// 解析逗号分隔的名称列表（implements 与 with 子句共用）。
    /// </summary>
    private List<string> ParseCommaSeparatedNames()
    {
        var names = new List<string>();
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
