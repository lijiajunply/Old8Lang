using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>类成员 IL 声明辅助：运算符方法名、方法属性/声明、构造与接口成员生成及运算符桥接。</summary>
internal static class ClassConstructorAndInterfaceEmitter
{
    /// <summary>运算符方法名集合。</summary>
    internal static readonly HashSet<string> OperatorNames =
    [
        "_add", "_sub", "_mul", "_div", "_mod", "_pow",
        "_neg", "_not",
        "_eq", "_lt", "_gt", "_le", "_ge",
        "_getitem", "_setitem"
    ];




    internal static MethodAttributes GetMethodAttributes(ClassMemberId memberId, bool staticMethod)
    {
        var visibility = MethodAttributes.Public;
        if (memberId.HasModifier(AccessModifierType.Private))
            visibility = MethodAttributes.Private;
        else if (memberId.HasModifier(AccessModifierType.Protected))
            visibility = MethodAttributes.Family;
        return visibility | (staticMethod
            ? MethodAttributes.Static
            : MethodAttributes.Virtual) | MethodAttributes.HideBySig;
    }

    /// <summary>
    /// 定义类的构造函数
    /// </summary>
    /// <param name="classContract">参数。</param>
    /// <param name="typeBuilder">类型构建器</param>
    /// <param name="baseType">基类类型</param>
    /// <param name="fieldBuilders">字段列表</param>
    /// <param name="local">局部变量管理器</param>
    internal static void DefineConstructor(TypeBuilder typeBuilder, Type baseType,
        List<(FieldInfo, LangExpression)> fieldBuilders, LocalManager local,
        Runtime.Contracts.BoundClassContract? classContract = null)
    {
        // 定义无参数构造函数
        var constructorBuilder = typeBuilder.DefineConstructor(
            MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName | MethodAttributes.HideBySig,
            CallingConventions.Standard | CallingConventions.HasThis,
            Type.EmptyTypes);

        // 保存到LocalManager，以便在方法中创建实例
        local.CurrentConstructorBuilder = constructorBuilder;
        
        var ctorIl = constructorBuilder.GetILGenerator(64 * 1024);

        // 1. 调用基类的无参数构造函数
        ctorIl.Emit(OpCodes.Ldarg_0);
        var baseCtor = baseType.GetConstructor(Type.EmptyTypes) ??
                       baseType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                           .FirstOrDefault(ctor => ctor.GetParameters().Length == 0);

        if (baseCtor is not null)
        {
            ctorIl.Emit(OpCodes.Call, baseCtor);
        }

        // 2. 初始化实例字段
        foreach (var (fieldBuilder, initExpr) in fieldBuilders)
        {
            // 未初始化的值类型字段由 CLR 赋予默认值，不能向其写入 null。
            if (initExpr is ILiteralSyntax { Kind: LiteralKind.Null } && fieldBuilder.FieldType.IsValueType)
            {
                continue;
            }
            // 加载 this
            ctorIl.Emit(OpCodes.Ldarg_0);

            // 创建临时 LocalManager 用于字段初始化
            var tempLocal = new LocalManager
            {
                FilePath = "",
                Interpreter = null,
                Globals = local.Globals,
                CompilationSession = local.CompilationSession,
                SessionModuleProvider = local.SessionModuleProvider,
                DynamicAssembly = local.DynamicAssembly,
                DynamicModule = local.DynamicModule
            };

            // 加载字段的初始值
            initExpr.Accept(RuntimeVisitors.CreateCompiler(ctorIl, tempLocal));

            var initializerType = initExpr.Accept(new TypeInferenceVisitor(tempLocal)) ?? typeof(object);
            if (fieldBuilder.FieldType == typeof(object) && initializerType.IsValueType)
            {
                ctorIl.Emit(OpCodes.Box, initializerType);
            }
            else if (fieldBuilder.FieldType.IsValueType && initializerType == typeof(object))
            {
                ctorIl.Emit(OpCodes.Unbox_Any, fieldBuilder.FieldType);
            }

            // 存储到字段
            ctorIl.Emit(OpCodes.Stfld, fieldBuilder);
        }

        // 3. 构造完成后执行一次类型不变量检查（无显式 init 的默认构造路径）
        if (classContract is { HasInvariants: true })
        {
            Runtime.Contracts.ContractIlEmitter.EmitExitChecks(
                ctorIl, null, classContract, null, null,
                il => il.Emit(OpCodes.Ldarg_0),
                name => local.FieldVar.TryGetValue(name, out var field) ? field : null);
        }

        // 4. 返回
        ctorIl.Emit(OpCodes.Ret);
    }
    /// <summary>
    /// 定义接口的方法
    /// </summary>
    /// <param name="typeBuilder">类型构建器</param>
    /// <param name="memberId">成员ID</param>
    /// <param name="funcValue">函数值</param>
    /// <param name="local">局部变量管理器</param>
    internal static void DefineInterfaceMethod(TypeBuilder typeBuilder, ClassMemberId memberId, FuncLangValue funcValue,
        LocalManager local)
    {
        // 获取方法名称
        string methodName = memberId.IdName;

        // 创建一个新的LocalManager实例，继承外部的函数和类定义
        var methodLocal = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            InClassEnv = typeBuilder,
            CurrentConstructorBuilder = local.CurrentConstructorBuilder,
            CurrentInitMethodBuilder = local.CurrentInitMethodBuilder,
            Globals = local.Globals,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule
        };

