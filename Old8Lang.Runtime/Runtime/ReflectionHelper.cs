using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using System.Reflection;
using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime;

/// <summary>
/// 反射运行时辅助类
/// 提供 IL 模式下的反射支持
/// </summary>
public static class ReflectionHelper
{
    /// <summary>
    /// IL 模式下源级声明的父类名（按运行时类型索引）。
    /// </summary>
    /// <remarks>
    /// IL 把「没写 extends」的类也生成成派生自 <see cref="LangObject"/>，因此单看 CLR 基类
    /// 无法区分「没有父类」与「显式 extends LangObject」。编译期把声明值登记在这里，
    /// 反射输出才能与解释器契约一致（没写父类 → null）。用弱引用表避免拖住动态程序集。
    /// </remarks>
    private static readonly ConditionalWeakTable<Type, string> DeclaredBaseClassNames = new();

    /// <summary>登记 IL 类型在源码里声明的父类名；无父类时不需要登记。</summary>
    public static void RegisterDeclaredBaseClass(Type type, string? parentClassName)
    {
        if (string.IsNullOrEmpty(parentClassName))
        {
            return;
        }

        DeclaredBaseClassNames.AddOrUpdate(type, parentClassName);
    }

    /// <summary>读取 IL 类型在源码里声明的父类名；未登记（即无父类）时为 null。</summary>
    public static string? GetDeclaredBaseClass(Type type)
    {
        return DeclaredBaseClassNames.TryGetValue(type, out var parentClassName) ? parentClassName : null;
    }

    /// <summary>
    /// 获取类的完整信息（合并了 GetClassName, GetClassMethods, GetClassFields）
    /// </summary>
    public static object GetClassInfo(object obj)
    {
        if (obj is AnyLangValue anyValue)
        {
            // 获取所有方法名
            var methods = anyValue.Metadata.MethodTable.GetAllMethods()
                .Select(m => new StringLangValue(m.MethodName))
                .Cast<LangValueType>()
                .ToList();

            // 获取所有字段名
            var fields = anyValue.Metadata.FieldTable.GetAllFields()
                .Select(f => new StringLangValue(f.FieldName))
                .Cast<LangValueType>()
                .ToList();

            // 构建完整的类信息字典
            var tuples = new List<TupleLangValue>
            {
                new TupleLangValue([new StringLangValue("className"), new StringLangValue(anyValue.ClassId.IdName)]),
                new TupleLangValue([new StringLangValue("methods"), new ListLangValue(methods)]),
                new TupleLangValue([new StringLangValue("fields"), new ListLangValue(fields)]),
                new TupleLangValue([new StringLangValue("isInterface"), new BoolLangValue(anyValue.Metadata.IsInterface)]),
                new TupleLangValue([new StringLangValue("isAbstract"), new BoolLangValue(anyValue.Metadata.IsAbstract)]),
                new TupleLangValue([new StringLangValue("isMixin"), new BoolLangValue(anyValue.Metadata.IsMixin)]),
                new TupleLangValue([
                    new StringLangValue("baseClass"),
                    anyValue.Metadata.ParentClassName is not null
                        ? new StringLangValue(anyValue.Metadata.ParentClassName)
                        : new NullLangValue()
                ]),
                new TupleLangValue([
                    new StringLangValue("interfaces"),
                    new ListLangValue(
                        anyValue.Metadata.InterfaceNames
                            .Select(name => new StringLangValue(name))
                            .Cast<LangValueType>()
                            .ToList()
                    )
                ])
            };

            return new DictionaryLangValue(tuples);
        }

        if (obj is not null and not LangValueType)
        {
            var type = obj.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var methods = type.GetMethods(flags)
                .Where(m => !m.IsSpecialName)
                .Select(m => (LangValueType)new StringLangValue(m.Name))
                .Distinct()
                .ToList();
            var fields = type.GetFields(flags)
                .Select(f => (LangValueType)new StringLangValue(f.Name))
                .ToList();
            var interfaces = type.GetInterfaces()
                .Select(i => (LangValueType)new StringLangValue(i.Name))
                .ToList();
            // 优先用编译期登记的声明值：显式 extends LangObject 与没写父类在 CLR 侧
            // 都表现为基类 LangObject，只有声明值能区分。
            var declaredBaseClass = GetDeclaredBaseClass(type);
            var baseClass = declaredBaseClass is not null
                ? (LangValueType)new StringLangValue(declaredBaseClass)
                : type.BaseType is not null && type.BaseType != typeof(object) && type.BaseType != typeof(LangObject)
                    ? new StringLangValue(type.BaseType.Name)
                    : new NullLangValue();

            var tuples = new List<TupleLangValue>
            {
                new TupleLangValue([new StringLangValue("className"), new StringLangValue(type.Name)]),
                new TupleLangValue([new StringLangValue("methods"), new ListLangValue(methods)]),
                new TupleLangValue([new StringLangValue("fields"), new ListLangValue(fields)]),
                new TupleLangValue([new StringLangValue("isInterface"), new BoolLangValue(type.IsInterface)]),
                new TupleLangValue([new StringLangValue("isAbstract"), new BoolLangValue(type.IsAbstract)]),
                new TupleLangValue([new StringLangValue("isMixin"), new BoolLangValue()]),
                new TupleLangValue([new StringLangValue("baseClass"), baseClass]),
                new TupleLangValue([new StringLangValue("interfaces"), new ListLangValue(interfaces)])
            };

            return new DictionaryLangValue(tuples);
        }
        throw new InvalidOperationException("对象不是类实例");
    }

