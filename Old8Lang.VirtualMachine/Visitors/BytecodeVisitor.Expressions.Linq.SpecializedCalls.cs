using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Expressions.Linq.</summary>
public partial class BytecodeVisitor
{

    /// <summary>
    /// 生成「创建特化类实例并调用构造函数」的字节码。
    /// </summary>
    /// <param name="constructorClassName">参数。</param>
    /// <param name="initializers">参数。</param>
    /// <param name="className">原始（泛型）类名，用于找与类同名的构造函数。</param>
    /// <param name="typeArgNames">已解析的类型实参名。</param>
    /// <param name="callArguments">构造实参；为 null 时不带参数。</param>
    private void EmitSpecializedClassInstantiation(string className, string constructorClassName,
        List<string> typeArgNames, IReadOnlyList<LangExpression>? callArguments,
        IReadOnlyList<ObjectInitializerMember>? initializers = null,
        IReadOnlyList<NamedArgument>? namedArguments = null)
    {
        // 获取泛型类模板
        _ = _compiler.GenericClasses[className];

        // 构建特化类名：ClassName$Type1_Type2_...
        var specializedClassName = EnsureSpecializedClass(className, typeArgNames);

        // 生成创建对象的字节码
        Emit(OpCode.NewObject, specializedClassName);

        // 查找并调用构造函数（优先 init，其次与原始类同名的方法）。
        // 泛型特化类自身通常不声明 init，构造函数继承自父类特化（IntBox$int -> Box$int），
        // 只查自己的 Methods 会漏掉继承来的 init 而让字段停留在默认值（批次 44）。
        var classMetadata = _compiler.GetClassMetadata(specializedClassName);
        string? constructorName = null;

        for (var currentClass = classMetadata;
             currentClass != null && constructorName == null;
             currentClass = string.IsNullOrEmpty(currentClass.BaseClassName)
                 ? null
                 : _compiler.GetClassMetadata(currentClass.BaseClassName))
        {
            // 优先查找 init 方法
            if (currentClass.Methods.Any(m => m.Name == "init"))
            {
                constructorName = "init";
            }
            // 其次查找与原始类名相同的方法
            else if (currentClass.Methods.Any(m => m.Name == constructorClassName))
            {
                constructorName = constructorClassName;
            }
        }

        // 如果找到构造函数，调用它
        var namedCount = namedArguments?.Count ?? 0;
        if (constructorName != null && (callArguments != null || namedCount > 0))
        {
            // 复制对象引用，因为 CallMethod 会消耗它
            Emit(OpCode.Dup);

            // 生成位置参数与命名参数的值（命名值位于栈顶尾部）
            if (callArguments != null)
            {
                foreach (var arg in callArguments)
                {
                    arg.Accept(this);
                }
            }

            if (namedArguments != null)
            {
                foreach (var namedArg in namedArguments)
                {
                    namedArg.Value.Accept(this);
                }
            }

            // 调用构造函数
            // CallMethod 操作数: [argCount, methodName, namedArgNames?]
            // argCount 包括对象本身 + 实际参数
            int totalArgCount = (callArguments?.Count ?? 0) + namedCount + 1; // +1 for 'this'
            if (namedCount > 0)
            {
                var namedArgNames = namedArguments!.Select(na => na.Name).ToArray();
                Emit(OpCode.CallMethod, new object[] { totalArgCount, constructorName, namedArgNames });
            }
            else
            {
                Emit(OpCode.CallMethod, new object[] { totalArgCount, constructorName });
            }


            // 实例已经留在栈上（NewObject 创建 + Dup 保留引用），
            // 构造函数自身的返回值（无返回值时是一个 VoidLangValue 占位）必须丢弃
            Emit(OpCode.Pop);
        }

        if (initializers is { Count: > 0 })
        {
            foreach (var member in initializers)
            {
                Emit(OpCode.Dup);
                member.Value.Accept(this);
                Emit(OpCode.SetField, "\u0001" + member.Name);
            }
        }
        Emit(OpCode.SetField, "\u0002__validate_required");
    }

    /// <summary>
    /// 处理泛型函数调用
    /// </summary>
    private void HandleGenericFunctionCall(GenericInstanceExpression node, string funcName)
    {
        // 获取泛型函数定义
        var genericFunc = _compiler.GenericFunctions[funcName];

        // 构建特化函数名：FuncName$Type1_Type2_...
        // 泛型函数体里写 f<T>(...) 时，T 要先按当前特化映射换成实际类型，否则会生成 f$T 这种特化
        var typeArgNames = ResolveGenericTypeArgumentNames(node.TypeArguments);
        var specializedFuncName = $"{funcName}${string.Join("_", typeArgNames)}";

        // 检查是否已经生成过特化函数（递归调用时内层直接按名字发指令，不重复生成）
        EnsureSpecializedFunction(genericFunc, typeArgNames, specializedFuncName);

        if (node.CallArguments is not null &&
            (CallSpreadRuntime.HasSpread(node.CallArguments) || node.NamedArgs is { Count: > 0 }))
        {
            EmitCallSpreadArguments(node.CallArguments!, node.NamedArgs, specializedFuncName,
                _compiler.GetFunctionIndex(specializedFuncName), dynamicKind: false);
            return;
        }

        // 生成调用参数的字节码
        if (node.CallArguments != null)
        {
            IReadOnlyDictionary<string, ITypeInfo>? explicitTypeArguments = null;
            if (genericFunc.GenericParameters is not null)
            {
                var mapping = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
                for (var i = 0; i < genericFunc.GenericParameters.Count && i < typeArgNames.Count; i++)
                {
                    mapping[genericFunc.GenericParameters[i].Name] = new PrimitiveTypeInfo(typeArgNames[i]);
                }

                explicitTypeArguments = mapping;
            }

            for (var i = 0; i < node.CallArguments.Count; i++)
            {
                var arg = node.CallArguments[i];
                List<string>? expectedLambdaParamTypes = null;
                if (arg is FuncLangValue or LambdaExpression &&
                    genericFunc.Ids is not null && i < genericFunc.Ids.Count)
                {
                    expectedLambdaParamTypes = GenericTypeInference.ResolveFunctionParameterTypes(
                        genericFunc.Ids[i].AssumptionType, explicitTypeArguments);
                }

                if (expectedLambdaParamTypes is not null)
                {
                    _compiler.ExpectedLambdaParamTypeNames.Push(expectedLambdaParamTypes);
                }

                try
                {
                    arg.Accept(this);
                }
                finally
                {
                    if (expectedLambdaParamTypes is not null)
                    {
                        _compiler.ExpectedLambdaParamTypeNames.Pop();
                    }
                }
            }
        }

        // 生成函数调用字节码
        int argCount = node.CallArguments?.Count ?? 0;
        Emit(OpCode.Call, new object[] { argCount, specializedFuncName });
    }
}
