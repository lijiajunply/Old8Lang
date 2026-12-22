using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 渐进式类型推断引擎：TypeScript风格的智能类型推断
/// </summary>
public class TypeInferenceEngine
{
    private readonly LocalManager _localManager;
    private readonly TypeInferenceContext _context;
    private readonly TypeConstraintCollector _collector;
    private readonly TypeConstraintSolver _solver;
    private readonly TypeInferenceConfig _config;

    /// <summary>
    /// 函数信息缓存：函数名 -> (参数列表, 返回类型, 函数体)
    /// </summary>
    private readonly Dictionary<string, FuncInit> _functionRegistry = [];
    private readonly Dictionary<string, AsyncFuncInit> _asyncFunctionRegistry = [];

    public TypeInferenceEngine(LocalManager localManager)
    {
        _localManager = localManager;
        _config = TypeInferenceConfig.Instance;
        _context = new TypeInferenceContext();
        _collector = new TypeConstraintCollector(_context, localManager);
        _solver = new TypeConstraintSolver(_context, _config);
    }

    /// <summary>
    /// 对整个程序进行类型推断
    /// </summary>
    public bool InferTypes(IOldLangTree program)
    {
        if (!_config.EnableTypeInference)
            return true;

        if (_config.DebugOutput)
        {
            ExecutionOutput.WriteLine("=== 开始渐进式类型推断 ===\n");
        }

        try
        {
            // 第一阶段：收集函数声明
            CollectFunctionDeclarations(program);

            // 第二阶段：分析函数调用并收集约束
            AnalyzeProgram(program);

            // 第三阶段：求解约束
            bool success = _solver.Solve();

            if (success)
            {
                // 第四阶段：应用推断结果到LocalManager
                ApplyInferredTypes();
            }

            return success;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            if (_config.DebugOutput)
            {
                ExecutionOutput.WriteLine($"类型推断失败: {ex.Message}");
            }

            return false;
        }
    }

    /// <summary>
    /// 收集所有函数声明
    /// </summary>
    private void CollectFunctionDeclarations(IOldLangTree? tree)
    {
        if (tree is FuncInit funcInit)
        {
            var funcName = funcInit.GetFuncValue().Id?.IdName ?? "anonymous";
            _functionRegistry[funcName] = funcInit;

            if (_config.DebugOutput)
            {
                ExecutionOutput.WriteLine($"注册函数: {funcName}");
            }
        }
        else if (tree is AsyncFuncInit asyncFuncInit)
        {
            var funcName = asyncFuncInit.GetAsyncFuncValue().Id?.IdName ?? "anonymous";
            _asyncFunctionRegistry[funcName] = asyncFuncInit;
        }

        // 递归遍历子节点（如果支持）
        if (tree is OldStatement stmt)
        {
            for (int i = 0; i < stmt.Count; i++)
            {
                CollectFunctionDeclarations(stmt[i]);
            }
        }
    }

    /// <summary>
    /// 分析程序并收集约束
    /// </summary>
    private void AnalyzeProgram(IOldLangTree tree)
    {
        // 遍历AST收集约束
        AnalyzeNode(tree);

        // 分析函数声明
        foreach (var funcInit in _functionRegistry.Values)
        {
            _collector.CollectFromFunction(funcInit);
        }
    }