    /// <summary>
    /// 获取成员详细信息（合并了 GetMethodInfo 和 GetFieldInfo）
    /// </summary>
    public static object GetMemberInfo(object obj, string memberName)
    {
        if (obj is AnyLangValue anyValue)
        {
            // 先尝试查找方法
            var methods = anyValue.Metadata.MethodTable.LookupMethod(memberName);
            if (methods is not null && methods.Count > 0)
            {
                var method = methods[0];
                var methodTuples = new List<TupleLangValue>
                {
                    new TupleLangValue([new StringLangValue("name"), new StringLangValue(method.MethodName)]),
                    new TupleLangValue([new StringLangValue("type"), new StringLangValue("method")]),
                    new TupleLangValue([new StringLangValue("isStatic"), new BoolLangValue(method.IsStatic)]),
                    new TupleLangValue([new StringLangValue("isPublic"), new BoolLangValue(!method.HasModifier(AccessModifierType.Private))]),
                    new TupleLangValue([new StringLangValue("isPrivate"), new BoolLangValue(method.HasModifier(AccessModifierType.Private))]),
                    new TupleLangValue([new StringLangValue("parameterCount"), new IntLangValue(method.ParameterCount)]),
                    new TupleLangValue([new StringLangValue("overloadCount"), new IntLangValue(methods.Count)])
                };
                return new DictionaryLangValue(methodTuples);
            }

            // 再尝试查找字段
            var field = anyValue.Metadata.FieldTable.LookupField(memberName);
            if (field is not null)
            {
                var fieldTuples = new List<TupleLangValue>
                {
                    new TupleLangValue([new StringLangValue("name"), new StringLangValue(field.FieldName)]),
                    new TupleLangValue([new StringLangValue("type"), new StringLangValue("field")]),
                    new TupleLangValue([new StringLangValue("isStatic"), new BoolLangValue(field.IsStatic)]),
                    new TupleLangValue([new StringLangValue("isPublic"), new BoolLangValue(!field.HasModifier(AccessModifierType.Private))]),
                    new TupleLangValue([new StringLangValue("isPrivate"), new BoolLangValue(field.HasModifier(AccessModifierType.Private))])
                };
                return new DictionaryLangValue(fieldTuples);
            }

            throw new AttributeError(anyValue, memberName, anyValue.ClassId.IdName);
        }

        // IL 模式下用户类的实例是编译生成的 CLR 类型（LangObject 子类），没有
        // AnyLangValue 的元数据表；与 GetClassInfo 一样按 CLR 成员表回答，
        // 保证 GetMemberInfo 在三种模式下都能返回同样的成员信息结构。
        if (obj is not null and not LangValueType)
        {
            return GetClrMemberInfo(obj.GetType(), memberName);
        }

        throw new InvalidOperationException("对象不是类实例");
    }

    /// <summary>
    /// 按 CLR 类型成员表生成成员信息字典（IL 模式下的类实例走这条路径）。
    /// </summary>
    private static object GetClrMemberInfo(Type type, string memberName)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Instance | BindingFlags.Static;

        var methods = type.GetMethods(flags)
            .Where(m => m.Name == memberName && m.DeclaringType != typeof(object) && !m.IsSpecialName)
            .ToArray();
        if (methods.Length > 0)
        {
            // 重载取第一条，与解释器按方法表顺序取第一个重载的约定一致。
            var method = methods[0];
            var methodTuples = new List<TupleLangValue>
            {
                new TupleLangValue([new StringLangValue("name"), new StringLangValue(method.Name)]),
                new TupleLangValue([new StringLangValue("type"), new StringLangValue("method")]),
                new TupleLangValue([new StringLangValue("isStatic"), new BoolLangValue(method.IsStatic)]),
                new TupleLangValue([new StringLangValue("isPublic"), new BoolLangValue(method.IsPublic)]),
                new TupleLangValue([new StringLangValue("isPrivate"), new BoolLangValue(method.IsPrivate)]),
                new TupleLangValue([new StringLangValue("parameterCount"), new IntLangValue(method.GetParameters().Length)]),
                new TupleLangValue([new StringLangValue("overloadCount"), new IntLangValue(methods.Length)])
            };
            return new DictionaryLangValue(methodTuples);
        }

        var field = type.GetFields(flags).FirstOrDefault(f => f.Name == memberName);
        if (field is not null)
        {
            var fieldTuples = new List<TupleLangValue>
            {
                new TupleLangValue([new StringLangValue("name"), new StringLangValue(field.Name)]),
                new TupleLangValue([new StringLangValue("type"), new StringLangValue("field")]),
                new TupleLangValue([new StringLangValue("isStatic"), new BoolLangValue(field.IsStatic)]),
                new TupleLangValue([new StringLangValue("isPublic"), new BoolLangValue(field.IsPublic)]),
                new TupleLangValue([new StringLangValue("isPrivate"), new BoolLangValue(field.IsPrivate)])
            };
            return new DictionaryLangValue(fieldTuples);
        }

