using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Values.</summary>
public partial class BytecodeVisitor
{

    /// <summary>
    /// 访问 FuncLangValue 节点
    /// </summary>
    public Instruction? VisitFuncLangValue(FuncLangValue node)
    {
        MarkPosition(node);
        // 1. 生成唯一的 Lambda 名称。写在类方法体里的 lambda 带上类名前缀：
        // 它的词法作用域属于该类，运行期判断 private/protected 成员访问权限时按类方法身份处理。
        var lambdaName = BuildLambdaName();

        // 2. 提取参数信息
        var paramNames = node.Ids?.Select(id => id.IdName).ToList() ?? [];
        var paramTypes = node.Ids?.Select(id => id.AssumptionType ?? "").ToList() ?? [];
        var expectedParamTypes = _compiler.ExpectedLambdaParamTypeNames.Count > 0
            ? _compiler.ExpectedLambdaParamTypeNames.Peek()
            : null;
        if (expectedParamTypes is not null)
        {
            for (var i = 0; i < paramTypes.Count && i < expectedParamTypes.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(paramTypes[i]) &&
                    !string.IsNullOrWhiteSpace(expectedParamTypes[i]))
                {
                    paramTypes[i] = expectedParamTypes[i];
                }
            }
        }
        var discardParameters = ComputeDiscardParameters(node);

        int paramsIndex = -1;
        if (node.Ids != null)
        {
            for (int i = 0; i < node.Ids.Count; i++)
            {
                if (node.Ids[i].IsParams) paramsIndex = i;
            }
        }

        // 3. 分析捕获的变量，并拦截无法支持的写回（全局变量计入捕获，沿用既有行为）
        var defaultExpressions = node.Ids?.Select(id => id.DefaultValue).ToList();
        var actualCapturedVars = AnalyzeClosureCaptures(node.BlockStatement, paramNames, defaultExpressions);
        var (defaultValues, defaultInitializerIndices) =
            _compiler.PrepareParameterDefaults(lambdaName, node.Ids, actualCapturedVars);

        // 4. 提取返回类型
        string returnType = node.Id?.AssumptionType ?? "";

        // 5. 编译 Lambda 函数体，传递捕获的变量列表和返回类型
        _compiler.CompileFunction(lambdaName, paramNames, paramTypes, defaultValues, node.BlockStatement, paramsIndex, actualCapturedVars, returnType, discardParameters, node.Position, defaultInitializerIndices: defaultInitializerIndices);

        // 6. 获取编译后的函数索引：有捕获则生成 MakeClosure，否则生成 MakeFunction
        int funcIndex = _compiler.GetFunctionIndex(lambdaName);
        EmitClosureOrFunction(funcIndex, actualCapturedVars);

