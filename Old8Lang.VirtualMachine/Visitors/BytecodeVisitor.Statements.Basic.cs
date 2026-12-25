using Old8Lang.Testing.Coverage;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Semantic;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 基础语句
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitExtensionDeclaration(ExtensionDeclaration node)
    {
        MarkPosition(node);
        // 在字节码模式下，扩展方法在编译阶段已经被处理
        // 在 BytecodeCompiler.PreprocessExtensionDefinitions 中
        // 扩展方法被编译为普通函数并添加到 BytecodeFile.Extensions 列表
        // 在 VM 初始化时，这些扩展方法会被注册到 InstanceMethodRegistry

        // 这里不需要生成任何字节码指令
        return null;
    }

    public Instruction? VisitBlockStatement(BlockStatement node)
    {
        MarkPosition(node);
        // 先处理导入语句（函数定义、类定义等）
        foreach (var statement in node.ImportStatements)
        {
            if (statement is { } oldStatement)
            {
                oldStatement.Accept(this);
            }
        }

        // 再处理其他语句
        var coverage = CoverageCollector.Current;
        foreach (var statement in node.OtherStatements)
        {
            if (coverage?.FindLine(statement) is { } line)
            {
                Emit(OpCode.CoverageHit, line);
            }

            statement.Accept(this);
            DiscardStatementValue(statement);
        }

        return null;
    }

    /// <summary>
    /// 丢弃语句位置上被调用的函数留下的返回值
    /// </summary>
    /// <remarks>
    /// 调用约定要求"一次调用在求值栈上恰好留下一个值"（无返回值的调用由 ExecuteFrame 补 VoidLangValue 占位）。
    /// FuncRunStatement 表示"把调用当语句执行"，其返回值按语言语义应被丢弃，
    /// 因此这里补一条 Pop，否则每次这样的调用都会在栈上多留一个值。
    /// </remarks>
    private void DiscardStatementValue(OldStatement statement)
    {
        if (statement is FuncRunStatement)
        {
            Emit(OpCode.Pop);
        }
    }

    public Instruction? VisitDelStatement(DelStatement node)
    {
        MarkPosition(node);
        var name = node.Id.IdName;

        // 锁定保护（T10）：lock() 登记过的绑定在作用域结束前不可 del
        if (_compiler.IsLockedVariable(name))
        {
            throw new InvalidOperationError(node, $"不能删除被锁定的变量 '{name}'");
        }

        if (_compiler.IsLocalVariable(name))
        {
            EnsureNotReadonly(node, name);
            int localIndex = _compiler.GetLocalIndex(name);
            Emit(OpCode.DeleteLocal, localIndex);
            // del 后注解在运行期失效（不是编译期注销）：死分支里的 del 不执行，
            // 因此不能在这里删掉类型表——否则没执行的 del 也会关掉后续写入的类型检查。
            Emit(OpCode.MarkAnnotationCleared, localIndex);
            return null;
        }

        if (_compiler.IsCapturedVariable(name))
        {
            EnsureNotReadonly(node, name);
            Emit(OpCode.DeleteGlobal, name);
            Emit(OpCode.MarkAnnotationCleared, name);
            return null;
        }

        // 以下都不是「变量绑定」：导入、函数/类声明与模块不允许删除。
        if (_compiler.IsImportedName(name))
            throw new InvalidOperationError(node, $"不能删除导入的符号 '{name}'");

        if (_compiler.HasFunction(name))
            throw new InvalidOperationError(node, $"不能删除函数声明 '{name}'");

        if (_compiler.IsClassName(name))
            throw new InvalidOperationError(node, $"不能删除类声明 '{name}'");

        if (Bytecode.VmStaticClassRegistry.IsStaticClass(name))
            throw new InvalidOperationError(node, $"不能删除模块 '{name}'");

        if (_compiler.IsClassField(name))
            throw new InvalidOperationError(node, $"不能删除类字段 '{name}'");

        if (_compiler.IsGlobalVariable(name))
        {
            EnsureNotReadonly(node, name);
            Emit(OpCode.DeleteGlobal, name);
            Emit(OpCode.MarkAnnotationCleared, name);
            return null;
        }

        throw new NameError(node, name);
    }

    private void EnsureNotReadonly(OldStatement node, string name)
    {
        if (_compiler.IsReadonlyName(name))
            throw new InvalidOperationError(node, $"不能删除只读变量 '{name}'");
    }

    /// <summary>
    /// 按当前泛型特化映射替换变量声明注解中的类型参数（T -> int）。
    /// 非泛型上下文或没有映射时原样返回。
    /// </summary>
    private string? ResolveGenericAnnotation(string? annotation)
    {
        if (string.IsNullOrEmpty(annotation))
            return annotation;
        string resolved;
        if (_compiler.CurrentTypeParameterMapping.Count == 0)
        {
            resolved = annotation;
        }
        else if (DeletionAnalysis.IsConstAnnotation(annotation))
        {
            // const 只是只读标记，真正的类型约束在其后，替换时保留前缀
            var typePart = annotation.Length > "const".Length ? annotation["const".Length..].Trim() : "";
            resolved = string.IsNullOrEmpty(typePart)
                ? annotation
                : "const " + ReplaceTypeParameters(typePart, _compiler.CurrentTypeParameterMapping);
        }
        else
        {
            resolved = ReplaceTypeParameters(annotation, _compiler.CurrentTypeParameterMapping);
        }

        return ResolveDefaultGenericClassAnnotation(resolved);
    }
}

