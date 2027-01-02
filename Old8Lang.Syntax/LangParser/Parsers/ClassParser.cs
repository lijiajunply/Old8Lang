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
public partial class ClassParser(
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

        string? parentClassName = null;
        List<string>? parentGenericTypeParameters = null;
        List<string> mixinNames = [];
        List<string> implementsNames = [];
        List<BaseTypeReference>? baseTypeReferences = null;
        var inheritanceSyntaxKind = ClassInheritanceSyntaxKind.Keyword;

        // 所有继承头统一为冒号列表：class Name : Base, I, M { ... }
        if (CurrentToken.Type is LangTokenType.Extends or LangTokenType.Implements or LangTokenType.With)
        {
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                $"继承位置不再使用 '{CurrentToken.Value}'，请统一改用冒号列表（: Base, Interface, Mixin）");
        }

        if (CurrentToken.Type == LangTokenType.Colon)
        {
            inheritanceSyntaxKind = ClassInheritanceSyntaxKind.Colon;
            baseTypeReferences = ParseColonBaseTypeReferences();
        }

        if (CurrentToken.Type is LangTokenType.Extends or LangTokenType.Implements or LangTokenType.With)
        {
            throw CreateSyntaxError(
                $"类 '{className}' 不能混写冒号继承与 '{CurrentToken.Value}' 子句；旧继承子句已移除，请统一使用冒号列表");
        }

        if (baseTypeReferences is not null && genericParameters is not { Count: > 0 })
        {
            var specialized = baseTypeReferences.FirstOrDefault(r => r.GenericTypeArguments is { Count: > 0 });
            if (specialized is not null)
            {
                throw CreateSyntaxError(specialized.Position, specialized.Name,
                    $"非泛型类不能直接继承泛型父类的特化形态（: {specialized.Name}<...>）；请让子类声明类型参数，或改为继承非泛型父类");
            }
        }

        if (CurrentToken.Type == LangTokenType.Where)
        {
            ParseWhereClause(ref genericParameters);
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

        if (CurrentToken.Type is LangTokenType.Colon or
            LangTokenType.Extends or LangTokenType.Implements or LangTokenType.With)
        {
            throw CreateSyntaxError($"record 声明暂不支持继承或 mixin（'{className}'）");
        }

        Expect(LangTokenType.LeftParen);
        List<RecordFieldSyntax> recordFields = [];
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
        var memberNames = new HashSet<string>(StringComparer.Ordinal);
        ValidateRecordBody(bodyBlock, memberNames);
        foreach (var field in recordFields)
        {
            if (memberNames.Contains(field.Name))
                throw CreateSyntaxError($"record 成员 '{field.Name}' 与主字段重名");
        }

        List<IOldLangTree> generated = [];
        List<IOldLangTree> initBodyStatements = [];
        List<LangId> initParams = [];
        foreach (var field in recordFields)
        {
            var backingName = PropertyRuntime.BackingFieldName(field.Name);
            var getterName = PropertyRuntime.GetterName(field.Name);
            var backingId = new ClassMemberId(backingName, "", [AccessModifierType.Private], field.Position);
            generated.Add(new ClassFieldSetStatement(backingId,
                new ScalarLiteralExpression(LiteralSyntax.Null(field.Position)) { IsImplicitFieldDefault = true }, field.Position));

            var thisField = new Operation(new ThisExpression(field.Position), LangTokenType.Dot,
                new LangId(backingName, position: field.Position), field.Position);
            var getterFn = new FunctionSyntax(
                new LangId(getterName, field.Type, position: field.Position),
                [],
                new BlockStatement([new ReturnStatement(thisField, field.Position)], field.Position) { IsSynthesized = true },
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
            new LangId("init",  position: classNamePosition),
            initParams,
            new BlockStatement(initBodyStatements, classNamePosition) { IsSynthesized = true },
            null, null, null, false, classNamePosition);
        generated.Add(new ClassFuncInitStatement(
            new ClassMemberId("init", "", [], classNamePosition), initFn, classNamePosition));

        List<IOldLangTree> allStatements = [.. generated];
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
            isRecord: true,
            invariants: recordInvariants.Count > 0 ? recordInvariants : null);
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

        if (CurrentToken.Type is LangTokenType.Colon or
            LangTokenType.Extends or LangTokenType.Implements or LangTokenType.With)
        {
            throw CreateSyntaxError($"union 声明不支持继承或 mixin（'{className}'）");
        }

        Expect(LangTokenType.LeftBrace);
        List<UnionTagSyntax> unionTags = [];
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

            List<UnionTagFieldSyntax> fields = [];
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
        List<RecordFieldSyntax> recordFields = [];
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

        List<IOldLangTree> generated = [];
        List<IOldLangTree> initBodyStatements = [];
        List<LangId> initParams = [];
        initBodyStatements.Add(new FuncRunStatement(
            new CallExpression(
                new LangId(UnionRuntimeSyntax.InitGuardFunctionName, position: classNamePosition),
                guardArgs,
                position: classNamePosition),
            classNamePosition));
        foreach (var field in recordFields)
        {
            var backingName = PropertyRuntime.BackingFieldName(field.Name);
            var getterName = PropertyRuntime.GetterName(field.Name);
            var backingId = new ClassMemberId(backingName, "", [AccessModifierType.Private], field.Position);
            generated.Add(new ClassFieldSetStatement(backingId,
                new ScalarLiteralExpression(LiteralSyntax.Null(field.Position)) { IsImplicitFieldDefault = true }, field.Position));

            var thisField = new Operation(new ThisExpression(field.Position), LangTokenType.Dot,
                new LangId(backingName, position: field.Position), field.Position);
            var getterFn = new FunctionSyntax(
                new LangId(getterName, field.Type, position: field.Position),
                [],
                new BlockStatement([new ReturnStatement(thisField, field.Position)], field.Position) { IsSynthesized = true },
                null, null, null, false, field.Position);
            generated.Add(new ClassFuncInitStatement(
                new ClassMemberId(getterName, field.Type, [AccessModifierType.Public], field.Position),
                getterFn, field.Position));

            var paramId = new LangId(field.Name, field.Type,  position: field.Position);
            initParams.Add(paramId);
            initBodyStatements.Add(new SetStatement(
                new Operation(new ThisExpression(field.Position), LangTokenType.Dot,
                    new LangId(backingName, position: field.Position), field.Position),
                new LangId(field.Name, field.Type, position: field.Position),
                field.Position));
        }

        var initFn = new FunctionSyntax(
            new LangId("init",  position: classNamePosition),
            initParams,
            new BlockStatement(initBodyStatements, classNamePosition) { IsSynthesized = true },
            null, null, null, false, classNamePosition);
        generated.Add(new ClassFuncInitStatement(
            new ClassMemberId("init", "", [], classNamePosition), initFn, classNamePosition));

        var genericTypeArgs = genericParameters?.Select(p => p.Name).ToList() ?? [];
        foreach (var tag in unionTags)
        {
            List<LangId> factoryParams = [];
            foreach (var field in tag.Fields)
            {
                factoryParams.Add(new LangId(field.Name, field.Type,  position: field.Position));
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
            var factoryBody = new BlockStatement([new ReturnStatement(ctorCall, tag.Position)], tag.Position) { IsSynthesized = true };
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
                        if (!memberNames.Add(funcName))
                            throw CreateSyntaxError($"record 成员 '{funcName}' 重复声明");
                    }
                    break;
                case AsyncFuncInit asyncFunc:
                    var asyncFuncName = asyncFunc.Syntax.Id?.IdName;
                    if (!string.IsNullOrEmpty(asyncFuncName))
                    {
                        ValidateRecordMethodName(asyncFuncName, asyncFunc.Position);
                        if (!memberNames.Add(asyncFuncName))
                            throw CreateSyntaxError($"record 成员 '{asyncFuncName}' 重复声明");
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
        name.StartsWith(PropertyRuntime.GetterPrefix, StringComparison.Ordinal)
            ? name[PropertyRuntime.GetterPrefix.Length..]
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
}
