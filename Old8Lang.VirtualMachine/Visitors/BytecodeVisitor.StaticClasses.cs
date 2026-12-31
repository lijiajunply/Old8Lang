using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 静态类 API（Task / Thread / Assert）
/// </summary>
/// <remarks>
/// 解释器把 <c>Task</c> / <c>Thread</c> / <c>Assert</c> 注册为运行期全局对象
/// （<c>LangInterpreter</c>），静态方法分发由各类的 <c>Dot(Instance, manager)</c> 完成。
/// 字节码模式没有这套对象，因此在编译期把 <c>类名.方法(参数)</c> 改写成带限定名的原生调用，
/// 由 <c>VirtualMachine</c> 在运行期分发。支持的方法集合见 <see cref="VmStaticClassRegistry"/>。
///
/// 注意 <c>Task.Delay(100)</c> 的语法树是
/// <c>Operation{ Dot, Left=LangId("Task"), Right=Instance("Delay",[100]) }</c>，
/// 不是 <c>FunctionCallExpression</c>，所以拦截点在本类的 <c>VisitOperation</c>。
/// </remarks>
public partial class BytecodeVisitor
{
    /// <summary>
    /// 尝试把静态类访问编译成静态类调用。
    /// </summary>
    /// <returns>该节点已被处理时返回 true；返回 false 时调用方按普通成员访问继续处理</returns>
    private bool TryCompileStaticClassAccess(Operation node)
    {
        // Task.Factory.StartNew(...)：左操作数本身是「静态属性」链，先于下面的单层判断处理。
        if (node.Left is Operation { Left: LangId { IdName: var owner }, Right: LangId { IdName: "Factory" } }
            && VmStaticClassRegistry.IsStaticClass(owner)
            && !IsShadowedName(owner)
            && CallSyntaxAdapter.Normalize(node.Right) is Instance factoryCall)
        {
            return CompileTaskFactoryCall(node, owner, factoryCall);
        }

        if (node.Left is not LangId { IdName: var className })
        {
            return false;
        }

        if (LangErrorStaticApi.IsStaticOwner(className) && !IsShadowedName(className))
        {
            if (CallSyntaxAdapter.Normalize(node.Right) is Instance staticInstance)
            {
                var staticPosition = staticInstance.Position.Line > 0 ? staticInstance.Position : node.Position;
                EmitErrorNativeCall("__error_static", [className, staticInstance.Id.IdName],
                    [staticPosition.Line, staticPosition.Column, staticPosition.FileName ?? string.Empty],
                    staticInstance.Ids, staticInstance.NamedArgs);
                return true;
            }

            if (node.Right is FunctionCallExpression staticCall &&
                staticCall.FunctionExpression is LangId callId)
            {
                var staticPosition = staticCall.Position.Line > 0 ? staticCall.Position : node.Position;
                EmitErrorNativeCall("__error_static", [className, callId.IdName],
                    [staticPosition.Line, staticPosition.Column, staticPosition.FileName ?? string.Empty],
                    staticCall.Arguments, staticCall.NamedArguments);
                return true;
            }
        }

        if (!VmStaticClassRegistry.IsStaticClass(className))
        {
            return false;
        }

        // 用户自己定义的变量/字段/类与静态类同名时，按普通成员访问处理：
        // 解释器是在运行期按左操作数的实际类型分发的，同名声明自然会走用户的那份。
        if (IsShadowedName(className))
        {
            return false;
        }

        if (CallSyntaxAdapter.Normalize(node.Right) is Instance instance)
        {
            string methodName = instance.Id.IdName;

            if (className == "TaskScheduler" && methodName == "Default")
            {
                Emit(OpCode.CallNative, new object[] { 0, VmStaticClassRegistry.StaticClassValuePrefix + className });
                Emit(OpCode.CallMethod, new object[] { 1, methodName });
                return true;
            }

            if (!VmStaticClassRegistry.TryCanonicalize(className, methodName, out _, out var qualifiedName))
            {
                throw new VmUnsupportedError(node,
                    $"{className}.{methodName}（{className} 在虚拟机模式下支持：" +
                    $"{VmStaticClassRegistry.DescribeSupportedMethods(className)}）");
            }

            IReadOnlyList<LangExpression> argsToEmit = instance.Ids;
            if (instance.NamedArgs is { Count: > 0 })
            {
                var namedPairs = instance.NamedArgs.Select(n => (n.Name, n.Value)).ToList();
                if (!VmStaticClassRegistry.TryReorderNamedArguments(
                        qualifiedName, instance.Ids, namedPairs, new NullLangValue(node.Position),
                        out var reordered, out var reorderError))
                {
                    throw new ArgumentError(node.Position, reorderError);
                }

                argsToEmit = reordered;
            }

            foreach (var argument in argsToEmit)
            {
                argument.Accept(this);
            }

            Emit(OpCode.CallNative, new object[] { argsToEmit.Count, qualifiedName });
            return true;
        }

        // 裸引用（不带括号）
        if (node.Right is LangId { IdName: var memberName })
        {
            if (!VmStaticClassRegistry.TryCanonicalize(className, memberName, out _, out var qualifiedName))
            {
                throw new VmUnsupportedError(node,
                    $"{className}.{memberName}（{className} 在虚拟机模式下支持：" +
                    $"{VmStaticClassRegistry.DescribeSupportedMethods(className)}）");
            }

            // 属性式成员（Task.Factory、Thread.CurrentThread）：裸形式就是取值
            if (VmStaticClassRegistry.IsPropertyLikeMember(className, memberName))
            {
                Emit(OpCode.CallNative, new object[] { 0, qualifiedName });
                return true;
            }

            // 其余方法名：把方法物化成可调用值（f <- Task.Delay; await f(10)）
            Emit(OpCode.CallNative,
                new object[] { 0, VmStaticClassRegistry.StaticMethodValuePrefix + qualifiedName });
            return true;
        }

        throw new VmUnsupportedError(node,
            $"把静态类 {className} 当作值使用（{className} 在虚拟机模式下只能写成 " +
            $"{className}.方法(...)，支持：{VmStaticClassRegistry.DescribeSupportedMethods(className)}）");
    }

