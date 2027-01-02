using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Statements.Special.</summary>
public partial class BytecodeVisitor
{

    /// <summary>
    /// 去掉已由 mixin 提供的方法名：mixin 成员优先于接口默认方法（与 IL 的合并顺序一致）。
    /// </summary>
    private List<(string methodName, FuncLangValue funcValue)> FilterOutMixinMethods(
        IEnumerable<string> mixinNames,
        List<(string methodName, FuncLangValue funcValue)> defaultMethods)
    {
        var mixinMethodNames = _compiler.CollectMixinMethodNames(mixinNames);
        if (mixinMethodNames.Count == 0)
        {
            return defaultMethods;
        }

        return [.. defaultMethods.Where(d => !mixinMethodNames.Contains(d.methodName))];
    }

    /// <summary>
    /// 收集一组接口（含其父接口）中带方法体的方法，供并入实现类的类方法表。
    /// </summary>
    /// <remarks>
    /// 抽象声明（只有签名、没有方法体）在语法上同样是空块，无法与 `func f() {}` 区分，
    /// 因此只收集确实写了语句的方法：未实现该方法的类调用时仍按原有的「方法未找到」处理。
    /// 遍历顺序与 IL 的 MergeTemplate 一致（先父接口、后自身，同名先到者生效），
    /// 这样多接口同名默认方法的解析结果与 IL 模式相同。
    /// </remarks>
    private List<(string methodName, FuncLangValue funcValue)> CollectInterfaceDefaultMethods(
        IEnumerable<string> interfaceNames)
    {
        var defaults = new List<(string, FuncLangValue)>();
        var collectedNames = new HashSet<string>(StringComparer.Ordinal);
        var visitedInterfaces = new HashSet<string>(StringComparer.Ordinal);

        void Collect(TypeTemplate interfaceTemplate)
        {
            if (!visitedInterfaces.Add(interfaceTemplate.ClassName))
            {
                return;
            }

            var parentNames = new List<string>();
            if (!string.IsNullOrEmpty(interfaceTemplate.ParentClassName))
            {
                parentNames.Add(interfaceTemplate.ParentClassName);
            }

            parentNames.AddRange(interfaceTemplate.ImplementsNames);
            parentNames.AddRange(interfaceTemplate.MixinNames);

            foreach (var parentName in parentNames)
            {
                if (_interfaceTemplates.TryGetValue(parentName, out var parentTemplate))
                {
                    Collect(parentTemplate);
                }
            }

            foreach (var (memberId, memberExpr) in interfaceTemplate.Variates)
            {
                if (memberExpr is not FuncLangValue { BlockStatement: { Total: > 0 } } funcValue)
                {
                    continue;
                }

                if (collectedNames.Add(memberId.IdName))
                {
                    defaults.Add((memberId.IdName, funcValue));
                }
            }
        }

        foreach (var interfaceName in interfaceNames)
        {
            if (_interfaceTemplates.TryGetValue(interfaceName, out var interfaceTemplate))
            {
                Collect(interfaceTemplate);
            }
        }

        return defaults;
    }

    /// <summary>
    /// 收集一组接口（含其父接口）中带方法体的异步默认方法。
    /// </summary>
    private List<(string methodName, AsyncFuncLangValue funcValue)> CollectInterfaceDefaultAsyncMethods(
        IEnumerable<string> interfaceNames)
    {
        var defaults = new List<(string, AsyncFuncLangValue)>();
        var collectedNames = new HashSet<string>(StringComparer.Ordinal);
        var visitedInterfaces = new HashSet<string>(StringComparer.Ordinal);

        void Collect(TypeTemplate interfaceTemplate)
        {
            if (!visitedInterfaces.Add(interfaceTemplate.ClassName))
                return;

            var parentNames = new List<string>();
            if (!string.IsNullOrEmpty(interfaceTemplate.ParentClassName))
                parentNames.Add(interfaceTemplate.ParentClassName);
            parentNames.AddRange(interfaceTemplate.ImplementsNames);
            parentNames.AddRange(interfaceTemplate.MixinNames);
            foreach (var parentName in parentNames)
            {
                if (_interfaceTemplates.TryGetValue(parentName, out var parentTemplate))
                    Collect(parentTemplate);
            }

            foreach (var (memberId, memberExpr) in interfaceTemplate.Variates)
            {
                if (memberExpr is not AsyncFuncLangValue { IsDeclarationOnly: false } asyncValue)
                    continue;
                if (collectedNames.Add(memberId.IdName))
                    defaults.Add((memberId.IdName, asyncValue));
            }
        }

        foreach (var interfaceName in interfaceNames)
        {
            if (_interfaceTemplates.TryGetValue(interfaceName, out var interfaceTemplate))
                Collect(interfaceTemplate);
        }

        return defaults;
    }

