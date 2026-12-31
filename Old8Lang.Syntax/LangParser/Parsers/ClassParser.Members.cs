using Old8Lang.AST;
using Old8Lang.Error;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser.Core;
using Old8Lang.Syntax;

namespace Old8Lang.LangParser.Parsers;

/// <summary>
/// 类解析器：字段、属性、访问器与方法成员（partial）。
/// </summary>
public partial class ClassParser
{
    private List<IOldLangTree> ParseFieldDeclarationList(List<AccessModifierType> modifiers, bool isRequired = false)
    {
        List<IOldLangTree> fields = [];
        List<(string name, string type, SourcePosition position)> fieldInfos = [];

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

            // 属性声明：name:type { accessors } | name:type -> expr
            if (CurrentToken.Type is LangTokenType.LeftBrace or LangTokenType.Arrow or LangTokenType.FatArrow)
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
            var fieldValue = initValue ?? new ScalarLiteralExpression(LiteralSyntax.Null(position)) { IsImplicitFieldDefault = true };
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
        var markerId = new ClassMemberId(PropertyRuntime.RequiredMarkerName(name), "",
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
        List<AccessModifierType> result = [];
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

        var savedFunctionScope = Context.EnterFunctionBody();
        var savedAsyncContext = Context.EnterSyncFunctionBody();
        try
        {
            return ParseFunctionScopeBody(() =>
            {
                List<IOldLangTree> statements = [];
                Expect(LangTokenType.LeftBrace);
                while (CurrentToken.Type != LangTokenType.RightBrace)
                {
                    if (CurrentToken.Type == LangTokenType.EndOfFile)
                        throw CreateSyntaxError("属性访问器缺少右花括号 '}'");
                    statements.Add(statementParserFactory().ParseStatement([]));
                }
                Expect(LangTokenType.RightBrace);
                return new BlockStatement(statements, start, CreateSourcePosition(CurrentToken));
            });
        }
        finally
        {
            Context.ExitAsyncFunctionBody(savedAsyncContext);
            Context.ExitFunctionBody(savedFunctionScope);
        }
    }

    private List<IOldLangTree> ParsePropertyDeclaration(
        string name, string type, SourcePosition position,
        List<AccessModifierType> modifiers, bool isRequired)
    {
        List<IOldLangTree> result = [];
        var backingName = PropertyRuntime.BackingFieldName(name);
        var getterName = PropertyRuntime.GetterName(name);
        var setterName = PropertyRuntime.SetterName(name);
        var initSetterName = PropertyRuntime.InitSetterName(name);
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
        bool hasShortGetter = false;
        BlockStatement? getterBody = null;
        SourcePosition getterPos = position;
        List<AccessModifierType> getterModifiers = [];
        List<AccessModifierType> effectiveSetterModifiers = [];

        if (CurrentToken.Type == LangTokenType.FatArrow)
        {
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                "属性短体请使用 '->'，不再支持 '=>'");
        }
        if (CurrentToken.Type == LangTokenType.Arrow)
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
                List<AccessModifierType> accessorModifiers = [];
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
                    throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                        "访问器短体请使用 '->'，不再支持 '=>'");
                }
                if (CurrentToken.Type == LangTokenType.Arrow)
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
                    {
                        hasShortGetter = true;
                        getterBody = ParseAccessorBlock(accessorPosition, arrowExpr);
                    }
                    else if (autoAccessor)
                        getterBody = new BlockStatement([new ReturnStatement(fieldAccess, fieldAccess.Position)], accessorPosition)
                            { IsSynthesized = true };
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
                    var effective = MergeAccessorModifiers(modifiers, accessorModifiers, accessorPosition);
                    effectiveSetterModifiers = [..effective];
                    var assignment = new SetStatement(new Operation(new ThisExpression(accessorPosition), LangTokenType.Dot,
                        new LangId(backingName, position: accessorPosition), accessorPosition), valueId, accessorPosition);
                    BlockStatement body;
                    if (setterArrowStatement is not null)
                        body = new BlockStatement([setterArrowStatement], accessorPosition);
                    else if (autoAccessor)
                        body = new BlockStatement([assignment], accessorPosition) { IsSynthesized = true };
                    else
                        body = ParseAccessorBlock(accessorPosition, null);

                    if (isRequired)
                    {
                        var markerClear = new SetStatement(new Operation(new ThisExpression(accessorPosition), LangTokenType.Dot,
                            new LangId(PropertyRuntime.RequiredMarkerName(name), position: accessorPosition), accessorPosition),
                            new ScalarLiteralExpression(LiteralSyntax.Bool(false, accessorPosition)), accessorPosition);
                        body = new BlockStatement(body.OtherStatements.Cast<IOldLangTree>().Append(markerClear), accessorPosition)
                            { IsSynthesized = body.IsSynthesized };
                    }
                    var fn = new FunctionSyntax(
                        new LangId(isInit ? initSetterName : setterName,  position: accessorPosition),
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
        // 只有一个短 getter 的读写属性归并为纯计算属性，不生成隐藏存储。
        if (hasShortGetter && !hasSetter && !hasInit)
            computed = true;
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
            LangExpression initial = new ScalarLiteralExpression(LiteralSyntax.Null(position)) { IsImplicitFieldDefault = true };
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
            var markerId = new ClassMemberId(PropertyRuntime.RequiredMarkerName(name), "", [AccessModifierType.Private], position);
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
        List<LangId> parameters = [];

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
            throw CreateSyntaxError(CreateSourcePosition(CurrentToken), CurrentToken.Value,
                "抽象方法返回类型请写在参数列表后（:返回类型），不再支持 '->' 注解");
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

}