    /// <summary>
    /// 分析单个AST节点，收集调用点与赋值的类型约束。
    /// </summary>
    /// <remarks>
    /// 除了语句节点，还必须深入表达式：调用可以出现在赋值右侧、return、
    /// 三元表达式、match 分支、集合字面量等任意位置，漏掉任何一处都会让
    /// 参数类型失去调用点证据。
    /// </remarks>
    private void AnalyzeNode(IOldLangTree? node)
    {
        switch (node)
        {
            // 表达式语句：x <- add(1, 2) 的裸调用形式
            case FuncRunStatement funcRun:
                AnalyzeNode(funcRun.Expression);
                return;

            // 简单调用语法（add(1, 2) 由解析器生成该节点）
            case CallExpression callExpr:
                AnalyzeDirectCall(callExpr.Id, callExpr.Arguments);
                foreach (var argument in callExpr.Arguments)
                {
                    AnalyzeNode(argument);
                }
                return;

            // 复合调用语法：expression(args)
            case FunctionCallExpression callExpr:
                AnalyzeFunctionCall(callExpr);
                AnalyzeNode(callExpr.FunctionExpression);
                foreach (var argument in callExpr.Arguments)
                {
                    AnalyzeNode(argument);
                }
                return;

            // 运行时调用节点：可能是顶层函数调用，也可能是方法调用，
            // 这里只深入实参，避免把 obj.add(1) 误当成顶层 add 的调用点。
            case Instance instance:
                foreach (var argument in instance.Ids)
                {
                    AnalyzeNode(argument);
                }
                return;

            case SetStatement setStmt:
                _collector.CollectFromAssignment(setStmt);
                AnalyzeNode(setStmt.Value);
                return;

            case ReturnStatement returnStmt:
                AnalyzeNode(returnStmt.Expression);
                return;

            case TernaryExpression ternary:
                AnalyzeNode(ternary.Condition);
                AnalyzeNode(ternary.TrueExpression);
                AnalyzeNode(ternary.FalseExpression);
                return;

            case Operation operation:
                AnalyzeNode(operation.Left);
                AnalyzeNode(operation.Right);
                return;

            case GenericInstanceExpression genericInstance:
                AnalyzeNode(genericInstance.BaseExpression);
                if (genericInstance.CallArguments is not null)
                {
                    foreach (var argument in genericInstance.CallArguments)
                    {
                        AnalyzeNode(argument);
                    }
                }
                return;

            case ListLiteralExpression listLiteral:
                foreach (var element in listLiteral.Elements)
                {
                    AnalyzeNode(element);
                }
                return;

            case DictionaryLiteralExpression dictionaryLiteral:
                foreach (var entry in dictionaryLiteral.Entries)
                {
                    AnalyzeNode(entry.Key);
                    AnalyzeNode(entry.Value);
                }
                return;

            case TupleLiteralExpression tupleLiteral:
                foreach (var element in tupleLiteral.Elements)
                {
                    AnalyzeNode(element);
                }
                return;

            case MatchExpression matchExpression:
                AnalyzeNode(matchExpression.MatchValue);
                foreach (var matchCase in matchExpression.Cases)
                {
                    AnalyzeNode(matchCase.Pattern);
                    AnalyzeNode(matchCase.GuardCondition);
                    AnalyzeNode(matchCase.ResultExpression);
                }
                return;

            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children)
                {
                    AnalyzeNode(child.Condition);
                    AnalyzeNode(child.Block);
                }
                AnalyzeNode(ifStatement.ElseBlock);
                return;

            case WhileStatement whileStatement:
                AnalyzeNode(whileStatement.Condition);
                AnalyzeNode(whileStatement.Block);
                return;

            case ForStatement forStatement:
                AnalyzeNode(forStatement.Condition);
                AnalyzeNode(forStatement.Block);
                return;

            case FuncInit funcInit:
                AnalyzeNode(funcInit.GetFuncValue());
                return;

            case FuncLangValue funcValue:
                AnalyzeNode(funcValue.BlockStatement);
                return;
        }

