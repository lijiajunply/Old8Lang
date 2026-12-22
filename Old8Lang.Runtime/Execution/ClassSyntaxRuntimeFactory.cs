using System.Reflection;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Visitor;

using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Statement;

/// <summary>
/// 类声明语法节点到运行时 TypeTemplate 的适配工厂（阶段 2 语法/运行时分界）。
/// </summary>
public static class ClassSyntaxRuntimeFactory
{
    /// <summary>从类语法模型创建 TypeTemplate，并收集成员与文档注释。</summary>
    public static TypeTemplate Create(ClassSyntax syntax)
    {
        var template = new TypeTemplate(
            syntax.ClassName,
            syntax.Body.ToAnyData(),
            syntax.Body.ToStaticData(),
            syntax.ParentClassName,
            syntax.IsMixin,
            syntax.MixinNames,
            syntax.ImplementsNames,
            syntax.IsInterface,
            syntax.IsAbstract,
            syntax.GenericParameters,
            syntax.ParentGenericTypeParameters,
            syntax.Position,
            isRecord: syntax.IsRecord,
            recordFields: syntax.RecordFields,
            unionTags: syntax.UnionTags,
            isUnion: syntax.IsUnion,
            invariants: syntax.Invariants);

        if (syntax.DocComment is not null) template.DocComment = syntax.DocComment;
        var classContract = Runtime.Contracts.ContractBinder.BindClass(syntax);
        template.Contract = classContract;
        Runtime.Contracts.ContractProgramValidator.ApplyClassContracts(syntax, classContract);
        return template;
    }

    /// <summary>
    /// 从类语法模型与当前上下文解析完成的继承分类结果创建新的 TypeTemplate（不写入共享静态缓存，保证多宿主上下文隔离）。
    /// </summary>
    public static TypeTemplate CreateResolved(
        ClassSyntax syntax,
        ClassifiedClassInheritance inheritance,
        Func<ClassInit, TypeTemplate>? nestedClassResolver = null)
    {
        var template = new TypeTemplate(
            syntax.ClassName,
            syntax.Body.ToAnyData(nestedClassResolver),
            syntax.Body.ToStaticData(nestedClassResolver),
            inheritance.ParentClassName,
            syntax.IsMixin,
            inheritance.MixinNames,
            inheritance.ImplementsNames,
            syntax.IsInterface,
            syntax.IsAbstract,
            syntax.GenericParameters,
            inheritance.ParentGenericTypeParameters,
            syntax.Position,
            isRecord: syntax.IsRecord,
            recordFields: syntax.RecordFields,
            unionTags: syntax.UnionTags,
            isUnion: syntax.IsUnion,
            invariants: syntax.Invariants);

        if (syntax.DocComment is not null) template.DocComment = syntax.DocComment;
        var classContract = Runtime.Contracts.ContractBinder.BindClass(syntax);
        template.Contract = classContract;
        Runtime.Contracts.ContractProgramValidator.ApplyClassContracts(syntax, classContract);
        return template;
    }

