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
    private void ExecuteStaticClassMethodCall(
        ClassMetadata staticClassMetadata,
        string methodName,
        object?[] args,
        int argCount,
        string[]? callNamedNames,
        object?[]? callNamedValues,
        Instruction instruction)
    {
        // 首先检查是否是嵌套类访问
        // 嵌套类的完整名称格式为 "OuterClass.NestedClass"
        string nestedClassName = staticClassMetadata.Name + "." + methodName;
        var nestedClass = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == nestedClassName);

        // 如果在当前字节码文件中没找到，从全局变量中查找
        if (nestedClass == null && TryGetGlobalValue(nestedClassName, out var globalNestedClass) &&
            globalNestedClass is ClassMetadata importedNestedClass)
        {
            nestedClass = importedNestedClass;
        }

        if (nestedClass != null)
        {
            // 这是嵌套类访问
            // 如果有参数（argCount > 1，因为第一个参数是类本身），说明是调用构造函数，需要创建对象实例
            if (argCount > 1 || (argCount == 1 && args.Length == 0))
            {
                // 创建嵌套类的实例
                // 首先创建对象
                var nestedObj = new BytecodeObjectInstance(nestedClassName);
                Execution.PropertyInitGuard.Begin(nestedObj);
                try
                {
                // 初始化接口信息（包括父类实现的接口）
                var allInterfaces = new HashSet<string>();
                var currentClassForInterfaces = nestedClass;
                while (currentClassForInterfaces != null)
                {
                    // 添加当前类实现的接口
                    foreach (var interfaceName in currentClassForInterfaces.InterfaceNames)
                        allInterfaces.Add(interfaceName);
                    foreach (var interfaceName in currentClassForInterfaces.ImplementsInterfaces)
                        allInterfaces.Add(interfaceName);

                    // 查找父类
                    if (!string.IsNullOrEmpty(currentClassForInterfaces.BaseClassName))
                    {
                        currentClassForInterfaces = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == currentClassForInterfaces.BaseClassName);
                    }
                    else
                    {
                        break;
                    }
                }
                nestedObj.Interfaces = [.. allInterfaces];

                // 初始化所有字段为默认值
                var allFields = new List<FieldMetadata>();
                var currentClass = nestedClass;
                while (currentClass != null)
                {
                    allFields.AddRange(currentClass.Fields);
                    if (!string.IsNullOrEmpty(currentClass.BaseClassName))
                    {
                        currentClass = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == currentClass.BaseClassName);
                    }
                    else
                    {
                        break;
                    }
                }

                foreach (var field in allFields)
                {
                    if (!nestedObj.Fields.ContainsKey(field.Name))
                    {
                        object? defaultValue = null;
                        if (field.DefaultValueIndex >= 0 && field.DefaultValueIndex < _bytecodeFile.ConstantPool.Count)
                        {
                            defaultValue = _bytecodeFile.ConstantPool.GetConstant(field.DefaultValueIndex);
                        }
                        else if (field.IsDefaultNull)
                        {
                            defaultValue = null;
                        }
                        nestedObj.Fields[field.Name] = defaultValue;
                    }
                }

                // 查找并调用构造函数（init方法，多个重载按实参选择）
                var initMethod = SelectOverloadedMethod(nestedClass.Methods, "init", args, 1);
                if (initMethod != null)
                {
                    // 调用构造函数，传入对象实例和参数
                    var initArgs = new object?[args.Length + 1];
                    initArgs[0] = nestedObj;
                    Array.Copy(args, 0, initArgs, 1, args.Length);
                    CallFunction(initMethod.Function, initArgs);
                }

                // 将对象实例压入栈
                Stack.PushRef(nestedObj);
                }
                finally
                {
                    Execution.PropertyInitGuard.End(nestedObj);
                }
            }
            else
            {
                // 没有参数，只是访问嵌套类，将嵌套类的 ClassMetadata 压入栈
                Stack.PushRef(nestedClass);
            }
            return;
        }

        // 不是嵌套类，尝试查找静态方法（同名重载按实参个数/类型选择）。
        // 经子类名调用继承的静态方法沿 BaseClassName 上溯（子类同名声明遮蔽父类），
        // 与静态字段、解释器的按名回退保持同一条语义。
        var staticMethodOwner = FindStaticMethodInHierarchy(staticClassMetadata, methodName, args,
            callNamedNames?.Length ?? 0, out var staticMethod);

        if (staticMethodOwner == null || staticMethod == null)
        {
            throw new MethodNotFoundError(GetPosition(instruction), methodName, staticClassMetadata.Name);
        }

        // 检查方法访问修饰符（按声明该方法的类判定内部访问）
        if (staticMethod.AccessModifier == AccessModifier.Private)
        {
            // 私有访问按「当前调用帧的声明类」判定，不能因调用栈上任意活跃帧碰巧同类实例而放行。
            if (!IsAccessAllowedFromCallStack(staticMethodOwner.Name, false))
            {
                throw new AccessViolationError(GetPosition(instruction), methodName,
                    staticMethodOwner.Name, "private");
            }
        }

        // 命名参数按方法形参名重排并补默认值
        if (callNamedNames is { Length: > 0 } && callNamedValues is not null)
        {
            args = ArrangeArgumentsWithNamed(staticMethod.Function, args, callNamedNames, callNamedValues, GetPosition(instruction));
        }

        // 补齐缺省实参后再检查参数类型；定义模块常量池/全局存储供非常量默认值求值。
        var staticModule = FindClassModule(staticMethodOwner);
        args = NormalizeArguments(staticMethod.Function, args, GetPosition(instruction), null,
            staticModule?.BytecodeFile.ConstantPool, staticModule?.Globals);
        ValidateParameterTypes(staticMethod.Function, args, instruction);

        // 静态方法不需要 this 参数，直接传递参数；关联声明类的定义模块全局存储
        var staticConstantPool = staticModule?.BytecodeFile.ConstantPool;
        var staticGlobals = staticModule?.Globals;
        var staticEnvironment = AttachModuleGlobalsEnvironment(null, staticGlobals);
        if (staticMethod.Function.IsGenerator)
            PushGeneratorForFunction(staticMethod.Function, args, staticConstantPool, staticEnvironment);
        else if (staticMethod.Function.IsAsync)
            StartAsyncFunctionTask(staticMethod.Function, args, staticEnvironment, staticConstantPool);
        else
            CallFunction(staticMethod.Function, args, staticConstantPool, staticGlobals);
    }

    private void ExecuteBytecodeInstanceMethodCall(
        BytecodeObjectInstance bytecodeObj,
        string methodName,
        object?[] args,
        string[]? callNamedNames,
        object?[]? callNamedValues,
        int argCount,
        object[] operands,
        Instruction instruction)
    {
        // Old8Lang 对象，查找类方法
        var classMetadata = bytecodeObj.Metadata ??
            _bytecodeFile.Classes.FirstOrDefault(c => c.Name == bytecodeObj.ClassName);

        // 如果在当前字节码文件中没找到，从全局变量和已加载模块中查找
        if (classMetadata == null)
        {
            if (TryGetGlobalValue(bytecodeObj.ClassName, out var globalClass) &&
                globalClass is ClassMetadata importedClass)
            {
                classMetadata = importedClass;
            }
        }

        if (classMetadata == null)
        {
            foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
            {
                try
                {
                    var symbol = _moduleRegistry.GetModuleSymbol(loadedModuleName, bytecodeObj.ClassName);
                    if (symbol is ClassMetadata moduleClass)
                    {
                        classMetadata = moduleClass;
                        break;
                    }
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    // 继续查找
                }
            }
        }

        if (classMetadata == null)
        {
            throw new ClassNotFoundError(GetPosition(instruction), bytecodeObj.ClassName);
        }

        var moduleFile = FindClassModule(classMetadata)?.BytecodeFile;
        var classFile = moduleFile ?? _bytecodeFile;

        // 在类的方法列表中查找方法（包括父类方法）
        MethodMetadata? methodMetadata = null;
        BytecodeFile methodFile = classFile;
        ClassMetadata? methodDeclaringClass = null;

        // 沿着继承链查找方法（同名重载按实参个数/类型选择）。
        // 先找签名能接受实参的候选，派生类同名不同参的方法不遮蔽基类可匹配版本；
        // 全链都不匹配时再回退到最近同名声明，由参数校验给出 TYPE_ERROR。
        foreach (var (candidate, candidateFile) in GetClassHierarchyWithFiles(classMetadata, classFile))
        {
            methodMetadata = SelectOverloadedMethod(candidate.Methods, methodName, args, 1,
                callNamedNames?.Length ?? 0, requireValidMatch: true);
            if (methodMetadata != null)
            {
                methodFile = candidateFile;
                methodDeclaringClass = candidate;
                break;
            }
        }

        if (methodMetadata == null)
        {
            foreach (var (candidate, candidateFile) in GetClassHierarchyWithFiles(classMetadata, classFile))
            {
                methodMetadata = SelectOverloadedMethod(candidate.Methods, methodName, args, 1,
                    callNamedNames?.Length ?? 0);
                if (methodMetadata != null)
                {
                    methodFile = candidateFile;
                    methodDeclaringClass = candidate;
                    break;
                }
            }
        }

        // 如果在类继承链中没找到，尝试在 Mixin 中查找。
        // 解析顺序与解释器一致：派生类声明的 mixin 优先于父类的；同一层里
        // `with A, B` 靠后的 B 优先；mixin 自身成员优先于它的父 mixin。
        // 类与 mixin 的 Mixins 列表在编译期都已按优先级排好序，
        // 因此这里按正序深度优先展开即可。
        if (methodMetadata == null && bytecodeObj.HasMixins)
        {
            var orderedMixins = new List<(MixinMetadata Mixin, BytecodeFile File)>();
            var visitedMixins = new HashSet<string>(StringComparer.Ordinal);

            void CollectMixins(IReadOnlyList<string>? mixinNames, BytecodeFile ownerFile)
            {
                if (mixinNames == null)
                {
                    return;
                }

                for (var i = 0; i < mixinNames.Count; i++)
                {
                    var name = mixinNames[i];
                    if (!visitedMixins.Add(name))
                    {
                        continue;
                    }

                    var mixinResolution = ResolveMixinWithFile(name, ownerFile);
                    if (mixinResolution is null)
                    {
                        continue;
                    }

                    var resolvedMixin = mixinResolution.Value;
                    orderedMixins.Add(resolvedMixin);
                    if (resolvedMixin.Mixin.Mixins.Count > 0)
                    {
                        CollectMixins(resolvedMixin.Mixin.Mixins, resolvedMixin.File);
                    }
                }
            }

            var mixinOwner = classMetadata;
            var mixinOwnerFile = classFile;
            while (mixinOwner != null)
            {
                CollectMixins(mixinOwner.Mixins, mixinOwnerFile);
                var parentResolution = ResolveDirectParent(mixinOwner, mixinOwnerFile);
                if (parentResolution is null)
                {
                    break;
                }

                mixinOwner = parentResolution.Value.ParentClass;
                mixinOwnerFile = parentResolution.Value.ParentFile;
            }

            for (var mi = 0; mi < orderedMixins.Count && methodMetadata == null; mi++)
            {
                var mixinEntry = orderedMixins[mi];
                var mixinMethods = mixinEntry.Mixin.Methods;
                for (var methodIndex = 0; methodIndex < mixinMethods.Count; methodIndex++)
                {
                    if (mixinMethods[methodIndex].Name == methodName)
                    {
                        methodMetadata = mixinMethods[methodIndex];
                        methodFile = mixinEntry.File;
                        break;
                    }
                }
            }
        }

        if (methodMetadata == null)
        {
            // 类方法优先：找不到时回退到用户类扩展方法
            var classExtension = TryGetVmClassExtensionMethod(bytecodeObj, methodName);
            if (classExtension != null)
            {
                Stack.PushObject(classExtension.ExecuteInVM(bytecodeObj, args));
                return;
            }

            // 若类没有同名方法，但存在保存函数值的字段（如 `this.validator(x)`），
            // 按字段访问权限校验后直接调用该函数值
            if (bytecodeObj.TryGetFieldVmValue(methodName, out var fieldVmVal) &&
                fieldVmVal.ToObject() is { } fieldValue &&
                fieldValue is FunctionMetadata or ClosureValue)
            {
                ValidateFieldAccess(bytecodeObj.ClassName, methodName, isStatic: false, instruction,
                    objectClass: classMetadata);
                var fieldCallResult = CallFunctionObject(fieldValue, args);
                Stack.Push(VmValue.FromObject(fieldCallResult));
                return;
            }

            // 语言层 GetType() 返回类型值（等价 TypeOf）：类实例没有同名的
            // 字节码方法时，原先会报 METHOD_NOT_FOUND；这里统一成类名类型值。
            // 类自己声明的方法、扩展方法与可调用字段已在上方优先命中。
            if (methodName == "GetType" && args.Length == 0 &&
                callNamedNames is null or { Length: 0 })
            {
                Stack.PushObject(new TypeLangValue(bytecodeObj.ClassName));
                return;
            }

            if (callNamedNames is null or { Length: 0 })
            {
                InstanceMethodInitializer.EnsureInitialized();
                var builtinMethod = InstanceMethodRegistry.Instance
                    .ResolveMethodByArity(
                        [typeof(AST.Expression.LangValueType), VMTypeMapper.GetEquivalentLangType(bytecodeObj.GetType())],
                        methodName, args.Length, includeExtensions: false);
                if (builtinMethod is not null)
                {
                    try
                    {
                        Stack.PushObject(builtinMethod.ExecuteInVM(bytecodeObj, args));
                        return;
                    }
                    catch (NotSupportedException)
                    {
                        // 回落到类方法未找到错误
                    }
                }
            }

            // 目标为 object（如按需导入的 Let/Also）的扩展声明也适用于用户类实例。
            var objectExtension = TryGetVmExtensionMethod(bytecodeObj.GetType(), methodName);
            if (objectExtension != null)
            {
                Stack.PushObject(objectExtension.ExecuteInVM(bytecodeObj, args));
                return;
            }

            throw new MethodNotFoundError(GetPosition(instruction), methodName, bytecodeObj.ClassName);
        }

        // 检查方法访问修饰符
        if (methodMetadata.AccessModifier == AccessModifier.Private)
        {
            // 只允许声明该方法的类自身调用：看当前帧（栈顶）的函数元数据，
            // 不能因为调用栈上别的帧首参是同类实例就视为内部访问。
            var declaringClassName = methodDeclaringClass?.Name ?? bytecodeObj.ClassName;
            if (!IsAccessAllowedFromCallStack(declaringClassName, false))
            {
                throw new AccessViolationError(GetPosition(instruction), methodName, declaringClassName,
                    "private");
            }
        }

        // 回填方法调用内联缓存（仅无命名参数且对象携带 ClassMetadata 时）。
        // 需按现有解析顺序证明目标唯一：允许同签名覆盖折叠，但真实重载、
        // 同名跨模块、非公开/默认参数/泛型/异步或参数形态不确定时退回常规分派。
        if (operands.Length == 2 && bytecodeObj.Metadata != null &&
            (instruction.InlineCache is not MethodCallInlineCache existingCache ||
             existingCache.CanRecord(bytecodeObj.Metadata, _globalsOwnerId)) &&
            TryGetUniqueMethodCacheTarget(
                bytecodeObj.Metadata,
                classFile,
                methodFile,
                methodName,
                methodMetadata,
                args.Length,
                argCount,
                out var cachedDeclaringClass,
                out var cachedDefiningModule))
        {
            var fastKindsReady = methodMetadata.Function.TryGetPositionalFastCallTypeKinds(argCount, out var fastParamKinds);
                if (instruction.InlineCache is not MethodCallInlineCache callMethodCache)
                {
                    callMethodCache = new MethodCallInlineCache();
                    instruction.InlineCache = callMethodCache;
                }
                callMethodCache.Record(
                bytecodeObj.Metadata,
                methodMetadata,
                methodFile.ConstantPool,
                fastKindsReady ? fastParamKinds : null,
                argCount,
                _globalsOwnerId,
                cachedDefiningModule,
                cachedDeclaringClass);
        }

        // 准备方法调用参数：第一个参数是 this（对象本身）
        object?[] methodArgs;
        if (callNamedNames is { Length: > 0 } && callNamedValues is not null)
        {
            // 命名参数按形参名重排并补默认值；this 占形参首位，一并参与排列
            var argsWithThis = new object?[args.Length + 1];
            argsWithThis[0] = bytecodeObj;
            Array.Copy(args, 0, argsWithThis, 1, args.Length);
            methodArgs = ArrangeArgumentsWithNamed(
                methodMetadata.Function, argsWithThis, callNamedNames, callNamedValues, GetPosition(instruction));
        }
        else
        {
            methodArgs = new object?[args.Length + 1];
            methodArgs[0] = bytecodeObj;
            Array.Copy(args, 0, methodArgs, 1, args.Length);
        }

        // 位置与命名调用都先补齐缺省实参，再做参数类型校验；
        // 定义模块常量池/全局存储供非常量默认值求值。
        var methodModuleGlobals = FindLoadedModuleForFile(methodFile)?.Globals;
        methodArgs = NormalizeArguments(methodMetadata.Function, methodArgs, GetPosition(instruction), null,
            methodFile.ConstantPool, methodModuleGlobals);
        ValidateParameterTypes(methodMetadata.Function, methodArgs, instruction);

        // 调用方法（返回值会自动压入栈），关联定义模块全局存储
        var methodEnvironment = AttachModuleGlobalsEnvironment(null, methodModuleGlobals);
        if (methodMetadata.Function.IsGenerator)
            PushGeneratorForFunction(methodMetadata.Function, methodArgs, methodFile.ConstantPool, methodEnvironment);
        else if (methodMetadata.Function.IsAsync)
            StartAsyncFunctionTask(methodMetadata.Function, methodArgs, methodEnvironment, methodFile.ConstantPool);
        else
            CallFunction(methodMetadata.Function, methodArgs, methodFile.ConstantPool,
                methodModuleGlobals);
    }
}
