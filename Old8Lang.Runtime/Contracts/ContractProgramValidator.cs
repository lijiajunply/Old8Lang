using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Semantic;

namespace Old8Lang.Runtime.Contracts;

/// <summary>
/// 程序级规约校验：在执行或编译前绑定全部函数 / 方法契约与类不变量，并检查跨声明限制。
/// </summary>
public static class ContractProgramValidator
{
    /// <summary>
    /// 校验一段程序 AST 中的全部规约声明；失败时抛出 <see cref="ContractDeclarationError"/>。
    /// </summary>
    public static void ValidateProgram(BlockStatement ast, string? fileName = null)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var classes = new List<ClassSyntax>();
        TypeSystem.TypeAliasRuntime.RegisterProgram(ast);
        ComptimeRuntime.SetProgramFunctions(ast.ImportStatements.Concat(ast.OtherStatements)
            .OfType<FuncInit>()
            .Where(func => func.Syntax.Id is not null)
            .Select(func => func.Syntax));
        ComptimeRuntime.ValidateProgram(ast);
        LoopInvariantScopeValidator.Validate(ast);
        VisitNode(ast, visited, classes);

        if (classes.Count > 0)
        {
            EnsureNoDerivedInvariantClasses(classes);
        }
    }

    private static void EnsureNoDerivedInvariantClasses(IReadOnlyList<ClassSyntax> classes)
    {
        var invariantClasses = new HashSet<string>(StringComparer.Ordinal);
        foreach (var syntax in classes)
        {
            if (ContractBinder.TryGetCachedClass(syntax, out var contract) &&
                contract is { HasInvariants: true })
            {
                invariantClasses.Add(syntax.ClassName);
            }
        }

        if (invariantClasses.Count == 0)
        {
            return;
        }

        foreach (var syntax in classes)
        {
            if (syntax.ParentClassName is { } parent && invariantClasses.Contains(parent))
            {
                throw new ContractDeclarationError(syntax.Position,
                    $"类型不变量暂不支持派生：类 '{syntax.ClassName}' 继承自带不变量的类 '{parent}'");
            }

            foreach (var reference in syntax.BaseTypeReferences)
            {
                if (invariantClasses.Contains(reference.Name))
                {
                    throw new ContractDeclarationError(reference.Position,
                        $"类型不变量暂不支持派生：类 '{syntax.ClassName}' 继承自带不变量的类 '{reference.Name}'");
                }
            }
        }
    }

    private static void VisitNode(object? node, HashSet<object> visited, List<ClassSyntax> classes)
    {
        if (node is null || node is string || !visited.Add(node))
        {
            return;
        }

        switch (node)
        {
            case ClassInit classInit:
                BindAndApplyClass(classInit.Syntax, classes);
                return;

            case ClassSyntax classSyntax:
                BindAndApplyClass(classSyntax, classes);
                return;

            case WhileStatement whileStatement:
                LoopInvariantValidator.Validate(whileStatement);
                break;

            case FunctionSyntax functionSyntax:
                if (functionSyntax.ContractClauses.Count > 0)
                {
                    var contract = ContractBinder.GetOrBindFunction(functionSyntax);
                    ApplyFunctionContract(functionSyntax, contract, null);
                }

                break;
        }

        foreach (var child in AstTreeChildEnumerator.GetChildren(node))
        {
            VisitNode(child, visited, classes);
        }
    }

    private static void BindAndApplyClass(ClassSyntax syntax, List<ClassSyntax> classes)
    {
        classes.Add(syntax);
        var classContract = ContractBinder.BindClass(syntax);
        ApplyClassContracts(syntax, classContract);

        // 继续校验类体内的嵌套类与成员方法体中的嵌套函数声明。
        foreach (var statement in syntax.Body.ImportStatements.Concat(syntax.Body.OtherStatements))
        {
            switch (statement)
            {
                case ClassInit nestedClass:
                    BindAndApplyClass(nestedClass.Syntax, classes);
                    break;
                case ClassFuncInitStatement method:
                    SubtreeVisitor.Visit(method.Function.Body, classes);
                    break;
                case FuncInit method:
                    SubtreeVisitor.Visit(method.Syntax.Body, classes);
                    break;
            }
        }
    }

    private sealed class SubtreeVisitor
    {
        public static void Visit(BlockStatement body, List<ClassSyntax> classes)
        {
            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            VisitNode(body, visited, classes);
        }
    }

    /// <summary>
    /// 把已绑定的类不变量与成员规约应用到该类的运行期函数值上。
    /// </summary>
    public static void ApplyClassContracts(ClassSyntax syntax, BoundClassContract? classContract)
    {
        foreach (var statement in syntax.Body.ImportStatements.Concat(syntax.Body.OtherStatements))
        {
            switch (statement)
            {
                case ClassFuncInitStatement method when method.Function.Id is not null && !method.Function.IsAsync:
                {
                    var isStatic = method.Id.HasModifier(AccessModifierType.Static);
                    ApplyMethodContract(method.Function, method.GetFuncValue(),
                        isStatic ? null : classContract, isStatic);
                    break;
                }
                case FuncInit method when method.Syntax.Id is not null:
                {
                    ApplyMethodContract(method.Syntax, method.GetFuncValue(), classContract, isStatic: false);
                    break;
                }
            }
        }
    }

    private static void ApplyMethodContract(
        FunctionSyntax syntax,
        AST.Expression.Value.FuncLangValue funcValue,
        BoundClassContract? ownerContract,
        bool isStatic)
    {
        ContractBinder.TryGetCachedFunction(syntax, out var contract);
        funcValue.Contract = contract;
        funcValue.OwnerContract = isStatic ? null : ownerContract;
        funcValue.ContractSyntax = syntax;
    }

    private static void ApplyFunctionContract(
        FunctionSyntax syntax,
        BoundFunctionContract? contract,
        BoundClassContract? ownerContract)
    {
        var funcValue = FunctionSyntaxRuntimeFactory.GetOrCreateFunc(syntax);
        funcValue.Contract = contract;
        funcValue.OwnerContract = ownerContract;
        funcValue.ContractSyntax = syntax;
    }
}