        throw new AttributeError(new SourcePosition(), memberName, type.Name);
    }

    /// <summary>
    /// 检查对象是否有指定成员（合并了 HasMethod 和 HasField）
    /// </summary>
    public static bool HasMember(object obj, string memberName)
    {
        if (obj is AnyLangValue anyValue)
        {
            bool hasMethod = anyValue.Metadata.MethodTable.ContainsMethod(memberName);
            bool hasField = anyValue.Metadata.FieldTable.ContainsField(memberName);
            // 静态成员不进实例的字段/方法表，但与 IL/VM 一致也算「存在该成员」。
            bool hasStatic = anyValue.Metadata.StaticMemberNames.Contains(memberName);
            return hasMethod || hasField || hasStatic;
        }
        if (obj is BytecodeObjectInstance instance)
        {
            var vm = VMContext.CurrentVM;
            if (vm != null)
            {
                var classMetadata = VMReflectionHelper.GetClassMetadataFromInstance(vm, instance);
                if (classMetadata != null)
                {
                    bool hasMethod = VMReflectionHelper.HasMethod(vm, classMetadata, memberName);
                    bool hasField = VMReflectionHelper.HasField(vm, classMetadata, memberName);
                    return hasMethod || hasField;
                }
            }
        }
        if (obj is IlClassInstance ilInstance)
        {
            return ilInstance.HasMethodNamed(memberName) || ilInstance.TryGetField(memberName, out _);
        }
        if (obj is not null)
        {
            return HasClrField(obj.GetType(), memberName) || HasClrMethod(obj.GetType(), memberName);
        }
        return false;
    }

    /// <summary>
    /// 获取函数信息（支持全局函数、普通函数、原生函数）
    /// </summary>
    public static object GetFunctionInfo(object function)
    {
        // 情况 1: 字符串 - 全局函数
        if (function is string functionName)
        {
            var globalFunc = GlobalFunctionRegistry.Instance.TryGetFunction(functionName);
            if (globalFunc != null)
            {
                return CreateGlobalFunctionInfoDict(globalFunc);
            }
            throw new InvalidOperationException($"全局函数 '{functionName}' 不存在");
        }

        // 情况 2: FuncLangValue - 普通函数或原生函数
        if (function is FuncLangValue funcValue)
        {
            if (funcValue.Method != null)
            {
                return CreateNativeFunctionInfoDict(funcValue.Method, funcValue.Id!.IdName);
            }
            return CreateUserFunctionInfoDict(funcValue);
        }

        // 情况 3: Delegate - IL 模式下具名函数/lambda 的函数值
        if (function is Delegate functionDelegate)
        {
            return CreateCompiledFunctionInfoDict(functionDelegate);
        }

        if (function is IlCallable ilCallable)
        {
            return CreateUserFunctionInfoDict(ilCallable.Name, ilCallable.ParameterNames,
                ilCallable.HasDefaultParams, ilCallable.IsGeneric);
        }

        throw new InvalidOperationException("GetFunctionInfo 需要：全局函数名（字符串）、函数对象（FuncLangValue）或函数值（Delegate）");
    }

    /// <summary>
    /// 获取函数信息（支持类方法）
    /// </summary>
    public static object GetFunctionInfo(object obj, string methodName)
    {
        if (obj is AnyLangValue anyValue)
        {
            var methods = anyValue.Metadata.MethodTable.LookupMethod(methodName);
            if (methods is null || methods.Count == 0)
            {
                throw new AttributeError(anyValue, methodName, anyValue.ClassId.IdName);
            }
            return CreateClassMethodInfoDict(methods[0], anyValue.ClassId.IdName);
        }

        // IL 模式的类实例是编译器生成的 CLR 类型（LangObject 子类），按 CLR 方法反射。
        if (obj is not null)
        {
            var clrType = obj.GetType();
            var clrMethod = clrType.GetMethod(
                methodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            if (clrMethod is not null)
            {
                return CreateClrClassMethodInfoDict(clrMethod, clrType.Name);
            }
        }

        throw new InvalidOperationException("对象不是类实例");
    }

    /// <summary>
    /// 创建全局函数信息字典
    /// </summary>
    private static object CreateGlobalFunctionInfoDict(IGlobalFunction func)
    {
        var tuples = new List<TupleLangValue>
        {
            new TupleLangValue([new StringLangValue("name"), new StringLangValue(func.Names[0])]),
            new TupleLangValue([new StringLangValue("type"), new StringLangValue("global_function")]),
            new TupleLangValue([
                new StringLangValue("names"),
                new ListLangValue(func.Names.Select(n => (LangValueType)new StringLangValue(n)).ToList())
            ]),
            new TupleLangValue([
                new StringLangValue("parameters"),
                CreateGlobalParameterList(func)
            ]),
            new TupleLangValue([new StringLangValue("minParameterCount"), new IntLangValue(func.MinParameterCount)]),
            new TupleLangValue([new StringLangValue("maxParameterCount"), new IntLangValue(func.MaxParameterCount)]),
            new TupleLangValue([new StringLangValue("returnType"), new StringLangValue("object")])
        };
        return new DictionaryLangValue(tuples);
    }

    /// <summary>
    /// 创建全局函数形参列表（与解释器/VM 的 name/type 字典一致）
    /// </summary>
    private static LangValueType CreateGlobalParameterList(IGlobalFunction func)
    {
        var parameters = new List<LangValueType>();
        if (func.ParameterNames is { Length: > 0 })
        {
            foreach (var paramName in func.ParameterNames)
            {
                parameters.Add(new DictionaryLangValue([
                    new TupleLangValue([new StringLangValue("name"), new StringLangValue(paramName)]),
                    new TupleLangValue([new StringLangValue("type"), new StringLangValue("object")])
                ]));
            }
        }

        return new ListLangValue(parameters);
    }

    /// <summary>
    /// 创建用户函数信息字典
    /// </summary>
    private static object CreateUserFunctionInfoDict(FuncLangValue func)
    {
        return CreateUserFunctionInfoDict(
            func.Id?.IdName ?? "<lambda>",
            func.Ids?.Select(id => id.IdName).ToList() ?? [],
            func.Ids?.Any(id => id.DefaultValue != null) ?? false,
            func.GenericParameters?.Count > 0);
    }

    /// <summary>
    /// 按名称与形参创建用户函数信息字典（IL 委托复用）
    /// </summary>
    private static DictionaryLangValue CreateUserFunctionInfoDict(
        string name,
        IReadOnlyList<string> parameters,
        bool hasDefaultParams,
        bool isGeneric)
    {
        var tuples = new List<TupleLangValue>
        {
            new TupleLangValue([new StringLangValue("name"), new StringLangValue(name)]),
            new TupleLangValue([new StringLangValue("type"), new StringLangValue("user_function")]),
            new TupleLangValue([
                new StringLangValue("parameters"),
                new ListLangValue(parameters.Select(p => (LangValueType)new StringLangValue(p)).ToList())
            ]),
            new TupleLangValue([new StringLangValue("parameterCount"), new IntLangValue(parameters.Count)]),
            new TupleLangValue([new StringLangValue("hasDefaultParams"), new BoolLangValue(hasDefaultParams)]),
            new TupleLangValue([new StringLangValue("isGeneric"), new BoolLangValue(isGeneric)])
        };
        return new DictionaryLangValue(tuples);
    }

    /// <summary>
    /// 创建 IL 模式函数值（Delegate）的函数信息字典。
    /// 优先读取编译期登记的函数名与形参；未登记（如持久化程序集）时退回 CLR 方法名。
    /// </summary>
    private static object CreateCompiledFunctionInfoDict(Delegate functionDelegate)
    {
        var method = functionDelegate.Method;
        if (FunctionReflectionRegistry.TryGet(method, out var descriptor))
        {
            return CreateUserFunctionInfoDict(
                descriptor.Name,
                descriptor.Parameters,
                descriptor.HasDefaultParams,
                descriptor.IsGeneric);
        }

        // 闭包方法的首个形参是捕获数组，不属于语言层形参。
        var parameters = method.GetParameters()
            .Where((p, index) => !(index == 0 && p.ParameterType == typeof(object[])))
            .Select(p => string.IsNullOrEmpty(p.Name) ? "param" : p.Name)
            .ToList();
        return CreateUserFunctionInfoDict(method.Name, parameters, false, false);
    }

    /// <summary>
    /// 创建原生函数信息字典
    /// </summary>
    private static object CreateNativeFunctionInfoDict(MethodInfo method, string name)
    {
        var parameters = method.GetParameters();
        var tuples = new List<TupleLangValue>
        {
            new TupleLangValue([new StringLangValue("name"), new StringLangValue(name)]),
            new TupleLangValue([new StringLangValue("type"), new StringLangValue("native_function")]),
            new TupleLangValue([
                new StringLangValue("parameters"),
                new ListLangValue(parameters.Select(p => (LangValueType)new StringLangValue(p.Name ?? "param")).ToList())
            ]),
            new TupleLangValue([new StringLangValue("parameterCount"), new IntLangValue(parameters.Length)]),
            new TupleLangValue([new StringLangValue("returnType"), new StringLangValue(method.ReturnType.Name)]),
            new TupleLangValue([new StringLangValue("isStatic"), new BoolLangValue(method.IsStatic)])
        };
        return new DictionaryLangValue(tuples);
    }

    /// <summary>
    /// 创建类方法信息字典
    /// </summary>
    private static object CreateClassMethodInfoDict(LangMethodInfo method, string className)
    {
        var tuples = new List<TupleLangValue>
        {
            new TupleLangValue([new StringLangValue("name"), new StringLangValue(method.MethodName)]),
            new TupleLangValue([new StringLangValue("type"), new StringLangValue("class_method")]),
            new TupleLangValue([new StringLangValue("className"), new StringLangValue(className)]),
            new TupleLangValue([new StringLangValue("parameterCount"), new IntLangValue(method.ParameterCount)]),
            new TupleLangValue([new StringLangValue("isStatic"), new BoolLangValue(method.IsStatic)]),
            new TupleLangValue([new StringLangValue("isPublic"), new BoolLangValue(!method.HasModifier(AccessModifierType.Private))]),
            new TupleLangValue([new StringLangValue("isPrivate"), new BoolLangValue(method.HasModifier(AccessModifierType.Private))]),
            new TupleLangValue([new StringLangValue("isAbstract"), new BoolLangValue(method.IsAbstract)]),
            new TupleLangValue([new StringLangValue("isVirtual"), new BoolLangValue(method.IsVirtual)])
        };
        return new DictionaryLangValue(tuples);
    }

    /// <summary>
    /// 创建 IL 模式 CLR 类方法信息字典（与解释器/VM 字段集合一致）
    /// </summary>
    private static object CreateClrClassMethodInfoDict(MethodInfo method, string className)
    {
        var tuples = new List<TupleLangValue>
        {
            new TupleLangValue([new StringLangValue("name"), new StringLangValue(method.Name)]),
            new TupleLangValue([new StringLangValue("type"), new StringLangValue("class_method")]),
            new TupleLangValue([new StringLangValue("className"), new StringLangValue(className)]),
            new TupleLangValue([new StringLangValue("parameterCount"), new IntLangValue(method.GetParameters().Length)]),
            new TupleLangValue([new StringLangValue("isStatic"), new BoolLangValue(method.IsStatic)]),
            new TupleLangValue([new StringLangValue("isPublic"), new BoolLangValue(method.IsPublic)]),
            new TupleLangValue([new StringLangValue("isPrivate"), new BoolLangValue(method.IsPrivate)]),
            new TupleLangValue([new StringLangValue("isAbstract"), new BoolLangValue(method.IsAbstract)]),
            new TupleLangValue([new StringLangValue("isVirtual"), new BoolLangValue(method.IsVirtual)])
        };
        return new DictionaryLangValue(tuples);
    }

    /// <summary>
    /// 获取对象的类名
    /// </summary>
    public static string GetClassName(object obj)
    {
        if (obj is AnyLangValue anyValue)
        {
            return anyValue.ClassId.IdName;
        }
        throw new InvalidOperationException("对象不是类实例");
    }

    /// <summary>
    /// 获取类的所有方法名列表
    /// </summary>
    public static object GetClassMethods(object obj)
    {
        if (obj is AnyLangValue anyValue)
        {
            var methods = anyValue.Metadata.MethodTable.GetAllMethods()
                .Select(m => new StringLangValue(m.MethodName))
                .Cast<LangValueType>()
                .ToList();
            return new ListLangValue(methods);
        }
        throw new InvalidOperationException("对象不是类实例");
    }

    /// <summary>
    /// 获取类的所有字段名列表
    /// </summary>
    public static object GetClassFields(object obj)
    {
        if (obj is AnyLangValue anyValue)
        {
            var fields = anyValue.Metadata.FieldTable.GetAllFields()
                .Select(f => new StringLangValue(f.FieldName))
                .Cast<LangValueType>()
                .ToList();
            return new ListLangValue(fields);
        }
        throw new InvalidOperationException("对象不是类实例");
    }

    /// <summary>
    /// 获取方法详细信息
    /// </summary>
    public static object GetMethodInfo(object obj, string methodName)
    {
        if (obj is AnyLangValue anyValue)
        {
            var methods = anyValue.Metadata.MethodTable.LookupMethod(methodName);
            if (methods is null || methods.Count == 0)
            {
                throw new AttributeError(anyValue, methodName, anyValue.ClassId.IdName);
            }

            // 如果有多个重载，返回第一个
            var method = methods[0];

            var tuples = new List<TupleLangValue>
            {
                new TupleLangValue([new StringLangValue("name"), new StringLangValue(method.MethodName)]),
                new TupleLangValue([new StringLangValue("isStatic"), new BoolLangValue(method.IsStatic)]),
                new TupleLangValue([new StringLangValue("isPublic"), new BoolLangValue(!method.HasModifier(AccessModifierType.Private))]),
                new TupleLangValue([new StringLangValue("isPrivate"), new BoolLangValue(method.HasModifier(AccessModifierType.Private))]),
                new TupleLangValue([new StringLangValue("parameterCount"), new IntLangValue(method.ParameterCount)])
            };
            return new DictionaryLangValue(tuples);
        }
        throw new InvalidOperationException("对象不是类实例");
    }

    /// <summary>
    /// 获取字段详细信息
    /// </summary>
    public static object GetFieldInfo(object obj, string fieldName)
    {
        if (obj is AnyLangValue anyValue)
        {
            var field = anyValue.Metadata.FieldTable.LookupField(fieldName);
            if (field is null)
            {
                throw new AttributeError(anyValue, fieldName, anyValue.ClassId.IdName);
            }

            var tuples = new List<TupleLangValue>
            {
                new TupleLangValue([new StringLangValue("name"), new StringLangValue(field.FieldName)]),
                new TupleLangValue([new StringLangValue("isStatic"), new BoolLangValue(field.IsStatic)]),
                new TupleLangValue([new StringLangValue("isPublic"), new BoolLangValue(!field.HasModifier(AccessModifierType.Private))]),
                new TupleLangValue([new StringLangValue("isPrivate"), new BoolLangValue(field.HasModifier(AccessModifierType.Private))])
            };
            return new DictionaryLangValue(tuples);
        }
        throw new InvalidOperationException("对象不是类实例");
    }

    /// <summary>
    /// 动态调用方法
    /// </summary>
    public static object? InvokeMethod(object obj, string methodName, object args, VariateManager? manager)
    {
        if (obj is AnyLangValue anyValue)
        {
            if (args is not ListLangValue argsList)
            {
                throw new InvalidOperationException("参数必须是列表");
            }

            // 将 LangValueType 转换为 LangExpression
            var arguments = argsList.Values.Select(v => new ValueExpression(v)).Cast<LangExpression>().ToList();

            if (manager is null)
            {
                throw new InvalidOperationException("调用语言层方法需要变量管理器");
            }

            return anyValue.ReflectionInvokeMethod(methodName, arguments, manager);
        }

        // IL 模式下对象是动态程序集里的原生类型：按名称在 CLR 类型上查找并调用
        var nativeArguments = ToNativeArguments(args);
        var method = obj.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(candidate => candidate.Name == methodName &&
                                candidate.GetParameters().Length == nativeArguments.Length)
            .OrderBy(candidate => candidate.GetParameters().Length)
            .FirstOrDefault();
        if (method is null)
        {
            throw new InvalidOperationException($"找不到方法 {methodName}");
        }

        return method.Invoke(obj, nativeArguments);
    }

    /// <summary>
    /// 把解释器的参数列表或 IL 的原生集合统一成反射调用需要的实参数组。
    /// </summary>
    private static object?[] ToNativeArguments(object? args)
    {
        return args switch
        {
            null => [],
            ListLangValue list => [.. list.Values.Select(UnwrapLangValue)],
            object?[] array => array,
            System.Collections.IEnumerable enumerable => [.. enumerable.Cast<object?>()],
            _ => throw new InvalidOperationException("参数必须是列表")
        };
    }

    /// <summary>
    /// 把解释器的语言值转换成反射调用可用的原生值。
    /// </summary>
    private static object? UnwrapLangValue(LangValueType value) => value.GetValue();

    /// <summary>
    /// 动态获取字段值
    /// </summary>
    public static object? GetField(object obj, string fieldName)
    {
        if (obj is AnyLangValue anyValue)
        {
            return anyValue.ReflectionGetField(fieldName);
        }

        var field = FindNativeField(obj, fieldName);
        return field.GetValue(obj);
    }

    /// <summary>
    /// 在原生对象的 CLR 类型（含基类链）上查找字段。
    /// </summary>
    private static FieldInfo FindNativeField(object obj, string fieldName)
    {
        var type = obj.GetType();
        while (type is not null && type != typeof(object))
        {
            var field = type.GetField(fieldName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (field is not null)
            {
                return field;
            }

            type = type.BaseType;
        }

        throw new AttributeError(new NullLangValue(), fieldName, obj.GetType().Name);
    }

    /// <summary>
    /// 动态设置字段值
    /// </summary>
    public static void SetField(object obj, string fieldName, object? value)
    {
        if (obj is AnyLangValue anyValue)
        {
            if (value is not LangValueType langValue)
            {
                throw new InvalidOperationException("值必须是 LangValueType");
            }

            anyValue.ReflectionSetField(fieldName, langValue);
            return;
        }

        var field = FindNativeField(obj, fieldName);
        var fieldType = field.FieldType;
        var nativeValue = value is LangValueType langValue2 ? UnwrapLangValue(langValue2) : value;
        if (nativeValue is not null && fieldType.IsInstanceOfType(nativeValue))
        {
            field.SetValue(obj, nativeValue);
            return;
        }

        // 数值等可转换的场景交给 Convert
        field.SetValue(obj, nativeValue is null
            ? null
            : Convert.ChangeType(nativeValue, Nullable.GetUnderlyingType(fieldType) ?? fieldType));
    }

    /// <summary>
    /// 动态创建实例
    /// </summary>
    public static object? CreateInstance(string className, object args, VariateManager? manager)
    {
        // 先按 IL 动态程序集里的原生类型创建；找不到再回退到解释器的类模板。
        var nativeType = FindNativeType(className);
        if (nativeType is not null)
        {
            var instance = Activator.CreateInstance(nativeType);
            var nativeArguments = ToNativeArguments(args);
            var initMethods = nativeType
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(method => method.Name == "init")
                .ToList();

            if (initMethods.Count > 0)
            {
                // 参数个数完全匹配的重载：直接调用（与解释器 / 虚拟机的分派一致）。
                var matched = initMethods.FirstOrDefault(method =>
                    method.GetParameters().Length == nativeArguments.Length);
                if (matched is not null)
                {
                    matched.Invoke(instance, nativeArguments);
                    return instance;
                }

                // 没有精确匹配时校验必需参数：解释器 / 虚拟机在 init 缺少必需实参时
                // 报 ARGUMENT_ERROR，IL 不能静默跳过 init 直接返回实例。
                var candidate = initMethods
                    .OrderBy(method => method.GetParameters().Count(parameter => !parameter.IsOptional))
                    .First();
                var parameters = candidate.GetParameters();
                var requiredCount = parameters.Count(parameter => !parameter.IsOptional);
                if (nativeArguments.Length < requiredCount)
                {
                    var missing = parameters[nativeArguments.Length];
                    throw new ArgumentError(new SourcePosition(),
                        $"函数 'init' 的参数 '{missing.Name}' 缺少实参且没有默认值");
                }

                // 仅缺少带默认值的形参时维持旧行为：不调用 init（默认值补全由调用点负责）。
            }

            return instance;
        }

        if (args is not ListLangValue argsList)
        {
            throw new InvalidOperationException("参数必须是列表");
        }

        // 查找类型
        var typeTemplate = TypeTemplate.FindType(className);
        if (typeTemplate is null)
        {
            throw new NameError(new SourcePosition(), className);
        }

        // 创建实例
        var created = typeTemplate.CreateInstance(manager!);
        created.Init(manager!.Interpreter);

        // 调用 init 构造函数
        var arguments = argsList.Values.Select(v => new ValueExpression(v)).Cast<LangExpression>().ToList();
        created.CallInit(arguments, manager);

        return created;
    }

    /// <summary>
    /// 在 IL 动态程序集里按类名查找已生成的类型。
    /// </summary>
    private static Type? FindNativeType(string className)
    {
        // 优先在当前编译会话自己的动态程序集中查找，避免多宿主或并发执行时命中其他会话的同名类。
        if (RuntimeGlobalWriter.CurrentSessionAssembly is { } currentAssembly)
        {
            var sessionType = TryFindTypeInAssembly(currentAssembly, className);
            if (sessionType is not null)
            {
                return sessionType;
            }
        }

        // 同一进程里多次编译会生成多个同名动态程序集（测试逐条编译/执行），
        // 必须优先取最近创建的那个，否则可能命中上一个用例里的同名类。
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Reverse())
        {
            if (assembly.GetName().Name != "Old8LangDynamicAssembly")
            {
                continue;
            }

            var type = TryFindTypeInAssembly(assembly, className);
            if (type is not null)
            {
                return type;
            }
        }

        return null;
    }

    private static Type? TryFindTypeInAssembly(Assembly assembly, string className)
    {
        try
        {
            var directType = assembly.GetType(className, throwOnError: false);
            if (directType is not null)
            {
                return directType;
            }

            return assembly.GetTypes().FirstOrDefault(candidate => candidate.Name == className);
        }
        catch (ReflectionTypeLoadException ex)
        {
            // 动态程序集里可能还有未完成的类型，优先在已加载类型中查找
            return ex.Types.FirstOrDefault(candidate => candidate is not null && candidate.Name == className);
        }
    }

    /// <summary>
    /// 检查对象是否是指定类的实例
    /// </summary>
    public static bool IsInstanceOf(object obj, string className)
    {
        if (obj is AnyLangValue anyValue)
        {
            return anyValue.ClassId.IdName == className;
        }
        if (obj is BytecodeObjectInstance instance)
        {
            return instance.ClassName == className;
        }
        if (obj is IlClassInstance ilInstance)
        {
            return string.Equals(ilInstance.ClassName, className, StringComparison.Ordinal);
        }
        if (obj is not null && !string.IsNullOrEmpty(className))
        {
            // 契约（Docs/API_REFERENCE.md §2.4）：类名精确匹配，
            // 不沿继承链或接口实现链判断，因此只比较对象自身的 CLR 类型名。
            if (MatchesClrTypeName(obj.GetType(), className))
            {
                return true;
            }

            // 兜底匹配 Old8Lang 逻辑类型名（例如内置值类型）
            if (string.Equals(VMReflectionHelper.DescribeValueType(obj), className, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool MatchesClrTypeName(Type type, string expectedName)
    {
        if (type.Name == expectedName)
        {
            return true;
        }

        // 泛型 CLR 类型名形如 Box`1，兼容按基名 Box 匹配
        var tickIndex = type.Name.IndexOf('`');
        if (tickIndex > 0 && type.Name[..tickIndex] == expectedName)
        {
            return true;
        }

        // IL 特化泛型类名可能形如 Box$int，兼容按基名匹配
        var dollarIndex = type.Name.IndexOf('$');
        if (dollarIndex > 0 && type.Name[..dollarIndex] == expectedName)
        {
            return true;
        }

        return false;
    }

    private static bool HasClrField(Type type, string fieldName)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Instance | BindingFlags.Static |
                                   BindingFlags.DeclaredOnly;
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            if (current.GetField(fieldName, flags) is not null ||
                current.GetProperty(fieldName, flags) is not null)
            {
                return true;
            }
        }

        var template = TypeTemplate.FindType(type.Name);
        if (template is not null)
        {
            var metadata = template.BuildMetadata(new VariateManager());
            if (metadata.FieldTable.ContainsField(fieldName))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasClrMethod(Type type, string methodName)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Instance | BindingFlags.Static |
                                   BindingFlags.DeclaredOnly;
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            if (current.GetMethods(flags).Any(m => !m.IsSpecialName && m.Name == methodName))
            {
                return true;
            }
        }

        var template = TypeTemplate.FindType(type.Name);
        if (template is not null)
        {
            var metadata = template.BuildMetadata(new VariateManager());
            if (metadata.MethodTable.ContainsMethod(methodName))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 检查对象是否有指定方法
    /// </summary>
    public static bool HasMethod(object obj, string methodName)
    {
        if (obj is AnyLangValue anyValue)
        {
            return anyValue.Metadata.MethodTable.ContainsMethod(methodName);
        }
        if (obj is BytecodeObjectInstance instance)
        {
            var vm = VMContext.CurrentVM;
            if (vm != null)
            {
                var classMetadata = VMReflectionHelper.GetClassMetadataFromInstance(vm, instance);
                if (classMetadata != null)
                {
                    return VMReflectionHelper.HasMethod(vm, classMetadata, methodName);
                }
            }
        }
        if (obj is not null)
        {
            return HasClrMethod(obj.GetType(), methodName);
        }
        return false;
    }

    /// <summary>
    /// 检查对象是否有指定字段
    /// </summary>
    public static bool HasField(object obj, string fieldName)
    {
        if (obj is AnyLangValue anyValue)
        {
            return anyValue.Metadata.FieldTable.ContainsField(fieldName);
        }
        if (obj is BytecodeObjectInstance instance)
        {
            var vm = VMContext.CurrentVM;
            if (vm != null)
            {
                var classMetadata = VMReflectionHelper.GetClassMetadataFromInstance(vm, instance);
                if (classMetadata != null)
                {
                    return VMReflectionHelper.HasField(vm, classMetadata, fieldName);
                }
            }
        }
        if (obj is not null)
        {
            return HasClrField(obj.GetType(), fieldName);
        }
        return false;
    }

    /// <summary>
    /// 从类型名获取 TypeLangValue
    /// </summary>
    public static TypeLangValue GetType(string typeName)
    {
        var template = TypeTemplate.FindType(typeName);
        if (template is not null)
        {
            return new TypeLangValue(template);
        }

        if (TypeLangValue.TryResolveBuiltinTypeName(typeName, out var builtinName))
        {
            return new TypeLangValue(builtinName);
        }

        // 与解释器一致：缺失类型统一报 INVALID_OPERATION_ERROR，而不是被 IL 执行包装成
        // 通用 RUNTIME_ERROR。位置取最近一次语句标记，保持 IL 的定位精度。
        throw new InvalidOperationError(
            IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0),
            $"找不到类型: {typeName}");
    }

    /// <summary>
    /// 按名取类型值（任意实参的 IL 桥接入口）。
    /// </summary>
    /// <remarks>
    /// 解释器与虚拟机对非字符串实参统一报「类型名必须是字符串」。IL 原先直接按
    /// <see cref="GetType(string)"/> 发射调用，实参是 int 等非字符串时生成无效 IL
    /// （IL001），这里先按 <c>object</c> 接收再给出同一语言错误。
    /// </remarks>
    public static TypeLangValue GetTypeChecked(object? typeName)
    {
        if (typeName is not string name)
        {
            throw new InvalidOperationError(
                IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0),
                "类型名必须是字符串");
        }

        return GetType(name);
    }

    /// <summary>
    /// 获取所有已注册类型
    /// </summary>
    public static ListLangValue GetAllTypes()
    {
        var typeNames = TypeTemplate.GetAllRegisteredTypes();
        var typeValues = typeNames
            .Select(name => new TypeLangValue(name))
            .Cast<LangValueType>()
            .ToList();
        return new ListLangValue(typeValues);
    }

    /// <summary>
    /// 从对象获取类型
    /// </summary>
    public static TypeLangValue TypeOf(object? obj)
    {
        if (Error.Enhanced.BusinessErrorRuntime.GetTypeName(obj) is { } businessClassName)
        {
            return new TypeLangValue(businessClassName);
        }

        if (obj is AnyLangValue anyValue)
        {
            var className = anyValue.ClassId.IdName;
            var template = TypeTemplate.FindType(className);
            return template is not null ? new TypeLangValue(template) : new TypeLangValue(className);
        }

        if (obj is Old8Lang.Runtime.IlSupport.IlClassInstance classInstance)
        {
            return new TypeLangValue(classInstance.ClassName);
        }

        if (obj is not null)
        {
            var nativeTemplate = TypeTemplate.FindType(obj.GetType().Name);
            if (nativeTemplate is not null)
            {
                return new TypeLangValue(nativeTemplate);
            }
        }

        // 非类实例（基本类型、枚举值、集合、元组、null 等）与解释器/VM 统一返回语言类型名。
        return new TypeLangValue(VMReflectionHelper.DescribeValueType(obj));
    }

    /// <summary>
    /// 获取类型的详细信息
    /// </summary>
    public static DictionaryLangValue GetTypeInfo(string typeName)
    {
        var template = TypeTemplate.FindType(typeName);
        if (template is null)
        {
            throw new InvalidOperationException($"找不到类型: {typeName}");
        }

        // 需要一个 VariateManager 来构建元数据
        // 在 IL 模式下，我们需要从当前上下文获取
        // 这里暂时创建一个临时的 manager
        var manager = new VariateManager();
        var metadata = template.BuildMetadata(manager);

        return BuildTypeInfoDictionary(template, metadata);
    }

    /// <summary>
    /// 构建类型信息字典（反射辅助与 GetTypeInfo 全局函数共用）。
    /// </summary>
    internal static DictionaryLangValue BuildTypeInfoDictionary(TypeTemplate template,
        AST.Expression.AnyValues.ClassMetadata metadata)
    {
        var tuples = new List<TupleLangValue>
        {
            new TupleLangValue([new StringLangValue("name"), new StringLangValue(metadata.ClassName)]),
            new TupleLangValue([new StringLangValue("isInterface"), new BoolLangValue(metadata.IsInterface)]),
            new TupleLangValue([new StringLangValue("isAbstract"), new BoolLangValue(metadata.IsAbstract)]),
            new TupleLangValue([new StringLangValue("isMixin"), new BoolLangValue(metadata.IsMixin)]),
            new TupleLangValue([
                new StringLangValue("baseClass"),
                metadata.ParentClassName is not null
                    ? new StringLangValue(metadata.ParentClassName)
                    : new NullLangValue()
            ]),
            new TupleLangValue([
                new StringLangValue("interfaces"),
                new ListLangValue(
                    metadata.InterfaceNames
                        .Select(name => new StringLangValue(name))
                        .Cast<LangValueType>()
                        .ToList()
                )
            ]),
            new TupleLangValue([
                new StringLangValue("mixins"),
                new ListLangValue(
                    metadata.MixinNames
                        .Select(name => new StringLangValue(name))
                        .Cast<LangValueType>()
                        .ToList()
                )
            ]),
            new TupleLangValue([
                new StringLangValue("methods"),
                new ListLangValue(
                    metadata.MethodTable.GetAllMethodNames()
                        .Select(name => new StringLangValue(name))
                        .Cast<LangValueType>()
                        .ToList()
                )
            ]),
            new TupleLangValue([
                new StringLangValue("fields"),
                new ListLangValue(
                    metadata.FieldTable.GetAllFieldNames()
                        .Select(name => new StringLangValue(name))
                        .Cast<LangValueType>()
                        .ToList()
                )
            ]),
            new TupleLangValue([new StringLangValue("isGeneric"), new BoolLangValue(template.IsGeneric)])
        };

        return new DictionaryLangValue(tuples);
    }

}

/// <summary>
/// ValueExpression - 用于包装已求值的 LangValueType 为 LangExpression。
/// Accept 直接返回包装值，避免对已求值结果再次触发 AST 求值（生成器步进、复合字面量重算）。
/// </summary>
public class ValueExpression(LangValueType value) : LangExpression
{
    public override TResult Accept<TResult>(AST.Visitor.IVisitor<TResult> visitor)
    {
        // ValueExpression 是一个辅助类，直接返回值
        return (TResult)(object)value;
    }
}
