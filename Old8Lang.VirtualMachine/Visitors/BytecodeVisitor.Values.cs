using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error.Enhanced;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Implementations;
using Old8Lang.Bytecode.Closures;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - Value节点的实现
/// </summary>
public partial class BytecodeVisitor
{
    // ===== 基础值类型 =====

    public Instruction? VisitIntLangValue(IntLangValue node)
    {
        MarkPosition(node);
        int constIndex = _compiler.ConstantPool.AddConstant(node.Value);
        Emit(OpCode.LoadConst, constIndex);
        return null;
    }

    public Instruction? VisitDoubleLangValue(DoubleLangValue node)
    {
        MarkPosition(node);
        int constIndex = _compiler.ConstantPool.AddConstant(node.Value);
        Emit(OpCode.LoadConst, constIndex);
        return null;
    }

    public Instruction? VisitStringLangValue(StringLangValue node)
    {
        MarkPosition(node);
        int constIndex = _compiler.ConstantPool.AddConstant(node.Value);
        Emit(OpCode.LoadConst, constIndex);
        return null;
    }

    public Instruction? VisitBoolLangValue(BoolLangValue node)
    {
        MarkPosition(node);
        Emit(node.Value ? OpCode.LoadTrue : OpCode.LoadFalse);
        return null;
    }

    public Instruction? VisitCharLangValue(CharLangValue node)
    {
        MarkPosition(node);
        int constIndex = _compiler.ConstantPool.AddConstant(node.Value);
        Emit(OpCode.LoadConst, constIndex);
        return null;
    }

    public Instruction? VisitNullLangValue(NullLangValue node)
    {
        MarkPosition(node);
        Emit(OpCode.LoadNull);
        return null;
    }

    public Instruction? VisitVoidLangValue(VoidLangValue node)
    {
        MarkPosition(node);
        Emit(OpCode.LoadNull); // Void表示为null
        return null;
    }

    // ===== 容器类型 =====

    public Instruction? VisitArrayLangValue(ArrayLangValue node)
    {
        MarkPosition(node);
        if (node.Values.Any(value => value is SpreadElementExpression))
        {
            var localIndex = _compiler.AllocateLocal($"<spread_array_{GetCurrentPosition()}>");
            Emit(OpCode.NewList, 0);
            Emit(OpCode.StoreLocal, localIndex);
            EmitSpreadElements(node.Values, localIndex);
            Emit(OpCode.LoadLocal, localIndex);
            Emit(OpCode.CallNative, new object[] { 1, "__list_to_array" });
            _compiler.FreeLocal(localIndex);
            return null;
        }

        // 为每个元素生成代码
        foreach (var value in node.Values)
        {
            value.Accept(this);
        }

        // 创建数组
        Emit(OpCode.NewArray, node.Values.Count);
        return null;
    }

    public Instruction? VisitListLangValue(ListLangValue node)
    {
        MarkPosition(node);
        if (node.Value.Any(expr => expr is SpreadElementExpression))
        {
            var localIndex = _compiler.AllocateLocal($"<spread_list_{GetCurrentPosition()}>");
            Emit(OpCode.NewList, 0);
            Emit(OpCode.StoreLocal, localIndex);
            EmitSpreadElements(node.Value, localIndex);
            Emit(OpCode.LoadLocal, localIndex);
            _compiler.FreeLocal(localIndex);
            return null;
        }

        // 为每个元素生成代码
        foreach (var expr in node.Value)
        {
            expr.Accept(this);
        }

        // 创建列表
        Emit(OpCode.NewList, node.Value.Count);
        return null;
    }

    /// <summary>
    /// 逐个生成集合元素并追加到目标列表局部变量；展开元素走运行期追加辅助。
    /// </summary>
    private void EmitSpreadElements(IReadOnlyList<LangExpression> elements, int listLocalIndex)
    {
        foreach (var element in elements)
        {
            Emit(OpCode.LoadLocal, listLocalIndex);
            if (element is SpreadElementExpression spread)
            {
                spread.Expression.Accept(this);
                Emit(OpCode.CallNative, new object[] { 2, "__spread_append" });
            }
            else
            {
                element.Accept(this);
                Emit(OpCode.CallNative, new object[] { 2, "__list_append" });
            }

            Emit(OpCode.Pop);
        }
    }

