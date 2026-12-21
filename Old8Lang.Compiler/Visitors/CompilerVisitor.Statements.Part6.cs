using System.Reflection.Emit;
using Old8Lang.Syntax;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Concurrency;
using Old8Lang.Execution;
using Old8Lang.ExternProviders;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Collections;
using System.Reflection;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// <summary>
    /// 访问 EnumInit 节点（编译器）
    /// </summary>
    public object? VisitEnumInit(EnumInit node)
    {

        // 检查枚举是否已经存在
        if (local.ClassVar.ContainsKey(node.EnumName))
        {
            return null;
        }

        // 确保有动态程序集和模块
        var moduleBuilder = local.EnsureDynamicModule();

        // 定义枚举类型
        var enumBuilder = moduleBuilder.DefineEnum(
            node.EnumName,
            TypeAttributes.Public,
            typeof(int)); // 枚举基础类型为 int

        // 计算枚举成员的实际值
        int currentValue = 0;
        var enumValues = new Dictionary<string, int>();

        foreach (var (memberName, memberValueExpr) in node.Members)
        {
            if (memberValueExpr is not null)
            {
                // 有显式赋值：与解释器一致，接受整数字面量与整型常量表达式（如 1 + 2）。
                if (EnumMemberValueEvaluator.TryEvaluate(memberValueExpr, out var intValue))
                {
                    currentValue = intValue;
                }
                else
                {
                    throw new SyntaxError(node.Position, $"枚举成员 '{memberName}' 的值必须是整数常量");
                }
            }

            // 定义枚举成员
            enumBuilder.DefineLiteral(memberName, currentValue);
            enumValues[memberName] = currentValue;
            currentValue++; // 下一个未赋值的成员值自动递增
        }

        // 创建枚举类型
        var createdEnumType = enumBuilder.CreateType();

        // 将枚举类型添加到 LocalManager
        local.ClassVar[node.EnumName] = createdEnumType;
    
    
        return null;
    }

    /// <summary>
    /// 访问 ExternStatement 节点（编译器）
    /// </summary>
    public object? VisitExternStatement(ExternStatement node)
    {

        // 使用工厂创建对应的提供者
        var provider = ExternProviderFactory.CreateProvider(node.ExternType);

        // 检查是否支持 IL 模式
        if (!provider.SupportsCompilation)
        {
            throw new InvalidOperationError(node,
                $"{node.ExternType} 类型的 extern 函数不支持 IL 模式，仅支持解释模式执行。");
        }

        // 委托给提供者生成 IL 代码
        provider.GenerateIL(node.DllName, node.Functions, node.DefaultCallingConvention, ilGenerator, local);

        return null;
    
    }

    /// <summary>
    /// 访问 FileHeaderDirective 节点（编译器）
    /// </summary>
    public object? VisitFileHeaderDirective(FileHeaderDirective node)
    {
        // 文件头指令在 IL 模式下不需要生成代码
        return null;
    }

    /// <summary>
    /// 访问 UsingStatement 节点（编译器）
    /// </summary>
    /// <remarks>
    /// 块出口通过共享的 <see cref="LifecycleRuntime.Dispose"/> 释放资源：用户类实例按
    /// <c>dispose</c> → <c>Dispose</c> 调用且恰好一次，dispose 抛出的异常被捕获并打印到
    /// stderr（与 defer 同规），不向 using 之外传播。
    /// </remarks>
    public object? VisitUsingStatement(UsingStatement node)
    {

        // 1. 创建局部变量存储资源
        Label? suspendedDisposeSkipLabel = null;
        node.ResourceExpression.Accept(this);
        var resourceType = node.ResourceExpression.Accept(new TypeInferenceVisitor(local));
        if (resourceType != null)
        {
            var resourceLocal = ilGenerator.DeclareLocal(resourceType);
            ilGenerator.Emit(OpCodes.Stloc, resourceLocal);

            // 2. 如果有变量名，添加到局部变量（`_` 是弃元，不建立绑定）
            if (node.VariableName is not null && node.VariableName != "_")
            {
                local.AddLocalVar(node.VariableName, resourceLocal);
                local.LocalVarTypes[node.VariableName] = resourceType;
            }

            // 3. 生成try-finally
            // 父区域派发先落到 try 之前的落点，再顺序进入 try 首指令。
            if (local.AsyncStateMachineGenerator is not null)
            {
                local.AsyncStateMachineGenerator.MarkProtectedRegionPreEntry(ilGenerator, node);
            }

            ilGenerator.BeginExceptionBlock();

            // 异步状态机：using 体也是可恢复的受保护区域，首指令处发射派发链
            if (local.AsyncStateMachineGenerator is not null)
            {
                local.AsyncStateMachineGenerator.EnterProtectedRegion(ilGenerator, node);
            }

            // try块：执行BlockStatement
            node.BlockStatement.Accept(this);

            // finally块
            ilGenerator.BeginFinallyBlock();

            // 挂起返回时不要提前释放资源（与用户 finally 同理）
            if (local.AsyncStateMachineGenerator is not null)
            {
                suspendedDisposeSkipLabel = ilGenerator.DefineLabel();
                local.AsyncStateMachineGenerator.EmitSuspendedFinallyGuard(
                    ilGenerator, suspendedDisposeSkipLabel.Value);
            }

            // 加载资源（值类型装箱成 object 后交给统一的释放逻辑）
            ilGenerator.Emit(OpCodes.Ldloc, resourceLocal);
            if (resourceType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, resourceType);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(LifecycleRuntime).GetMethod(nameof(LifecycleRuntime.Dispose))!);

            if (suspendedDisposeSkipLabel is not null)
            {
                ilGenerator.MarkLabel(suspendedDisposeSkipLabel.Value);
            }

            ilGenerator.EndExceptionBlock();
        }
        else
        {
            // 类型推断失败时不建立绑定，丢弃表达式结果（与旧行为一致，但不进入异常块）
            ilGenerator.Emit(OpCodes.Pop);
        }

        return null;
    
    }

    /// <summary>
    /// 访问 FuncRunStatement 节点（表达式语句，按原实现销毁调用结果）
    /// </summary>
    public object? VisitFuncRunStatement(FuncRunStatement node)
    {
        // 迁移自 FuncRunStatement.GenerateIl()
        if (node.Expression is null) return null;

        node.Expression.Accept(this);
        var outputType = node.Expression is Operation operation
            ? OperationTypeCache.Get(local, operation) ?? node.Expression.Accept(new TypeInferenceVisitor(local))
            : node.Expression.Accept(new TypeInferenceVisitor(local));
        // 无正常出口的表达式不留下值，不能出栈。
        if (outputType != typeof(void) && !NoNormalExitType.Is(outputType)) ilGenerator.Emit(OpCodes.Pop);
        return null;
    }
} 