        // 其余语句按索引递归（块、try、switch 等由各自 Count/indexer 暴露子块）
        if (node is OldStatement stmt)
        {
            for (int i = 0; i < stmt.Count; i++)
            {
                AnalyzeNode(stmt[i]);
            }
        }
    }

    /// <summary>
    /// 分析直接标识符调用（<see cref="CallExpression"/>），把实参类型记为调用点约束。
    /// </summary>
    private void AnalyzeDirectCall(LangId? id, IReadOnlyList<LangExpression> arguments)
    {
        var funcName = id?.IdName;
        if (funcName is null || !_functionRegistry.ContainsKey(funcName))
            return;

        _collector.CollectFromCallArguments(arguments, funcName);

        if (_config.DebugOutput)
        {
            ExecutionOutput.WriteLine($"分析函数调用: {funcName}");
        }
    }

    /// <summary>
    /// 分析函数调用
    /// </summary>
    private void AnalyzeFunctionCall(FunctionCallExpression callExpr)
    {
        // 获取函数名
        string? funcName = null;

        if (callExpr.FunctionExpression is LangId langId)
        {
            funcName = langId.IdName;
        }

        if (funcName is not null && _functionRegistry.ContainsKey(funcName))
        {
            // 从调用处收集参数类型约束
            _collector.CollectFromFunctionCall(callExpr, funcName);

            if (_config.DebugOutput)
            {
                ExecutionOutput.WriteLine($"分析函数调用: {funcName}");
            }
        }
    }

    /// <summary>
    /// 应用推断结果到LocalManager
    /// </summary>
    private void ApplyInferredTypes()
    {
        if (_config.DebugOutput)
        {
            ExecutionOutput.WriteLine("\n=== 应用推断结果 ===");
        }

        foreach (var (typeVar, inferredType) in _context.TypeVariableBindings)
        {
            if (inferredType is null)
                continue;

            if (TypeInferenceKeys.TryParseParam(typeVar, out var funcName, out var paramIndex))
            {
                ApplyParameterType(funcName, paramIndex, inferredType);
            }
            else if (TypeInferenceKeys.TryParseReturn(typeVar, out var returnFuncName))
            {
                ApplyReturnType(returnFuncName, inferredType);
            }
            else
            {
                // 普通变量
                _localManager.LocalVarTypes.TryAdd(typeVar, inferredType);
            }
        }
    }

    /// <summary>
    /// 应用参数类型推断结果
    /// </summary>
    private void ApplyParameterType(string funcName, int paramIndex, Type inferredType)
    {
        List<LangId>? ids = null;
        if (_functionRegistry.TryGetValue(funcName, out var funcInit))
        {
            ids = funcInit.GetFuncValue().Ids;
        }
        else if (_asyncFunctionRegistry.TryGetValue(funcName, out var asyncFuncInit))
        {
            ids = asyncFuncInit.GetAsyncFuncValue().Ids;
        }

        if (ids is null || paramIndex < 0 || paramIndex >= ids.Count)
            return;

        var param = ids[paramIndex];

        // 显式类型注解与默认值优先，推断结果只用于完全没有类型信息的参数。
        if (!string.IsNullOrEmpty(param.AssumptionType) || param.DefaultValue is not null)
            return;

        if (!_localManager.InferredFunctionParamTypes.TryGetValue(funcName, out var parameterTypes) ||
            parameterTypes.Length != ids.Count)
        {
            parameterTypes = new Type?[ids.Count];
            _localManager.InferredFunctionParamTypes[funcName] = parameterTypes;
        }

        parameterTypes[paramIndex] = inferredType;

        if (_config.DebugOutput)
        {
            ExecutionOutput.WriteLine($"  ✓ 推断参数类型: {funcName}.{param.IdName} = {inferredType.Name}");
        }
    }

    /// <summary>
    /// 应用返回类型推断结果
    /// </summary>
    private void ApplyReturnType(string funcName, Type inferredType)
    {
        if (!_functionRegistry.TryGetValue(funcName, out var funcInit))
            return;

        if (!string.IsNullOrEmpty(funcInit.GetFuncValue().Id?.AssumptionType))
            return;

        _localManager.InferredFunctionReturnTypes[funcName] = inferredType;

        if (_config.DebugOutput)
        {
            ExecutionOutput.WriteLine($"  ✓ 推断返回类型: {funcName} -> {inferredType.Name}");
        }
    }

    /// <summary>
    /// 为特定函数推断类型
    /// </summary>
    public bool InferFunctionTypes(FuncInit funcInit)
    {
        if (!_config.EnableTypeInference)
            return true;

        try
        {
            // 清空上下文
            _context.Clear();

            // 收集函数约束
            _collector.CollectFromFunction(funcInit);

            // 分析函数体
            AnalyzeNode(funcInit.GetFuncValue());

            // 求解约束
            bool success = _solver.Solve();

            if (success)
            {
                ApplyInferredTypes();
            }

            return success;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            if (_config.DebugOutput)
            {
                ExecutionOutput.WriteLine($"函数 {funcInit.GetFuncValue().Id?.IdName} 类型推断失败: {ex.Message}");
            }

            return _config.FallbackToDynamic;
        }
    }

    /// <summary>
    /// 获取变量的推断类型
    /// </summary>
    public Type? GetInferredType(string variableName)
    {
        return _context.GetTypeBinding(variableName) ??
               _localManager.LocalVarTypes.GetValueOrDefault(variableName);
    }

    /// <summary>
    /// 检查是否需要类型推断
    /// </summary>
    public bool NeedsTypeInference(FuncInit funcInit)
    {
        if (!_config.EnableTypeInference)
            return false;

        // 检查是否有参数缺少类型注解
        var ids = funcInit.GetFuncValue().Ids;
        if (ids is not null)
        {
            foreach (var param in ids)
            {
                if (string.IsNullOrEmpty(param.AssumptionType) && param.DefaultValue is null)
                {
                    return true;
                }
            }
        }

        // 检查是否缺少返回类型
        if (string.IsNullOrEmpty(funcInit.GetFuncValue().Id?.AssumptionType))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 获取推断统计信息
    /// </summary>
    public (int totalConstraints, int resolvedTypes, int unresolvedTypes) GetStatistics()
    {
        var totalConstraints = _context.Constraints.Count;
        var resolvedTypes = _context.TypeVariableBindings.Count;
        var unresolvedTypes = _context.Constraints
            .Where(c => _context.GetTypeBinding(c.TypeVariable) is null)
            .Select(c => c.TypeVariable)
            .Distinct()
            .Count();

        return (totalConstraints, resolvedTypes, unresolvedTypes);
    }

    /// <summary>
    /// 推断表达式的类型名称
    /// </summary>
    public string InferExpressionType(LangExpression expr, LocalManager localManager)
    {
        return expr switch
        {
            IntLangValue => "int",
            DoubleLangValue => "double",
            StringLangValue => "string",
            BoolLangValue => "bool",
            CharLangValue => "char",
            ListLangValue list => list.ElementType is not null ? $"list<{list.ElementType}>" : "list",
            ArrayLangValue array => array.ElementType is not null ? $"array<{array.ElementType}>" : "array",
            DictionaryLangValue dict => dict.KeyType is not null && dict.ValueType is not null
                ? $"dict<{dict.KeyType},{dict.ValueType}>"
                : "dict",
            _ => "any"
        };
    }

    /// <summary>
    /// 推断集合字面量的泛型类型
    /// </summary>
    public string InferCollectionElementType(List<LangExpression> elements, LocalManager localManager)
    {
        if (elements.Count == 0)
        {
            return "any";  // 空集合默认为 any
        }

        // 收集所有元素的类型
        var elementTypes = new HashSet<string>();
        foreach (var expr in elements)
        {
            var type = InferExpressionType(expr, localManager);
            elementTypes.Add(type);
        }

        // 如果所有元素类型一致，返回该类型
        if (elementTypes.Count == 1)
        {
            return elementTypes.First();
        }

        // 混合类型：默认返回 any
        return "any";
    }

    /// <summary>
    /// 推断字典键值类型
    /// </summary>
    public (string KeyType, string ValueType) InferDictTypes(
        List<KeyValuePair<LangExpression, LangExpression>> dict,
        LocalManager localManager)
    {
        if (dict.Count == 0)
        {
            return ("any", "any");
        }

        var keyTypes = new HashSet<string>();
        var valueTypes = new HashSet<string>();

        foreach (var (key, value) in dict)
        {
            keyTypes.Add(InferExpressionType(key, localManager));
            valueTypes.Add(InferExpressionType(value, localManager));
        }

        var keyType = keyTypes.Count == 1 ? keyTypes.First() : "any";
        var valueType = valueTypes.Count == 1 ? valueTypes.First() : "any";

        return (keyType, valueType);
    }
}