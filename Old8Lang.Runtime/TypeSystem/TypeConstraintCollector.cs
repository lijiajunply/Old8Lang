using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;

using Old8Lang.AST.Visitor;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 类型约束收集器：遍历AST收集类型约束
/// </summary>
public class TypeConstraintCollector(TypeInferenceContext context)
{
    /// <summary>
    /// 从函数声明收集约束
    /// </summary>
    public void CollectFromFunction(FuncInit funcInit)
    {
        var funcValue = funcInit.GetFuncValue();
        if (funcValue.Ids is null)
            return;

        var funcName = funcValue.Id?.IdName ?? "anonymous";
        var parameters = funcValue.Ids;

        // 1. 收集参数约束
        for (int i = 0; i < parameters.Count; i++)
        {
            var param = parameters[i];
            var paramName = TypeInferenceKeys.Param(funcName, i);

            // 情况1：显式类型注解
            if (!string.IsNullOrEmpty(param.AssumptionType))
            {
                var paramType = ParseTypeAnnotation(param.AssumptionType);
                if (paramType is not null)
                {
                    context.AddConstraint(new TypeConstraint(
                        TypeConstraintKind.Equality,
                        paramName,
                        paramType,
                        param.Position,
                        confidence: 1.0
                    ));
                }
            }
            // 情况2：默认值推断
            else if (param.DefaultValue is not null)
            {
                var defaultType = InferSimpleLiteralType(param.DefaultValue);
                if (defaultType is not null && defaultType != typeof(object))
                {
                    context.AddConstraint(new TypeConstraint(
                        TypeConstraintKind.Equality,
                        paramName,
                        defaultType,
                        param.Position,
                        confidence: 0.9
                    ));
                }
            }
            // 情况3：无约束，等待从调用处推断
            else
            {
                context.AddConstraint(new TypeConstraint(
                    TypeConstraintKind.Equality,
                    paramName,
                    null, // 待推断
                    param.Position,
                    confidence: 0.0
                ));
            }
        }

        // 2. 收集返回类型约束
        var returnTypeName = TypeInferenceKeys.Return(funcName);

        // 显式返回类型注解
        var funcId = funcValue.Id;
        if (funcId is not null && !string.IsNullOrEmpty(funcId.AssumptionType))
        {
            var returnType = ParseTypeAnnotation(funcId.AssumptionType);
            if (returnType is not null)
            {
                context.AddConstraint(new TypeConstraint(
                    TypeConstraintKind.Equality,
                    returnTypeName,
                    returnType,
                    funcInit.Position,
                    confidence: 1.0
                ));
            }
        }
        else
        {
            // 从函数体推断返回类型
            CollectReturnConstraints(funcInit.GetFuncValue(), returnTypeName);
        }
    }

    /// <summary>
    /// 从函数体收集返回类型约束
    /// </summary>
    private void CollectReturnConstraints(FuncLangValue funcValue, string returnTypeName)
    {
        var returnTypes = new List<Type>();
        CollectReturnTypes(funcValue, returnTypes);

        if (returnTypes.Count == 0)
        {
            // 无return语句，推断为void
            context.AddConstraint(new TypeConstraint(
                TypeConstraintKind.Return,
                returnTypeName,
                typeof(void),
                funcValue.Position,
                confidence: 1.0
            ));
        }
        else if (returnTypes.Count == 1)
        {
            // 单一返回类型
            context.AddConstraint(new TypeConstraint(
                TypeConstraintKind.Return,
                returnTypeName,
                returnTypes[0],
                funcValue.Position,
                confidence: 0.9
            ));
        }
        else
        {
            // 多个返回类型，尝试找到公共基类型
            var commonType = TypeUnifier.FindCommonType(returnTypes);
            context.AddConstraint(new TypeConstraint(
                TypeConstraintKind.Return,
                returnTypeName,
                commonType,
                funcValue.Position,
                confidence: 0.7
            ));
        }
    }

    /// <summary>
    /// 递归收集所有return语句的类型
    /// </summary>
    private void CollectReturnTypes(IOldLangTree? tree, List<Type> returnTypes)
    {
        // 嵌套函数/闭包有自己的返回类型，不能算进外层函数
        if (tree is FuncInit)
            return;

        if (tree is ReturnStatement returnStmt)
        {
            var returnType = InferSimpleLiteralType(returnStmt.Expression) ?? typeof(object);
            if (returnType != typeof(void))
            {
                returnTypes.Add(returnType!);
            }
        }

        // 尝试遍历子节点（如果支持）
        if (tree is OldStatement stmt)
        {
            for (int i = 0; i < stmt.Count; i++)
            {
                CollectReturnTypes(stmt[i], returnTypes);
            }
        }
    }

    /// <summary>
    /// 从函数调用收集约束
    /// </summary>
    public void CollectFromFunctionCall(FunctionCallExpression callExpr, string targetFuncName)
    {
        if (callExpr.Arguments is null)
            return;

        CollectFromCallArguments(callExpr.Arguments, targetFuncName);
    }

    /// <summary>
    /// 从任意调用节点的实参列表收集约束。
    /// </summary>
    /// <remarks>
    /// 供 <c>CallExpression</c>（直接标识符调用）与运行时 <c>Instance</c> 复用；
    /// 二者与 <c>FunctionCallExpression</c> 的实参语义完全一致。
    /// </remarks>
    public void CollectFromCallArguments(IReadOnlyList<LangExpression> arguments, string targetFuncName)
    {
        CollectFromCallArguments(
            arguments,
            targetFuncName,
            InferSimpleLiteralType);
    }

