using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Implementations;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Values.</summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitInstance(Instance node)
    {
        MarkPosition(node);
        var callPosition = _currentPosition;
        // Instance 是函数调用表达式 a(b, c)
        string funcName = node.Id.IdName;
        int positionalCount = node.Ids.Count;
        int namedCount = node.NamedArgs.Count;

        // 检查是否是类实例化
        bool isClassName = _compiler.IsClassName(funcName);

        // 类方法体内按裸名引用嵌套类时解析成完整名（Outer.Inner）。
        if (!isClassName &&
            !_compiler.IsGenericClass(funcName) &&
            _compiler.TryResolveNestedClassName(funcName, out var qualifiedNestedName))
        {
            funcName = qualifiedNestedName;
            isClassName = true;
        }
        // 省略类型参数的泛型类实例化：Pair(1, 2.5)。
        // 泛型类名同时登记了只含静态成员的外壳类，必须先按泛型类处理，
        // 否则 Pair(1, 2.5) 会被当成外壳类实例化。
        bool isGenericClass = _compiler.IsGenericClass(funcName);

        if (!isClassName && !isGenericClass && _compiler.GetFunctionIndex(funcName) < 0 &&
            LangErrorTypes.IsConstructible(funcName) && !IsShadowedName(funcName))
        {
            EmitErrorNativeCall("__error_construct", [funcName],
                [node.Position.Line, node.Position.Column, node.Position.FileName ?? string.Empty],
                node.Ids, node.NamedArgs);
            return null;
        }

        if (isGenericClass)
        {
            HandleImplicitGenericClassInstantiation(node, funcName);
        }
        else if (isClassName)
        {
            // 类实例化: Person(arg1, arg2)
            // 1. 生成 NewObject 指令创建对象
            Emit(OpCode.NewObject, funcName);

            // 2. 查找构造函数：优先 init，其次与类名相同的方法
            // 沿着继承链查找构造函数
            var classMetadata = _compiler.GetClassMetadata(funcName);
            string? constructorName = null;
            ClassMetadata? currentClass = classMetadata;

            while (currentClass != null && constructorName == null)
            {
                // 优先查找 init 方法
                if (currentClass.Methods.Any(m => m.Name == "init"))
                {
                    constructorName = "init";
                    break;
                }
                // 其次查找与类名相同的方法（只在当前类中查找，不在父类中查找）
                else if (currentClass.Name == funcName && currentClass.Methods.Any(m => m.Name == funcName))
                {
                    constructorName = funcName;
                    break;
                }

                // 在父类中继续查找
                if (!string.IsNullOrEmpty(currentClass.BaseClassName))
                {
                    currentClass = _compiler.GetClassMetadata(currentClass.BaseClassName);
                }
                else
                {
                    break;
                }
            }

            bool isBusinessClass = classMetadata != null && classMetadata.IsBusinessExceptionClass != false;

            // 3. 如果找到构造函数，调用它
            if (constructorName != null)
            {
                // 复制对象引用，因为 CallMethod 会消耗它
                Emit(OpCode.Dup);

                if (CallSpreadRuntime.HasSpread(node.Ids))
                {
                    EmitRawCallArguments(node.Ids);
                    foreach (var namedArg in node.NamedArgs)
                        namedArg.Value.Accept(this);
                    var spreadNamedNames = namedCount > 0
                        ? [.. node.NamedArgs.Select(na => na.Name)]
                        : Array.Empty<string>();
                    EmitCallAt(callPosition, OpCode.CallSpread, new object[]
                    {
                        2, node.Ids.Count, namedCount, constructorName, spreadNamedNames,
                        -1, BuildSpreadFlags(node.Ids)
                    });
                }
                else
                {
                    // 生成位置参数代码
                    foreach (var arg in node.Ids)
                    {
                        arg.Accept(this);
                    }

                    // 生成命名参数的值
                    if (namedCount > 0)
                    {
                        foreach (var namedArg in node.NamedArgs)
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
                        var namedArgNames = node.NamedArgs.Select(na => na.Name).ToArray();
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
                EmitBusinessDefaultInit(node.Ids, node.NamedArgs, node.Position);
            }
        }
        else
        {
            // 普通函数调用

            // 检查函数名是否是局部变量或全局变量（Lambda 函数）
            bool isLocalVariable = _compiler.IsLocalVariable(funcName);
            bool isGlobalVariable = _compiler.IsGlobalVariable(funcName);
            bool isLambdaVariable = isLocalVariable || isGlobalVariable;
            bool isFunctionDefined = _compiler.GetFunctionIndex(funcName) >= 0;

            // 非泛型专用重载优先：实参静态类型能精确命中某个专用重载时走该重载，
            // 命中不了才回退到泛型兜底（与解释器 / IL 的分派优先级一致）。
            int resolvedOverloadIndex = namedCount == 0
                ? _compiler.ResolveTopLevelOverloadIndex(funcName, GetStaticArgumentTypeNames(node.Ids))
                : -1;

            // 锁定保护（T10）：未被用户绑定遮蔽时，lock(标识符) 在编译期登记绑定锁定标记
            if (!isLambdaVariable && !isFunctionDefined &&
                (funcName == "Lock" || funcName == "lock") &&
                node.Ids.Count == 1 && node.Ids[0] is LangId lockedId)
            {
                _compiler.MarkLockedVariable(lockedId.IdName);
            }

            // 类方法体内的裸方法调用（隐式 this，Todo 1566）：裸调用按「局部绑定 →
            // 本类/父类实例方法 → 全局函数」解析（Todo 1598，解释器/IL 同口径）；
            // 虚拟机此前只按全局函数名查找，父类方法里调用同类方法（如 A.describe 里调
            // value()）会报 NAME_ERROR。这里发 LoadThis + CallMethod，运行期按实际类型分派。
            // 命名实参与显式 this.method(name: value) 走同一形态：命名值紧跟位置实参压栈，
            // 方法名后的操作数携带命名参数名，由 CallMethod 按形参名重排并校验。
            if (!isLocalVariable &&
                _compiler.IsCompilingClassMethodBody &&
                _compiler.CurrentClassName is { } enclosingClass &&
                _compiler.IsInstanceMethodInClassChain(enclosingClass, funcName))
            {
                Emit(OpCode.LoadThis);
                if (CallSpreadRuntime.HasSpread(node.Ids))
                {
                    EmitRawCallArguments(node.Ids);
                    if (namedCount > 0)
                    {
                        foreach (var namedArg in node.NamedArgs)
                            namedArg.Value.Accept(this);
                    }
                    var spreadNamedNames = namedCount > 0
                        ? [.. node.NamedArgs.Select(na => na.Name)]
                        : Array.Empty<string>();
                    EmitCallAt(callPosition, OpCode.CallSpread, new object[]
                    {
                        2, node.Ids.Count, namedCount, funcName, spreadNamedNames,
                        -1, BuildSpreadFlags(node.Ids)
                    });
                }
                else
                {
                    foreach (var arg in node.Ids)
                    {
                        arg.Accept(this);
                    }

                    if (namedCount > 0)
                    {
                        foreach (var namedArg in node.NamedArgs)
                        {
                            namedArg.Value.Accept(this);
                        }

                        var namedArgNames = node.NamedArgs.Select(na => na.Name).ToArray();
                        EmitCallAt(callPosition, OpCode.CallMethod,
                            new object[] { positionalCount + namedCount + 1, funcName, namedArgNames });
                    }
                    else
                    {
                        EmitCallAt(callPosition, OpCode.CallMethod, new object[] { positionalCount + 1, funcName });
                    }
                }
            }
            // 如果是 Lambda 变量，使用 CallDynamic 指令
            else if (isLambdaVariable && !isFunctionDefined)
            {
                // Lambda 变量调用: f(arg1, arg2)
                // 1. 加载函数对象到栈
                if (isLocalVariable)
                {
                    int localIndex = _compiler.GetLocalIndex(funcName);
                    Emit(OpCode.LoadLocal, localIndex);
                }
                else
                {
                    Emit(OpCode.LoadGlobal, funcName);
                }

                if (CallSpreadRuntime.HasSpread(node.Ids))
                {
                    if (namedCount > 0)
                        throw new Exception("字节码模式下的动态函数调用暂不支持命名参数");
                    EmitCallSpreadArguments(node.Ids, null, funcName, -1, dynamicKind: true);
                }
                else
                {
                    // 2. 生成参数代码（位置参数 + 命名参数）
                    foreach (var arg in node.Ids)
                    {
                        arg.Accept(this);
                    }

                    // 生成命名参数的值
                    if (namedCount > 0)
                    {
                        foreach (var namedArg in node.NamedArgs)
                        {
                            namedArg.Value.Accept(this);
                        }
                    }

                    // 3. 使用 CallDynamic 指令调用
                    int totalArgCount = positionalCount + namedCount;
                    EmitCallAt(callPosition, OpCode.CallDynamic, totalArgCount);
                }
            }
            else if (resolvedOverloadIndex < 0 && _compiler.IsGenericFunction(funcName))
            {
                // 泛型用户函数的普通调用（second(1, 2.5)）：按实参静态类型推断类型实参，
                // 生成特化版本后按名字发 Call；否则会落到运行期「方法未找到」。
                EmitImplicitGenericFunctionCall(node, funcName);
            }
            else
            {
                // 普通函数调用
                // 生成参数代码（位置参数 + 命名参数）

                // spawn(obj.method)：绑定方法入口合成为等价 lambda 后再编译，
                // 与解释器 / IL 的绑定方法语义保持一致。
                var boundSpawnTarget = funcName is "spawn" or "Spawn" &&
                                       node.Ids.Count > 0 &&
                                       namedCount == 0 &&
                                       _compiler.GetFunctionIndex(funcName) < 0
                    ? SpawnFunction.TryCreateBoundMethodLambda(
                        node.Ids[0], [.. node.Ids.Skip(1)], node.Position)
                    : null;

                if (CallSpreadRuntime.HasSpread(node.Ids) && boundSpawnTarget is null)
                {
                    EmitCallSpreadArguments(node.Ids, node.NamedArgs, funcName,
                        _compiler.GetFunctionIndex(funcName), dynamicKind: false);
                    return null;
                }

                // 先生成位置参数
                for (var i = 0; i < node.Ids.Count; i++)
                {
                    var argument = i == 0 && boundSpawnTarget is not null
                        ? boundSpawnTarget
                        : node.Ids[i];
                    argument.Accept(this);
                }

                // 生成命名参数的值
                if (namedCount > 0)
                {
                    foreach (var namedArg in node.NamedArgs)
                    {
                        namedArg.Value.Accept(this);
                    }
                }

                // 检查是否是原生函数。用户定义的函数优先于同名内置函数：
                // 只有不存在同名用户函数时才走原生调用（与解释器/IL 的词法遮蔽一致）。
                int funcIndex = resolvedOverloadIndex >= 0
                    ? resolvedOverloadIndex
                    : _compiler.GetFunctionIndex(funcName);
                bool hasFunctionIndex = funcIndex >= 0;
                var targetFunction = _compiler.GetFunctionMetadata(funcIndex);
                if (funcIndex < 0 && _compiler.IsNativeFunction(funcName))
                {
                    if (namedCount > 0)
                    {
                        // 有命名参数: [positionalCount, namedCount, funcName, namedArgNames[]]
                        var namedArgNames = node.NamedArgs.Select(na => na.Name).ToArray();
                        EmitCallAt(callPosition, OpCode.CallNative, new object[] { positionalCount, namedCount, funcName, namedArgNames });
                    }
                    else
                    {
                        // 无命名参数: [argCount, funcName]
                        EmitCallAt(callPosition, OpCode.CallNative, new object[] { positionalCount, funcName });
                    }
                }
                // 检查是否是生成器函数（包括异步生成器）
                // 注意：生成器函数调用不执行函数体，而是创建生成器对象
                else if (targetFunction?.IsGenerator ?? _compiler.IsGeneratorFunction(funcName))
                {
                    if (namedCount > 0)
                    {
                        var namedArgNames = node.NamedArgs.Select(na => na.Name).ToArray();
                        if (hasFunctionIndex)
                        {
                            EmitCallAt(callPosition, OpCode.Call, new object[] { positionalCount, namedCount, funcName, namedArgNames, funcIndex });
                        }
                        else
                        {
                            EmitCallAt(callPosition, OpCode.Call, new object[] { positionalCount, namedCount, funcName, namedArgNames });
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
                            EmitCallAt(callPosition, OpCode.Call, new object[] { positionalCount, funcName });
                        }
                    }
                }
                // 检查是否是异步函数（非生成器）
                else if (targetFunction?.IsAsync ?? _compiler.IsAsyncFunction(funcName))
                {
                    if (namedCount > 0)
                    {
                        // 有命名参数: [positionalCount, namedCount, funcName, namedArgNames[]]
                        var namedArgNames = node.NamedArgs.Select(na => na.Name).ToArray();
                        EmitCallAt(callPosition, OpCode.CallAsync, new object[] { positionalCount, namedCount, funcName, namedArgNames });
                    }
                    else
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
                }
                else
                {
                    if (namedCount > 0)
                    {
                        var namedArgNames = node.NamedArgs.Select(na => na.Name).ToArray();
                        if (hasFunctionIndex)
                        {
                            EmitCallAt(callPosition, OpCode.Call, new object[] { positionalCount, namedCount, funcName, namedArgNames, funcIndex });
                        }
                        else
                        {
                            EmitCallAt(callPosition, OpCode.Call, new object[] { positionalCount, namedCount, funcName, namedArgNames });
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
                            EmitCallAt(callPosition, OpCode.Call, new object[] { positionalCount, funcName });
                        }
                    }
                }
            }
        }

        return null;
    }
    /// <summary>
    /// 安全索引：接收者只求值一次，null 时跳过索引求值并返回 null；
    /// 非 null 时沿用 GetIndex 的负索引/缺键/越界/_getitem 行为。
    /// </summary>
    private void EmitSafeIndexAccess(LangExpression receiver, LangExpression key)
    {
        receiver.Accept(this);
        Emit(OpCode.Dup);
        Emit(OpCode.IsNull);
        int nonNullJump = GetCurrentPosition();
        Emit(OpCode.JumpIfFalse, -1);

        Emit(OpCode.Pop);
        Emit(OpCode.LoadNull);
        int endJump = GetCurrentPosition();
        Emit(OpCode.Jump, -1);

        PatchJump(nonNullJump, GetCurrentPosition());
        key.Accept(this);
        Emit(OpCode.GetIndex);
        PatchJump(endJump, GetCurrentPosition());
    }

    public Instruction? VisitLangListItem(LangListItem node)
    {
        MarkPosition(node);
        if (node.IsSafe)
        {
            EmitSafeIndexAccess(node.ListId, node.Key);
            return null;
        }

        // 访问列表/数组/字典变量
        node.ListId.Accept(this);

        // 访问索引/键
        node.Key.Accept(this);

        // 发出GetIndex指令来执行索引访问
        Emit(OpCode.GetIndex);

        return null;
    }
    /// <summary>
    /// 生成列表推导式的字节码
    /// </summary>
    /// <remarks>
    /// 节点结构：最外层节点持有元素表达式、首个 for 子句及其 if 条件，
    /// 后续 for 子句以链式结构挂在 NestedLoops 上（每层最多一个）。
    /// 生成的字节码等价于：
    /// <code>
    /// result = []
    /// for v1 in iterable1:            # 逐层嵌套
    ///     if cond1:
    ///         for v2 in iterable2:
    ///             if cond2:
    ///                 result.Add(expr)
    /// </code>
    /// 解释器会在最内层重新检查外层条件，对无副作用的条件表达式而言两种做法结果一致，
    /// 这里按层级就地检查，避免重复求值。
    /// </remarks>
    public Instruction? VisitListComprehension(ListComprehension node)
    {
        MarkPosition(node);
        // 结果列表局部变量
        int resultLocalIndex = _compiler.AllocateLocal($"<comprehension_result_{GetCurrentPosition()}>");

        Emit(OpCode.NewList, 0);
        Emit(OpCode.StoreLocal, resultLocalIndex);

        EmitComprehensionLevel(node, resultLocalIndex, 0);

        // 推导式整体的值就是收集到的列表
        Emit(OpCode.LoadLocal, resultLocalIndex);

        _compiler.FreeLocal(resultLocalIndex);

        return null;
    }
}