        return null;
    }

    /// <summary>
    /// 计算形参中哪些是弃元（所有名为 `_` 的形参）。
    /// </summary>
    private static List<bool>? ComputeDiscardParameters(IReadOnlyList<LangId>? ids) =>
        ids is { Count: > 0 } && ids.Any(id => id.IdName == "_")
            ? [.. ids.Select(id => id.IdName == "_")]
            : null;

    private static List<bool>? ComputeDiscardParameters(FuncLangValue node) =>
        ComputeDiscardParameters(node.Ids);

    private static List<bool>? ComputeDiscardParameters(AsyncFuncLangValue node) =>
        ComputeDiscardParameters(node.Ids);

    /// <summary>
    /// 分析函数体（lambda 或嵌套具名函数）对外层变量的捕获。
    /// </summary>
    /// <param name="body">函数体</param>
    /// <param name="paramNames">形参名，形参不算捕获</param>
    /// <remarks>
    /// 捕获项只取「外层的局部变量或已被外层闭包捕获的变量」。全局变量不进捕获列表：
    /// 运行期按名直接查全局表，既能读到最新值，也不会把每个引用全局的函数都变成闭包。
    /// </remarks>
    private List<string> AnalyzeClosureCaptures(
        BlockStatement body, List<string> paramNames, IEnumerable<LangExpression?>? defaultExpressions = null)
    {
        var analyzer = new ClosureCaptureAnalyzer();
        var captureDefaults = defaultExpressions?
            .Where(expression => expression is not null && !_compiler.IsFunctionTypeAnnotation(expression))
            .ToList();
        var capturedVars = captureDefaults is { Count: > 0 }
            ? analyzer.AnalyzeCaptures(body, paramNames, captureDefaults!)
            : analyzer.AnalyzeCaptures(body, paramNames);

        var candidates = new List<string>(capturedVars);

        // lambda 直接访问实例成员时必须捕获 this；否则 LoadThis 会把调用帧的
        // 第一个形参当作实例。嵌套 lambda 需要 this 时同样由本层先捕获再传递。
        if (analyzer.ReferencesThis && !candidates.Contains("this"))
        {
            candidates.Add("this");
        }

        // 只读引用只是捕获的一部分。闭包**只写**某个外层局部变量（不读它）时，
        // AnalyzeCaptures 不会把该名字算作自由变量；若漏掉它，闭包内会另建一个同名局部
        // 变量，静默遮蔽外层那个，写回悄悄地不生效。因此「闭包内赋值 + 恰好是外层变量」
        // 的名字也必须捕获。
        foreach (var assignedName in analyzer.AssignedVariables)
        {
            if (!candidates.Contains(assignedName))
            {
                candidates.Add(assignedName);
            }
        }

        // 本闭包体内的嵌套闭包（例如 lambda 里的 func）需要的名字也要算进来：
        // 那些名字只出现在嵌套具名函数的函数体里，AnalyzeCaptures 不会把它算作本层的
        // 自由变量，但只有本层先捕获它，嵌套闭包才能沿父环境链取到。
        // 本层自己声明的局部变量与形参由本层直接提供，不算捕获。
        var ownLocals = new HashSet<string>(analyzer.AssignedVariables, StringComparer.Ordinal);
        foreach (var paramName in paramNames)
        {
            ownLocals.Add(paramName);
        }
        foreach (var neededName in analyzer.NamesNeededByNestedClosures)
        {
            if (!ownLocals.Contains(neededName) && !candidates.Contains(neededName))
            {
                candidates.Add(neededName);
            }
        }

        var actualCapturedVars = new List<string>();
        foreach (var varName in candidates)
        {
            if (_compiler.IsLocalVariable(varName) ||
                _compiler.IsCapturedVariable(varName))
            {
                actualCapturedVars.Add(varName);
            }
        }

        return actualCapturedVars;
    }

    /// <summary>
    /// 发出「构造函数值」的指令，lambda 与嵌套具名函数共用。
    /// </summary>
    /// <remarks>
    /// 有捕获变量时发 MakeClosure：外层局部变量会就地装箱成共享单元，闭包与外层此后
    /// 共用同一个盒子（双向可见）；否则发 MakeFunction（裸函数元数据，调用时
    /// frame.ClosureEnvironment 为 null）。
    /// 操作数编码: [funcIndex, capturedVarCount, kind0, operand0, name0, kind1, operand1, name1, ...]
    ///   kind 0 = 外层局部变量（operand 是该局部变量的下标）
    ///   kind 1 = 外层闭包已捕获的变量（运行期沿父环境链查找）
    ///   kind 2 = 全局变量（运行期查全局表）
    /// </remarks>
    private void EmitClosureOrFunction(int funcIndex, List<string> capturedVars)
    {
        if (capturedVars.Count == 0)
        {
            Emit(OpCode.MakeFunction, funcIndex);
            return;
        }

        var operand = new object[2 + capturedVars.Count * 3];
        operand[0] = funcIndex;
        operand[1] = capturedVars.Count;

        for (var i = 0; i < capturedVars.Count; i++)
        {
            var varName = capturedVars[i];
            var baseIndex = 2 + i * 3;
            if (_compiler.IsLocalVariable(varName))
            {
                operand[baseIndex] = 0;
                operand[baseIndex + 1] = _compiler.GetLocalIndex(varName);
                operand[baseIndex + 2] = varName;
            }
            else if (_compiler.IsCapturedVariable(varName))
            {
                operand[baseIndex] = 1;
                operand[baseIndex + 1] = -1;
                operand[baseIndex + 2] = varName;
            }
            else
            {
                operand[baseIndex] = 2;
                operand[baseIndex + 1] = -1;
                operand[baseIndex + 2] = varName;
            }
        }

        Emit(OpCode.MakeClosure, operand);
    }

    public Instruction? VisitAsyncFuncLangValue(AsyncFuncLangValue node)
    {
        var lambdaName = node.Id?.IdName ?? BuildLambdaName();
        var paramNames = node.Ids?.Select(id => id.IdName).ToList() ?? [];
        var paramTypes = node.Ids?.Select(id => id.AssumptionType ?? "").ToList() ?? [];
        var discardParameters = ComputeDiscardParameters(node);
        int paramsIndex = -1;
        if (node.Ids != null)
        {
            for (int i = 0; i < node.Ids.Count; i++)
            {
                if (node.Ids[i].IsParams)
                {
                    paramsIndex = i;
                }
            }
        }

        var returnType = node.Id?.AssumptionType ?? "";
        var defaultExpressions = node.Ids?.Select(id => id.DefaultValue).ToList();
        var actualCapturedVars = AnalyzeClosureCaptures(node.BlockStatement, paramNames, defaultExpressions);
        var (defaultValues, defaultInitializerIndices) =
            _compiler.PrepareParameterDefaults(lambdaName, node.Ids, actualCapturedVars);

        _compiler.CompileAsyncFunction(
            lambdaName,
            paramNames,
            paramTypes,
            defaultValues,
            node.BlockStatement,
            paramsIndex,
            returnType,
            actualCapturedVars,
            discardParameters,
            node.Position,
            defaultInitializerIndices);

        int funcIndex = _compiler.GetFunctionIndex(lambdaName);
        EmitClosureOrFunction(funcIndex, actualCapturedVars);
        return null;
    }

    public Instruction? VisitNativeAnyLangValue(NativeAnyLangValue node)
    {
        return null;
    }

    public Instruction? VisitVMThreadLangValue(VMThreadLangValue node)
    {
        return null;
    }
}
