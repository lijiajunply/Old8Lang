using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Helpers.CallDispatch.</summary>
public partial class VirtualMachine
{

    /// <summary>
    /// 命名参数全局函数没有匹配到任何重载时，若某个参数名不属于任何重载，
    /// 报参数名错误而不是笼统的「方法未找到」。
    /// </summary>
    private static void ThrowIfUnknownNamedGlobalArgument(
        string name,
        string[] namedArgNames,
        SourcePosition position)
    {
        var group = GlobalFunctionRegistry.Instance.GetOverloadGroup(name);
        if (group is null)
        {
            return;
        }

        var knownNames = new HashSet<string>(
            group.Overloads
                .Where(overload => overload.ParameterNames is { Length: > 0 })
                .SelectMany(overload => overload.ParameterNames!),
            StringComparer.Ordinal);
        if (knownNames.Count == 0)
        {
            return;
        }

        foreach (var argumentName in namedArgNames)
        {
            if (!knownNames.Contains(argumentName))
            {
                throw new ArgumentError(position,
                    $"全局函数 '{name}' 没有名为 '{argumentName}' 的参数。" +
                    $"可用的参数名称: {string.Join(", ", knownNames)}");
            }
        }
    }

    private void ExecuteCallSpreadInstruction(Instruction instruction, CallFrame frame)
    {
        var operands = (object[])instruction.Operand!;
        int kind = (int)operands[0];
        int rawPositionalCount = (int)operands[1];
        int namedCount = (int)operands[2];
        string funcName = (string)operands[3];
        string[] namedArgNames = (string[])operands[4];
        int functionIndexHint = ParseFunctionIndex(operands, 5);
        string spreadFlags = (string)operands[6];

        var namedArgValues = namedCount > 0 ? PopArguments(namedCount) : [];
        var rawPositional = rawPositionalCount > 0 ? PopArguments(rawPositionalCount) : [];
        object? callable = kind is 1 or 2 or 3 ? Stack.PopObject() : null;

        var expanded = CallSpreadRuntime.ExpandObjectPositional(rawPositional, spreadFlags, GetPosition(instruction));

        if (kind == 1)
        {
            Stack.PushObject(callable);
            foreach (var value in expanded)
            {
                Stack.PushObject(value);
            }

            ExecuteCallDynamicInstruction(new Instruction(OpCode.CallDynamic, expanded.Count)
            {
                SourceFile = instruction.SourceFile,
                LineNumber = instruction.LineNumber,
                ColumnNumber = instruction.ColumnNumber
            });
            return;
        }

        if (kind is 2 or 3)
        {
            Stack.PushObject(callable);
            foreach (var value in expanded)
            {
                Stack.PushObject(value);
            }

            foreach (var value in namedArgValues)
            {
                Stack.PushObject(value);
            }

            var methodName = funcName;
            int totalArgCount = expanded.Count + namedCount + 1;
            object[] methodOperands = namedCount > 0
                ? [totalArgCount, methodName, namedArgNames]
                : [totalArgCount, methodName];
            ExecuteExceptionOperation(new Instruction(kind == 2 ? OpCode.CallMethod : OpCode.CallSuperMethod, methodOperands)
            {
                SourceFile = instruction.SourceFile,
                LineNumber = instruction.LineNumber,
                ColumnNumber = instruction.ColumnNumber
            }, frame);
            return;
        }

        foreach (var value in expanded)
        {
            Stack.PushObject(value);
        }

        foreach (var value in namedArgValues)
        {
            Stack.PushObject(value);
        }

        object[] callOperands = namedCount > 0
            ? functionIndexHint >= 0
                ? [expanded.Count, namedCount, funcName, namedArgNames, functionIndexHint]
                : [expanded.Count, namedCount, funcName, namedArgNames]
            : functionIndexHint >= 0
                ? [expanded.Count, funcName, functionIndexHint]
                : [expanded.Count, funcName];
        var synthetic = new Instruction(OpCode.Call, callOperands)
        {
            SourceFile = instruction.SourceFile,
            LineNumber = instruction.LineNumber,
            ColumnNumber = instruction.ColumnNumber
        };
        ExecuteCallInstruction(synthetic, frame);
    }