    /// <summary>
    /// 使用调用方已推断的实参类型收集约束，供不执行脚本的静态语义分析复用。
    /// </summary>
    public void CollectFromCallArguments(
        IReadOnlyList<LangExpression> arguments,
        string targetFuncName,
        Func<LangExpression, Type?> argumentTypeResolver)
    {
        var argTypes = new List<Type>();
        for (int i = 0; i < arguments.Count; i++)
        {
            var arg = arguments[i];
            Type? argType;
            try
            {
                argType = argumentTypeResolver(arg);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                argType = null;
            }

            if (argType is not null)
            {
                argTypes.Add(argType);
                var paramName = TypeInferenceKeys.Param(targetFuncName, i);
                context.AddConstraint(new TypeConstraint(
                    TypeConstraintKind.Call,
                    paramName,
                    argType,
                    arg.Position,
                    confidence: 0.8
                ));
            }
        }

        if (!context.FunctionCallInfo.ContainsKey(targetFuncName))
        {
            context.FunctionCallInfo[targetFuncName] = (argTypes, typeof(object));
        }
    }

    /// <summary>
    /// 从赋值语句收集约束
    /// </summary>
    public void CollectFromAssignment(SetStatement setStmt)
    {
        var varName = setStmt.Id?.IdName;
        var valueType = InferSimpleLiteralType(setStmt.Value);

        if (valueType is not null)
        {
            // 如果变量有显式类型注解，验证兼容性
            if (!string.IsNullOrEmpty(setStmt.Id?.AssumptionType))
            {
                var declaredType = ParseTypeAnnotation(setStmt.Id.AssumptionType);
                if (declaredType is not null)
                {
                    context.AddConstraint(new TypeConstraint(
                        TypeConstraintKind.Equality,
                        varName ?? "",
                        declaredType,
                        setStmt.Position,
                        confidence: 1.0
                    ));
                }
            }
            else
            {
                // 从赋值推断变量类型
                context.AddConstraint(new TypeConstraint(
                    TypeConstraintKind.Assignment,
                    varName ?? "",
                    valueType,
                    setStmt.Position,
                    confidence: 0.85
                ));
            }
        }
    }

    /// <summary>
    /// 仅对无需局部变量表的简单字面量做静态类型推断。
    /// </summary>
    private static Type? InferSimpleLiteralType(LangExpression? expression)
    {
        if (expression is null) return null;
        if (expression is ScalarLiteralExpression scalar)
        {
            return scalar.Kind switch
            {
                Old8Lang.Syntax.LiteralKind.Int => typeof(int),
                Old8Lang.Syntax.LiteralKind.Double => typeof(double),
                Old8Lang.Syntax.LiteralKind.String or Old8Lang.Syntax.LiteralKind.RawString => typeof(string),
                Old8Lang.Syntax.LiteralKind.Bool => typeof(bool),
                Old8Lang.Syntax.LiteralKind.Char => typeof(char),
                Old8Lang.Syntax.LiteralKind.Null => typeof(object),
                Old8Lang.Syntax.LiteralKind.Void => typeof(void),
                _ => null
            };
        }
        return expression switch
        {
            IntLangValue => typeof(int),
            DoubleLangValue => typeof(double),
            StringLangValue => typeof(string),
            BoolLangValue => typeof(bool),
            CharLangValue => typeof(char),
            NullLangValue => typeof(object),
            _ => null
        };
    }

    /// <summary>
    /// 解析类型注解字符串
    /// </summary>
    private Type? ParseTypeAnnotation(string typeAnnotation)
    {
        if (string.IsNullOrEmpty(typeAnnotation))
            return null;

        try
        {
            return typeAnnotation.ToLowerInvariant() switch
            {
                "int" => typeof(int),
                "double" => typeof(double),
                "string" => typeof(string),
                "bool" => typeof(bool),
                "char" => typeof(char),
                "void" => typeof(void),
                "object" => typeof(object),
                _ when typeAnnotation.StartsWith("list<") => ParseGenericType(typeAnnotation, typeof(List<>)),
                _ when typeAnnotation.StartsWith("array<") => ParseArrayType(typeAnnotation),
                _ when typeAnnotation.StartsWith("dictionary<") => ParseGenericType(typeAnnotation,
                    typeof(Dictionary<,>)),
                _ => typeof(object)
            };
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return null;
        }
    }

    private Type? ParseGenericType(string typeAnnotation, Type genericTypeDefinition)
    {
        // 简化的泛型解析（完整实现应该使用TypeAnnotationManager）
        var startIndex = typeAnnotation.IndexOf('<');
        var endIndex = typeAnnotation.LastIndexOf('>');

        if (startIndex < 0 || endIndex < 0)
            return null;

        var innerType = typeAnnotation.Substring(startIndex + 1, endIndex - startIndex - 1).Trim();
        var elementType = ParseTypeAnnotation(innerType);

        if (elementType is not null)
        {
            return genericTypeDefinition.MakeGenericType(elementType);
        }

        return null;
    }

    private Type? ParseArrayType(string typeAnnotation)
    {
        var startIndex = typeAnnotation.IndexOf('<');
        var endIndex = typeAnnotation.LastIndexOf('>');

        if (startIndex < 0 || endIndex < 0)
            return null;

        var innerType = typeAnnotation.Substring(startIndex + 1, endIndex - startIndex - 1).Trim();
        var elementType = ParseTypeAnnotation(innerType);

        return elementType?.MakeArrayType();
    }

}
