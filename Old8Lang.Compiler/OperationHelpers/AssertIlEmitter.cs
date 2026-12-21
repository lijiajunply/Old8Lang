using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>Assert 静态方法调用的 IL 发射组件。</summary>
internal static class AssertIlEmitter
{
    /// <summary>
    /// 生成 Assert 静态方法调用的IL代码
    /// </summary>
    internal static Type GenerateAssertMethodCall(
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Operation operation)
    {
        // Assert静态方法调用，如Assert.True(condition)
        var methodName = instance.Id.IdName;

        // 映射方法名：支持 "True" 和 "AssertTrue" 两种形式
        var actualMethodName = methodName switch
        {
            "True" => "AssertTrue",
            "False" => "AssertFalse",
            "Equal" => "AssertEqual",
            "NotEqual" => "AssertNotEqual",
            "Null" => "AssertNull",
            "NotNull" => "AssertNotNull",
            "Greater" => "AssertGreater",
            "GreaterOrEqual" => "AssertGreaterOrEqual",
            "Less" => "AssertLess",
            "LessOrEqual" => "AssertLessOrEqual",
            "Contains" => "AssertContains",
            "NotContains" => "AssertNotContains",
            "StartsWith" => "AssertStartsWith",
            "EndsWith" => "AssertEndsWith",
            "Matches" => "AssertMatches",
            "ContainsItem" => "AssertContainsItem",
            "NotContainsItem" => "AssertNotContainsItem",
            "Empty" => "AssertEmpty",
            "NotEmpty" => "AssertNotEmpty",
            "Length" => "AssertLength",
            "Throws" => "AssertThrows",
            "NotThrows" => "AssertNotThrows",
            "InstanceOf" => "AssertInstanceOf",
            "NotInstanceOf" => "AssertNotInstanceOf",
            _ => methodName // 如果已经是 AssertXxx 形式，直接使用
        };

        // 收集参数类型
        var paramTypes = instance.Ids.Select(id => id.Accept(new TypeInferenceVisitor(local)) ?? typeof(object)).ToList();

        // 从 AssertHelper 类中查找匹配的方法
        var assertMethod = typeof(AssertHelper).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name == actualMethodName)
            .FirstOrDefault(m =>
            {
                var parameters = m.GetParameters();
                // 跳过可选参数
                var requiredParamCount = parameters.Count(p => !p.IsOptional);
                if (paramTypes.Count < requiredParamCount || paramTypes.Count > parameters.Length)
                    return false;

                // 检查参数类型是否兼容
                for (int i = 0; i < paramTypes.Count; i++)
                {
                    var expectedType = parameters[i].ParameterType;
                    var actualType = paramTypes[i];

                    // 如果期望的是 object 类型,任何类型都可以
                    if (expectedType == typeof(object))
                        continue;

                    // 如果类型完全匹配或者可以赋值
                    if (expectedType.IsAssignableFrom(actualType))
                        continue;

                    // 如果实际类型是 object，且期望是值类型，允许（我们将尝试拆箱）
                    if (actualType == typeof(object) && expectedType.IsValueType)
                        continue;

                    // string 形参接受任意实参：运行期按语言的显示规则转换，
                    // 例如 Assert.Contains("Error:", 捕获到的异常)。
                    if (expectedType == typeof(string))
                        continue;

                    return false;
                }

                return true;
            });

        if (assertMethod is not null)
        {
            // 加载参数,根据方法签名决定是否装箱
            var parameters = assertMethod.GetParameters();
            for (int i = 0; i < instance.Ids.Count; i++)
            {
                instance.Ids[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var idType = instance.Ids[i].Accept(new TypeInferenceVisitor(local));
                var paramType = parameters[i].ParameterType;

                // 如果参数类型是 object,且值是值类型,需要装箱
                if (paramType == typeof(object) && idType is not null && idType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, idType);
                }

                // 静态类型为 object 的实参可能是运行期语言值（如 Thread.Join 的结果）：
                // 先取出底层原生值，Assert.Equal("x", joinResult) 才能按字符串/数值比较。
                if (paramType == typeof(object) &&
                    (idType == typeof(object) || idType == typeof(LangValueType)))
                {
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.UnwrapDynamic))!);
                }

                // 如果参数类型是值类型,且栈上是 object,需要拆箱
                if (paramType.IsValueType && idType == typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, paramType);
                }

                // string 形参但实参不是 string：先装箱再按语言的显示规则转成字符串
                if (paramType == typeof(string) && idType != typeof(string))
                {
                    if (idType is { IsValueType: true })
                    {
                        ilGenerator.Emit(OpCodes.Box, idType);
                    }

                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Runtime.VMValueFormatter).GetMethod(
                            nameof(Runtime.VMValueFormatter.ToDisplayString))!);
                }
            }

            // 未显式传入的可选参数必须补上默认值：
            // C# 的可选参数在 IL 层面仍是完整形参（如 AssertHelper.AssertEqual 的 message），
            // 只压入实际实参会让 call 的栈深度不足，生成无效 IL。
            for (var i = instance.Ids.Count; i < parameters.Length; i++)
            {
                var optionalParamType = parameters[i].ParameterType;
                if (optionalParamType.IsValueType)
                {
                    var defaultLocal = ilGenerator.DeclareLocal(optionalParamType);
                    ilGenerator.Emit(OpCodes.Ldloca, defaultLocal);
                    ilGenerator.Emit(OpCodes.Initobj, optionalParamType);
                    ilGenerator.Emit(OpCodes.Ldloc, defaultLocal);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Ldnull);
                }
            }

            ilGenerator.Emit(OpCodes.Call, assertMethod);

            // 处理 void 返回类型
            // void 方法不会在栈上留下任何值，直接返回 void 类型
            // IL 验证器会正确处理这种情况
            return assertMethod.ReturnType;
        }

        throw new InvalidOperationError(operation, $"Assert方法 '{methodName}' 未找到",
            $"无法在 AssertHelper 类中找到方法 '{actualMethodName}'，参数类型: {string.Join(", ", paramTypes.Select(t => t.Name))}");
    }
}
