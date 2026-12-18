using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.Add 方法 - 向列表中添加元素
/// </summary>
public class ListAddMethod : BaseInstanceMethod, IIlNativeValueInstanceMethod
{
    public override string[] Names => ["Add", "add"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[] ParameterNames => ["item"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    /// <summary>
    /// 参数类型：item 可以是任意类型
    /// </summary>
    public override Type?[]? ParameterTypes => [null]; // null 表示接受任意类型

    /// <summary>
    /// 返回类型：返回添加的元素
    /// </summary>
    public override Type? DeclaredReturnType => typeof(LangValueType);

    /// <summary>
    /// 方法文档
    /// </summary>
    public override string? Documentation => "向列表中添加一个元素";

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;
        var item = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        return list.IsImmutable
            ? list.AppendImmutable(item)
            : AddMutable(list, item);
    }

    private static LangValueType AddMutable(ListLangValue list, LangValueType item)
    {
        lock (list.GetSyncRoot())
        {
            CapacityListRuntime.EnsureBeforeAdd(list.Values, 1);
            list.Values.Add(item);
        }

        return item;
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        // IL 模式下列表字面量与局部变量实际是原生 List<T>（见 ListLangValue.LoadIlValue），
        // 而不是 ListLangValue。对原生列表必须直接调用列表的 Add，
        // 否则 ldfld ListLangValue.Values 会读错对象布局，运行期直接 AccessViolation。
        var instanceType = instance.Accept(new TypeInferenceVisitor(local));
        if (instanceType is { IsGenericType: true } &&
            instanceType.GetGenericTypeDefinition() == typeof(List<>))
        {
            EmitNativeListAdd(instance, parameters[0], ilGenerator, local, castToList: false);
            return;
        }

        // 顶层未注解变量在 IL 里的静态类型是 object（实际值是 List<object>）。
        // 对这类接收者先 castclass IList 再调用 Add；cast 失败会得到可捕获的
        // InvalidCastException，而不是把 List 对象按 ListLangValue 布局解析导致进程崩溃。
        if (instanceType == typeof(object))
        {
            EmitDynamicListAdd(instance, parameters[0], ilGenerator, local);
            return;
        }

        // ListLangValue 静态类型分支（如非流式 LINQ 结果）：与解释器/VM 一致，
        // 写 Values 时持 GetSyncRoot()，并发 Add 才不会丢写。
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        parameters[0].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var itemType = parameters[0].Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (itemType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, itemType);
        }

        ilGenerator.Emit(OpCodes.Call, typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Wrap))!);
        ilGenerator.Emit(OpCodes.Call,
            typeof(NativeCollectionWriteHelper).GetMethod(nameof(NativeCollectionWriteHelper.AddLangValue))!);
    }

    private static void EmitDynamicListAdd(LangExpression instance, LangExpression item,
        ILGenerator ilGenerator, LocalManager local)
    {
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        item.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argumentType = item.Accept(new TypeInferenceVisitor(local));
        if (argumentType is { IsValueType: true })
            ilGenerator.Emit(OpCodes.Box, argumentType);
        ilGenerator.Emit(OpCodes.Call,
            typeof(NativeCollectionWriteHelper).GetMethod(nameof(NativeCollectionWriteHelper.AddDynamic))!);
    }

    /// <summary>
    /// 为原生列表生成 Add 调用（走非泛型 IList，兼容 List&lt;object&gt; / List&lt;int&gt; 等具体泛型）。
    /// </summary>
    private static void EmitNativeListAdd(LangExpression instance, LangExpression item,
        ILGenerator ilGenerator, LocalManager local, bool castToList)
    {
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (castToList)
        {
            ilGenerator.Emit(OpCodes.Castclass, typeof(System.Collections.IList));
        }

        item.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argumentType = item.Accept(new TypeInferenceVisitor(local));
        if (argumentType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argumentType);
        }

        // 与解释器/VM 一致：并发 Add 必须持同一把锁，否则 List<T> 的 _size 读改写会丢写。
        var addHelper = typeof(NativeCollectionWriteHelper).GetMethod(nameof(NativeCollectionWriteHelper.Add))!;
        ilGenerator.Emit(OpCodes.Call, addHelper);

        // 声明返回类型是 LangValueType；原生列表的元素是 int/string 等，
        // 必须包装后再返回，否则调用点按 LangValueType 使用时生成无效 IL。
        item.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (argumentType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argumentType);
        }

        ilGenerator.Emit(OpCodes.Call, typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Wrap))!);
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(LangValueType);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is ListLangValue listLangValue)
        {
            var item = IlValueBridge.Wrap(arguments[0]);
            if (listLangValue.IsImmutable)
                return listLangValue.AppendImmutable(item);
            lock (listLangValue.GetSyncRoot())
            {
                CapacityListRuntime.EnsureBeforeAdd(listLangValue.Values, 1);
                listLangValue.Values.Add(item);
            }

            return arguments[0];
        }

        if (instance is System.Collections.IList list)
        {
            var item = arguments[0];
            lock (list)
            {
                CapacityListRuntime.EnsureBeforeAdd(list, 1);
                list.Add(item);
            }

            return item;
        }

        throw new ArgumentException("实例必须是 List 类型");
    }
}