    private void ExecuteCallDynamicInstruction(Instruction instruction)
    {
        int argCount = instruction.IntOperand;

        // 零分配快速路径：纯位置调用普通闭包/函数时，直接从类型化栈弹出 VmValue 写入池化 Locals，
        // 避免每次调用分配 new object?[argCount] 并避免基础类型装箱。
        if (Stack.Count > argCount)
        {
            var peekFunc = Stack.PeekAt(argCount);
            if (peekFunc.Kind == VmValueKind.Object)
            {
                if (peekFunc.ObjectRef is ClosureValue fastClosure &&
                    CanUseDynamicFastPath(fastClosure.Function, argCount, out var fastClosureKinds))
                {
                    var funcMeta = fastClosure.Function;
                    var stackBaseline = Math.Max(0, Stack.Count - argCount - 1);
                    var locals = RentLocalsBuffer(funcMeta.LocalCount);
                    var fastFrame = RentCallFrame(funcMeta, locals, funcMeta.LocalCount, usesPooledLocals: funcMeta.LocalCount > 0);
                    var fastPool = ResolveConstantPool(funcMeta, fastClosure.ConstantPool);
                    fastFrame.ClosureEnvironment = fastClosure.CapturedVariables;
                    fastFrame.ConstantPool = fastPool;
                    fastFrame.DefiningFile = ResolveFunctionBytecodeFile(funcMeta, fastPool);

                    try
                    {
                        BindPositionalFastArguments(funcMeta, fastClosureKinds, argCount,
                            instruction, Stack, fastFrame.Locals);
                    }
                    catch
                    {
                        ReturnLocalsBuffer(fastFrame);
                        ReturnCallFrame(fastFrame);
                        while (Stack.Count > stackBaseline)
                            Stack.PopDiscard();
                        throw;
                    }

                    Stack.PopDiscard(); // 弹出闭包对象
                    ExecuteFrame(fastFrame);
                    return;
                }

                if (peekFunc.ObjectRef is FunctionMetadata fastFunc &&
                    CanUseDynamicFastPath(fastFunc, argCount, out var fastFuncKinds))
                {
                    var stackBaseline = Math.Max(0, Stack.Count - argCount - 1);
                    var locals = RentLocalsBuffer(fastFunc.LocalCount);
                    var fastFrame = RentCallFrame(fastFunc, locals, fastFunc.LocalCount, usesPooledLocals: fastFunc.LocalCount > 0);
                    var fastPool = ResolveConstantPool(fastFunc, null);
                    fastFrame.ConstantPool = fastPool;
                    fastFrame.DefiningFile = ResolveFunctionBytecodeFile(fastFunc, fastPool);

                    try
                    {
                        BindPositionalFastArguments(fastFunc, fastFuncKinds, argCount,
                            instruction, Stack, fastFrame.Locals);
                    }
                    catch
                    {
                        ReturnLocalsBuffer(fastFrame);
                        ReturnCallFrame(fastFrame);
                        while (Stack.Count > stackBaseline)
                            Stack.PopDiscard();
                        throw;
                    }

                    Stack.PopDiscard(); // 弹出函数对象
                    ExecuteFrame(fastFrame);
                    return;
                }
            }
        }

        var args = PopArguments(argCount);
        var funcObj = Stack.PopObject();

        // 静态类方法被当作函数值保存后调用（f <- Task.Delay; await f(10)）
        if (funcObj is VmStaticMethodValue staticMethod)
        {
            Stack.PushObject(CallNativeFunction(staticMethod.QualifiedName, args, instruction));
            return;
        }

        if (funcObj is ClosureValue closure)
        {
            ValidateParameterTypes(closure.Function, args, instruction);
            InvokeResolvedFunction(closure.Function, args, closure.CapturedVariables, closure.ConstantPool);
            return;
        }

        if (funcObj is FunctionMetadata functionMetadata)
        {
            ValidateParameterTypes(functionMetadata, args, instruction);
            InvokeResolvedFunction(functionMetadata, args, null, null);
            return;
        }

        throw new TypeError(GetPosition(instruction), $"尝试调用非函数对象: {DescribeValueType(funcObj)}");
    }

