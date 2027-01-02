using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 函数和类定义
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitFuncInit(FuncInit node)
    {
        MarkPosition(node);
        // 编译函数定义
        var funcValue = node.GetFuncValue();
        var funcName = funcValue.Id?.IdName ?? "<lambda>";

        // 检查是否是泛型函数
        if (funcValue.GenericParameters is { Count: > 0 })
        {
            // 泛型函数：注册到泛型函数缓存，不立即编译
            _compiler.RegisterGenericFunction(funcName, funcValue);
            return null;
        }

        // 非泛型函数：正常编译
        var paramNames = funcValue.Ids?.Select(id => id.IdName).ToList() ?? [];
        var paramTypes = funcValue.Ids?.Select(id => ResolveGenericAnnotation(id.AssumptionType) ?? "").ToList() ?? [];

        // 检查函数是否已经被编译过。
        // 函数体内的同名嵌套函数属于各自的外层函数，重复的名字不能共用编译结果，
        // 因此只按本层作用域的登记判断。
        // 顶层的同名函数按「名字 + 形参类型」区分重载：只有签名完全相同的重复访问才复用，
        // 不同签名的专用重载各自编译一份，调用点才能按实参类型选中它们。
        bool isNestedFunction = _compiler.IsCompilingFunctionBody;
        bool alreadyCompiled = isNestedFunction
            ? _compiler.IsNestedFunctionDeclaredHere(funcName)
            : _compiler.HasTopLevelOverload(funcName, paramTypes);

        // 提取 params 参数索引（默认值在捕获分析后编译，供闭包共享外层捕获）
        int paramsIndex = -1;
        if (funcValue.Ids != null)
        {
            for (int i = 0; i < funcValue.Ids.Count; i++)
            {
                if (funcValue.Ids[i].IsParams)
                {
                    paramsIndex = i;
                }
            }
        }

        // 获取返回类型
        var returnType = ResolveGenericAnnotation(funcValue.Id?.AssumptionType) ?? "";

        // 如果函数还没有被编译过，编译函数体
        //
        // 嵌套具名函数可能引用外层函数的局部变量。这种名字在函数体里既不是局部变量
        // 也不是全局变量，不加处理会被 VisitLangId 降级成 LoadGlobal，运行时查全局表
        // 失败并报「名称 'x' 未定义」（连带 0:0 的错位位置）。因此这里与 lambda 一样
        // 做捕获分析，把捕获值随 MakeClosure 一起绑定。
        // 顶层函数没有外层局部变量，分析结果为空，行为与以往完全一致。
        // 全局变量不计入捕获（includeGlobals: false）：运行时直接查全局表既能读到最新值，
        // 也避免把每个引用了全局的函数都变成闭包。
        var defaultExpressions = funcValue.Ids?.Select(id => id.DefaultValue).ToList();
        var capturedVars = AnalyzeClosureCaptures(funcValue.BlockStatement, paramNames, defaultExpressions);

        if (!alreadyCompiled)
        {
            var (defaultValues, defaultInitializerIndices) =
                _compiler.PrepareParameterDefaults(funcName, funcValue.Ids, capturedVars);
            funcValue.EnsureContractsBound();
            var compiledFunction = _compiler.CompileFunction(funcName, paramNames, paramTypes, defaultValues,
                funcValue.BlockStatement, paramsIndex, capturedVars, returnType,
                ComputeDiscardParameters(funcValue.Ids), funcValue.Position,
                funcValue.Contract, funcValue.OwnerContract, defaultInitializerIndices);

            if (isNestedFunction)
            {
                // 登记到本外层函数的作用域：函数表里可以有多个同名嵌套函数，
                // 调用点必须解析到本层声明的这一份。
                _compiler.RegisterNestedFunction(funcName, _compiler.GetFunctionIndex(compiledFunction));
            }
            else
            {
                // 登记顶层重载签名，供后续声明去重与调用点按实参类型选取
                _compiler.RegisterTopLevelOverload(funcName, paramTypes, _compiler.GetFunctionIndex(compiledFunction));
            }

            if (capturedVars.Count > 0)
            {
                // 调用点必须走绑定查找才能取到闭包环境，不能按函数索引直达函数体
                _compiler.MarkFunctionNeedsClosureEnvironment(funcName);
            }
        }

        // 检查是否有装饰器
        if (funcValue.Decorators is { Count: > 0 })
        {
            // 装饰器会在运行期用包装后的函数覆盖绑定，与 MakeClosure 携带的闭包环境
            // 无法并存：包装函数拿不到捕获值，函数体开头的取捕获值序言也无从成立。
            // 这种组合此前就会报「名称 'x' 未定义」，原因完全不指向真实问题，因此明确报错。
            if (capturedVars.Count > 0)
            {
                throw new VmUnsupportedError(node,
                    $"嵌套函数 '{funcName}' 同时使用装饰器与对外层局部变量 " +
                    $"'{string.Join("', '", capturedVars)}' 的捕获");
            }

            // 标记为带装饰器：调用点必须走全局绑定，否则会绕过装饰器
            _compiler.MarkFunctionDecorated(funcName);

            // 应用装饰器
            ApplyDecorators(funcName, funcValue.Decorators);
        }
        else
        {
            // 获取函数索引：声明处的全局绑定仍指向同名函数的第一份（与改动前一致），
            // 调用点由 ResolveTopLevelOverloadIndex 按实参类型选取具体重载。
            int funcIndex = _compiler.GetFunctionIndex(funcName);

            // 有捕获则构造闭包（捕获值按值快照），否则是普通的裸函数元数据。
            // 回读元数据里记录的捕获列表而非本地变量 capturedVars：同一函数声明
            // 可能被访问多次，两次可见的作用域未必相同，操作数必须与编译函数体时
            // 用的那份列表一致，否则闭包环境槽位对不上。
            EmitClosureOrFunction(funcIndex, _compiler.GetFunctionCapturedVariables(funcName));
            Emit(OpCode.StoreGlobal, funcName);
            _compiler.RegisterFunctionDeclarationStore(_instructions[^1]);
        }

        return null;
    }

    // ===== 其他语句 - 默认实现 =====


    public Instruction? VisitClassInit(ClassInit node)
    {
        MarkPosition(node);
        // 类定义编译
        // 从当前编译上下文解析 TypeTemplate（冒号继承在此按实际符号种类分类）
        var typeTemplate = _compiler.ResolveClassTemplate(node);
        string className = typeTemplate.ClassName;

        // 检查类是否已经被编译过（在PreprocessClassDefinitions阶段）
        // 如果已经编译过，直接返回，避免重复编译
        if (_compiler.GetClassMetadata(className) != null)
        {
            return null;
        }

        // 首先递归处理所有嵌套类
        ProcessNestedClasses(typeTemplate);

        // 检查是否是泛型类
        if (typeTemplate.GenericParameters is { Count: > 0 })
        {
            // 泛型类：注册到泛型类缓存，不立即编译
            _compiler.RegisterGenericClass(className, typeTemplate);
            // 同时按类名登记只含静态成员的「外壳」类，让 Holder.count / Holder.bump() 可按普通类静态访问解析。
            DeclareGenericStaticShell(typeTemplate);
            return null;
        }

        // 处理接口定义
        if (typeTemplate.IsInterface)
        {
            CompileInterfaceDefinition(typeTemplate);
            return null;
        }

        // 处理 Mixin 定义
        if (typeTemplate.IsMixin)
        {
            CompileMixinDefinition(typeTemplate);
            return null;
        }

        // 非泛型类：正常编译
        var fields = new List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)>();
        var staticFields = new List<(string fieldName, string fieldType, LangExpression initialValue, AccessModifier accessModifier)>();
        var methods = new List<(string methodName, FuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)>();
        var asyncMethods = new List<(string methodName, AsyncFuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)>();
        var declaredMemberPositions = new Dictionary<string, SourcePosition>(StringComparer.Ordinal);
        var hasExplicitInit = false;
        var initPosition = typeTemplate.Position;

        foreach (var (memberId, _) in typeTemplate.Variates)
        {
            declaredMemberPositions.TryAdd(memberId.IdName,
                memberId.Position.Line > 0 ? memberId.Position : typeTemplate.Position);
            if (memberId.IdName == "init" && !hasExplicitInit)
            {
                hasExplicitInit = true;
                initPosition = memberId.Position.Line > 0 ? memberId.Position : typeTemplate.Position;
            }
        }

        foreach (var (memberId, _) in typeTemplate.StaticVariates)
        {
            declaredMemberPositions.TryAdd(memberId.IdName,
                memberId.Position.Line > 0 ? memberId.Position : typeTemplate.Position);
        }

        // 遍历实例成员，提取字段和方法
        foreach (var (memberId, memberExpr) in typeTemplate.Variates)
        {
            if (memberExpr is FuncLangValue funcValue)
            {
                // 这是一个实例方法
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                methods.Add((memberId.IdName, funcValue, false, accessModifier));
            }
            else if (memberExpr is TypeTemplate)
            {
                // 这是一个嵌套类，已在上面的 ProcessNestedClasses 中处理，跳过
            }
            else if (memberExpr is MethodOverloadList overloadList)
            {
                // 同名重载方法在类模板里以 MethodOverloadList 存储，不是字段初值：
                // 逐个登记为方法，调用点再按实参个数/类型选择。
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                foreach (var overload in overloadList.Overloads)
                {
                    methods.Add((memberId.IdName, overload, false, accessModifier));
                }
            }
            else if (memberExpr is AsyncFuncLangValue asyncFuncValue)
            {
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                asyncMethods.Add((memberId.IdName, asyncFuncValue, false, accessModifier));
            }
            else
            {
                // 这是一个实例字段，保存字段名、类型、初始值和访问修饰符
                var fieldType = ResolveGenericAnnotation(memberId.AssumptionType) ?? "";
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                fields.Add((memberId.IdName, fieldType, memberExpr, accessModifier));
            }
        }

        // 遍历静态成员，提取静态字段和静态方法
        foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
        {
            if (memberExpr is FuncLangValue funcValue)
            {
                // 这是一个静态方法
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                methods.Add((memberId.IdName, funcValue, true, accessModifier));
            }
            else if (memberExpr is TypeTemplate)
            {
                // 这是一个嵌套类，已在上面的 ProcessNestedClasses 中处理，跳过
            }
            else if (memberExpr is MethodOverloadList overloadList)
            {
                // 静态重载方法同样按方法登记，避免被当成静态字段初值求常量。
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                foreach (var overload in overloadList.Overloads)
                {
                    methods.Add((memberId.IdName, overload, true, accessModifier));
                }
            }
            else if (memberExpr is AsyncFuncLangValue asyncFuncValue)
            {
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                asyncMethods.Add((memberId.IdName, asyncFuncValue, true, accessModifier));
            }
            else
            {
                // 这是一个静态字段，保存字段名、类型、初始值和访问修饰符
                var fieldType = ResolveGenericAnnotation(memberId.AssumptionType) ?? "";
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                staticFields.Add((memberId.IdName, fieldType, memberExpr, accessModifier));
            }
        }

        // 在编译器中注册类定义（包括方法、接口和Mixin）
        // 非泛型子类继承裸泛型父类（class IntBox extends Box）时，父类类型参数没有实参可绑，
        // 按动态类型处理：把父链指向父类模板的 object 特化（Box$object），与 IL 的 Box_Object 同一条规则。
        _compiler.DeclareClass(className, fields, staticFields, methods,
            ResolveDeclaredParentClassName(typeTemplate),
            typeTemplate.ImplementsNames, typeTemplate.MixinNames, typeTemplate.Position,
            hasExplicitInit, initPosition, declaredMemberPositions,
            typeTemplate.IsRecord,
            typeTemplate.IsRecord
                ? [.. typeTemplate.RecordFields.Select(f => new RecordFieldMetadata { Name = f.Name, TypeName = f.Type })]
                : null,
            typeTemplate.IsUnion,
            typeTemplate.IsUnion ? ToUnionTagMetadata(typeTemplate.UnionTags) : null,
            typeTemplate.IsUnion ? typeTemplate.ClassName : null,
            typeTemplate.DeclarationIdentity,
            classContract: typeTemplate.Contract,
            asyncMethods: asyncMethods);

        // 接口先于类声明时，默认方法的模板已经就绪：把带方法体的默认方法并入类方法表。
        // 类自身同名方法与 mixin 提供的方法优先（AppendInterfaceDefaultMethods 跳过已有类方法，
        // 这里先过滤掉 mixin 方法名）。类在接口之前声明的情况由 CompileInterfaceDefinition 回填。
        if (typeTemplate.ImplementsNames.Count > 0)
        {
            _compiler.AppendInterfaceDefaultMethods(className,
                FilterOutMixinMethods(typeTemplate.MixinNames,
                    CollectInterfaceDefaultMethods(typeTemplate.ImplementsNames)));
            _compiler.AppendInterfaceDefaultAsyncMethods(className,
                FilterOutMixinMethods(typeTemplate.MixinNames,
                    CollectInterfaceDefaultAsyncMethods(typeTemplate.ImplementsNames)));
        }

        // 类定义本身不生成运行时指令
        return null;
    }



    /// <summary>
    /// 访问 FuncRunStatement 节点（字节码模式：委托给内部表达式）
    /// </summary>
    public Instruction? VisitFuncRunStatement(FuncRunStatement node)
    {
        MarkPosition(node);
        return node.Expression?.Accept(this);
    }
}