    /// <summary>
    /// 编译 <c>Task.Factory.StartNew(...)</c>：只有 <c>StartNew</c> 在解释器的
    /// <c>TaskFactoryClassLangValue</c> 里可用，其余方法名直接给出可读的报错。
    /// </summary>
    private bool CompileTaskFactoryCall(Operation node, string owner, Instance factoryCall)
    {
        string methodName = factoryCall.Id.IdName;
        if (methodName != "StartNew")
        {
            throw new VmUnsupportedError(node,
                $"{owner}.Factory.{methodName}（TaskFactory 在虚拟机模式下只支持 StartNew）");
        }

        IReadOnlyList<LangExpression> argsToEmit = factoryCall.Ids;
        if (factoryCall.NamedArgs is { Count: > 0 })
        {
            var namedPairs = factoryCall.NamedArgs.Select(n => (n.Name, n.Value)).ToList();
            if (!VmStaticClassRegistry.TryReorderNamedArguments(
                    $"{owner}.Factory.StartNew", factoryCall.Ids, namedPairs, new NullLangValue(node.Position),
                    out var reordered, out var reorderError))
            {
                throw new ArgumentError(node.Position, reorderError);
            }

            argsToEmit = reordered;
        }

        foreach (var argument in argsToEmit)
        {
            argument.Accept(this);
        }

        Emit(OpCode.CallNative, new object[] { argsToEmit.Count, $"{owner}.Factory.StartNew" });
        return true;
    }

    /// <summary>
    /// 名称是否被用户自己的声明遮蔽。
    /// </summary>
    private bool IsShadowedName(string name)
    {
        return _compiler.IsLocalVariable(name)
               || _compiler.IsGlobalVariable(name)
               || _compiler.IsClassName(name)
               || _compiler.IsCapturedVariable(name)
               || _compiler.IsClassField(name);
    }
}