    public Instruction? VisitSpreadElementExpression(SpreadElementExpression node) =>
        throw new InvalidOperationError(node, "展开元素 '...' 只能出现在数组或列表字面量中");

    private void EmitRawCallArguments(IReadOnlyList<LangExpression> args)
    {
        foreach (var arg in args)
        {
            if (arg is SpreadElementExpression spread)
                spread.Expression.Accept(this);
            else
                arg.Accept(this);
        }
    }

    private static string BuildSpreadFlags(IReadOnlyList<LangExpression> args) =>
        string.Concat(args.Select(arg => arg is SpreadElementExpression ? '1' : '0'));

    private void EmitCallSpreadArguments(IReadOnlyList<LangExpression> args, IReadOnlyList<NamedArgument>? namedArgs,
        string funcName, int functionIndex, bool dynamicKind)
    {
        EmitRawCallArguments(args);
        var named = namedArgs ?? Array.Empty<NamedArgument>();
        foreach (var namedArg in named)
            namedArg.Value.Accept(this);
        var namedNames = named.Count > 0 ? named.Select(na => na.Name).ToArray() : Array.Empty<string>();
        Emit(OpCode.CallSpread, new object[]
        {
            dynamicKind ? 1 : 0, args.Count, named.Count, funcName, namedNames,
            dynamicKind ? -1 : functionIndex, BuildSpreadFlags(args)
        });
    }

    public Instruction? VisitDictionaryLangValue(DictionaryLangValue node)
    {
        MarkPosition(node);
        // 生成所有键值对的代码
        foreach (var tuple in node.Tuples)
        {
            // 访问元组，会生成键和值的代码
            tuple.Accept(this);
        }

        // 创建字典，参数是键值对的数量
        Emit(OpCode.NewDict, node.Tuples.Count);
        return null;
    }

    public Instruction? VisitTupleLangValue(TupleLangValue node)
    {
        MarkPosition(node);
        // 生成所有元素的代码
        foreach (var element in node.Elements)
        {
            element.Accept(this);
        }

        // 创建元组，参数是元素数量
        Emit(OpCode.NewTuple, node.Elements.Count);
        var fieldNames = node.GetFieldNames();
        if (fieldNames is not null)
        {
            Emit(OpCode.Dup);
            Emit(OpCode.SetField, "\u0003" + string.Join(",", fieldNames.Select(n => n ?? string.Empty)));
        }
        return null;
    }

    // ===== 其他值类型 - 默认实现 =====
    // 说明：这些节点在字节码模式下没有对应实现。此处必须显式报错而不是静默返回 null——
    // 静默返回会让表达式不产出任何字节码，栈随之失衡，最终在无关指令处抛出
    // "Stack empty" 之类的错误，报出的原因和位置都与真实问题无关。

    public Instruction? VisitAnyLangValue(AnyLangValue node) =>
        throw new VmUnsupportedError(node, "类实例值参与表达式求值");

    public Instruction? VisitAsyncGeneratorLangValue(AsyncGeneratorLangValue node) =>
        throw new VmUnsupportedError(node, "异步生成器值");

    public Instruction? VisitAsyncStreamLangValue(AsyncStreamLangValue node) =>
        throw new VmUnsupportedError(node, "异步流值");

    public Instruction? VisitAsyncSequenceLangValue(AsyncSequenceLangValue node) =>
        throw new VmUnsupportedError(node, "异步序列值");

    public Instruction? VisitCancellationTokenLangValue(CancellationTokenLangValue node) =>
        throw new VmUnsupportedError(node, "CancellationToken");

    public Instruction? VisitCancellationTokenSourceLangValue(CancellationTokenSourceLangValue node) =>
        throw new VmUnsupportedError(node, "CancellationTokenSource");

