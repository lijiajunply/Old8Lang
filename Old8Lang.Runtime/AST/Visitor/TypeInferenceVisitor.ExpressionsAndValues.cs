using Old8Lang.AST;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;

using Old8Lang.Error.Enhanced;
namespace Old8Lang.AST.Visitor;

/// <summary>
/// TypeInferenceVisitor - Expression 和 Value 节点的类型推断实现
/// </summary>
public partial class TypeInferenceVisitor
{
    // ===== Expression 节点实现 =====

    public Type VisitAsyncStreamExpression(AsyncStreamExpression node)
    {

        // IL 后端把 async { ... } 编译成返回 IAsyncEnumerable<object> 的动态方法，
        // 变量槽与 for-in 消费都按该类型生成代码，不能声明成解释器侧的 AsyncStreamLangValue。
        return typeof(IAsyncEnumerable<object>);
    
    
    }

    public Type VisitAwaitExpression(AwaitExpression node)
    {

        // await Task<T> 返回 T
        var exprType = node.Expression.Accept(this);
        if (exprType == typeof(Task)) return typeof(object); // Task 返回 void -> null

        // 检查是否是泛型 Task<T>
        if (exprType is { IsGenericType: true } && exprType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            return exprType.GetGenericArguments()[0];
        }

        // 鸭子类型：查找 GetAwaiter().GetResult() 返回类型
        var getAwaiter = exprType?.GetMethod("GetAwaiter");
        if (getAwaiter != null)
        {
            var awaiterType = getAwaiter.ReturnType;
            var getResult = awaiterType.GetMethod("GetResult");
            if (getResult != null)
            {
                var resultType = getResult.ReturnType;
                if (resultType == typeof(void)) return typeof(object);
                return resultType;
            }
        }

        return typeof(object);
    
    
    }

    public Type VisitThrowExpression(ThrowExpression node)
    {
        // 有值 throw 在每条路径上都抛出：用「无正常出口」标记参与分支合并
        return NoNormalExitType.Value;
    }

    public Type VisitFunctionCallExpression(FunctionCallExpression node)
    {
        if (node.FunctionExpression is LangId builtinErrorId &&
            LangErrorTypes.IsConstructible(builtinErrorId.IdName) &&
            !LangErrorBridge.IsUserShadowed(local, builtinErrorId.IdName))
        {
            return typeof(object);
        }

        // 1. 尝试分析函数表达式的类型
        var funcType = node.FunctionExpression.Accept(this);

        // 2. 如果是委托类型（包括 Action/Func），获取 Invoke 方法的返回类型
        if (typeof(Delegate).IsAssignableFrom(funcType))
        {
            var invokeMethod = funcType.GetMethod("Invoke");
            if (invokeMethod != null)
            {
                return invokeMethod.ReturnType;
            }
        }

        // 3. 局部/捕获的 lambda 委托：发射端按 LocalDelegateTypes 的签名直接调用，
        // 推断必须返回同一静态类型，否则赋值/return 会按 object 处理而留下裸值类型。
        if (node.FunctionExpression is LangId localId &&
            local.LocalDelegateReturnTypes.TryGetValue(localId.IdName, out var localReturnType))
        {
            return localReturnType;
        }

        // 4. 如果是 LangId，尝试从 DelegateVar 中查找（针对直接函数调用）
        if (node.FunctionExpression is LangId funcId)
        {
            // 尝试构建委托键查找
            // 这里有一个循环依赖问题：我们需要参数类型来构建键，但参数类型推断可能依赖于函数返回类型？
            // 通常参数类型是独立的。
            try
            {
                var paramTypes = node.Arguments.Select(arg => arg.Accept(this) ?? typeof(object)).ToArray();
                var paramTypeNames = string.Join("_", paramTypes.Select(t => t.Name));
                var delegateKey = $"{funcId.IdName}${paramTypeNames}";

                if (local.DelegateVar.TryGetValue(delegateKey, out var method))
                {
                    if (method is DynamicMethod dm) return dm.ReturnType;
                    return method.ReturnType;
                }
            }
            catch
            {
                // 忽略错误，回退到 object
            }
        }

        // return typeof(object);

        // 如果无法推断，返回 object
        // 这是一个妥协，允许编译继续，但在运行时可能会有问题（除非我们处理了 object）
        // 如果是 Async 函数，通常返回 Task<object>
        if (node.FunctionExpression is LangId id && (id.IdName.StartsWith("Async") || id.IdName.EndsWith("Async")))
        {
            return typeof(Task<object>);
        }

        return typeof(object);

        // Debug:
        // throw new InvalidOperationError(node, $"无法推断函数调用返回类型。函数表达式类型: {funcType.FullName}, IsDelegate: {typeof(Delegate).IsAssignableFrom(funcType)}");
    
    
    }

