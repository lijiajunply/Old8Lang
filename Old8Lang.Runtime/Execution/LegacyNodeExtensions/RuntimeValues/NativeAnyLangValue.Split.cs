using Old8Lang.AST.Visitor;
using System.Reflection;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>
/// NativeAnyLangValue 的执行/编译辅助实现（原位于 AST 目录，阶段 1 迁出）。
/// </summary>
public partial class NativeAnyLangValue
{
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
        {
            // 使用缓存获取成员
            var member = GetCachedMember(id.IdName);

            // 尝试访问属性
            if (member is PropertyInfo prop)
            {
                try
                {
                    // 如果有实例对象，访问实例成员；否则访问静态成员
                    var value = prop.GetValue(InstanceObj);
                    return ObjToValue(value);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationError(this, $"访问属性 '{id.IdName}' 失败: {ex.Message}");
                }
            }

            // 尝试访问字段
            if (member is FieldInfo field)
            {
                try
                {
                    // 如果有实例对象，访问实例成员；否则访问静态成员
                    var value = field.GetValue(InstanceObj);
                    return ObjToValue(value);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationError(this, $"访问字段 '{id.IdName}' 失败: {ex.Message}");
                }
            }

            throw new AttributeError(this, id.IdName, ClassName);
        }

        if (dotExpression is Instance instance)
        {
            var memberName = instance.Id.IdName;

            // 原生类引用（没有实例）上的同名调用按构造处理：VectorN(3.0, 4.0)、Vector2(1, 2)
            if (InstanceObj is null && ClassType is not null && memberName == ClassType.Name)
            {
                New(EvaluateInstanceValues(instance, manager), instance.Position);
                return this;
            }

            // 使用缓存获取方法
            var member = GetCachedMember(memberName);
            if (member is not MethodInfo method)
                throw new AttributeError(this, memberName, ClassName);

            // 处理命名参数：将命名参数重新排序为位置参数
            var orderedArgs = instance.NamedArgs is { Count: > 0 }
                ? ReorderArgumentsWithNamedParameters(method, instance.Ids, instance.NamedArgs, instance.Position)
                : instance.Ids;

            // 计算参数值
            var arguments = orderedArgs.Select(arg => arg.Accept(RuntimeVisitors.CreateInterpreter(manager))).ToList();

            // 将 Old8Lang 值转换为 .NET 对象，并按形参列表做元数校验 / params 展开
            var nativeArguments = arguments.Select(ValueToObj).ToArray();
            if (!TryBindNativeArguments(method.GetParameters(), nativeArguments, true, out var bound, out var failure))
            {
                throw new ArgumentError(instance.Position, $"方法 '{memberName}' {failure}");
            }

            var errorPosition = instance.Position.Line > 0 ? instance.Position : Position;
            try
            {
                using var _ = VariateManager.PushNativeCallManager(manager);
                // params 数组已由绑定器展开，其余情况复用委托缓存
                var result = method.GetParameters().Any(parameter =>
                                 parameter.GetCustomAttributes(typeof(ParamArrayAttribute), false).Any())
                    ? method.Invoke(InstanceObj, bound)
                    : MethodInvokerCache.Invoke(method, InstanceObj, bound);

                // 将结果转换为 Old8Lang 值
                return ObjToValue(result);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw CreateNativeInvocationError(ex.InnerException, $"调用方法 '{memberName}'", errorPosition);
            }
            catch (ArgumentException ex)
            {
                // 委托缓存直接调用原生方法时，参数类异常不会被包装成 TargetInvocationException。
                // 与 TargetInvocationException 分支保持一致，统一报语言级参数错误，
                // 否则同一类非法实参在解释/IL 下是 INVALID_OPERATION_ERROR，与构造路径的 ARGUMENT_ERROR 不一致。
                throw new ArgumentError(errorPosition, $"调用方法 '{memberName}' 失败: {ex.Message}");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationError(errorPosition, $"调用方法 '{memberName}' 失败: {ex.Message}", ex);
            }
        }

        throw new InvalidOperationError(this, "不支持的点操作表达式类型");
    }

    /// <summary>求值一次方法调用的实参（位置参数在前，命名参数按声明顺序追加）。</summary>
    private static object?[] EvaluateInstanceValues(Instance instance, VariateManager manager)
    {
        var expressions = new List<LangExpression>(instance.Ids);
        if (instance.NamedArgs is { Count: > 0 })
            expressions.AddRange(instance.NamedArgs.Select(item => item.Value));

        return expressions
            .Select(expression => ValueToObj(expression.Accept(RuntimeVisitors.CreateInterpreter(manager))))
            .ToArray();
    }
}