    private List<(string methodName, AsyncFuncLangValue funcValue)> FilterOutMixinMethods(
        IEnumerable<string> mixinNames,
        List<(string methodName, AsyncFuncLangValue funcValue)> defaultMethods)
    {
        var mixinMethodNames = _compiler.CollectMixinMethodNames(mixinNames);
        if (mixinMethodNames.Count == 0)
            return defaultMethods;
        return [.. defaultMethods.Where(d => !mixinMethodNames.Contains(d.methodName))];
    }

    /// <summary>
    /// 编译 Mixin 定义
    /// </summary>
    private void CompileMixinDefinition(TypeTemplate typeTemplate)
    {
        string mixinName = typeTemplate.ClassName;
        var fields = new List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)>();
        var methods = new List<(string methodName, FuncLangValue funcValue)>();
        var asyncMethods = new List<(string methodName, AsyncFuncLangValue funcValue)>();
        var staticFields = new List<(string fieldName, string fieldType, LangExpression initialValue, AccessModifier accessModifier)>();
        var staticMethods = new List<(string methodName, FuncLangValue funcValue, AccessModifier accessModifier)>();
        var asyncStaticMethods = new List<(string methodName, AsyncFuncLangValue funcValue, AccessModifier accessModifier)>();

        // 提取 Mixin 字段和方法
        foreach (var (memberId, memberExpr) in typeTemplate.Variates)
        {
            if (memberExpr is FuncLangValue funcValue)
            {
                methods.Add((memberId.IdName, funcValue));
            }
            else if (memberExpr is AsyncFuncLangValue asyncFuncValue)
            {
                asyncMethods.Add((memberId.IdName, asyncFuncValue));
            }
            else if (memberExpr is not TypeTemplate)
            {
                var fieldType = memberId.AssumptionType ?? "";
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                fields.Add((memberId.IdName, fieldType, memberExpr, accessModifier));
            }
        }

        // 静态成员不进入混入实例，但 `MixinName.member` 要能像类静态成员一样访问，
        // 因此单独登记为混入同名的「静态外壳」类（见 DeclareMixinStaticHolder）。
        foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
        {
            if (memberExpr is FuncLangValue funcValue)
            {
                staticMethods.Add((memberId.IdName, funcValue, GetAccessModifier(memberId.Modifiers)));
            }
            else if (memberExpr is AsyncFuncLangValue asyncFuncValue)
            {
                asyncStaticMethods.Add((memberId.IdName, asyncFuncValue, GetAccessModifier(memberId.Modifiers)));
            }
            else if (memberExpr is not TypeTemplate)
            {
                var fieldType = memberId.AssumptionType ?? "";
                staticFields.Add((memberId.IdName, fieldType, memberExpr, GetAccessModifier(memberId.Modifiers)));
            }
        }

        // `mixin B extends A` 的父 mixin 记在 ParentClassName 上（与类 extends 同一条语法），
        // 只读 MixinNames 会漏掉它，导致父 mixin 的字段与方法既不进实例也不参与分派。
        // 顺序：`with` 列表中靠后者优先，`extends` 父 mixin 优先级最低（与解释器一致）。
        var parentMixins = new List<string>();
        for (var i = typeTemplate.MixinNames.Count - 1; i >= 0; i--)
        {
            if (!parentMixins.Contains(typeTemplate.MixinNames[i]))
            {
                parentMixins.Add(typeTemplate.MixinNames[i]);
            }
        }

        if (!string.IsNullOrEmpty(typeTemplate.ParentClassName) &&
            !parentMixins.Contains(typeTemplate.ParentClassName))
        {
            parentMixins.Add(typeTemplate.ParentClassName);
        }

