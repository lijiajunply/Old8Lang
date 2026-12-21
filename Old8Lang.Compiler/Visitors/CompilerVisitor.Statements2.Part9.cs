using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using System.Reflection.Emit;
using Old8Lang.Compiler.Helpers;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// <summary>
    /// 访问 SwitchStatement 节点（编译器）
    /// </summary>
    public object? VisitSwitchStatement(SwitchStatement node)
    {

        var labelEnd = ilGenerator.DefineLabel();
        var defaultLabel = node.DefaultBlockStatement is not null ? ilGenerator.DefineLabel() : labelEnd;

        // 保存switch表达式的值到局部变量
        node.SwitchExpression.Accept(this);
        var switchValueType = node.SwitchExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        var switchValueLocal = ilGenerator.DeclareLocal(switchValueType);
        ilGenerator.Emit(OpCodes.Stloc, switchValueLocal);

        // 为每个case创建标签
        var caseLabels = node.SwitchCaseList.Select(_ => ilGenerator.DefineLabel()).ToList();

        // 尝试使用 Switch 指令优化（针对整数）
        bool optimized = false;
        if (switchValueType == typeof(int))
        {
            optimized = node.TryGenerateIntSwitch(ilGenerator, switchValueLocal, defaultLabel, caseLabels);
        }

        if (!optimized)
        {
            // 生成case匹配逻辑（if-else链）
            for (int i = 0; i < node.SwitchCaseList.Count; i++)
            {
                var oldCase = node.SwitchCaseList[i];
                var caseLabel = caseLabels[i];

                // 检查是否是范围匹配
                if (oldCase.Expression is RangeLiteralExpression or RangeLangValue)
                {
                    // 范围匹配：检查 switchValue 是否在范围数组中
                    // 加载case值（数组）
                    oldCase.Expression.Accept(this);

                    // 加载switch值
                    ilGenerator.Emit(OpCodes.Ldloc, switchValueLocal);

                    // 装箱 switch 值（因为 Array.IndexOf 需要 object 参数）
                    if (switchValueType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, switchValueType);
                    }

                    // 调用 Array.IndexOf 方法
                    var indexOfMethod = typeof(Array).GetMethod("IndexOf", [typeof(Array), typeof(object)])!;
                    ilGenerator.Emit(OpCodes.Call, indexOfMethod);

                    // 检查返回值是否 >= 0（表示找到了）
                    // IndexOf >= 0 等价于 IndexOf > -1
                    ilGenerator.Emit(OpCodes.Ldc_I4_M1);
                    ilGenerator.Emit(OpCodes.Cgt);

                    // 如果找到，跳转到对应的case标签
                }
                else
                {
                    // 普通匹配
                    // 枚举在 IL 里按 int32 承载，case 里的枚举标签同样是 ldc.i4，
                    // 直接 ceq 即可匹配（与解释器/VM 一致）。
                    if (switchValueType == typeof(int) || switchValueType == typeof(bool) ||
                        switchValueType == typeof(char) || switchValueType == typeof(double) ||
                        switchValueType.IsEnum)
                    {
                        // 值类型：重新加载 switch 值后直接 Ceq
                        ilGenerator.Emit(OpCodes.Ldloc, switchValueLocal);
                        oldCase.Expression.Accept(this);
                        ilGenerator.Emit(OpCodes.Ceq);
                    }
                    else if (switchValueType == typeof(string))
                    {
                        // 字符串比较需要调用 string.Equals(string, string)
                        ilGenerator.Emit(OpCodes.Ldloc, switchValueLocal);
                        oldCase.Expression.Accept(this);
                        var equalsMethod = typeof(string).GetMethod("Equals", [typeof(string), typeof(string)])!;
                        ilGenerator.Emit(OpCodes.Call, equalsMethod);
                    }
                    else
                    {
                        // 其他类型（含静态类型 object，例如 for-in 循环变量）：
                        // 逐个操作数装箱后调用 object.Equals(object, object)。
                        // 之前按「实例方法 object.Equals(object)」调用，只压了实参、且
                        // 实参未装箱，生成无效 IL（for-in 里的 switch 整段无法验证）。
                        ilGenerator.Emit(OpCodes.Ldloc, switchValueLocal);
                        if (switchValueType.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, switchValueType);
                        }

                        oldCase.Expression.Accept(this);
                        var caseType = oldCase.Expression.Accept(new TypeInferenceVisitor(local));
                        if (caseType is { IsValueType: true })
                        {
                            ilGenerator.Emit(OpCodes.Box, caseType);
                        }

                        var equalsMethod = typeof(object).GetMethod("Equals", [typeof(object), typeof(object)])!;
                        ilGenerator.Emit(OpCodes.Call, equalsMethod);
                    }

                    // 如果相等，跳转到对应的case标签
                }

                ilGenerator.Emit(OpCodes.Brtrue, caseLabel);
            }

            // 所有case都不匹配，跳转到default或结束
            ilGenerator.Emit(OpCodes.Br, defaultLabel);
        }

        // 生成各个case块
        for (var i = 0; i < node.SwitchCaseList.Count; i++)
        {
            var oldCase = node.SwitchCaseList[i];
            var caseLabel = caseLabels[i];

            // 标记case标签
            ilGenerator.MarkLabel(caseLabel);

            // 生成case块的IL代码
            oldCase.BlockStatement.Accept(this);

            // 检查case块是否以return语句结尾
            var lastStatement = oldCase.BlockStatement.Count > 0
                ? oldCase.BlockStatement[^1]
                : null;

            // 如果不是return语句，跳转到结束标签
            if (lastStatement is not ReturnStatement)
            {
                ilGenerator.Emit(OpCodes.Br, labelEnd);
            }
        }

        // 生成default块
        if (node.DefaultBlockStatement is not null)
        {
            ilGenerator.MarkLabel(defaultLabel);
            node.DefaultBlockStatement.Accept(this);
        }

        // 结束标签
        ilGenerator.MarkLabel(labelEnd);

        return null;
    
    }

}
