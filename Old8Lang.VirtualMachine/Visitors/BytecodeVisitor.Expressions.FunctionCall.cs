using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.GlobalFunctions.Implementations;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 函数调用
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitFunctionCallExpression(FunctionCallExpression node)
    {
        MarkPosition(node);
        var callPosition = _currentPosition;
        int positionalCount = node.Arguments.Count;
        int namedCount = node.NamedArguments.Count;

        // 检查函数表达式的类型
        bool isComplexExpression = node.FunctionExpression is not LangId;
        bool isClassName = false;
        string funcName = "";

        if (!isComplexExpression)
        {
            funcName = ((LangId)node.FunctionExpression).IdName;

            // 类方法体内按裸名引用嵌套类时解析成完整名（Outer.Inner），
            // 与类表登记方式一致，后续 NewObject / init 查找才命中嵌套类。
            if (!_compiler.IsClassName(funcName) &&
                _compiler.TryResolveNestedClassName(funcName, out var qualifiedNestedName))
            {
                funcName = qualifiedNestedName;
            }

            isClassName = _compiler.IsClassName(funcName);
        }

        if (!isComplexExpression && TypeAliasRuntime.IsDistinctTypeName(funcName) &&
            !_compiler.IsClassName(funcName) && !_compiler.IsLocalVariable(funcName) &&
            !_compiler.IsGlobalVariable(funcName) && !IsShadowedName(funcName))
        {
            EmitDistinctConstruct(funcName, node.Arguments, node.Position);
            return null;
        }

        if (!isComplexExpression && !isClassName && _compiler.GetFunctionIndex(funcName) < 0 &&
            LangErrorTypes.IsConstructible(funcName) && !IsShadowedName(funcName))
        {
            EmitErrorNativeCall("__error_construct", [funcName],
                [node.Position.Line, node.Position.Column, node.Position.FileName ?? string.Empty],
                node.Arguments, node.NamedArguments);
            return null;
        }

        // 如果是类实例化
        if (!isComplexExpression && isClassName)
        {
            // 类实例化: Person(arg1, arg2)
            // 1. 生成 NewObject 指令创建对象
            Emit(OpCode.NewObject, funcName);

            // 2. 查找构造函数：优先 init，其次与类名相同的方法（沿继承链）
            var classMetadata = _compiler.GetClassMetadata(funcName);
            string? constructorName = null;
            ClassMetadata? currentClass = classMetadata;

            while (currentClass != null && constructorName == null)
            {
                if (currentClass.Methods.Any(m => m.Name == "init"))
                {
                    constructorName = "init";
                    break;
                }
                if (currentClass.Name == funcName && currentClass.Methods.Any(m => m.Name == funcName))
                {
                    constructorName = funcName;
                    break;
                }

                currentClass = !string.IsNullOrEmpty(currentClass.BaseClassName)
                    ? _compiler.GetClassMetadata(currentClass.BaseClassName)
                    : null;
            }

            bool isBusinessClass = classMetadata != null && classMetadata.IsBusinessExceptionClass != false;

            // 3. 如果找到构造函数，调用它
            if (constructorName != null)
            {
                // 复制对象引用，因为 CallMethod 会消耗它
                Emit(OpCode.Dup);

                if (CallSpreadRuntime.HasSpread(node.Arguments))
                {
                    EmitRawCallArguments(node.Arguments);
                    foreach (var namedArg in node.NamedArguments)
                        namedArg.Value.Accept(this);
                    var spreadNamedNames = namedCount > 0
                        ? [.. node.NamedArguments.Select(na => na.Name)]
                        : Array.Empty<string>();
                    EmitCallAt(callPosition, OpCode.CallSpread, new object[]
                    {
                        2, node.Arguments.Count, namedCount, constructorName, spreadNamedNames,
                        -1, BuildSpreadFlags(node.Arguments)
                    });
                }
                else
                {
                    // 生成位置参数代码
                    foreach (var arg in node.Arguments)
                    {
                        arg.Accept(this);
                    }

                    // 生成命名参数的值
                    if (namedCount > 0)
                    {
                        foreach (var namedArg in node.NamedArguments)
                        {
                            namedArg.Value.Accept(this);
                        }
                    }

                    // 调用构造函数
                    // CallMethod 操作数: [argCount, methodName]
                    // argCount 包括对象本身 + 实际参数
                    int totalArgCount = positionalCount + namedCount + 1; // +1 for 'this'

                    if (namedCount > 0)
                    {
                        var namedArgNames = node.NamedArguments.Select(na => na.Name).ToArray();
                        EmitCallAt(callPosition, OpCode.CallMethod, new object[] { totalArgCount, constructorName, namedArgNames });
                    }
                    else
                    {
                        EmitCallAt(callPosition, OpCode.CallMethod, new object[] { totalArgCount, constructorName });
                    }
                }


                // 实例已经留在栈上（NewObject 创建 + Dup 保留引用），
                // 构造函数自身的返回值（无返回值时是一个 VoidLangValue 占位）必须丢弃
                Emit(OpCode.Pop);

                if (isBusinessClass)
                {
                    EmitBusinessEnsure(node.Position);
                }
            }
            else if (isBusinessClass)
            {
                EmitBusinessDefaultInit(node.Arguments, node.NamedArguments, node.Position);
            }

            if (node.Initializers is { Count: > 0 })
            {
                foreach (var member in node.Initializers)
                {
                    Emit(OpCode.Dup);
                    member.Value.Accept(this);
                    Emit(OpCode.SetField, "\u0001" + member.Name);
                }
            }
            Emit(OpCode.SetField, "\u0002__validate_required");
        }
        else
        {
            // 普通函数调用或复杂表达式调用

            // 如果是复杂表达式，使用 CallIndirect
            if (isComplexExpression)
            {
                // 复杂表达式调用: lambda(arg1, arg2) 或 map(lambda, array)
                // 1. 编译函数表达式
                node.FunctionExpression.Accept(this);

                if (CallSpreadRuntime.HasSpread(node.Arguments))
                {
                    if (namedCount > 0)
                        throw new Exception("字节码模式下的动态函数调用暂不支持命名参数");
                    EmitCallSpreadArguments(node.Arguments, null, "", -1, dynamicKind: true);
                }
                else
                {
                    // 2. 生成参数代码
                    foreach (var arg in node.Arguments)
                    {
                        arg.Accept(this);
                    }

                    if (namedCount > 0)
                    {
                        throw new Exception("字节码模式下的动态函数调用暂不支持命名参数");
                    }

                    // 3. 生成 CallDynamic 指令
                    EmitCallAt(callPosition, OpCode.CallDynamic, positionalCount);
                }
            }
            // 1. 检查是否是局部变量 holding a function (Lambda调用)
            else if (_compiler.IsLocalVariable(funcName))
            {
                // 加载函数对象到栈底
                int localIndex = _compiler.GetLocalIndex(funcName);
                Emit(OpCode.LoadLocal, localIndex);

                if (CallSpreadRuntime.HasSpread(node.Arguments))
                {
                    if (namedCount > 0)
                        throw new Exception("字节码模式下的动态函数调用暂不支持命名参数");
                    EmitCallSpreadArguments(node.Arguments, null, funcName, -1, dynamicKind: true);
                }
                else
                {
                    // 生成参数代码
                    foreach (var arg in node.Arguments)
                    {
                        arg.Accept(this);
                    }

                    if (namedCount > 0)
                    {
                        throw new Exception("字节码模式下的动态函数调用暂不支持命名参数");
                    }

                    // 调用 CallDynamic
                    EmitCallAt(callPosition, OpCode.CallDynamic, positionalCount);
                }
            }
            else
            {
                // 普通静态/原生函数调用

                // spawn(obj.method)：绑定方法入口合成为等价 lambda 后再编译，
                // 与解释器 / IL 的绑定方法语义保持一致。
                LangExpression? boundSpawnTarget = null;
                if (funcName is "spawn" or "Spawn" && node.Arguments.Count > 0 && namedCount == 0)
                {
                    boundSpawnTarget = SpawnFunction.TryCreateBoundMethodLambda(
                        node.Arguments[0], [.. node.Arguments.Skip(1)], node.Position);
                }

                if (CallSpreadRuntime.HasSpread(node.Arguments) && boundSpawnTarget is null)
                {
                    EmitCallSpreadArguments(node.Arguments, node.NamedArguments, funcName,
                        _compiler.GetFunctionIndex(funcName), dynamicKind: false);
                    return null;
                }

                // 生成位置参数代码
                for (var i = 0; i < node.Arguments.Count; i++)
                {
                    var argument = i == 0 && boundSpawnTarget is not null
                        ? boundSpawnTarget
                        : node.Arguments[i];
                    argument.Accept(this);
                }

                // 生成命名参数的值
                if (namedCount > 0)
                {
                    foreach (var namedArg in node.NamedArguments)
                    {
                        namedArg.Value.Accept(this);
                    }
                }

                // 检查是否是原生函数。用户定义的函数优先于同名内置函数：
                // 只有不存在同名用户函数时才走原生调用（与解释器/IL 的词法遮蔽一致）。
                // 同名非泛型重载能按实参静态类型精确命中时，调用该专用重载。
                int resolvedOverloadIndex = namedCount == 0
                    ? _compiler.ResolveTopLevelOverloadIndex(funcName, GetStaticArgumentTypeNames(node.Arguments))
                    : -1;
                int funcIndex = resolvedOverloadIndex >= 0
                    ? resolvedOverloadIndex
                    : _compiler.GetFunctionIndex(funcName);
                bool isNative = funcIndex < 0 && _compiler.IsNativeFunction(funcName);
                bool hasFunctionIndex = funcIndex >= 0;

                // 检查是否是异步函数（按解析到的重载元数据判断，避免同名其它重载误判）
                bool isAsync = _compiler.GetFunctionMetadata(funcIndex)?.IsAsync
                               ?? _compiler.IsAsyncFunction(funcName);

                if (namedCount > 0)
                {
                    if (isAsync)
                    {
                        throw new Exception("异步函数暂不支持命名参数调用");
                    }

                    // 有命名参数: [positionalCount, namedCount, funcName, namedArgNames[]]
                    var namedArgNames = node.NamedArguments.Select(na => na.Name).ToArray();
                    if (hasFunctionIndex)
                    {
                        EmitCallAt(callPosition, OpCode.Call, new object[] { positionalCount, namedCount, funcName, namedArgNames, funcIndex });
                    }
                    else
                    {
                        EmitCallAt(callPosition, isNative ? OpCode.CallNative : OpCode.Call,
                            new object[] { positionalCount, namedCount, funcName, namedArgNames });
                    }
                }
                else
                {
                    // 无命名参数: [argCount, funcName]
                    if (isAsync)
                    {
                        if (hasFunctionIndex)
                        {
                            EmitCallAt(callPosition, OpCode.CallAsync, new object[] { positionalCount, funcName, funcIndex });
                        }
                        else
                        {
                            EmitCallAt(callPosition, OpCode.CallAsync, new object[] { positionalCount, funcName });
                        }
                    }
                    else
                    {
                        if (hasFunctionIndex)
                        {
                            EmitCallAt(callPosition, OpCode.Call, new object[] { positionalCount, funcName, funcIndex });
                        }
                        else
                        {
                            EmitCallAt(callPosition, isNative ? OpCode.CallNative : OpCode.Call,
                                new object[] { positionalCount, funcName });
                        }
                    }
                }
            }
        }

        return null;
    }


}