        // 静态成员挂在混入同名类型上，使 `MixinName.count` / `MixinName.method()` 与类静态访问一致。
        // 先登记外壳：mixin 方法体里的裸名静态字段要按外壳解析（DeclareMixin 会读取它）。
        _compiler.DeclareMixinStaticHolder(mixinName, staticFields, staticMethods, asyncStaticMethods);

        // 在编译器中注册 Mixin 定义（含字段与父 Mixin）
        _compiler.DeclareMixin(mixinName, methods, fields, parentMixins, asyncMethods);
    }

    /// <summary>
    /// 应用装饰器到函数
    /// </summary>
    private void ApplyDecorators(string funcName, List<FunctionDecorator> decorators)
    {
        var builtinKinds = Old8Lang.Runtime.Testing.TestDecoratorRegistry.SplitBuiltinDecorators(
            decorators, out var remainingDecorators);

        // 1. 加载原始函数
        int funcIndex = _compiler.GetFunctionIndex(funcName);
        Emit(OpCode.MakeFunction, funcIndex);

        // 2. 从下到上应用普通装饰器（@test / @beforeEach / @afterEach 只登记，不包装函数）
        for (int i = (remainingDecorators?.Count ?? 0) - 1; i >= 0; i--)
        {
            var decorator = remainingDecorators![i];
            ApplySingleDecorator(decorator);
        }

        // 3. 登记内置测试装饰器：栈顶保留最终函数，复制一份作为调用值传给运行时登记入口
        foreach (var kind in builtinKinds)
        {
            Emit(OpCode.Dup);
            Emit(OpCode.LoadConst, _compiler.AddConstant(kind.ToString().ToLowerInvariant() == "beforeeach"
                ? "beforeEach"
                : kind.ToString().ToLowerInvariant() == "aftereach" ? "afterEach" : "test"));
            Emit(OpCode.Swap);
            Emit(OpCode.LoadConst, _compiler.AddConstant(funcName));
            Emit(OpCode.Swap);
            Emit(OpCode.CallNative, new object[] { 3, "__test_decorator_register" });
            Emit(OpCode.Pop);
        }

        // 4. 存储最终函数
        Emit(OpCode.StoreGlobal, funcName);
    }

    /// <summary>
    /// 应用单个装饰器
    /// </summary>
    private void ApplySingleDecorator(FunctionDecorator decorator)
    {
        // 栈顶是目标函数

        if (decorator.Arguments is { Count: > 0 })
        {
            // 带参数的装饰器：decorator(args...)(targetFunc)

            // 1. 加载装饰器函数
            Emit(OpCode.LoadGlobal, decorator.Name);

            // 2. 计算装饰器参数
            foreach (var arg in decorator.Arguments)
            {
                arg.Accept(this);
            }

            // 3. 调用装饰器函数获取包装器
            Emit(OpCode.CallDynamic, decorator.Arguments.Count);

            // 4. 交换栈顶两个元素（包装器和目标函数）
            // 栈：[targetFunc, wrapper] -> [wrapper, targetFunc]
            Emit(OpCode.Swap);

            // 5. 调用包装器
            Emit(OpCode.CallDynamic, 1);
        }
        else
        {
            // 无参数的装饰器：decorator(targetFunc)

            // 1. 加载装饰器函数
            Emit(OpCode.LoadGlobal, decorator.Name);

            // 2. 交换栈顶两个元素
            // 栈：[targetFunc, decorator] -> [decorator, targetFunc]
            Emit(OpCode.Swap);

            // 3. 调用装饰器
            Emit(OpCode.CallDynamic, 1);
        }

        // 栈顶现在是装饰后的函数
    }

    /// <summary>
    /// 将 AccessModifierType 转换为 AccessModifier
    /// </summary>
    private AccessModifier GetAccessModifier(HashSet<AccessModifierType> modifiers)
    {
        if (modifiers.Contains(AccessModifierType.Private))
        {
            return AccessModifier.Private;
        }

        if (modifiers.Contains(AccessModifierType.Protected))
        {
            return AccessModifier.Protected;
        }

        return AccessModifier.Public;
    }
}
