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
    private void ExecuteSuperAccessInstruction(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.LoadSuper:
            {
                // 加载当前实例（this）作为 super 上下文
                // this 是方法的第一个参数
                var currentFrame = CallStack.Peek();

                // 优先从 Arguments 中获取 this（第一个参数）
                if (currentFrame.Arguments is { Length: > 0 })
                {
                    var thisInstance = currentFrame.Arguments[0];
                    if (thisInstance == null)
                    {
                        throw new StateError(GetPosition(instruction), "super 只能在实例方法中使用");
                    }

                    Stack.PushObject(thisInstance);
                }
                // 如果 Arguments 为空，尝试从 Locals 获取
                else if (currentFrame.Locals.Length > 0)
                {
                    var thisVal = currentFrame.Locals[0];
                    var resolved = thisVal.Kind == VmValueKind.UpValue ? thisVal.AsUpValue.Value : thisVal;
                    if (resolved.IsNull)
                    {
                        throw new StateError(GetPosition(instruction), "super 只能在实例方法中使用");
                    }

                    Stack.Push(resolved);
                }
                else
                {
                    throw new StateError(GetPosition(instruction), "super 只能在实例方法中使用");
                }
            }
                break;

            case OpCode.LoadThis:
            {
                // 加载当前实例（this）
                // 普通方法是第一个参数；lambda 的 Arguments[0] 是它的第一个形参，
                // 因此闭包内必须先查捕获环境里的 this。
                var currentFrame = CallStack.Peek();

                if (currentFrame.ClosureEnvironment is { } closureEnvironment &&
                    closureEnvironment.TryGetVmValue("this", out var capturedThis) &&
                    !capturedThis.IsNull)
                {
                    Stack.Push(capturedThis);
                }
                // 优先从 Arguments 中获取 this（第一个参数）
                else if (currentFrame.Arguments is { Length: > 0 })
                {
                    var thisInstance = currentFrame.Arguments[0];
                    if (thisInstance == null)
                    {
                        throw new StateError(GetPosition(instruction), "this 只能在实例方法中使用");
                    }

                    Stack.PushObject(thisInstance);
                }
                // 如果 Arguments 为空，尝试从 Locals 获取
                else if (currentFrame.Locals.Length > 0)
                {
                    var thisVal = currentFrame.Locals[0];
                    var resolved = thisVal.Kind == VmValueKind.UpValue ? thisVal.AsUpValue.Value : thisVal;
                    if (resolved.IsNull)
                    {
                        throw new StateError(GetPosition(instruction), "this 只能在实例方法中使用");
                    }

                    Stack.Push(resolved);
                }
                else
                {
                    throw new StateError(GetPosition(instruction), "this 只能在实例方法中使用");
                }
            }
                break;

            case OpCode.CallSuperMethod:
            {
                // 操作数: argCount (int), methodName (string)
                var operands = (object[])instruction.Operand!;
                int argCount = (int)operands[0];
                string methodName = (string)operands[1];
                // 命名实参的名字跟在位置参数之后（与 CallMethod 的操作数布局一致）。
                string[]? callNamedNames = operands.Length > 2 ? operands[2] as string[] : null;

                // 从栈中弹出参数（逆序）
                var args = new object?[argCount - 1]; // -1 因为第一个参数是 this
                for (int i = args.Length - 1; i >= 0; i--)
                {
                    args[i] = Stack.PopObject();
                }

                // 弹出 this 实例
                var thisInstance = Stack.PopObject();
                if (thisInstance == null)
                {
                    throw new NullReferenceError(GetPosition(instruction), methodName);
                }

                // 检查是否是 BytecodeObjectInstance
                if (thisInstance is BytecodeObjectInstance bytecodeObj)
                {
                    // 命名实参的值紧跟在位置实参之后；分开后按父类形参名重排。
                    var positionalArgs = args;
                    object?[]? callNamedValues = null;
                    if (callNamedNames is { Length: > 0 } && callNamedNames.Length <= positionalArgs.Length)
                    {
                        callNamedValues = positionalArgs[^callNamedNames.Length..];
                        positionalArgs = positionalArgs[..^callNamedNames.Length];
                    }

                    // super 的分派起点必须是「定义当前方法的类」，而不是运行时对象类。
                    // 运行时类恒为最派生类：若每层 super 都从它找父类，会反复落到同一父类
                    // （C -> B -> B -> ...），最终栈溢出。
                    var (currentClass, classFile) =
                        ResolveSuperDeclaringClass(bytecodeObj, frame, GetPosition(instruction));

                    // 查找父类
                    if (string.IsNullOrEmpty(currentClass.BaseClassName))
                    {
                        // 与解释器/IL 一致：没有父类的类里用 super 报 INVALID_OPERATION_ERROR，
                        // 消息带语言层类名（super 的解析起点，而不是最派生实例类）。
                        throw new InvalidOperationError(GetPosition(instruction), $"类 '{currentClass.Name}' 没有父类");
                    }

                    EnsureVmBusinessRegistration(currentClass);
                    if (BusinessErrorRuntime.TryGetInfo(currentClass, out var currentBusinessInfo) &&
                        currentBusinessInfo.Parent is not { HasExplicitInit: true } &&
                        (methodName == "init" || methodName == currentClass.BaseClassName))
                    {
                        var superPosition = GetPosition(instruction);
                        BusinessErrorRuntime.InitializeBusinessBaseFromArgs(
                            bytecodeObj, positionalArgs, callNamedNames, callNamedValues,
                            superPosition.Line, superPosition.Column, superPosition.FileName);
                        Stack.PushRef(VoidLangValue.Instance);
                        break;
                    }

                    var parentResolution = ResolveDirectParent(currentClass, classFile);
                    if (parentResolution == null)
                    {
                        throw new ClassNotFoundError(GetPosition(instruction), currentClass.BaseClassName);
                    }

                    var (parentClass, parentFile) = parentResolution.Value;

                    // super.父类名(...) 与 super.init(...) 在解释器里都映射到父类构造：
                    // 先查 init，只有该名字完全缺席时才退回「与父类同名」的旧式构造方法。
                    var lookupNames = methodName == "init" || methodName == parentClass.Name
                        ? new[] { "init", parentClass.Name }
                        : [methodName];

                    MethodMetadata? methodMetadata = null;
                    BytecodeFile? methodFile = null;
                    foreach (var lookupName in lookupNames)
                    {
                        // 从父类开始沿继承链查找：中间层未覆盖时继续上溯到祖先实现，
                        // 每层按声明类自己的文件解析父类，目标方法保留其所属文件供常量/函数解析。
                        var visited = new HashSet<ClassMetadata>();
                        var searchClass = (ClassMetadata?)parentClass;
                        var searchFile = parentFile;
                        while (searchClass != null && visited.Add(searchClass))
                        {
                            methodMetadata = SelectOverloadedMethod(searchClass.Methods, lookupName, positionalArgs, 1,
                                callNamedNames?.Length ?? 0);
                            if (methodMetadata != null)
                            {
                                methodFile = searchFile;
                                break;
                            }

                            if (string.IsNullOrEmpty(searchClass.BaseClassName))
                            {
                                break;
                            }

                            var nextParent = ResolveDirectParent(searchClass, searchFile);
                            if (nextParent == null)
                            {
                                break;
                            }

                            searchClass = nextParent.Value.ParentClass;
                            searchFile = nextParent.Value.ParentFile;
                        }

                        if (methodMetadata != null)
                        {
                            break;
                        }
                    }

                    if (methodMetadata == null)
                    {
                        throw new MethodNotFoundError(GetPosition(instruction), methodName, parentClass.Name);
                    }

                    // 准备方法调用参数：第一个参数是 this
                    object?[] methodArgs;
                    if (callNamedNames is { Length: > 0 } && callNamedValues is not null)
                    {
                        // 命名实参按父类形参重排并补默认值；this 占形参首位，一并参与排列。
                        // 重复/未知/与位置实参冲突/缺失都由 ArrangeArgumentsWithNamed 报 ARGUMENT_ERROR。
                        var argsWithThis = new object?[positionalArgs.Length + 1];
                        argsWithThis[0] = bytecodeObj;
                        Array.Copy(positionalArgs, 0, argsWithThis, 1, positionalArgs.Length);
                        methodArgs = ArrangeArgumentsWithNamed(
                            methodMetadata.Function, argsWithThis, callNamedNames, callNamedValues, GetPosition(instruction));
                    }
                    else
                    {
                        // 目标方法存在但实参元数不匹配：与解释器同文抛 ARGUMENT_ERROR
                        // （原先由 NormalizeArguments 抛措辞不同、计数含隐式 this 的错误）。
                        VmExceptionAndSuperValidationHelper.ValidateSuperArguments(methodMetadata, positionalArgs, GetPosition(instruction));
                        methodArgs = new object?[positionalArgs.Length + 1];
                        methodArgs[0] = bytecodeObj;
                        Array.Copy(positionalArgs, 0, methodArgs, 1, positionalArgs.Length);
                    }

                    // 位置与命名调用都先补齐缺省实参，再做参数类型校验；
                    // 定义模块常量池/全局存储供非常量默认值求值。
                    var methodModuleGlobals = FindLoadedModuleForFile(methodFile)?.Globals;
                    methodArgs = NormalizeArguments(methodMetadata.Function, methodArgs, GetPosition(instruction),
                        null, methodFile?.ConstantPool, methodModuleGlobals);
                    ValidateParameterTypes(methodMetadata.Function, methodArgs, instruction);

                    // 调用父类方法（常量与函数按目标方法所属文件解析），并关联定义模块全局存储
                    CallFunction(methodMetadata.Function, methodArgs, methodFile?.ConstantPool,
                        methodModuleGlobals);
                }
                else
                {
                    // 原生 C# 对象，使用反射调用父类方法
                    var objType = thisInstance.GetType();
                    var method = objType.GetMethod(methodName);

                    if (method == null)
                    {
                        throw new MethodNotFoundError(GetPosition(instruction), methodName,
                            objType.BaseType?.Name ?? "unknown");
                    }

                    var result = method.Invoke(thisInstance, args);

                    // 如果方法有返回值，压入栈
                    if (method.ReturnType != typeof(void))
                    {
                        Stack.PushObject(result);
                    }
                }
            }
                break;
        }
    }

    /// <summary>
    /// 解析 super 的声明类：沿实例的类层级找到「当前正在执行帧所属的类」，
    /// 即定义该方法的类，而不是运行时最派生类。
    /// </summary>
    private (ClassMetadata CurrentClass, BytecodeFile ClassFile) ResolveSuperDeclaringClass(
        BytecodeObjectInstance bytecodeObj,
        CallFrame frame,
        SourcePosition position)
    {
        var runtimeClass = bytecodeObj.Metadata
                           ?? FindClassMetadataAcrossFiles(bytecodeObj.ClassName)
                           ?? throw new ClassNotFoundError(position, bytecodeObj.ClassName);
        var classFile = ResolveClassFile(runtimeClass);

        ClassMetadata? currentClass = null;
        BytecodeFile? currentFile = null;
        foreach (var (candidate, candidateFile) in GetClassHierarchyWithFiles(runtimeClass, classFile))
        {
            if (candidate.Methods.Any(m => ReferenceEquals(m.Function, frame.Function)))
            {
                currentClass = candidate;
                currentFile = candidateFile;
                break;
            }
        }

        return (currentClass ?? runtimeClass, currentFile ?? classFile);
    }
}