    public Type VisitLangId(LangId node)
    {

        // 处理 node 关键字
        if (node.IdName == "this")
        {
            // 如果在类环境中，返回当前类类型
            if (local.InClassEnv is not null)
            {
                return local.InClassEnv;
            }
            // 否则返回 object
            return typeof(object);
        }

        if (!string.IsNullOrEmpty(node.AssumptionType))
        {
            // 在泛型类特化的方法体中，注解可能引用当前正在创建的类型，
            // 例如 ComparableBox<T>。必须先交给当前泛型解析器，它会复用
            // 已缓存的 TypeBuilder；否则下面的集合类型分支会把未知泛型类型
            // 降级为 object，进而让字段访问和数值比较发射出无效 IL。
            if (local.CurrentGenericTypeResolver is not null)
            {
                var resolvedType = local.CurrentGenericTypeResolver.ResolveType(node.AssumptionType.Trim());
                if (resolvedType != typeof(object) ||
                    string.Equals(node.AssumptionType.Trim(), "object", StringComparison.OrdinalIgnoreCase))
                {
                    return resolvedType;
                }
            }

            // 解析泛型类型注解，如 "list<int>" 或 "array<string>"
            var typeName = node.AssumptionType.Trim().ToLower();

            // 处理可空类型（例如 "int?", "string?"）
            // 在编译器中，可空类型被视为其基础类型（因为.NET的可空类型会自动处理null）
            if (typeName.EndsWith('?'))
            {
                typeName = typeName[..^1].Trim();
            }

            // 检查是否为泛型类型
            if (typeName.Contains('<') && typeName.EndsWith('>'))
            {
                // 提取泛型类型名称和参数
                var genericIndex = typeName.IndexOf('<');
                var baseTypeName = typeName[..genericIndex].Trim();
                var genericArg = typeName[(genericIndex + 1)..^1].Trim();

                // 首先尝试使用泛型类型解析器解析泛型参数
                Type argType;
                if (local.CurrentGenericTypeResolver is not null)
                {
                    var resolvedType = local.CurrentGenericTypeResolver.ResolveType(genericArg);
                    if (resolvedType is not null)
                    {
                        argType = resolvedType;
                    }
                    else
                    {
                        // 回退到基本类型映射
                        argType = genericArg switch
                        {
                            "int" => typeof(int),
                            "double" => typeof(double),
                            "string" => typeof(string),
                            "bool" => typeof(bool),
                            "char" => typeof(char),
                            "cancellationtoken" => typeof(CancellationToken),
                            "cancellationtokensource" => typeof(CancellationTokenSource),
                            "object" => typeof(object),
                            _ => typeof(object) // 默认为object
                        };
                    }
                }
                else
                {
                    // 没有泛型解析器时使用基本类型映射
                    argType = genericArg switch
                    {
                        "int" => typeof(int),
                        "double" => typeof(double),
                        "string" => typeof(string),
                        "bool" => typeof(bool),
                        "char" => typeof(char),
                        "cancellationtoken" => typeof(CancellationToken),
                        "cancellationtokensource" => typeof(CancellationTokenSource),
                        "object" => typeof(object),
                        _ => typeof(object) // 默认为object
                    };
                }

                // 返回泛型类型。IL 运行期集合统一用 object 容器（字面量
                // `{1,2,3}` 生成 List<object>、`[...]` 生成 object[]），
                // 注解 `list<int>` / `array<int>` 若映射成 List<int> / int[]
                // 会与实参/返回值类型不一致（返回类型不匹配或无效 IL）。
                return baseTypeName switch
                {
                    "list" => typeof(List<object>),
                    "array" => typeof(object[]),
                    "dictionary" => typeof(Dictionary<object, object>),
                    _ => typeof(object) // 未知泛型类型，默认为object
                };
            }

            // 检查是否为自定义泛型类
            if (typeName.Contains('<') && typeName.EndsWith('>'))
            {
                var genericIndex = typeName.IndexOf('<');
                var baseTypeName = typeName[..genericIndex].Trim();
                var genericArg = typeName[(genericIndex + 1)..^1].Trim();

                if (local.GenericClasses.TryGetValue(baseTypeName, out var typeTemplate))
                {
                    var typeMapping = new Dictionary<string, Type>();
                    // 简单处理泛型参数（不支持嵌套泛型参数的逗号分割，如 Map<string, List<int>>）
                    // 如果需要支持复杂嵌套，需要完整的类型解析器
                    var args = genericArg.Split(',').Select(s => s.Trim()).ToArray();
                    
                    if (typeTemplate.GenericParameters != null)
                    {
                        for (int i = 0; i < typeTemplate.GenericParameters.Count && i < args.Length; i++)
                        {
                            var paramName = typeTemplate.GenericParameters[i].Name;
                            var argTypeName = args[i];
                            
                            // 解析参数类型
                            Type t = typeof(object);
                            if (local.CurrentGenericTypeResolver is not null)
                            {
                                t = local.CurrentGenericTypeResolver.ResolveType(argTypeName) ?? typeof(object);
                            }
                            
                            if (t == typeof(object))
                            {
                                t = argTypeName switch
                                {
                                    "int" => typeof(int),
                                    "double" => typeof(double),
                                    "string" => typeof(string),
                                    "bool" => typeof(bool),
                                    "char" => typeof(char),
                                    "cancellationtoken" => typeof(CancellationToken),
                                    "cancellationtokensource" => typeof(CancellationTokenSource),
                                    _ => typeof(object)
                                };
                            }
                            
                            typeMapping[paramName] = t;
                        }
                    }
                    return GenericClassSpecializer.CreateSpecialization(typeTemplate, typeMapping, local);
                }
            }

            // 首先尝试使用泛型类型解析器
            if (local.CurrentGenericTypeResolver is not null)
            {
                var resolvedType = local.CurrentGenericTypeResolver.ResolveType(typeName);
                if (resolvedType is not null)
                {
                    return resolvedType;
                }
            }

            // 非泛型类型或解析失败时的默认映射
            var basicType = typeName switch
            {
                "int" => typeof(int),
                "double" => typeof(double),
                "string" => typeof(string),
                "bool" => typeof(bool),
                "char" => typeof(char),
                "void" => typeof(void),
                "list" => typeof(List<object>),
                "array" => typeof(object[]),
                "dict" => typeof(Dictionary<object, object>),
                "dictionary" => typeof(Dictionary<object, object>),
                // `tuple` 注解不携带元素类型与元数，任何固定的 ValueTuple`N 都会与
                // 其它元数的返回值/实参不兼容（此前固定为 ValueTuple<object, object>，
                // 导致 `-> tuple` 返回三元组时报「找不到元组字段 Item3」）。按 `object`
                // 承载，索引/成员调用走运行期 ITuple 分派。
                "tuple" => typeof(object),
                "cancellationtoken" => typeof(CancellationToken),
                "cancellationtokensource" => typeof(CancellationTokenSource),
                "object" => typeof(object),
                _ => (Type?)null
            };

            if (basicType is not null)
            {
                return basicType;
            }

            // 检查是否是自定义类类型（使用原始的 AssumptionType，因为类名是大小写敏感的）
            var originalTypeName = node.AssumptionType.Trim();
            if (originalTypeName.EndsWith('?'))
            {
                originalTypeName = originalTypeName[..^1].Trim();
            }
            if (local.ClassVar.TryGetValue(originalTypeName, out var customClassType))
            {
                return customClassType;
            }

            // 如果找不到，返回 object
            return typeof(object);
        }

        // 如果没有显式类型注解，但有默认值，从默认值推断类型
        if (node.DefaultValue is not null)
        {
            return node.DefaultValue.Accept(this) ?? typeof(object);
        }

        // 流敏感窄化（分支内 x is T）优先于物理槽位类型
        if (local.NarrowedVarTypes.TryGetValue(node.IdName, out var narrowedType))
        {
            return narrowedType;
        }

        var value = local.GetLocalVar(node.IdName);
        if (value is not null)
        {
            return value.LocalType;
        }

        // 如果LocalVar中没有，检查LocalVarTypes（用于函数参数类型推断）
        if (local.LocalVarTypes.TryGetValue(node.IdName, out var varType))
        {
            return varType;
        }

        // 与 LoadIlValue 保持一致：类实例方法内没有同名局部变量或参数时，
        // 裸标识符解析为当前实例字段。若把字段误报为 object，返回语句会对
        // 已在栈上的值类型再执行 Unbox_Any，生成无效 IL 或在运行时抛出异常。
        if (local.FieldVar.TryGetValue(node.IdName, out var field))
        {
            return field.FieldType;
        }

        // 检查是否是全局静态类（Assert, Task, Thread等）
        if (local.GlobalStaticClasses.ContainsKey(node.IdName))
        {
            // 返回对应静态类的实际类型
            return node.IdName switch
            {
                "Assert" => typeof(AssertHelper),
                "Task" => typeof(Task),
                "Thread" => typeof(Thread),
                _ => typeof(object)
            };
        }

        // 检查是否是类或枚举类型（在 IL 模式下，枚举和类都存储在 ClassVar 中）
        if (local.ClassVar.TryGetValue(node.IdName, out var classType))
        {
            return classType;
        }

        // 被函数体访问的顶层变量：使用分析阶段记录的静态类型。
        if (local.Globals is { } globals && globals.IsSlotScoped(node.IdName))
        {
            return globals.GetScopedType(node.IdName);
        }

        return typeof(object);
    
    
    }

