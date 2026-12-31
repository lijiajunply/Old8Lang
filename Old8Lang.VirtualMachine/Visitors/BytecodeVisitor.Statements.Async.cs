using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 异步和生成器
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitYieldStatement(YieldStatement node)
    {
        MarkPosition(node);
        // Yield 语句（生成器）
        // 1. 生成 yield 表达式的字节码（将值压入栈）
        node.YieldExpression.Accept(this);

        // 2. 根据当前函数是否是异步函数，生成不同的指令
        if (_compiler.IsCurrentFunctionAsync)
        {
            // 异步生成器：生成 AwaitYield 指令
            Emit(OpCode.AwaitYield);
        }
        else
        {
            // 普通生成器：生成 Yield 指令
            Emit(OpCode.Yield);
        }

        return null;
    }


    public Instruction? VisitAsyncFuncInit(AsyncFuncInit node)
    {
        MarkPosition(node);
        // 编译异步函数定义
        var funcValue = node.GetAsyncFuncValue();
        var funcName = funcValue.Id?.IdName ?? "<async_lambda>";

        // 函数体内的同名嵌套异步函数按所在外层函数分别编译（同上，见 VisitFuncInit）
        var isNestedFunction = _compiler.IsCompilingFunctionBody;
        var alreadyCompiled = isNestedFunction
            ? _compiler.IsNestedFunctionDeclaredHere(funcName)
            : _compiler.GetFunctionIndex(funcName) >= 0;

        var paramNames = funcValue.Ids?.Select(id => id.IdName).ToList() ?? [];
        var paramTypes = funcValue.Ids?.Select(id => id.AssumptionType ?? "").ToList() ?? [];
        var defaultExpressions = funcValue.Ids?.Select(id => id.DefaultValue).ToList();
        var capturedVars = AnalyzeClosureCaptures(funcValue.BlockStatement, paramNames, defaultExpressions);

        if (!alreadyCompiled)
        {
            // 提取 params 参数索引（默认值在捕获分析后编译）
            int paramsIndex = -1;
            if (funcValue.Ids != null)
            {
                for (int i = 0; i < funcValue.Ids.Count; i++)
                {
                    if (funcValue.Ids[i].IsParams)
                    {
                        paramsIndex = i;
                    }
                }
            }

            // 检测函数体是否包含 yield 语句
            bool containsYield = _compiler.ContainsYieldStatement(funcValue.BlockStatement);

            // 获取返回类型
            var returnType = funcValue.Id?.AssumptionType ?? "";
            var (defaultValues, defaultInitializerIndices) =
                _compiler.PrepareParameterDefaults(funcName, funcValue.Ids, capturedVars);

            // 根据是否包含 yield 调用不同的编译方法
            FunctionMetadata compiledFunction;
            if (containsYield)
            {
                // 异步生成器函数
                compiledFunction = _compiler.CompileAsyncGeneratorFunction(funcName, paramNames, paramTypes,
                    defaultValues, funcValue.BlockStatement, paramsIndex, returnType,
                    ComputeDiscardParameters(funcValue.Ids), funcValue.Position, defaultInitializerIndices,
                    capturedVars);
            }
            else
            {
                // 普通异步函数
                compiledFunction = _compiler.CompileAsyncFunction(funcName, paramNames, paramTypes, defaultValues,
                    funcValue.BlockStatement, paramsIndex, returnType, capturedVars,
                    ComputeDiscardParameters(funcValue.Ids), funcValue.Position, defaultInitializerIndices);
            }

            if (isNestedFunction)
            {
                // 登记到本外层函数的作用域，调用点据此解析到本层的同名声明
                _compiler.RegisterNestedFunction(funcName, _compiler.GetFunctionIndex(compiledFunction));
            }

            if (capturedVars.Count > 0)
            {
                // 调用点必须走绑定查找才能取到闭包环境，不能按函数索引直达函数体
                _compiler.MarkFunctionNeedsClosureEnvironment(funcName);
            }
        }

        if (funcValue.Decorators is { Count: > 0 })
        {
            if (capturedVars.Count > 0)
            {
                throw new VmUnsupportedError(node,
                    $"嵌套函数 '{funcName}' 同时使用装饰器与对外层局部变量 " +
                    $"'{string.Join("', '", capturedVars)}' 的捕获");
            }

            _compiler.MarkFunctionDecorated(funcName);
            ApplyDecorators(funcName, funcValue.Decorators);
        }
        else
        {
            int funcIndex = _compiler.GetFunctionIndex(funcName);
            if (funcIndex >= 0)
            {
                EmitClosureOrFunction(funcIndex, _compiler.GetFunctionCapturedVariables(funcName));
                Emit(OpCode.StoreGlobal, funcName);
                _compiler.RegisterFunctionDeclarationStore(_instructions[^1]);
            }
        }

        return null;
    }
}