    public Instruction? VisitErrorLangValue(ErrorLangValue node) =>
        throw new VmUnsupportedError(node, "错误值（ErrorValue）");

    public Instruction? VisitGeneratorLangValue(GeneratorLangValue node) =>
        throw new VmUnsupportedError(node, "生成器值");
    public Instruction? VisitInstance(Instance node)
    {
        MarkPosition(node);
        // Instance 是函数调用表达式 a(b, c)
        string funcName = node.Id.IdName;
        int positionalCount = node.Ids.Count;
        int namedCount = node.NamedArgs!?.Count ?? 0;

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
                    foreach (var namedArg in node.NamedArgs!)
                        namedArg.Value.Accept(this);
                    var spreadNamedNames = namedCount > 0
                        ? node.NamedArgs!.Select(na => na.Name).ToArray()
                        : Array.Empty<string>();
                    Emit(OpCode.CallSpread, new object[]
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
                        foreach (var namedArg in node.NamedArgs!)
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
                        var namedArgNames = node.NamedArgs!.Select(na => na.Name).ToArray();
                        Emit(OpCode.CallMethod, new object[] { totalArgCount, constructorName, namedArgNames });
                    }
                    else
                    {
                        Emit(OpCode.CallMethod, new object[] { totalArgCount, constructorName });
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
                        foreach (var namedArg in node.NamedArgs!)
                            namedArg.Value.Accept(this);
                    }
                    var spreadNamedNames = namedCount > 0
                        ? node.NamedArgs!.Select(na => na.Name).ToArray()
                        : Array.Empty<string>();
                    Emit(OpCode.CallSpread, new object[]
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
                        foreach (var namedArg in node.NamedArgs!)
                        {
                            namedArg.Value.Accept(this);
                        }

                        var namedArgNames = node.NamedArgs!.Select(na => na.Name).ToArray();
                        Emit(OpCode.CallMethod,
                            new object[] { positionalCount + namedCount + 1, funcName, namedArgNames });
                    }
                    else
                    {
                        Emit(OpCode.CallMethod, new object[] { positionalCount + 1, funcName });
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
                        foreach (var namedArg in node.NamedArgs!)
                        {
                            namedArg.Value.Accept(this);
                        }
                    }

                    // 3. 使用 CallDynamic 指令调用
                    int totalArgCount = positionalCount + namedCount;
                    Emit(OpCode.CallDynamic, totalArgCount);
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
                        node.Ids[0], node.Ids.Skip(1).ToList(), node.Position)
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
                    foreach (var namedArg in node.NamedArgs!)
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
                        var namedArgNames = node.NamedArgs!.Select(na => na.Name).ToArray();
                        Emit(OpCode.CallNative, new object[] { positionalCount, namedCount, funcName, namedArgNames });
                    }
                    else
                    {
                        // 无命名参数: [argCount, funcName]
                        Emit(OpCode.CallNative, new object[] { positionalCount, funcName });
                    }
                }
                // 检查是否是生成器函数（包括异步生成器）
                // 注意：生成器函数调用不执行函数体，而是创建生成器对象
                else if (targetFunction?.IsGenerator ?? _compiler.IsGeneratorFunction(funcName))
                {
                    if (namedCount > 0)
                    {
                        var namedArgNames = node.NamedArgs!.Select(na => na.Name).ToArray();
                        if (hasFunctionIndex)
                        {
                            Emit(OpCode.Call, new object[] { positionalCount, namedCount, funcName, namedArgNames, funcIndex });
                        }
                        else
                        {
                            Emit(OpCode.Call, new object[] { positionalCount, namedCount, funcName, namedArgNames });
                        }
                    }
                    else
                    {
                        if (hasFunctionIndex)
                        {
                            Emit(OpCode.Call, new object[] { positionalCount, funcName, funcIndex });
                        }
                        else
                        {
                            Emit(OpCode.Call, new object[] { positionalCount, funcName });
                        }
                    }
                }
                // 检查是否是异步函数（非生成器）
                else if (targetFunction?.IsAsync ?? _compiler.IsAsyncFunction(funcName))
                {
                    if (namedCount > 0)
                    {
                        // 有命名参数: [positionalCount, namedCount, funcName, namedArgNames[]]
                        var namedArgNames = node.NamedArgs!.Select(na => na.Name).ToArray();
                        Emit(OpCode.CallAsync, new object[] { positionalCount, namedCount, funcName, namedArgNames });
                    }
                    else
                    {
                        if (hasFunctionIndex)
                        {
                            Emit(OpCode.CallAsync, new object[] { positionalCount, funcName, funcIndex });
                        }
                        else
                        {
                            Emit(OpCode.CallAsync, new object[] { positionalCount, funcName });
                        }
                    }
                }
                else
                {
                    if (namedCount > 0)
                    {
                        var namedArgNames = node.NamedArgs!.Select(na => na.Name).ToArray();
                        if (hasFunctionIndex)
                        {
                            Emit(OpCode.Call, new object[] { positionalCount, namedCount, funcName, namedArgNames, funcIndex });
                        }
                        else
                        {
                            Emit(OpCode.Call, new object[] { positionalCount, namedCount, funcName, namedArgNames });
                        }
                    }
                    else
                    {
                        if (hasFunctionIndex)
                        {
                            Emit(OpCode.Call, new object[] { positionalCount, funcName, funcIndex });
                        }
                        else
                        {
                            Emit(OpCode.Call, new object[] { positionalCount, funcName });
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

    /// <summary>
    /// 生成列表推导式中一层 for 子句的字节码
    /// </summary>
    /// <param name="level">当前层节点</param>
    /// <param name="resultLocalIndex">收集结果的列表所在局部变量下标</param>
    /// <param name="depth">嵌套深度，仅用于生成唯一的临时变量名</param>
    private void EmitComprehensionLevel(ListComprehension level, int resultLocalIndex, int depth)
    {
        int iteratorLocalIndex = _compiler.AllocateLocal($"<comprehension_iterator_{GetCurrentPosition()}_{depth}>");

        // 求值可迭代对象并取出迭代器
        level.Iterable.Accept(this);
        Emit(OpCode.GetIterator);
        Emit(OpCode.StoreLocal, iteratorLocalIndex);

        int loopStart = GetCurrentPosition();

        // 迭代器在循环开始时压栈，跳出循环时弹出，与 for-in 的栈约定保持一致
        Emit(OpCode.LoadLocal, iteratorLocalIndex);
        Emit(OpCode.IteratorMoveNext);
        int jumpIfNoMore = GetCurrentPosition();
        Emit(OpCode.JumpIfFalse, -1);

        // IteratorCurrent / IteratorMoveNext 都只做 Peek，取完当前元素后需要手动弹出迭代器
        Emit(OpCode.IteratorCurrent);

        var varName = level.Variable.IdName;
        if (_compiler.IsLocalVariable(varName))
        {
            Emit(OpCode.StoreLocal, _compiler.GetLocalIndex(varName));
        }
        else
        {
            Emit(OpCode.StoreLocal, _compiler.DeclareLocalVariable(varName));
        }

        Emit(OpCode.Pop);

        // 条件筛选
        int jumpIfConditionFalse = -1;
        if (level.Condition is not null)
        {
            level.Condition.Accept(this);
            jumpIfConditionFalse = GetCurrentPosition();
            Emit(OpCode.JumpIfFalse, -1);
        }

        var nestedLoops = level.NestedLoops;
        if (nestedLoops is { Count: > 0 })
        {
            // 还有后续 for 子句，继续向下嵌套
            foreach (var nested in nestedLoops)
            {
                EmitComprehensionLevel(nested, resultLocalIndex, depth + 1);
            }
        }
        else
        {
            // 最内层：求值元素表达式并追加到结果列表。
            // CallNative 按约定无条件压回返回值（__list_append 返回 null），
            // 这里是语句位置，净增必须为 0，否则每轮迭代都在栈上留下残值（R11/R12）。
            Emit(OpCode.LoadLocal, resultLocalIndex);
            level.Expression.Accept(this);
            Emit(OpCode.CallNative, new object[] { 2, "__list_append" });
            Emit(OpCode.Pop);
        }

        // 本轮结束：条件不满足时直接跳到循环末尾
        int continueTarget = GetCurrentPosition();
        if (jumpIfConditionFalse >= 0)
        {
            PatchJump(jumpIfConditionFalse, continueTarget);
        }

        Emit(OpCode.Jump, loopStart);

        int loopEnd = GetCurrentPosition();
        PatchJump(jumpIfNoMore, loopEnd);

        // 跳出循环时栈上还留着迭代器
        Emit(OpCode.Pop);

        _compiler.FreeLocal(iteratorLocalIndex);
    }
    /// <summary>
    /// 访问惰性推导式节点（字节码）：外层来源立即求值，其余回调编译为闭包。
    /// </summary>
    public Instruction? VisitLazyComprehension(LazyComprehension node)
    {
        MarkPosition(node);
        var loops = node.Flatten();

        // 1. 外层来源立即求值
        node.Iterable.Accept(this);

        // 2. 层数
        Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(loops.Count));

        // 3. 每层：来源提供者（第 0 层占位 null）+ 筛选条件（可空）
        for (var i = 0; i < loops.Count; i++)
        {
            if (i > 0)
            {
                EmitLazyCallback(loops[i].Iterable, loops, i);
            }
            else
            {
                Emit(OpCode.LoadNull);
            }

            if (loops[i].Condition is not null)
            {
                EmitLazyCallback(loops[i].Condition!, loops, i + 1);
            }
            else
            {
                Emit(OpCode.LoadNull);
            }
        }

        // 4. 投影
        EmitLazyCallback(node.Expression, loops, loops.Count);

        Emit(OpCode.CallNative, new object[] { 2 + loops.Count * 2 + 1, "__lazy_comprehension" });
        return null;
    }

    /// <summary>
    /// 惰性序列语言值是解释器侧的运行时值，字节码模式不直接求值该节点。
    /// </summary>
    public Instruction? VisitLazySequenceLangValue(LazySequenceLangValue node) =>
        throw new VmUnsupportedError(node, "惰性序列值");

    private void EmitLazyCallback(LangExpression expression, List<LazyComprehension> loops, int parameterCount)
    {
        var parameters = new List<LangId>(parameterCount);
        for (var i = 0; i < parameterCount; i++)
        {
            parameters.Add(new LangId(loops[i].Variable.IdName));
        }

        var body = new BlockStatement([new ReturnStatement(expression, expression.Position)]);
        var lambda = new LambdaExpression(null, parameters, body, false, expression.Position);
        lambda.Accept(this);
    }

    /// <summary>
    /// 方法重载列表是编译期的元数据集合，本身不是可求值的表达式，因此不产出字节码。
    /// 这里返回 null 是设计如此（与 CompilerVisitor 的处理一致），并非未实现的桩。
    /// </summary>
    public Instruction? VisitMethodOverloadList(MethodOverloadList node) => null;
    public Instruction? VisitNestedIndexAccess(NestedIndexAccess node)
    {
        MarkPosition(node);
        if (node.IsSafe)
        {
            EmitSafeIndexAccess(node.BaseExpression, node.NestedIndex);
            return null;
        }

        // 访问基础表达式 (例如 array[index1] 或更深的嵌套)
        node.BaseExpression.Accept(this);

        // 访问嵌套索引 (例如 index2)
        node.NestedIndex.Accept(this);

        // 发出GetIndex指令来执行嵌套索引访问
        Emit(OpCode.GetIndex);

        return null;
    }
    public Instruction? VisitNestedSliceAccess(NestedSliceAccess node)
    {
        MarkPosition(node);
        // 访问基础表达式
        node.BaseExpression.Accept(this);

        // 访问切片起始索引
        node.SliceStart.Accept(this);

        // 访问切片结束索引(如果有)
        if (node.SliceEnd != null)
        {
            node.SliceEnd.Accept(this);
        }
        else
        {
            // 如果没有结束索引,使用int.MaxValue表示到末尾
            int constIndex = _compiler.ConstantPool.AddConstant(int.MaxValue);
            Emit(OpCode.LoadConst, constIndex);
        }

        // 访问切片步长(如果有)
        if (node.SliceStep != null)
        {
            node.SliceStep.Accept(this);
        }
        else
        {
            // 如果没有步长,默认为1
            int constIndex = _compiler.ConstantPool.AddConstant(1);
            Emit(OpCode.LoadConst, constIndex);
        }

        // 发出Slice指令
        Emit(OpCode.Slice);

        return null;
    }
    public Instruction? VisitRangeLangValue(RangeLangValue node)
    {
        MarkPosition(node);
        if (node.Start is not null)
            node.Start.Accept(this);
        else
            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(0));

        if (node.End is not null)
            node.End.Accept(this);
        else
            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(0));

        node.Step?.Accept(this);
        Emit(node.IncludeStart ? OpCode.LoadTrue : OpCode.LoadFalse);
        Emit(node.IncludeEnd ? OpCode.LoadTrue : OpCode.LoadFalse);

        // 无操作数的旧指令仍从栈弹出四项，显式步长使用第五项。
        Emit(OpCode.NewRange, node.Step is null ? null : true);

        return null;
    }
    public Instruction? VisitSliceLangValue(SliceLangValue node)
    {
        MarkPosition(node);
        // 访问集合变量
        node.Id.Accept(this);

        // 访问起始索引(如果有)
        if (node.Start != null)
        {
            node.Start.Accept(this);
        }
        else
        {
            // 省略起始索引：null 交给 Slice 指令按步长方向补默认值（反向切片为 length-1）
            Emit(OpCode.LoadNull);
        }

        // 访问结束索引(如果有)
        if (node.End != null)
        {
            node.End.Accept(this);
        }
        else
        {
            // 省略结束索引：null 交给 Slice 指令按步长方向补默认值（反向切片为 -1）
            Emit(OpCode.LoadNull);
        }

        // 访问步长(如果有)
        if (node.Step != null)
        {
            node.Step.Accept(this);
        }
        else
        {
            // 默认步长为1
            int constIndex = _compiler.ConstantPool.AddConstant(1);
            Emit(OpCode.LoadConst, constIndex);
        }

        // 发出Slice指令
        Emit(OpCode.Slice);

        return null;
    }
    public Instruction? VisitStringTemplateValue(StringTemplateValue node)
    {
        MarkPosition(node);
        // 字符串模板: $"Hello {name}, you are {age} years old"
        // 策略: 将所有表达式结果压入栈，创建数组，然后调用string.Concat

        var expressionList = node.ExpressionList;

        if (expressionList.Count == 0)
        {
            // 空模板,返回空字符串
            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(""));
            return null;
        }

        // 1. 遍历所有表达式,将结果压入栈；带 D6 格式/对齐的片段先经共享格式器转为字符串
        for (var i = 0; i < expressionList.Count; i++)
        {
            var expr = expressionList[i];
            expr.Accept(this);
            var spec = i < node.FormatSpecs.Count ? node.FormatSpecs[i] : null;
            if (spec is { HasFormatting: true })
            {
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(spec.Format ?? string.Empty));
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(spec.Alignment ?? int.MinValue));
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(spec.Position.Line));
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(spec.Position.Column));
                Emit(OpCode.CallNative, new object[] { 5, "__template_format" });
            }
        }

        // 2. 创建对象数组: NewArray指令 (会从栈中弹出 expressionList.Count 个元素)
        Emit(OpCode.NewArray, expressionList.Count);

        // 3. 调用string.Concat(object[])方法
        var concatMethodName = "System.String::Concat";
        Emit(OpCode.CallNative, new object[] { 1, concatMethodName });

        return null;
    }
    public Instruction? VisitSuperExpression(SuperExpression node)
    {
        MarkPosition(node);
        // 加载 super 引用（实际上是加载当前实例 this）
        // LoadSuper 指令会将当前实例压栈，并标记为 super 上下文
        Emit(OpCode.LoadSuper);
        return null;
    }

    public Instruction? VisitThisExpression(ThisExpression node)
    {
        MarkPosition(node);
        // 加载 this 引用
        // LoadThis 指令会将当前实例压栈
        Emit(OpCode.LoadThis);
        return null;
    }

    public Instruction? VisitDslExpression(DslExpression node)
    {
        MarkPosition(node);
        var sourceFile = node.BodyPosition.FileName ?? _compiler.SourceFilePath ?? "";
        Emit(OpCode.DslExecute, new object?[]
        {
            node.DslId,
            node.Body,
            sourceFile,
            node.BodyPosition.Line,
            node.BodyPosition.Column
        });
        return null;
    }

    public Instruction VisitSuperProxy(SuperProxy node)
    {
        // SuperProxy 在字节码模式中不应该直接访问
        // 它应该通过 super.method() 或 super.field 的形式使用
        throw new NotSupportedException("SuperProxy 不应该在字节码模式中直接访问");
    }
    // 以下静态类在解释器模式下由 LangInterpreter 注册为全局对象，字节码模式尚未提供对应实现，
    // 详见 Docs/MODE_SUPPORT.md 的支持矩阵。这里显式报错以指明真实原因。

    public Instruction? VisitTaskClassLangValue(TaskClassLangValue node) =>
        throw new VmUnsupportedError(node, "Task 静态 API（Task.Delay / Task.WhenAll / Task.WhenAny）");

    public Instruction? VisitTaskCompletionSourceLangValue(TaskCompletionSourceLangValue node) =>
        throw new VmUnsupportedError(node, "TaskCompletionSource");

    public Instruction? VisitTaskFactoryClassLangValue(TaskFactoryClassLangValue node) =>
        throw new VmUnsupportedError(node, "TaskFactory");

    public Instruction? VisitTaskFactoryStaticMethodWrapper(TaskFactoryStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "TaskFactory 静态方法");

    public Instruction? VisitTaskLangValue(TaskLangValue node) =>
        throw new VmUnsupportedError(node, "Task 实例");

    public Instruction? VisitDateTimeLangValue(DateTimeLangValue node) =>
        throw new VmUnsupportedError(node, "DateTime 实例");
    public Instruction? VisitTimeSpanLangValue(TimeSpanLangValue node) =>
        throw new VmUnsupportedError(node, "TimeSpan 实例");
    public Instruction? VisitDateTimeClassLangValue(DateTimeClassLangValue node) =>
        throw new VmUnsupportedError(node, "DateTime 静态 API");
    public Instruction? VisitTimeSpanClassLangValue(TimeSpanClassLangValue node) =>
        throw new VmUnsupportedError(node, "TimeSpan 静态 API");

    public Instruction? VisitTaskSchedulerClassLangValue(TaskSchedulerClassLangValue node) =>
        throw new VmUnsupportedError(node, "TaskScheduler");

    public Instruction? VisitTaskSchedulerLangValue(TaskSchedulerLangValue node) =>
        throw new VmUnsupportedError(node, "TaskScheduler 实例");

    public Instruction? VisitTaskStaticMethodWrapper(TaskStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "Task 静态方法");

    public Instruction? VisitThreadClassLangValue(ThreadClassLangValue node) =>
        throw new VmUnsupportedError(node, "Thread 静态 API（Thread.Sleep / Thread.CurrentThread）");

    public Instruction? VisitThreadLangValue(ThreadLangValue node) =>
        throw new VmUnsupportedError(node, "Thread 实例");

    public Instruction? VisitThreadStaticMethodWrapper(ThreadStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "Thread 静态方法");

    public Instruction? VisitTypeLangValue(TypeLangValue node) =>
        throw new VmUnsupportedError(node, "Type 类型对象");

    public Instruction? VisitAssertClassLangValue(AssertClassLangValue node) =>
        throw new VmUnsupportedError(node, "Assert 断言 API（Assert.Equal 等）");

    public Instruction? VisitTestRunnerClassLangValue(TestRunnerClassLangValue node) =>
        throw new VmUnsupportedError(node, "TestRunner API");

    public Instruction? VisitMockLibClassLangValue(MockLibClassLangValue node) =>
        throw new VmUnsupportedError(node, "Mock API");
    public Instruction? VisitEnumLangValue(EnumLangValue node)
    {
        MarkPosition(node);
        // 枚举值在字节码模式下加载其整数值
        Emit(OpCode.LoadConst, node.Value);
        return null;
    }
    public Instruction? VisitAssertStaticMethodWrapper(AssertStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "Assert 静态方法");

    public Instruction? VisitMockObjectLangValue(MockObjectLangValue node) =>
        throw new VmUnsupportedError(node, "Mock 对象");

    public Instruction? VisitMockLibStaticMethodWrapper(MockLibStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "Mock 静态方法");

    public Instruction? VisitTestRunnerStaticMethodWrapper(TestRunnerStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "TestRunner 静态方法");

    public Instruction? VisitLockedVariableLangValue(LockedVariableLangValue node) =>
        throw new VmUnsupportedError(node, "锁变量（lock）");

    /// <summary>
    /// 生成唯一的 lambda 函数名；在类方法体内编译时带类名前缀。
    /// </summary>
    /// <remarks>
    /// 运行期按函数名的 <c>类名.</c> 前缀判断成员访问权限，方法体里的 lambda 在词法上属于
    /// 该类的成员，因此必须带上同一个前缀，否则写回 private 成员会被判为越权访问。
    /// </remarks>
    private string BuildLambdaName()
    {
        var lambdaName = $"<lambda_{Guid.NewGuid():N}>";
        return _compiler.CurrentClassName is { } className ? $"{className}.{lambdaName}" : lambdaName;
    }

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
                    paramTypes[i] = expectedParamTypes[i]!;
                }
            }
        }
        var discardParameters = ComputeDiscardParameters(node);

        var defaultValues = new List<object?>();
        int paramsIndex = -1;

        if (node.Ids != null)
        {
            for (int i = 0; i < node.Ids.Count; i++)
            {
                var param = node.Ids[i];
                if (param.IsParams) paramsIndex = i;

                defaultValues.Add(EvaluateParameterDefaultValue(param.DefaultValue));
            }
        }

        // 3. 分析捕获的变量，并拦截无法支持的写回（全局变量计入捕获，沿用既有行为）
        var actualCapturedVars = AnalyzeClosureCaptures(node.BlockStatement, paramNames);

        // 4. 提取返回类型
        string returnType = node.Id?.AssumptionType ?? "";

        // 5. 编译 Lambda 函数体，传递捕获的变量列表和返回类型
        _compiler.CompileFunction(lambdaName, paramNames, paramTypes, defaultValues, node.BlockStatement, paramsIndex, actualCapturedVars, returnType, discardParameters, node.Position);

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
            ? ids.Select(id => id.IdName == "_").ToList()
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
        BlockStatement body, List<string> paramNames)
    {
        var analyzer = new ClosureCaptureAnalyzer();
        var capturedVars = analyzer.AnalyzeCaptures(body, paramNames);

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
        // 本层自己声明的局部变量由本层直接提供，不算捕获。
        var ownLocals = new HashSet<string>(analyzer.AssignedVariables, StringComparer.Ordinal);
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
        var defaultValues = new List<object?>();
        int paramsIndex = -1;

        if (node.Ids != null)
        {
            for (int i = 0; i < node.Ids.Count; i++)
            {
                var param = node.Ids[i];
                if (param.IsParams)
                {
                    paramsIndex = i;
                }

                defaultValues.Add(EvaluateParameterDefaultValue(param.DefaultValue));
            }
        }

        var returnType = node.Id?.AssumptionType ?? "";
        var actualCapturedVars = AnalyzeClosureCaptures(node.BlockStatement, paramNames);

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
            node.Position);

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
