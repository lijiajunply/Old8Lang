using System.Collections;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private void ExecuteCallMethodInstruction(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.CallMethod:
            {
                // 操作数: argCount (int), methodName (string)
                var operands = (object[])instruction.Operand!;
                int argCount = (int)operands[0];
                string methodName = (string)operands[1];

                // 零分配快速路径：无命名参数且命中 BytecodeObjectInstance 方法内联缓存时，
                // 直接从求值栈将 [this, arg1, ...] 弹入池化 CallFrame.Locals，避免两次 object?[] 分配与装箱。
                if (operands.Length == 2 &&
                    instruction.InlineCache is MethodCallInlineCache methodCache &&
                    Stack.Count >= argCount)
                {
                    var receiverVal = Stack.PeekAt(argCount - 1);
                    if (receiverVal.Kind == VmValueKind.Object &&
                        receiverVal.ObjectRef is BytecodeObjectInstance cachedObj &&
                        cachedObj.Metadata is { } cachedClassMeta)
                    {
                        var cachedEntry = LookupMethodCallInlineCache(methodCache, cachedClassMeta);
                        if (cachedEntry is { CanFastPositional: true } &&
                            cachedEntry.ExpectedArgCount == argCount &&
                            TryInvokeResolvedFunctionPositionalFastFromStack(
                                cachedEntry.Method.Function,
                                argCount,
                                cachedEntry.FastParamKinds!,
                                null,
                                cachedEntry.ModuleConstantPool,
                                instruction,
                                moduleGlobals: cachedEntry.DefiningModule?.Globals))
                        {
                            break;
                        }
                    }
                }

                // 从栈中弹出参数（逆序）
                var args = new object?[argCount - 1]; // -1 因为第一个参数是对象本身
                for (int i = args.Length - 1; i >= 0; i--)
                {
                    args[i] = Stack.PopObject();
                }

                // 命名参数的值紧跟在位置参数之后；只有标准库模块调用按名绑定，
                // 其余目标维持按位置传参（命名值不参与）。
                string[]? callNamedNames = operands.Length > 2 ? operands[2] as string[] : null;
                object?[]? callNamedValues = null;
                if (callNamedNames is { Length: > 0 } && callNamedNames.Length <= args.Length)
                {
                    callNamedValues = args[^callNamedNames.Length..];
                    args = args[..^callNamedNames.Length];
                }

                // 弹出对象
                var obj = Stack.PopObject();
                if (obj == null)
                {
                    // 与解释器/IL 一致：空引用的 ToStr() 返回 "null"，
                    // GetType() 与 TypeOf(null) 一样给出语言类型值 Null。
                    if (methodName == "ToStr" && args.Length == 0)
                    {
                        Stack.PushRef("null");
                        break;
                    }

                    if (methodName == "GetType" && args.Length == 0 &&
                        callNamedNames is null or { Length: 0 })
                    {
                        Stack.PushObject(new TypeLangValue("Null"));
                        break;
                    }

                    throw new NullReferenceError(GetPosition(instruction), methodName);
                }

                if (obj is BytecodeObjectInstance businessReceiver &&
                    BusinessErrorRuntime.IsBusinessException(businessReceiver) &&
                    BusinessErrorRuntime.IsReservedMember(methodName))
                {
                    var businessResult = LangErrorBridge.InvokeMemberOrThrow(businessReceiver, methodName, args,
                        callNamedNames, callNamedValues, GetPosition(instruction));
                    Stack.PushObject(UnwrapToVmValue(businessResult));
                    break;
                }

                if (!BusinessErrorRuntime.IsBusinessException(obj) &&
                    LangErrorBridge.GetErrorCapture(obj) is not null)
                {
                    var errorResult = LangErrorBridge.InvokeMemberOrThrow(obj, methodName, args,
                        callNamedNames, callNamedValues, GetPosition(instruction));
                    Stack.PushObject(UnwrapToVmValue(errorResult));
                    break;
                }

                // 检查是否是静态类一等值（如 t <- Task; t.Delay(10) 或 a <- Assert; a.Equal(expected: 1, actual: 1)）
                if (obj is VmStaticClassValue staticClassValue)
                {
                    if (staticClassValue.ClassName == "TaskScheduler" && methodName == "Default")
                    {
                        throw new AttributeError(GetPosition(instruction), methodName, staticClassValue.ClassName);
                    }
                    if (!VmStaticClassRegistry.TryCanonicalize(staticClassValue.ClassName, methodName, out _, out var qualifiedName))
                    {
                        throw new AttributeError(GetPosition(instruction), methodName, staticClassValue.ClassName);
                    }

                    var finalArgs = args;
                    if (callNamedNames is { Length: > 0 } && callNamedValues is not null)
                    {
                        var namedPairs = new List<(string Name, object? Value)>(callNamedNames.Length);
                        for (int i = 0; i < callNamedNames.Length; i++)
                        {
                            namedPairs.Add((callNamedNames[i], callNamedValues[i]));
                        }

                        if (!VmStaticClassRegistry.TryReorderNamedArguments(
                                qualifiedName, args, namedPairs, null, out var reordered, out var reorderError))
                        {
                            throw new ArgumentError(GetPosition(instruction), reorderError);
                        }

                        finalArgs = [.. reordered];
                    }

                    if (TryInvokeStaticClassMethod(qualifiedName, finalArgs, instruction, out var staticCallResult))
                    {
                        Stack.PushObject(staticCallResult);
                        break;
                    }

                    throw new AttributeError(GetPosition(instruction), methodName, staticClassValue.ClassName);
                }

                // 检查是否是 ClassMetadata（静态方法调用或嵌套类访问）
                if (obj is ClassMetadata staticClassMetadata)
                {
                    ExecuteStaticClassMethodCall(staticClassMetadata, methodName, args, argCount, callNamedNames, callNamedValues, instruction);
                }
                else if (obj is BytecodeObjectInstance bytecodeObj)
                {
                    ExecuteBytecodeInstanceMethodCall(bytecodeObj, methodName, args, callNamedNames, callNamedValues, argCount, operands, instruction);
                }
                // 锁定变量成员（R02）：原子操作在 Runtime 核心方法内加锁，与解释器语义一致
                else if (obj is LockedVariableLangValue lockedVar)
                {
                    Stack.PushObject(InvokeLockedVariableMember(lockedVar, methodName, args, instruction));
                }
                // 文件模块别名（import "mod" as m）：方法调用按导出符号解析后直接调用
                else if (obj is VmModuleValue moduleValue)
                {
                    if (!moduleValue.TryGetSymbol(methodName, out var moduleMember))
                    {
                        throw new AttributeError(GetPosition(instruction), methodName, moduleValue.Name);
                    }

                    switch (moduleMember)
                    {
                        case ClosureValue moduleClosure:
                            InvokeResolvedFunction(moduleClosure.Function, args,
                                moduleClosure.CapturedVariables, moduleClosure.ConstantPool);
                            break;
                        case FunctionMetadata moduleFunction:
                            InvokeResolvedFunction(moduleFunction, args, null, null);
                            break;
                        default:
                            throw new AttributeError(GetPosition(instruction), methodName, moduleValue.Name);
                    }
                }
                else
                {
                    // 原生 C# 对象或 Old8Lang 类型：先尝试内建实例方法内联缓存
                    object? result;
                    if (callNamedNames == null &&
                        obj is not AST.Expression.ModuleObjects.UnifiedModule &&
                        obj is not NativeAnyLangValue &&
                        obj is not System.Runtime.CompilerServices.ITuple &&
                        instruction.InlineCache is BuiltinMethodInlineCache builtinCache &&
                        builtinCache.OwnerId == _globalsOwnerId &&
                        builtinCache.ArgCount == args.Length &&
                        ReferenceEquals(builtinCache.ReceiverType, obj.GetType()))
                    {
                        if (builtinCache.InstanceMethod != null)
                        {
                            try { result = builtinCache.InstanceMethod.ExecuteInVM(obj, args); }
                            catch (OverflowError error) when (methodName is "Sum" or "sum" && error.Position.Line <= 0 && error.OriginalMessage == "数值溢出: 整数求和")
                            {
                                throw new OverflowError(GetPosition(instruction), "整数求和");
                            }
                        }
                        else
                        {
                            result = GetReflectedPropertyValue(builtinCache.Property!, obj);
                        }
                    }
                    else
                    {
                        result = InvokeTypeMethod(obj, methodName, args, callNamedNames, callNamedValues,
                            GetPosition(instruction));

                        // 仅当无命名参数、非模块/元组且无 VM 扩展方法覆盖时填充内联缓存
                        if (callNamedNames == null &&
                            obj is not AST.Expression.ModuleObjects.UnifiedModule &&
                            obj is not NativeAnyLangValue &&
                            obj is not System.Runtime.CompilerServices.ITuple &&
                            !(methodName == "Sqrt" && args.Length == 0 && obj is double or int or long or float or decimal))
                        {
                            var receiverType = obj.GetType();
                            if (TryGetVmExtensionMethod(receiverType, methodName) == null)
                            {
                                // 与 InvokeTypeMethod 的分派顺序一致：注册表优先，CLR 属性兜底，
                                // 否则 Keys/Values 会把宿主集合属性缓存进内联缓存。
                                var resolvedMethod = ResolveVmInstanceMethod(
                                    InstanceMethodRegistry.Instance,
                                    receiverType, methodName, args.Length);
                                if (resolvedMethod != null)
                                {
                                    instruction.InlineCache = new BuiltinMethodInlineCache(
                                        receiverType, args.Length, resolvedMethod, null, _globalsOwnerId);
                                }
                                else
                                {
                                    var prop = args.Length == 0 ? receiverType.GetProperty(methodName) : null;
                                    if (prop is { CanRead: true })
                                    {
                                        instruction.InlineCache = new BuiltinMethodInlineCache(
                                            receiverType, args.Length, null, prop, _globalsOwnerId);
                                    }
                                }
                            }
                        }
                    }

                    // 必须无条件压入：调用方按"一次调用在栈上留下一个值"的约定消费。
                    // 无返回值的方法本身就以 VoidLangValue 表示"没有值"，直接压它即可
                    // （与解释器语义一致：void 不是 null）；漏压则会把无返回值的方法调用当作值使用时读到空栈。
                    Stack.PushObject(result);
                }
            }
                break;
        }
    }
}