        // 继承外部的函数定义（包括内置函数如 PrintLine）
        foreach (var kvp in local.DelegateVar)
        {
            methodLocal.DelegateVar[kvp.Key] = kvp.Value;
        }

        foreach (var kvp in local.GlobalStaticClasses)
            methodLocal.GlobalStaticClasses[kvp.Key] = kvp.Value;

        // 继承外部的类定义
        foreach (var kvp in local.ClassVar)
        {
            methodLocal.ClassVar[kvp.Key] = kvp.Value;
        }

        // 获取参数类型（不包含 this，this 是隐式的）
        var parameterTypes = new List<Type>();

        // 添加方法参数，并将它们添加到LocalVarTypes中，以便OutputType能正确推断类型
        if (funcValue.Ids is not null)
        {
            foreach (var paramId in funcValue.Ids)
            {
                Type paramType;
                try
                {
                    paramType = paramId.Accept(new TypeInferenceVisitor(methodLocal))!;
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    paramType = typeof(object);
                }

                parameterTypes.Add(paramType);
                // 将参数类型添加到LocalVarTypes中，以便在获取返回类型时能正确推断
                methodLocal.LocalVarTypes[paramId.IdName] = paramType;
            }
        }

        // 获取返回类型（现在methodLocal中已经有参数信息了）
        Type returnType;
        try
        {
            returnType = funcValue.Accept(new TypeInferenceVisitor(methodLocal))!;
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            returnType = typeof(void);
        }