    /// <summary>
    /// 后缀自增/自减表达式的结果类型：与目标变量的读取类型一致（旧值参与运算）。
    /// </summary>
    /// <remarks>
    /// <c>void</c> 不会有值，按 <c>object</c> 处理；IL 发射对这类目标本身就会抛运行期错误。
    /// </remarks>
    public Type? VisitPostfixUpdateExpression(PostfixUpdateExpression node)
    {
        var targetType = node.Target.Accept(this);
        return targetType is null || targetType == typeof(void) ? typeof(object) : targetType;
    }

    public Type? VisitOperation(Operation node)
    {
        if (node is PatternConditionExpression)
            return typeof(bool);
        // 内部 null 身份判定（异步降级器生成）：结果固定为 bool
        if (node.Opera == LangTokenType.NullIdentityCheck)
        {
            return typeof(bool);
        }

        if (node.Opera is LangTokenType.Dot or LangTokenType.QuestionDot &&
            node.Left is LangId errorOwnerId &&
            LangErrorStaticApi.IsStaticOwner(errorOwnerId.IdName) &&
            !LangErrorBridge.IsUserShadowed(local, errorOwnerId.IdName))
        {
            var normalizedErrorRight = CallSyntaxAdapter.Normalize(node.Right);
            if (normalizedErrorRight is Instance or FunctionCallExpression ||
                (node.Right is FunctionCallExpression && normalizedErrorRight is LangId))
                return typeof(object);
        }

        // ?. 安全成员访问：接收者按物理槽位确定有效类型；object 槽位走动态访问，
        // 成员结果按共享规则转换（值类型装箱为 object，引用类型保留）。
        if (node.Opera == LangTokenType.QuestionDot)
        {
            var leftInferred = node.Left?.Accept(new TypeInferenceVisitor(local));
            if (NoNormalExitType.Is(leftInferred)) return NoNormalExitType.Value;
            var effectiveLeft = NullishCoalescingTypeRules.ComputeEffectiveOperandType(node.Left, local, leftInferred);
            var memberType = effectiveLeft == typeof(object)
                ? typeof(object)
                : VisitOperation(new Operation(node.Left, LangTokenType.Dot,
                    CallSyntaxAdapter.Normalize(node.Right), node.Position));
            return SafeMemberAccessTypeRules.ComputeResultType(memberType);
        }

        var right = node.Opera == LangTokenType.Dot ? CallSyntaxAdapter.Normalize(node.Right) : node.Right;
        if (node.Opera == LangTokenType.Dot &&
            CallSyntaxAdapter.Normalize(node.Right) is GenericInstanceExpression
            {
                BaseExpression: LangId { IdName: "OfType" },
                IsFunctionCall: true,
                TypeArguments.Count: 1,
                CallArguments: { Count: 0 }
            })
            return typeof(NativeLazySequenceValue);

        // 同一个方法 AST 会被多个泛型函数/泛型类特化复用；缓存按 LocalManager 隔离，避免跨特化污染。
        var isThisField = node.Opera == LangTokenType.Dot &&
                          (node.Left is LangId { IdName: "this" } || node.Left is ThisExpression) && right is LangId;
        if (!isThisField && OperationTypeCache.Get(local, node) is { } cachedType) return cachedType;
        if (node.Opera == LangTokenType.Dot && StandardLibraryILHelper.TryResolve(node.Left, right, local, out var library, out var libraryCall))
            return StandardLibraryILHelper.GetReturnType(library, libraryCall);
        if (node.Opera == LangTokenType.Dot && StandardLibraryILHelper.TryResolveStaticMember(node.Left, right, local, out _, out _))
            return typeof(object);
        // 模块链 / 模块别名链 / 选择性导入的原生类静态成员与方法统一按 object 处理
        if (node.Opera == LangTokenType.Dot && StandardLibraryILHelper.TryResolveNativeClass(node.Left, local, out _))
            return typeof(object);
        if (node.Opera == LangTokenType.Dot && node.Left is LangId { IdName: "Thread" } &&
            (right is LangId { IdName: "CurrentThread" } ||
             right is Instance { Id.IdName: "CurrentThread", Ids.Count: 0 }))
            return typeof(Thread);
        // Task.Factory：IL 发射的是 TaskFactoryClassLangValue（与解释器/虚拟机的值对象一致），
        // 不能按 CLR 的 Task.Factory 属性推断成宿主 TaskFactory。
        if (node.Opera == LangTokenType.Dot && node.Left is LangId { IdName: "Task" } &&
            right is LangId { IdName: "Factory" })
            return typeof(TaskFactoryClassLangValue);
        // 直接返回类型信息，不创建临时方法
        var leftType = node.Left?.Accept(new TypeInferenceVisitor(local));
        // 点成员的右侧可能是带命名实参的调用式；它不是独立表达式，不能按裸名全局函数推断，
        // 否则 `seq.Take(count: 2)` 会触发全局 Take 缺 source 的参数错误。
        var rightType = node.Opera == LangTokenType.Dot ? null : right?.Accept(new TypeInferenceVisitor(local));

        // 无正常出口操作数：运算不会产生正常结果。
        // 例外：?? 右侧与 &&/|| 右侧在左值决定结果时可以跳过求值。
        if (NoNormalExitType.Is(leftType)) return NoNormalExitType.Value;
        if (NoNormalExitType.Is(rightType) &&
            node.Opera is not (LangTokenType.NullishCoalescing or LangTokenType.And or LangTokenType.Or))
            return NoNormalExitType.Value;

        // 枚举成员（Color.Red）保留枚举类型：IL 里枚举是 int32 承载的值类型，
        // 保留类型才能让 `c as string` 取成员名、跨枚举比较区分类型。
        // 显示 / ToStr / type() / 算术等按整数处理的位置已在对应助手内单独适配。
        if (node.Opera == LangTokenType.Dot && right is LangId)
        {
            // 枚举名可能没有局部变量类型记录，需要从编译期类表里取。
            if (leftType is { IsEnum: true })
            {
                return leftType;
            }

            if (node.Left is LangId enumId &&
                local.ClassVar.TryGetValue(enumId.IdName, out var enumType) && enumType.IsEnum)
            {
                return enumType;
            }
        }

        // 处理 node.member 访问（类环境内）- 需要在 TypeBuilder 转换之前处理
        // 支持 LangId { IdName: "this" } 和 ThisExpression 两种形式
        if (node.Opera == LangTokenType.Dot && (node.Left is LangId { IdName: "this" } || node.Left is ThisExpression) && right is LangId thisMemberId)
        {
            // 优先从 FieldVar 中查找字段类型
            if (local.FieldVar.TryGetValue(thisMemberId.IdName, out var fieldInfo))
            {
                return fieldInfo.FieldType;
            }
            // 如果在类环境中，尝试从 TypeBuilder 的基类中查找
            if (local.InClassEnv is TypeBuilder classTypeBuilder)
            {
                var baseType = classTypeBuilder.BaseType;
                while (baseType is not null && baseType != typeof(object))
                {
                    var baseField = baseType.GetField(thisMemberId.IdName, BindingFlags.Public | BindingFlags.Instance);
                    if (baseField is not null)
                    {
                        return baseField.FieldType;
                    }
                    baseType = baseType.BaseType;
                }
            }
            // 属性访问（自动/手写/record 主字段）在类方法内走合成 getter；类型推断需与
            // IL 发射一致取 getter 的返回类型，否则 return this.prop 会被当成 object 做错误转换。
            var syntheticGetter = PropertyRuntime.GetterName(thisMemberId.IdName);
            if (local.InClassEnv is TypeBuilder pendingOwner &&
                local.BuildingClassMethods.TryGetValue(pendingOwner, out var pendingMethods))
            {
                var pendingGetter = pendingMethods.FirstOrDefault(m => m.Name == syntheticGetter);
                if (pendingGetter is not null) return pendingGetter.ReturnType;
            }
            if (local.InClassEnv is { } completedOwner && completedOwner is not TypeBuilder)
            {
                var getter = completedOwner.GetMethod(syntheticGetter,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                if (getter is not null) return getter.ReturnType;
            }
            // 如果找不到字段，返回 object
            return typeof(object);
        }

        // 如果leftType是TypeBuilder，需要查找对应的已完成的类型
        if (leftType is TypeBuilder typeBuilder && typeBuilder != local.InClassEnv && !typeBuilder.IsCreated())
        {
            // 尝试从local.ClassVar中查找对应的已完成类型
            var typeName = typeBuilder.Name;
            leftType = local.ClassVar.TryGetValue(typeName, out var completedType)
                ? completedType
                : typeof(object); // 如果找不到对应的类型，说明类还在编译中，返回object
        }

        // 一元 not / ! 恒返回 bool（此前落到末尾返回 null，调用方再兜底成 object，
        // 条件发射就会对原生 bool 再调一次 ToBoolean，生成无效 IL）
        if (node.Left is null && node.Opera == LangTokenType.Exclamation)
        {
            return typeof(bool);
        }

        // 一元负号 -x：支持 LangObject._neg() 返回类型推断与动态 object 操作数
        if (node.Left is null && node.Opera == LangTokenType.Minus)
        {
            if (rightType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(rightType))
            {
                return ResolveOperatorReturnType(rightType, "_neg", local);
            }

            if (rightType == typeof(object))
            {
                return typeof(object);
            }

            return rightType ?? typeof(int);
        }

        // 处理成员访问（Dot操作符）
        if (node.Opera == LangTokenType.Dot && right is LangId rightId)
        {
            if (leftType is not null)
            {
                // IL 发射阶段会把集合的语言层 Length 属性映射到 CLR ICollection.Count。
                // 这里必须同步返回 int，否则 Length 参与比较时会被当作 object，
                // 进而生成错误的装箱/比较 IL。
                if (rightId.IdName == "Length" &&
                    typeof(System.Collections.ICollection).IsAssignableFrom(leftType) &&
                    !leftType.IsValueType)
                {
                    return typeof(int);
                }

                // 原生字典的点访问在 IL 发射阶段按语言层语义分派：Keys/Values 物化成
                // List<object>，其余成员按字符串键取 object 值。不能沿用 CLR 的
                // KeyCollection/ValueCollection 属性类型，否则后续 Length()/Join() 无法解析。
                if (typeof(System.Collections.IDictionary).IsAssignableFrom(leftType) && !leftType.IsValueType)
                {
                    if (rightId.IdName is "Keys" or "Values")
                    {
                        return typeof(List<object>);
                    }

                    if (rightId.IdName is not ("Count" or "Length"))
                    {
                        return typeof(object);
                    }
                }

                // 查询绑定变量（join ... into g / select ... into h）的静态类型是
                // LangValueType，分组值的 Length 在 IL 发射阶段走运行期集合回退并返回 int。
                if (rightId.IdName == "Length" && leftType == typeof(LangValueType))
                {
                    return typeof(int);
                }

                // 检查是否是枚举类型的成员访问
                if (leftType.IsEnum)
                {
                    // 枚举成员访问返回枚举类型本身
                    var enumField = leftType.GetField(rightId.IdName);
                    if (enumField is not null)
                    {
                        return leftType; // 返回枚举类型
                    }
                }

                // 类属性与 record 主字段在 IL 中由合成 getter（__get_*）承载，
                // 推断结果必须与 GenerateFieldOrPropertyAccess 一致，否则值类型结果会被
                // 当作 object 参与算术/比较，发射非法的装箱调用。
                var syntheticGetterName = PropertyRuntime.GetterName(rightId.IdName);
                if (leftType is TypeBuilder pendingOwner &&
                    local.BuildingClassMethods.TryGetValue(pendingOwner, out var pendingMethods))
                {
                    var pendingGetter = pendingMethods.FirstOrDefault(m => m.Name == syntheticGetterName);
                    if (pendingGetter is not null) return pendingGetter.ReturnType;
                }
                if (!(leftType is TypeBuilder tb && !tb.IsCreated()))
                {
                    var getter = leftType.GetMethod(syntheticGetterName,
                        BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Instance | BindingFlags.Static,
                        null, Type.EmptyTypes, null);
                    if (getter is not null) return getter.ReturnType;
                }

                // 正在构建的类还不能通过 TypeBuilder 反射查询字段；类自身的
                // FieldBuilder 已登记在 FieldVar 中，供静态成员访问和类型推断复用。
                FieldInfo? field = leftType is TypeBuilder && leftType == local.InClassEnv
                    ? local.FieldVar.GetValueOrDefault(rightId.IdName)
                    : leftType.GetField(rightId.IdName);
                if (field is not null)
                {
                    return field.FieldType;
                }

                // 泛型类的静态字段由未特化类名的外壳类型承载（特化类型不各存一份），
                // Holder<int>.count 的类型要按外壳字段推断，否则参与运算时会被当成 object。
                if (TryResolveGenericStaticShellType(node.Left, local) is { } staticShell)
                {
                    var shellField = staticShell.GetField(rightId.IdName,
                        BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                    if (shellField is { IsStatic: true })
                    {
                        return shellField.FieldType;
                    }
                }

                // 尝试获取属性类型
                var property = leftType.GetProperty(rightId.IdName);
                if (property is not null)
                {
                    return property.PropertyType;
                }
            }

            return typeof(object);
        }

        // 处理方法调用（Dot操作符 + Instance）
        if (node.Opera == LangTokenType.Dot && right is Instance instance)
        {
            // 特殊处理ToStr()方法，返回string类型
            if (instance.Id.IdName == "ToStr" && instance.Ids.Count == 0)
            {
                return typeof(string);
            }

            // 泛型类的静态方法经未特化类名的外壳类型调用（Holder<int>.bump()），
            // 返回类型按外壳上的同名方法推断，避免调用结果被当成 object。
            if (node.Left is GenericInstanceExpression { IsFunctionCall: false } &&
                TryResolveGenericStaticShellType(node.Left, local) is { } staticShellForMethod)
            {
                var shellStaticMethod = staticShellForMethod
                    .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                    .FirstOrDefault(candidate => candidate.Name == instance.Id.IdName &&
                                                 candidate.GetParameters().Length == instance.Ids.Count);
                if (shellStaticMethod is not null)
                {
                    return shellStaticMethod.ReturnType;
                }
            }

            if (instance.Id.IdName == "Sqrt" && instance.Ids.Count == 0 &&
                leftType is not null && OperationTypeHelper.IsNumericType(leftType))
            {
                return typeof(double);
            }

            // 特殊处理Assert静态方法调用，返回void类型
            if (node.Left is LangId { IdName: "Assert" })
            {
                return typeof(void);
            }

            // TestRunner 静态方法在 IL 里直接调用运行时实现，统一返回语言值
            if (node.Left is LangId { IdName: "TestRunner" })
            {
                return typeof(LangValueType);
            }

            // 特殊处理 Task 静态方法调用，确保返回类型与 DotOperatorILHelper 发射一致
            if (node.Left is LangId { IdName: "Task" })
            {
                return instance.Id.IdName switch
                {
                    "Completed" => typeof(Task),
                    // 语言层 void 按 VoidLangValue 承载：IL 调用点会补压空值单例
                    "WaitAll" => typeof(VoidLangValue),
                    "WaitAny" => typeof(int),
                    "Delay" => typeof(Task),
                    "FromResult" or "FromException" or "Run" or "StartNew" or "Retry" => typeof(Task<object>),
                    "WhenAll" => typeof(Task<object[]>),
                    // 与解释器/虚拟机一致：WhenAny 在 await 后给出首个完成任务的取值，
                    // 发射的静态类型必须是 Task<object>（内层 Task 形态已废弃）。
                    "WhenAny" => typeof(Task<object>),
                    _ => typeof(object)
                };
            }

            // 同上的运行期回退：LangValueType 接收者的无参 Count() 按语言层集合计数，
            // 与 IL 发射阶段 RuntimeLangValueCount 的返回类型保持一致。
            if (leftType == typeof(LangValueType) && instance.Ids.Count == 0 &&
                instance.Id.IdName == "Count")
            {
                return typeof(int);
            }

            // TaskFactory 值对象（f <- Task.Factory）上的 StartNew：IL 按 Task.Run 语义发射
            // （见 DotOperatorILHelper 的值对象分支），静态类型与 Task.StartNew 一致。
            if (leftType == typeof(TaskFactoryClassLangValue) && instance.Id.IdName == "StartNew")
            {
                return typeof(Task<object>);
            }

            if (CallSpreadRuntime.HasSpread(instance.Ids))
            {
                var spreadReturn = TryInferSpreadMethodReturnType(node, instance, leftType);
                if (spreadReturn is not null)
                    return spreadReturn;
            }

            // 处理内置类型的扩展方法返回类型
            var builtInReturnType = OperationTypeHelper.GetBuiltInMethodReturnType(leftType, instance.Id.IdName, instance.Ids.Count);
            if (builtInReturnType is not null)
            {
                return builtInReturnType;
            }

            // 正在创建的类自身登记了同名方法时，直接按它推断返回类型（与发射端把类自身方法
            // 置于实例方法注册表之前的顺序一致），避免触发内置实例方法表的全量初始化。
            // 基类方法 / GetType 等特殊方法仍走原有顺序，保证与发射端的语言特判一致。
            if (leftType is TypeBuilder buildingTypeForInference)
            {
                var pendingReturnType = TryInferPendingClassMethodReturnType(buildingTypeForInference, instance, local, node.Left);
                if (pendingReturnType is not null)
                {
                    return pendingReturnType;
                }
            }

            // 物理槽位是 object 的接收者（如 for-in 循环里装箱的字符、动态值）在 IL 发射端
            // 一律走 DotOperatorILHelper.GenerateDynamicObjectMethodCall，运行期经实例方法注册表
            // 分派后把结果按 object 压栈；这里若再按注册表推出 int/string 等精确类型，调用点会
            // 按值类型语义读取栈上的引用（例如把装箱 int 当 int32 直接相加），得到垃圾值。
            // 因此动态接收者保持 object，与发射端严格一致。
            if (leftType is not null && leftType != typeof(object))
            {
                var registeredReturnType = InstanceMethodTypeResolver.InferInstanceMethodReturnType(leftType, instance, local);
                if (registeredReturnType is not null)
                {
                    return registeredReturnType;
                }
            }

            // 正在创建的类型（TypeBuilder）在 CreateType 之前不支持反射查询，
            // 先查 LocalManager 预登记的 MethodBuilder（含已完成基类方法）以获取精确返回类型；
            // 条件与 DotOperatorILHelper.TryEmitBuildingClassMethodCall 保持严格一致，确保栈类型匹配。
            if (leftType is TypeBuilder buildingType)
            {
                if (!local.IsInDynamicMethod &&
                    local.AsyncStateMachineGenerator is null &&
                    local.InClassEnv is TypeBuilder)
                {
                    string[]? namedNames = null;
                    Type[]? positionalTypes = null;
                    if (instance.NamedArgs is { Count: > 0 })
                    {
                        namedNames = new string[instance.NamedArgs.Count];
                        for (var i = 0; i < instance.NamedArgs.Count; i++)
                        {
                            namedNames[i] = instance.NamedArgs[i].Name;
                        }
                    }
                    else
                    {
                        positionalTypes = new Type[instance.Ids.Count];
                        for (var i = 0; i < instance.Ids.Count; i++)
                        {
                            positionalTypes[i] = instance.Ids[i].Accept(this) ?? typeof(object);
                        }
                    }

                    if (local.TryResolveBuildingMethod(
                            buildingType,
                            instance.Id.IdName,
                            instance.Ids.Count,
                            namedNames,
                            positionalTypes,
                            out var pendingMethod,
                            out var completedBaseMethod))
                    {
                        var isStatic = pendingMethod?.IsStatic ?? completedBaseMethod?.IsStatic ?? false;
                        var canEmitDirect = !isStatic || node.Left is ThisExpression or LangId;
                        if (canEmitDirect)
                        {
                            if (pendingMethod is not null)
                            {
                                return pendingMethod.ReturnType;
                            }

                            if (completedBaseMethod is not null)
                            {
                                return completedBaseMethod.ReturnType;
                            }
                        }
                    }
                }
            }
            // 物理槽位是 object 时（联合类型/未注解/动态值），发射端统一走动态成员调用、
            // 结果按 object 压栈；若这里反射 typeof(object) 上的成员（如 GetType）会推出
            // System.Type 等精确类型，与发射端不一致，外层 `.Name` 会按具体类型直接 call
            // 抽象 getter，生成无效 IL。动态接收者一律按 object 推断。
            else if (leftType is not null && leftType != typeof(object))
            {
                MethodInfo? method;
                if (instance.NamedArgs is { Count: > 0 })
                {
                    var totalArgCount = instance.Ids.Count + instance.NamedArgs.Count;
                    var methods = leftType.GetMethods();
                    MethodInfo? fallback = null;
                    method = null;
                    foreach (var candidate in methods)
                    {
                        if (candidate.Name != instance.Id.IdName)
                        {
                            continue;
                        }

                        var parameters = candidate.GetParameters();
                        if (parameters.Length != totalArgCount)
                        {
                            continue;
                        }

                        fallback ??= candidate;
                        var allNamed = true;
                        foreach (var namedArgument in instance.NamedArgs)
                        {
                            var found = false;
                            foreach (var parameter in parameters)
                            {
                                if (parameter.Name == namedArgument.Name)
                                {
                                    found = true;
                                    break;
                                }
                            }

                            if (!found)
                            {
                                allNamed = false;
                                break;
                            }
                        }

                        if (allNamed)
                        {
                            method = candidate;
                            break;
                        }
                    }

                    method ??= fallback;
                }
                else
                {
                    var paramTypes = new Type[instance.Ids.Count];
                    for (var i = 0; i < instance.Ids.Count; i++)
                    {
                        paramTypes[i] = instance.Ids[i].Accept(this) ?? typeof(object);
                    }

                    method = leftType.GetMethod(instance.Id.IdName, paramTypes);
                }

                if (method is not null)
                {
                    return method.ReturnType;
                }
            }

            return typeof(object);
        }

        // 处理空值合并运算符 ??
        if (node.Opera == LangTokenType.NullishCoalescing)
        {
            // 与 IL 发射共用同一规则，避免两份逻辑漂移；
            // `int?` 注解被擦除为 object 槽位，需按物理槽位推导有效类型。
            var effectiveLeft = NullishCoalescingTypeRules.ComputeEffectiveOperandType(node.Left, local, leftType);
            var effectiveRight = NullishCoalescingTypeRules.ComputeEffectiveOperandType(node.Right, local, rightType);
            return NullishCoalescingTypeRules.ComputeResultType(effectiveLeft, effectiveRight);
        }

        // 处理类型转换运算符 as
        if (node.Opera == LangTokenType.As && right is LangId rightAsId)
        {
            // 返回目标类型
            var typeName = rightAsId.IdName;
            return typeName.ToLower() switch
            {
                "int" => typeof(int),
                "double" => typeof(double),
                "string" => typeof(string),
                "bool" => typeof(bool),
                "char" => typeof(char),
                "list" => typeof(List<object>),
                "array" => leftType is { IsGenericType: true } listType &&
                           listType.GetGenericTypeDefinition() == typeof(List<>)
                    ? listType.GetGenericArguments()[0].MakeArrayType()
                    : typeof(object[]),
                "dictionary" => typeof(Dictionary<object, object>),
                _ => local.ClassVar.TryGetValue(typeName, out var customClassType)
                    ? customClassType
                    : typeof(object)
            };
        }

        // 处理类型检查运算符 is 和 is not
        if (node.Opera == LangTokenType.Is || node.Opera == LangTokenType.IsNot)
        {
            return typeof(bool);
        }

        // 处理比较运算符和逻辑运算符
        // `in` 也在这里：它恒返回 bool。此前漏掉后落到末尾「返回左操作数类型」，
        // 于是 `"x" + (1 in list)` 会把右侧的 bool 当作 int/string 处理，
        // 轻则拼出错误文本（"x1"），重则 `string.Concat(object, object)` 收到未装箱的
        // bool，生成无效 IL（InvalidProgramException）。
        if (node.Opera == LangTokenType.GreaterThan || node.Opera == LangTokenType.LessThan || 
            node.Opera == LangTokenType.Equals || node.Opera == LangTokenType.NotEquals || 
            node.Opera == LangTokenType.GreaterThanEquals || node.Opera == LangTokenType.LessThanEquals ||
            node.Opera == LangTokenType.And || node.Opera == LangTokenType.Or || node.Opera == LangTokenType.Xor ||
            node.Opera == LangTokenType.In)
        {
            return typeof(bool);
        }

        // 自定义类（LangObject 子类）算术运算符重载：优先于 string 拼接与数值推断，
        // 且与 NumericBinaryOpHelper 共享 ResolveOperatorReturnType 保持栈类型一致。
        if ((node.Opera == LangTokenType.Plus || node.Opera == LangTokenType.Minus ||
             node.Opera == LangTokenType.Star || node.Opera == LangTokenType.Slash ||
             node.Opera == LangTokenType.Percent || node.Opera == LangTokenType.Caret) &&
            leftType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(leftType))
        {
            var opMethodName = node.Opera switch
            {
                LangTokenType.Plus => "_add",
                LangTokenType.Minus => "_sub",
                LangTokenType.Star => "_mul",
                LangTokenType.Slash => "_div",
                LangTokenType.Percent => "_mod",
                LangTokenType.Caret => "_pow",
                _ => null
            };
            if (opMethodName is not null)
            {
                return ResolveOperatorReturnType(leftType, opMethodName, local);
            }
        }

        // 对于加法运算，如果任一操作数是字符串，则返回字符串类型
        if (node.Opera == LangTokenType.Plus && (leftType == typeof(string) || rightType == typeof(string)))
        {
            return typeof(string);
        }

        // 对于二元运算，根据操作类型返回合适的类型
        if (node.Opera == LangTokenType.Star || node.Opera == LangTokenType.Plus || node.Opera == LangTokenType.Minus ||
            node.Opera == LangTokenType.Slash || node.Opera == LangTokenType.Percent || node.Opera == LangTokenType.Caret)
        {
            if (node.Opera == LangTokenType.Star && leftType == typeof(string))
            {
                return typeof(string);
            }

            // 任一操作数静态类型为 object 时走运行期动态算术，结果类型为 object
            if (leftType == typeof(object) || rightType == typeof(object))
            {
                return typeof(object);
            }

            // LangValueType（查询绑定变量等）参与算术时，IL 发射走 LangValueType 运算符
            // 并返回 LangValueType；推断必须一致，否则外层表达式会按 int 处理该引用。
            if (leftType is not null && typeof(LangValueType).IsAssignableFrom(leftType) ||
                rightType is not null && typeof(LangValueType).IsAssignableFrom(rightType))
            {
                return typeof(LangValueType);
            }

            // 如果有浮点数，返回double
            if (leftType == typeof(double) || rightType == typeof(double))
            {
                return typeof(double);
            }

            // 整数幂：结果类型取决于指数值（2 ^ -1 = 0.5 是 double，2 ^ 3 = 8 是 int）。
            // 负常量指数按动态语言值推断，与 IL 的生成路径一致；其余沿用 int。
            if (node.Opera == LangTokenType.Caret &&
                leftType == typeof(int) && rightType == typeof(int) &&
                IntegerPowerContract.IsNegativeConstantInt(node.Right))
            {
                return typeof(LangValueType);
            }

            // 整数乘法：IL 发码与解释器 / VM 一致，乘积溢出 int 范围时提升为 double，
            // 因此运行期结果可能是 int 也可能是 double，静态类型统一按 object 处理
            // （与 NumericBinaryOpHelper.GenerateMultiplication 的返回类型保持同步）。
            if (node.Opera == LangTokenType.Star && leftType == typeof(int) && rightType == typeof(int))
            {
                return typeof(object);
            }

            // 否则返回int
            return typeof(int);
        }

        return leftType == typeof(object) ? rightType : leftType;
    
    
    }

}
