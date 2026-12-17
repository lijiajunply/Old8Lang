using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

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

        if (!alreadyCompiled)
        {
            var paramNames = funcValue.Ids?.Select(id => id.IdName).ToList() ?? [];
            var paramTypes = funcValue.Ids?.Select(id => id.AssumptionType ?? "").ToList() ?? [];

            // 提取默认参数值和params参数索引
            var defaultValues = new List<object?>();
            int paramsIndex = -1;
            if (funcValue.Ids != null)
            {
                for (int i = 0; i < funcValue.Ids.Count; i++)
                {
                    var param = funcValue.Ids[i];

                    // 检查是否是params参数
                    if (param.IsParams)
                    {
                        paramsIndex = i;
                    }

                    defaultValues.Add(EvaluateParameterDefaultValue(param.DefaultValue));
                }
            }

            // 检测函数体是否包含 yield 语句
            bool containsYield = _compiler.ContainsYieldStatement(funcValue.BlockStatement);

            // 获取返回类型
            var returnType = funcValue.Id?.AssumptionType ?? "";

            // 根据是否包含 yield 调用不同的编译方法
            FunctionMetadata compiledFunction;
            if (containsYield)
            {
                // 异步生成器函数
                compiledFunction = _compiler.CompileAsyncGeneratorFunction(funcName, paramNames, paramTypes,
                    defaultValues, funcValue.BlockStatement, paramsIndex, returnType,
                    ComputeDiscardParameters(funcValue.Ids), funcValue.Position);
            }
            else
            {
                // 普通异步函数
                compiledFunction = _compiler.CompileAsyncFunction(funcName, paramNames, paramTypes, defaultValues,
                    funcValue.BlockStatement, paramsIndex, returnType, null, ComputeDiscardParameters(funcValue.Ids), funcValue.Position);
            }

            if (isNestedFunction)
            {
                // 登记到本外层函数的作用域，调用点据此解析到本层的同名声明
                _compiler.RegisterNestedFunction(funcName, _compiler.GetFunctionIndex(compiledFunction));
            }
        }

        if (funcValue.Decorators is { Count: > 0 })
        {
            _compiler.MarkFunctionDecorated(funcName);
            ApplyDecorators(funcName, funcValue.Decorators);
        }
        else
        {
            int funcIndex = _compiler.GetFunctionIndex(funcName);
            if (funcIndex >= 0)
            {
                Emit(OpCode.MakeFunction, funcIndex);
                Emit(OpCode.StoreGlobal, funcName);
            }
        }

        return null;
    }


}