    private bool TryResolveCallableFunction(CallFrame frame, string funcName, int functionIndexHint,
        SourcePosition position, [NotNullWhen(true)] out FunctionMetadata? function, out ClosureEnvironment? closureEnvironment,
        out ConstantPool? closureConstantPool)
    {
        function = null;
        closureEnvironment = null;
        closureConstantPool = null;

        // 新协议优先：函数索引命中时快速直达
        //
        // 两类函数例外，必须走下面的绑定查找：
        // 1. 带装饰器的函数：装饰器在运行期把包装后的函数写回同名全局变量，
        //    函数体本身已经不是调用该名字时应该执行的东西。若按索引直达，
        //    装饰器会被静默绕过（@twice 包装的 inc(10) 得到 11）。
        // 2. 捕获了外层局部变量的嵌套具名函数：捕获值按值快照存在声明的那个
        //    ClosureValue 里，索引快捷路径给出的裸 FunctionMetadata 不带环境，
        //    函数体里对被捕获变量的读取会退化成查全局表并报「名称未定义」。
        var isDecoratedFunction = false;
        var hasNonCallableGlobalBinding = false;
        var globalIsSameNamedFunction = false;
        // 同名函数被重新赋值为另一个可调用值（例如 lambda 或别的具名函数）后，
        // 全局绑定才是调用该名字时应执行的目标，不能被原函数索引快捷路径绕过。
        if (TryGetGlobalValue(funcName, out var reboundValue))
        {
            if (reboundValue is FunctionMetadata reboundFunction)
            {
                if (!string.Equals(reboundFunction.Name, funcName, StringComparison.Ordinal))
                {
                    function = reboundFunction;
                    return true;
                }

                globalIsSameNamedFunction = true;
            }
            else if (reboundValue is ClosureValue reboundClosure)
            {
                function = reboundClosure.Function;
                closureEnvironment = reboundClosure.CapturedVariables;
                closureConstantPool = reboundClosure.ConstantPool;
                return true;
            }
            else if (reboundValue is not (ClassMetadata or AST.Expression.AnyValues.EnumTemplate or
                         AST.Expression.Intermediates.NativeAnyLangValue or FuncLangValue or
                         AsyncFuncLangValue or VmStaticMethodValue))
            {
                hasNonCallableGlobalBinding = true;
            }
        }

        FunctionMetadata? hintedFunction = null;
        if (functionIndexHint >= 0 && functionIndexHint < _bytecodeFile.Functions.Count)
        {
            var indexedFunction = _bytecodeFile.Functions[functionIndexHint];
            if (indexedFunction.Name == funcName)
            {
                hintedFunction = indexedFunction;
                isDecoratedFunction = indexedFunction.IsDecorated;
                if (!hasNonCallableGlobalBinding &&
                    !indexedFunction.IsDecorated &&
                    (!indexedFunction.IsNameRebound || globalIsSameNamedFunction) &&
                    !indexedFunction.NeedsClosureEnvironment)
                {
                    function = indexedFunction;
                    return true;
                }
            }
        }

        if (frame.ClosureEnvironment != null && frame.ClosureEnvironment.TryGetValue(funcName, out var closureFunc))
        {
            if (closureFunc is FunctionMetadata closureFunction)
            {
                function = closureFunction;
                return true;
            }

            if (closureFunc is ClosureValue closureValue)
            {
                function = closureValue.Function;
                closureEnvironment = closureValue.CapturedVariables;
                closureConstantPool = closureValue.ConstantPool;
                return true;
            }
        }

        if (TryGetGlobalValue(funcName, out var funcObj))
        {
            if (funcObj is FunctionMetadata globalFunction)
            {
                function = globalFunction;
                return true;
            }

            if (funcObj is ClosureValue globalClosure)
            {
                function = globalClosure.Function;
                closureEnvironment = globalClosure.CapturedVariables;
                closureConstantPool = globalClosure.ConstantPool;
                return true;
            }

            // 带装饰器的函数，其全局绑定就是调用该名字时该执行的东西。
            // 绑定不是函数说明装饰器写错了（例如返回了 123），此时若继续往下退回
            // 原函数，用户只会看到装饰器“不生效”，拿不到任何提示。
            if (isDecoratedFunction)
            {
                throw new TypeError(position,
                    $"装饰器返回值不是函数，无法调用 '{funcName}'（实际类型: {DescribeValueType(funcObj)}）");
            }
        }

        if (hasNonCallableGlobalBinding)
        {
            // 与解释器/IL 一致：变量在函数声明之前赋值时，函数名仍可调用；
            // 函数声明之后被重新赋成不可调用值时才遮挡函数并报错。
            if (_globals.TryGetValue(funcName, out var globalSlot) &&
                TryGetPositionalFallbackFunction(funcName, hintedFunction, out var fallbackFunction) &&
                IsStoredBeforeDeclaration(globalSlot, fallbackFunction))
            {
                function = fallbackFunction;
                return true;
            }

            throw new TypeError(position,
                $"尝试调用非函数对象: {funcName}（类型: {DescribeValueType(globalSlotValueOrNull(funcName))}）");
        }

        if (_functionByName.TryGetValue(funcName, out var cachedFunction))
        {
            function = cachedFunction;
            return true;
        }

        foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
        {
            if (!TryGetModuleSymbolCached(loadedModuleName, funcName, out var symbol))
            {
                continue;
            }

            if (symbol is FunctionMetadata moduleFunction)
            {
                function = moduleFunction;
                return true;
            }

            if (symbol is ClosureValue moduleClosure)
            {
                function = moduleClosure.Function;
                closureEnvironment = moduleClosure.CapturedVariables;
                closureConstantPool = moduleClosure.ConstantPool;
                return true;
            }
        }

        return false;
    }