        // 定义接口方法（必须是抽象的）
        typeBuilder.DefineMethod(
            methodName,
            MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual,
            returnType,
            [.. parameterTypes]);
    }
    /// <summary>
    /// 定义类的方法
    /// </summary>
    /// <param name="typeBuilder">类型构建器</param>
    /// <param name="memberId">成员ID</param>
    /// <param name="funcValue">函数值</param>
    /// <param name="local">局部变量管理器</param>
    /// <returns>方法构建器</returns>
    internal static MethodBuilder DefineMethod(TypeBuilder typeBuilder, ClassMemberId memberId, FuncLangValue funcValue,
        LocalManager local)
    {
        return ClassMethodBodyIlEmitter.DefineMethodInternal(typeBuilder, memberId, funcValue, local, 
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig);
    }

    /// <summary>
    /// 生成运算符重载的桥接方法（供普通类与泛型特化类复用）
    /// </summary>
    internal static void GenerateOperatorBridge(TypeBuilder typeBuilder, string methodName, MethodBuilder userMethod, Type[] paramTypes, Type returnType)
    {
        // 1. 确定期望的基类方法签名
        Type expectedReturnType = typeof(object);
        Type[] expectedParamTypes = [typeof(object)];

        if (methodName == "_setitem")
        {
            expectedReturnType = typeof(void);
            expectedParamTypes = [typeof(object), typeof(object)];
        }
        else if (methodName == "_neg")
        {
            expectedReturnType = typeof(object);
            expectedParamTypes = Type.EmptyTypes;
        }
        else if (methodName == "_not")
        {
            expectedReturnType = typeof(bool);
            expectedParamTypes = Type.EmptyTypes;
        }
        else if (methodName is "_eq" or "_lt" or "_gt" or "_le" or "_ge")
        {
            expectedReturnType = typeof(bool);
            expectedParamTypes = [typeof(object)];
        }

        // 参数个数不匹配时不生成桥接（保留用户普通方法，避免生成非法 IL）
        if (paramTypes.Length != expectedParamTypes.Length)
        {
            return;
        }

        // 2. 检查用户方法是否已经完全匹配 LangObject 基类虚方法签名
        bool signatureMatches = returnType == expectedReturnType &&
                                paramTypes.SequenceEqual(expectedParamTypes);

        if (signatureMatches)
        {
            // 签名完全匹配且用户方法已带 Public | Virtual | HideBySig，会自动重写基类虚方法
            return;
        }

        var baseMethod = typeof(Runtime.LangObject).GetMethod(methodName, expectedParamTypes);
        if (baseMethod is null)
        {
            return;
        }

        // 3. 定义显式重写桥接方法，避免同名同参不同返回类型引发反射 AmbiguousMatchException
        var bridgeMethod = typeBuilder.DefineMethod(
            $"__op_bridge_{methodName}",
            MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
            expectedReturnType,
            expectedParamTypes);

        typeBuilder.DefineMethodOverride(bridgeMethod, baseMethod);

        var il = bridgeMethod.GetILGenerator(64 * 1024);

        // 4. 加载 this
        il.Emit(OpCodes.Ldarg_0);

        // 5. 加载参数并进行类型转换
        for (int i = 0; i < expectedParamTypes.Length; i++)
        {
            il.Emit(OpCodes.Ldarg, i + 1);
            var targetType = paramTypes[i];
            if (targetType == typeof(double))
            {
                il.Emit(OpCodes.Call, typeof(Convert).GetMethod(nameof(Convert.ToDouble), [typeof(object)])!);
            }
            else if (targetType != typeof(object))
            {
                il.Emit(targetType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, targetType);
            }
        }

        // 6. 调用用户方法（非虚调用自身实现，避免递归）
        il.Emit(OpCodes.Call, userMethod);

        // 7. 处理返回值
        if (expectedReturnType == typeof(void))
        {
            if (returnType != typeof(void))
            {
                il.Emit(OpCodes.Pop);
            }
        }
        else if (expectedReturnType == typeof(object))
        {
            if (returnType == typeof(void))
            {
                il.Emit(OpCodes.Ldnull);
            }
            else if (returnType.IsValueType)
            {
                il.Emit(OpCodes.Box, returnType);
            }
        }
        else if (expectedReturnType == typeof(bool) && returnType != typeof(bool))
        {
            if (returnType == typeof(void))
            {
                il.Emit(OpCodes.Ldnull);
            }
            else if (returnType.IsValueType)
            {
                il.Emit(OpCodes.Box, returnType);
            }

            il.Emit(OpCodes.Ldstr, methodName);
            il.Emit(OpCodes.Call,
                typeof(Runtime.LangObject).GetMethod(nameof(Runtime.LangObject.EnsureBoolResult))!);
        }

        il.Emit(OpCodes.Ret);
    }
}