    /// <summary>
    /// 检查类语法（含其任意层级嵌套类）是否包含冒号继承列表。
    /// </summary>
    public static bool ContainsColonInheritance(ClassSyntax syntax)
    {
        if (syntax.UsesColonInheritance)
        {
            return true;
        }

        foreach (var stmt in syntax.Body.OtherStatements.Concat(syntax.Body.ImportStatements))
        {
            if (stmt is ClassInit nested && ContainsColonInheritance(nested.Syntax))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// <see cref="ClassInit"/> 的运行时 TypeTemplate 访问入口；按语法节点缓存以保持原对象身份。
/// </summary>
public static class ClassInitRuntimeExtensions
{
    private static readonly ConditionalWeakTable<ClassSyntax, TypeTemplate> Cache = new();
    private static readonly ConditionalWeakTable<ClassInit, TypeTemplate> TemplateOverrides = new();

    extension(ClassInit init)
    {
        /// <summary>获取该类声明的运行时 TypeTemplate（同一语法节点返回同一实例）。</summary>
        public TypeTemplate GetTypeTemplate() =>
            TemplateOverrides.TryGetValue(init, out var overridden)
                ? overridden
                : Cache.GetValue(init.Syntax, ClassSyntaxRuntimeFactory.Create);

        /// <summary>注册类类型到类型注解系统。</summary>
        public void RegisterTypeToTypeSystem() =>
            ClassInitRuntimeExtensions.RegisterTypeToTypeSystem(init.GetTypeTemplate());
    }

    extension(TypeTemplate template)
    {
        /// <summary>注册已绑定继承关系的 TypeTemplate 到类型注解系统。</summary>
        public void RegisterTypeToTypeSystem()
        {
            try
            {
                if (template.IsInterface)
                {
                    // 接口的父接口存储在 ImplementsNames 中（见 ClassParser.ParseInterfaceDeclaration）
                    List<string> parentInterfaceNames = template.ImplementsNames;
                    TypeChecker.RegisterInterfaceType(template.ClassName, parentInterfaceNames);
                }
                else
                {
                    TypeChecker.RegisterClassType(
                        template.ClassName,
                        template.ParentClassName,
                        template.ImplementsNames);
                }
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 如果类型注册失败，不影响类定义的正常执行（向后兼容）
            }
        }
    }

    /// <summary>
    /// 为内部重算的 TypeTemplate（如嵌套类的完整限定名）创建 ClassInit，并绑定指定模板。
    /// </summary>
    public static ClassInit CreateForTemplate(TypeTemplate template)
    {
        var syntax = new ClassSyntax(
            template.ClassName,
            new BlockStatement([]),
            template.ParentClassName,
            template.IsMixin,
            template.MixinNames,
            template.ImplementsNames,
            template.IsInterface,
            template.IsAbstract,
            template.GenericParameters,
            template.ParentGenericTypeParameters,
            template.DocComment,
            template.Position,
            isRecord: template.IsRecord,
            recordFields: template.RecordFields,
            unionTags: template.UnionTags,
            isUnion: template.IsUnion,
            invariants: template.Invariants);
        var init = new ClassInit(syntax, template.Position);
        TemplateOverrides.Add(init, template);
        return init;
    }

    extension(ClassInit node)
    {
        /// <summary>
        /// 递归注册嵌套类
        /// </summary>
        /// <param name="manager">变量管理器</param>
        internal void RegisterNestedClasses(VariateManager manager)
        {
            // 查找Variates中的嵌套类
            foreach (var (_, memberExpr) in node.GetTypeTemplate().Variates)
            {
                if (memberExpr is TypeTemplate nestedTypeTemplate)
                {
                    // 递归注册嵌套类的嵌套类
                    var nestedClassInit = CreateForTemplate(nestedTypeTemplate);
                    nestedClassInit.RegisterNestedClasses(manager);

                    // 注册嵌套类到管理器
                    manager.AddClassAndFunc(nestedTypeTemplate);
                }
            }

            // 查找StaticVariates中的嵌套类
            foreach (var (_, memberExpr) in node.GetTypeTemplate().StaticVariates)
            {
                if (memberExpr is TypeTemplate nestedTypeTemplate)
                {
                    // 递归注册嵌套类的嵌套类
                    var nestedClassInit = CreateForTemplate(nestedTypeTemplate);
                    nestedClassInit.RegisterNestedClasses(manager);

                    // 注册嵌套类到管理器
                    manager.AddClassAndFunc(nestedTypeTemplate);
                }
            }
        }
    }
}

/// <summary>
/// <see cref="ClassFuncInitStatement"/> 的运行时函数值访问入口；按语法节点缓存。
/// </summary>
public static class ClassFuncInitRuntimeExtensions
{
    extension(ClassFuncInitStatement init)
    {
        /// <summary>获取该方法的运行时函数值（同一语法节点返回同一实例）。</summary>
        public FuncLangValue GetFuncValue() =>
            FunctionSyntaxRuntimeFactory.GetOrCreateFunc(init.Function);
    }
}
