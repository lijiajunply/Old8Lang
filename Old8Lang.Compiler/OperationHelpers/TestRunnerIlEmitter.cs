using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>TestRunner 静态方法调用的 IL 发射组件。</summary>
internal static class TestRunnerIlEmitter
{
    private static readonly HashSet<string> TestRunnerMethodNames =
    [
        "Describe", "It", "Test", "RunAll", "RunSuite", "RunTest", "Clear",
        "GetSuiteCount", "GetTestCount", "PrintSummary", "PrintDetailed",
        "RunAllWithReport", "GetStatistics"
    ];

    /// <summary>
    /// 编译 TestRunner 静态方法调用：把实参按序求值并包装成语言值列表，
    /// 再直接调用 <see cref="TestRunnerClassLangValue"/> 上对应的静态实现。
    /// </summary>
    /// <remarks>
    /// 解释器/VM 都按语言值分派；IL 里若把 <c>TestRunner</c> 当作 CLR 类型反射，
    /// 运行期会报 <c>System.RuntimeType.&lt;方法&gt; not found</c>。
    /// 命名实参在解释器里被忽略（按位置参数个数校验），这里保持一致，仅使用位置实参。
    /// </remarks>
    internal static Type GenerateTestRunnerStaticMethodCall(
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Operation operation)
    {
        var methodName = instance.Id.IdName;
        if (!TestRunnerMethodNames.Contains(methodName))
        {
            throw new InvalidOperationError(operation,
                $"TestRunner 静态方法 '{methodName}' 未在 IL 模式实现");
        }

        var invokeMethod = typeof(TestRunnerClassLangValue).GetMethod(
            nameof(TestRunnerClassLangValue.InvokeFromIl),
            [typeof(string), typeof(List<LangValueType>), typeof(SourcePosition)])!;

        var listType = typeof(List<LangValueType>);
        var listAddMethod = listType.GetMethod(nameof(List<LangValueType>.Add), [typeof(LangValueType)])!;
        var wrapMethod = typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Wrap), [typeof(object)])!;

        ilGenerator.Emit(OpCodes.Newobj, listType.GetConstructor(Type.EmptyTypes)!);
        var listLocal = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, listLocal);

        foreach (var argument in instance.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, listLocal);
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Call, wrapMethod);
            ilGenerator.Emit(OpCodes.Callvirt, listAddMethod);
        }

        ilGenerator.Emit(OpCodes.Ldstr, methodName);
        ilGenerator.Emit(OpCodes.Ldloc, listLocal);

        var positionLocal = ilGenerator.DeclareLocal(typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloca, positionLocal);
        ilGenerator.Emit(OpCodes.Initobj, typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloc, positionLocal);

        ilGenerator.Emit(OpCodes.Call, invokeMethod);
        return typeof(LangValueType);
    }
}
