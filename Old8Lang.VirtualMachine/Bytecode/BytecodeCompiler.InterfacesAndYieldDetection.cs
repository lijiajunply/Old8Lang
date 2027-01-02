using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    /// <summary>
    /// 检测语句块中是否包含yield语句
    /// </summary>
    public bool ContainsYieldStatement(BlockStatement block)
    {
        return ContainsYieldInStatements(block.OtherStatements);
    }

    /// <summary>
    /// 递归检测语句列表中是否包含yield语句
    /// </summary>
    private bool ContainsYieldInStatements(IEnumerable<OldStatement> statements)
    {
        foreach (var stmt in statements)
        {
            if (stmt is YieldStatement)
                return true;

            // 递归检查子语句（使用索引器遍历）
            for (int i = 0; i < stmt.Count; i++)
            {
                var child = stmt[i];
                if (child != null && ContainsYieldInStatement(child))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 检测单个语句中是否包含yield
    /// </summary>
    private bool ContainsYieldInStatement(OldStatement stmt)
    {
        if (stmt is YieldStatement)
            return true;

        if (stmt is BlockStatement blockStmt)
            return ContainsYieldStatement(blockStmt);

        // 递归检查子语句
        for (int i = 0; i < stmt.Count; i++)
        {
            var child = stmt[i];
            if (child != null && ContainsYieldInStatement(child))
                return true;
        }

        return false;
    }

    // ===== 接口和 Mixin 支持 =====

    /// <summary>
    /// 声明接口定义
    /// </summary>
    public void DeclareInterface(string interfaceName, List<string> methods, List<string> parentInterfaces)
    {
        var interfaceMetadata = new InterfaceMetadata
        {
            Name = interfaceName,
            Methods = methods,
            ParentInterfaces = parentInterfaces
        };

        _bytecodeFile.Interfaces.Add(interfaceMetadata);
    }

    /// <summary>
    /// 检查是否是接口名称
    /// </summary>
    public bool IsInterfaceName(string name)
    {
        return _bytecodeFile.Interfaces.Any(i => i.Name == name);
    }

    /// <summary>
    /// 获取接口元数据
    /// </summary>
    public InterfaceMetadata? GetInterfaceMetadata(string name)
    {
        return _bytecodeFile.Interfaces.FirstOrDefault(i => i.Name == name);
    }

    /// <summary>
    /// 获取接口的所有方法（包括父接口的方法）
    /// </summary>
    public List<string> GetAllInterfaceMethods(string interfaceName)
    {
        var result = new HashSet<string>();
        var visited = new HashSet<string>();
        CollectInterfaceMethods(interfaceName, result, visited);
        return [.. result];
    }

    /// <summary>
    /// 递归收集接口的所有方法（包括父接口）
    /// </summary>
    private void CollectInterfaceMethods(string interfaceName, HashSet<string> methods, HashSet<string> visited)
    {
        if (visited.Contains(interfaceName))
            return;
        visited.Add(interfaceName);

        var interfaceMetadata = GetInterfaceMetadata(interfaceName);
        if (interfaceMetadata == null)
            return;

        // 添加当前接口的方法
        foreach (var method in interfaceMetadata.Methods)
        {
            methods.Add(method);
        }

        // 递归收集父接口的方法
        foreach (var parentInterface in interfaceMetadata.ParentInterfaces)
        {
            CollectInterfaceMethods(parentInterface, methods, visited);
        }
    }

    /// <summary>
    /// 把源码里的 `with A, B` 列表转换成「优先级从高到低」的列表（后者优先）。
    /// </summary>
    private static List<string> ToMixinPriorityOrder(List<string>? mixinNames)
    {
        if (mixinNames is not { Count: > 0 })
        {
            return [];
        }

        var ordered = new List<string>(mixinNames.Count);
        for (var i = mixinNames.Count - 1; i >= 0; i--)
        {
            if (!ordered.Contains(mixinNames[i]))
            {
                ordered.Add(mixinNames[i]);
            }
        }

        return ordered;
    }

    private void MergeMixinFieldsIntoClass(ClassMetadata classMetadata, List<string> mixinNames, HashSet<string> visited)
    {
        foreach (var mixinName in mixinNames)
        {
            if (!visited.Add(mixinName))
            {
                continue;
            }

            var mixin = _bytecodeFile.Mixins.FirstOrDefault(m => m.Name == mixinName);
            if (mixin == null)
            {
                continue;
            }

            // 列表本身已按优先级排序：先收本 mixin 的字段，再展开它的父 mixin，
            // 保证「自身 > 后混入 > 先混入 > extends 父 mixin」且同名只登记一次。
            foreach (var field in mixin.Fields)
            {
                if (classMetadata.Fields.All(f => f.Name != field.Name))
                {
                    classMetadata.Fields.Add(field);
                }
            }

            if (mixin.Mixins.Count > 0)
            {
                MergeMixinFieldsIntoClass(classMetadata, mixin.Mixins, visited);
            }
        }
    }

    /// <summary>
    /// 声明 Mixin 定义
    /// </summary>
    public void DeclareMixin(
        string mixinName,
        List<(string methodName, FuncLangValue funcValue)> methods,
        List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)>? fields = null,
        List<string>? parentMixins = null,
        List<(string methodName, AsyncFuncLangValue funcValue)>? asyncMethods = null)
    {
        var mixinMetadata = new MixinMetadata
        {
            Name = mixinName,
            Methods = [],
            Fields = [],
            Mixins = parentMixins ?? []
        };

        // 处理 Mixin 字段
        if (fields != null)
        {
            foreach (var (fieldName, fieldType, initialValue, accessModifier) in fields)
            {
                var fieldMetadata = new FieldMetadata
                {
                    Name = fieldName,
                    AccessModifier = accessModifier,
                    IsStatic = false,
                    TypeName = string.IsNullOrEmpty(fieldType) ? null : fieldType
                };

                if (initialValue != null && TryEvaluateConstantExpression(initialValue, out var constantValue) &&
                    IsStorableDefaultConstant(constantValue))
                {
                    if (constantValue == null)
                    {
                        fieldMetadata.IsDefaultNull = true;
                        fieldMetadata.DefaultValueIndex = -1;
                    }
                    else
                    {
                        fieldMetadata.DefaultValueIndex = ConstantPool.AddConstant(constantValue);
                    }
                }
                else if (initialValue != null)
                {
                    CompileDeferredFieldInitializer(mixinName, fieldName, initialValue);
                    fieldMetadata.DefaultValueIndex = DeferredFieldInitializerMarker;
                }
                else
                {
                    fieldMetadata.IsDefaultNull = true;
                    fieldMetadata.DefaultValueIndex = -1;
                }

                mixinMetadata.Fields.Add(fieldMetadata);
            }
        }

        // 编译所有 Mixin 方法
        //
        // Mixin 方法体里直接写字段名（`return "tag:" + tag`）和类方法一样是 `this.tag`：
        // 字段名能不能识别取决于当前类上下文，因此这里临时把 _currentClass 指向
        // 「mixin 自身 + 父 mixin」的字段集合，否则这些名字会退化成全局变量查找。
        var mixinFieldContext = new ClassMetadata { Name = mixinName };
        mixinFieldContext.Fields.AddRange(mixinMetadata.Fields);
        if (mixinMetadata.Mixins.Count > 0)
        {
            MergeMixinFieldsIntoClass(mixinFieldContext, mixinMetadata.Mixins, new HashSet<string>(StringComparer.Ordinal));
        }

        // 静态成员挂在同名「静态外壳」类上（调用方已先行登记）。方法体里的裸名静态字段
        // 必须落到外壳的类级存储，才能与限定名 `MixinName.field` 共享；父 mixin 的静态字段
        // 沿 Mixins 链由 GetStaticFieldOwner 解析到对应外壳。
        mixinFieldContext.Mixins.AddRange(mixinMetadata.Mixins);
        if (GetClassMetadata(mixinName) is { } staticHolder)
        {
            mixinFieldContext.StaticFields.AddRange(staticHolder.StaticFields);
        }

        // 先登记全部方法签名（占位元数据），再编译方法体：mixin 方法体里的裸名调用
        // 与类方法同样按隐式 this 解析。签名先就位后，方法体才能命中写在后面的
        // 同类 mixin 方法；方法体编译完成后回填 Function。
        var methodBodies = new List<(string MethodName, MethodMetadata Method, FuncLangValue Body)>(methods.Count);
        foreach (var (methodName, funcValue) in methods)
        {
            var methodMetadata = new MethodMetadata
            {
                Name = methodName,
                IsStatic = false
            };
            mixinMetadata.Methods.Add(methodMetadata);
            methodBodies.Add((methodName, methodMetadata, funcValue));
        }

        var asyncMethodBodies = new List<(string MethodName, MethodMetadata Method, AsyncFuncLangValue Body)>();
        if (asyncMethods is not null)
        {
            foreach (var (methodName, funcValue) in asyncMethods)
            {
                var methodMetadata = new MethodMetadata
                {
                    Name = methodName,
                    IsStatic = false,
                    Function = new FunctionMetadata { Name = methodName, IsAsync = true }
                };
                mixinMetadata.Methods.Add(methodMetadata);
                asyncMethodBodies.Add((methodName, methodMetadata, funcValue));
            }
        }

        // 方法体里的裸名方法要沿 mixin 自身与父 mixin 的方法表解析，
        // 查找表是 _bytecodeFile.Mixins，因此元数据必须在编译方法体之前入表。
        _bytecodeFile.Mixins.Add(mixinMetadata);

        var previousClass = _currentClass;
        _currentClass = mixinFieldContext;

        try
        {
            foreach (var (methodName, methodMetadata, funcValue) in methodBodies)
            {
                var paramNames = new List<string>();
                var paramTypes = new List<string>();
                if (funcValue.Ids is not null)
                {
                    foreach (var id in funcValue.Ids)
                    {
                        paramNames.Add(id.IdName);
                        paramTypes.Add(id.AssumptionType);
                    }
                }

                var (defaultValues, defaultInitializerIndices) = PrepareParameterDefaults(
                    $"{mixinName}.{methodName}",
                    funcValue.Ids,
                    includeReceiverParameter: true,
                    receiverType: mixinName);

                // Mixin 方法需要在参数列表开头添加 this 参数
                // 因为 CallMethod 指令会将对象作为第一个参数传递
                paramNames.Insert(0, "this");
                paramTypes.Insert(0, mixinName); // this 的类型是 mixin 名

                var mixinMethodDiscards = ComputeDiscardParameters(funcValue.Ids);
                if (mixinMethodDiscards is not null)
                {
                    mixinMethodDiscards.Insert(0, false); // Mixin 方法的 this 参数占首位
                }

                var functionMetadata = CompileFunction(
                    $"{mixinName}.{methodName}",
                    paramNames,
                    paramTypes,
                    defaultValues,
                    funcValue.BlockStatement,
                    discardParameters: mixinMethodDiscards,
                    declarationPosition: funcValue.Position,
                    defaultInitializerIndices: defaultInitializerIndices
                );

                methodMetadata.Function = functionMetadata;
            }

            foreach (var (methodName, methodMetadata, funcValue) in asyncMethodBodies)
            {
                var paramNames = new List<string>();
                var paramTypes = new List<string>();
                var paramsIndex = -1;
                if (funcValue.Ids is not null)
                {
                    for (var i = 0; i < funcValue.Ids.Count; i++)
                    {
                        paramNames.Add(funcValue.Ids[i].IdName);
                        paramTypes.Add(funcValue.Ids[i].AssumptionType);
                        if (funcValue.Ids[i].IsParams) paramsIndex = i;
                    }
                }

                var (defaultValues, defaultInitializerIndices) = PrepareParameterDefaults(
                    $"{mixinName}.{methodName}",
                    funcValue.Ids,
                    includeReceiverParameter: true,
                    receiverType: mixinName);

                paramNames.Insert(0, "this");
                paramTypes.Insert(0, mixinName);
                if (paramsIndex >= 0) paramsIndex++;

                var discards = ComputeDiscardParameters(funcValue.Ids);
                if (discards is not null)
                    discards.Insert(0, false);

                var declaredReturn = funcValue.Id?.AssumptionType ?? "";
                methodMetadata.Function = ContainsYieldStatement(funcValue.BlockStatement)
                    ? CompileAsyncGeneratorFunction(
                        $"{mixinName}.{methodName}", paramNames, paramTypes, defaultValues,
                        funcValue.BlockStatement, paramsIndex, declaredReturn,
                        discards, funcValue.Position, defaultInitializerIndices, null)
                    : CompileAsyncFunction(
                        $"{mixinName}.{methodName}", paramNames, paramTypes, defaultValues,
                        funcValue.BlockStatement, paramsIndex, declaredReturn, null,
                        discards, funcValue.Position, defaultInitializerIndices);
            }
        }
        finally
        {
            _currentClass = previousClass;
        }
    }

    /// <summary>
    /// 为 mixin 的静态成员登记一个同名「静态外壳」类。
    /// </summary>
    /// <remarks>
    /// 字节码格式里 mixin 只承载实例字段/方法；`MixinName.count` / `MixinName.method()`
    /// 需要像类一样从类型级存储读取，因此把静态成员放进 <see cref="ClassMetadata"/>，
    /// 让它进入全局类表与静态字段表。外壳只含静态成员，不参与混入展开（展开查 Mixins 表）。
    /// </remarks>
    public void DeclareMixinStaticHolder(
        string mixinName,
        List<(string fieldName, string fieldType, LangExpression initialValue, AccessModifier accessModifier)> staticFields,
        List<(string methodName, FuncLangValue funcValue, AccessModifier accessModifier)> staticMethods,
        List<(string methodName, AsyncFuncLangValue funcValue, AccessModifier accessModifier)>? asyncStaticMethods = null)
    {
        if (staticFields.Count == 0 && staticMethods.Count == 0 &&
            (asyncStaticMethods is null || asyncStaticMethods.Count == 0))
        {
            return;
        }

        // 与 mixin 同名的类已经存在时保持既有类（类与 mixin 重名按类处理）。
        if (GetClassMetadata(mixinName) != null)
        {
            return;
        }

        var methods = staticMethods
            .Select(method => (method.methodName, method.funcValue, isStatic: true, method.accessModifier))
            .ToList();
        var asyncMethods = asyncStaticMethods?
            .Select(method => (method.methodName, method.funcValue, isStatic: true, method.accessModifier))
            .ToList();

        DeclareClass(
            mixinName,
            new List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)>(),
            staticFields,
            methods,
            parentClassName: null,
            asyncMethods: asyncMethods);

        if (GetClassMetadata(mixinName) is { } holder)
        {
            holder.IsMixin = true;
        }
    }
} 