    private object? globalSlotValueOrNull(string name) =>
        TryGetGlobalValue(name, out var value) ? value : null;

    private bool TryGetPositionalFallbackFunction(string name, FunctionMetadata? hinted,
        out FunctionMetadata function)
    {
        if (hinted is not null && !hinted.IsDecorated)
        {
            function = hinted;
            return true;
        }

        if (_functionByName.TryGetValue(name, out var cached) && !cached.IsDecorated)
        {
            function = cached;
            return true;
        }

        function = null!;
        return false;
    }

    private static bool IsStoredBeforeDeclaration(GlobalSlot slot, FunctionMetadata function)
    {
        if (slot.LastStoreFromNested) return false;
        var declaration = function.DeclarationPosition;
        if (declaration.Line <= 0 || slot.LastStoreLine <= 0) return false;
        if (slot.LastStoreLine != declaration.Line)
            return slot.LastStoreLine < declaration.Line;
        return slot.LastStoreColumn < declaration.Column;
    }

    private bool TryResolveClassByName(string className, CallFrame? frame, [NotNullWhen(true)] out ClassMetadata? classMetadata)
    {
        var definingFile = frame is null ? null : ResolveFrameBytecodeFile(frame);
        if (definingFile is not null && !ReferenceEquals(definingFile, _bytecodeFile))
        {
            // 模块内函数构造/引用类时先按声明文件自身及其导入依赖解析，
            // 避免多个模块导出同名类时按已加载模块顺序串用身份。
            var localClass = definingFile.Classes.FirstOrDefault(candidate => candidate.Name == className);
            if (localClass is not null)
            {
                classMetadata = localClass;
                return true;
            }

            if (definingFile.Dependencies.Count > 0)
            {
                var dependency = ResolveSymbolFromDependencies(className, definingFile);
                if (dependency.Matched)
                {
                    if (dependency.Symbol is ClassMetadata dependencyClass && dependency.File is not null)
                    {
                        classMetadata = dependencyClass;
                        return true;
                    }

                    classMetadata = null;
                    return false;
                }
            }
        }

        return TryResolveClassByName(className, out classMetadata);
    }

    private bool TryResolveClassByName(string className, [NotNullWhen(true)] out ClassMetadata? classMetadata)
    {
        classMetadata = null;

        if (TryGetGlobalValue(className, out var globalValue) && globalValue is ClassMetadata globalClassMetadata)
        {
            classMetadata = globalClassMetadata;
            return true;
        }

        if (_classByName.TryGetValue(className, out var cachedClassMetadata))
        {
            classMetadata = cachedClassMetadata;
            return true;
        }

        foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
        {
            if (!TryGetModuleSymbolCached(loadedModuleName, className, out var symbol))
            {
                continue;
            }

            if (symbol is ClassMetadata moduleClassMetadata)
            {
                classMetadata = moduleClassMetadata;
                return true;
            }
        }

        return false;
    }
}
