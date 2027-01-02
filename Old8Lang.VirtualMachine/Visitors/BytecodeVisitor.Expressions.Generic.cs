using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 泛型表达式
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitGenericInstanceExpression(GenericInstanceExpression node)
    {
        MarkPosition(node);
        // 泛型实例化的字节码生成
        // 策略：在编译时进行泛型特化，生成具体类型的类或函数

        // 获取基础表达式名称
        if (node.BaseExpression is not LangId identifier)
        {
            throw new InvalidOperationException("字节码模式下泛型表达式必须使用简单的标识符");
        }

        if (_compiler.IsGenericClass(identifier.IdName) &&
            _compiler.GenericClasses.TryGetValue(identifier.IdName, out var genericTemplate) &&
            genericTemplate.GenericParameters is { Count: > 0 } classParameters &&
            node.TypeArguments.Count < classParameters.Count)
        {
            var filledClassArgs = Old8Lang.TypeSystem.GenericDefaultResolver.Fill(
                classParameters, node.TypeArguments, node.Position);
            node = CloneGenericWithTypeArguments(node, filledClassArgs);
        }
        else if (_compiler.IsGenericFunction(identifier.IdName))
        {
            var genericFunctionValue = _compiler.GenericFunctions[identifier.IdName];
            if (genericFunctionValue.GenericParameters is { Count: > 0 } functionParameters &&
                node.TypeArguments.Count < functionParameters.Count)
            {
                var filledFunctionArgs = Old8Lang.TypeSystem.GenericDefaultResolver.Fill(
                    functionParameters, node.TypeArguments, node.Position);
                node = CloneGenericWithTypeArguments(node, filledFunctionArgs);
            }
        }

        CompileGenericExpression(node, identifier.IdName);
        return null;
    }

    private static GenericInstanceExpression CloneGenericWithTypeArguments(GenericInstanceExpression node,
        List<string> typeArguments)
    {
        var clone = node.IsFunctionCall
            ? new GenericInstanceExpression(node.BaseExpression, typeArguments, node.CallArguments ?? [],
                node.Position, node.NamedArgs)
            : new GenericInstanceExpression(node.BaseExpression, typeArguments, node.Position);
        clone.Initializers = node.Initializers;
        return clone;
    }

    private void CompileGenericExpression(GenericInstanceExpression node, string name)
    {
        // 判断是泛型类还是泛型函数
        if (_compiler.IsGenericClass(name))
        {
            if (!node.IsFunctionCall)
            {
                // 不带调用括号的类型引用（Holder<int>.count / Holder<int>.bump()）：
                // 静态方法形参里的 T 要按类型实参特化，因此加载对应特化类元数据；
                // 静态字段由特化类与未特化外壳共享的静态值字典承载。
                var typeArgNames = ResolveGenericTypeArgumentNames(node.TypeArguments);
                var specializedClassName = EnsureSpecializedClass(name, typeArgNames);
                Emit(OpCode.LoadGlobal, specializedClassName);
                return;
            }

            // 处理泛型类实例化
            HandleGenericClassInstantiation(node, name);
        }
        else if (_compiler.IsGenericFunction(name))
        {
            // 处理泛型函数调用
            HandleGenericFunctionCall(node, name);
        }
        else if (name == "Set" && node.IsFunctionCall)
        {
            var args = node.CallArguments ?? [];
            if (node.TypeArguments.Count > 0)
            {
                var elementType = ResolveGenericTypeArgumentNames(node.TypeArguments)[0];
                Emit(OpCode.LoadConst, _compiler.AddConstant(elementType));
                foreach (var argument in args)
                    argument.Accept(this);
                Emit(OpCode.CallNative, new object[] { args.Count + 1, "__set_typed" });
            }
            else
            {
                foreach (var argument in args)
                    argument.Accept(this);
                Emit(OpCode.CallNative, new object[] { args.Count, "Set" });
            }
        }
        else
        {
            throw new InvalidOperationException($"找不到泛型类或泛型函数定义：{name}");
        }
    }


}
