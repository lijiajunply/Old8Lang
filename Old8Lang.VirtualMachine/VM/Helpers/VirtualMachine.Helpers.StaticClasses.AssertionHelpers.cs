using System.Collections;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Helpers.StaticClasses.</summary>
public partial class VirtualMachine
{

    /// <summary>
    /// 相等语义的断言。
    /// </summary>
    /// <remarks>
    /// 刻意不复用 <c>AssertClassLangValue</c> 各方法，因为它们的相等判定在遇到不认识的类型时会退回
    /// 比较 <c>ToDisplayString()</c>，而虚拟机自有对象（<c>BytecodeObjectInstance</c>）的
    /// <c>ToString()</c> 只含类名，会把同一类的两个不同实例判成相等
    /// （<c>Assert.Equal</c> 假通过、<c>Assert.NotEqual</c> 假失败）。
    /// </remarks>
    private object InvokeAssertEquality(string qualifiedName, object?[] args, SourcePosition position)
    {
        // 报错信息里用源码中的写法（Assert.Equal 而不是 Assert.AssertEqual）
        string displayName = qualifiedName[(qualifiedName.IndexOf('.') + 1)..];

        switch (qualifiedName)
        {
            case "Assert.AssertEqual":
            case "Assert.AssertNotEqual":
            {
                if (args.Length is < 2 or > 3)
                {
                    throw new ArgumentError(position,
                        $"Assert.{displayName} 期望 2-3 个参数(expected, actual, message)，但提供了 {args.Length} 个");
                }

                bool shouldBeEqual = qualifiedName == "Assert.AssertEqual";
                if (StaticClassValuesEqual(args[0], args[1], position) != shouldBeEqual)
                {
                    string defaultMessage = shouldBeEqual
                        ? $"断言失败: 期望值 '{DisplayAssertValue(args[0])}' 但实际为 '{DisplayAssertValue(args[1])}'"
                        : $"断言失败: 期望值不为 '{DisplayAssertValue(args[0])}' 但实际相等";
                    throw new AssertionError(position, StaticClassMessage(args, 2, defaultMessage, position));
                }

                return new VoidLangValue();
            }

            case "Assert.AssertContainsItem":
            case "Assert.AssertNotContainsItem":
            {
                if (args.Length is < 2 or > 3)
                {
                    throw new ArgumentError(position,
                        $"Assert.{displayName} 期望 2-3 个参数(collection, item, message)，但提供了 {args.Length} 个");
                }

                bool shouldContain = qualifiedName == "Assert.AssertContainsItem";
                bool contains = GetStaticClassItems(args[0], position)
                    .Any(item => StaticClassValuesEqual(item, args[1], position));
                if (contains != shouldContain)
                {
                    string defaultMessage = shouldContain
                        ? $"断言失败: 集合不包含元素 '{DisplayAssertValue(args[1])}'"
                        : $"断言失败: 集合包含元素 '{DisplayAssertValue(args[1])}'";
                    throw new AssertionError(position, StaticClassMessage(args, 2, defaultMessage, position));
                }

                return new VoidLangValue();
            }

            default:
                throw new InvalidOperationError(position, $"未处理的断言方法：{qualifiedName}");
        }
    }

    /// <summary>
    /// 断言里的相等判定。
    /// </summary>
    private bool StaticClassValuesEqual(object? left, object? right, SourcePosition position)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (IsOpaqueVmValue(left) || IsOpaqueVmValue(right))
        {
            // 类实例、函数值这类没有 LangValueType 表示的值：只能用虚拟机自身的相等语义
            // （认 _eq 运算符重载，否则引用相等）。两个方向都试一次，
            // 因为虚拟机的 Equals 只在左操作数是 LangValueType 时才换算右操作数。
            return Equals(left, right) || Equals(right, left);
        }

        // 其余值换算到解释器的口径后，沿用解释器的断言相等规则：
        // 这样 42 与 IntLangValue(42)、两个内容相同的列表、混合数值比较都能按解释器的结果判等。
        return AssertClassLangValue.AreEqual(ToStaticClassArgument(left, position),
            ToStaticClassArgument(right, position));
    }

    /// <summary>
    /// 该值是否是没有等价 <see cref="LangValueType"/> 表示的虚拟机自有值（类实例、函数值等）。
    /// </summary>
    /// <remarks>
    /// 判定口径与 <see cref="ToStaticClassArgument"/> 退回 <see cref="NativeAnyLangValue"/> 的条件一致。
    /// </remarks>
    private static bool IsOpaqueVmValue(object? value) =>
        value is not null
            and not LangValueType
            and not List<object?>
            and not object[]
            and not Dictionary<object, object?>
            and not int and not long and not short and not byte and not sbyte
            and not ushort and not uint and not ulong and not float and not double
            and not string and not bool and not char;

    /// <summary>
    /// 断言失败信息里的值展示。
    /// </summary>
    /// <remarks>
    /// 虚拟机自有对象的 <c>ToString()</c> 只含类名，同一类的两个不同实例会显示成完全一样的一串，
    /// 断言失败时无法分辨。这里改用“类型名#实例标识”。
    /// </remarks>
    private string DisplayAssertValue(object? value)
    {
        // 非自有对象统一走语言显示口径：字符串带引号、bool 小写、集合展开，
        // 与解释器断言消息（LangValueType.ToString）以及 IL 侧 AssertHelper 保持一致。
        return IsOpaqueVmValue(value)
            ? $"{GetStaticClassTypeName(value)}#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value):x8}"
            : Runtime.VMValueFormatter.FormatValueForDisplay(value);
    }

    /// <summary>
    /// <c>Assert.InstanceOf</c> / <c>Assert.NotInstanceOf</c>。
    /// </summary>
    private object InvokeAssertInstanceOf(string qualifiedName, object?[] args, SourcePosition position)
    {
        bool expectInstance = qualifiedName == "Assert.AssertInstanceOf";
        string displayName = expectInstance ? "AssertInstanceOf" : "AssertNotInstanceOf";

        if (args.Length is < 2 or > 3)
        {
            throw new ArgumentError(position,
                $"{displayName} 期望 2-3 个参数(obj, type, message)，但提供了 {args.Length} 个");
        }

        string expectedType = ToString(args[1]);
        string actualType = GetStaticClassTypeName(args[0]);
        if (string.Equals(actualType, expectedType, StringComparison.OrdinalIgnoreCase) != expectInstance)
        {
            string defaultMessage = expectInstance
                ? $"断言失败: 期望类型为 '{expectedType}' 但实际为 '{actualType}'"
                : $"断言失败: 期望类型不为 '{expectedType}' 但实际为该类型";
            throw new AssertionError(position, StaticClassMessage(args, 2, defaultMessage, position));
        }

        return new VoidLangValue();
    }

    /// <summary>
    /// 取断言比较用的类型名。虚拟机自有对象用类名（与解释器里 <c>AnyLangValue</c> 的口径一致），
    /// 其余走 <see cref="LangValueType"/> 的口径（<c>Int</c> / <c>List</c> / <c>Dictionary</c> ...），
    /// 这样按解释器写好的断言在虚拟机下同样成立。
    /// </summary>
    private string GetStaticClassTypeName(object? value)
    {
        switch (value)
        {
            case null:
                return "Null";
            case BytecodeObjectInstance instance:
                return instance.ClassName;
            case LangValueType langValue:
                return langValue.TypeToString();
        }

        try
        {
            return ConvertToLangValueType(value).TypeToString();
        }
        catch (CastError)
        {
            return GetValueTypeName(value);
        }
    }

    private static IEnumerable<object?> GetStaticClassItems(object? collection, SourcePosition position)
        => collection switch
        {
            Array array => array.Cast<object?>(),
            ILangList langList => langList.GetItems().Cast<object?>(),
            IList list => list.Cast<object?>(),
            _ => throw new TypeError(position, "collection",
                "collection",
                DescribeValueType(collection)),
        };



    /// <summary>
    /// 在当前虚拟机上同步重入执行一个函数值并返回其结果，严格保护求值栈深度与外层调用帧边界。
    /// </summary>
    internal object? CallCallableReentrant(object callable, object?[] args, SourcePosition position)
    {
        var stackSnapshot = Stack.Count;
        var frameSnapshot = CallStack.Count;
        var outerFrame = frameSnapshot > 0 ? CallStack.Peek() : null;
        var outerIp = outerFrame?.IP ?? -1;

        object? result = null;
        Exception? failure = null;
        try
        {
            InvokeCallable(callable, args, position);

            if (Stack.Count < stackSnapshot)
            {
                throw new InvalidOperationException(
                    $"VM 同步重入导致求值栈下溢（快照={stackSnapshot}，当前={Stack.Count}）");
            }

            result = Stack.Count > stackSnapshot ? Stack.PopObject() : null;
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            failure = caughtException;
        }
        finally
        {
            while (Stack.Count > stackSnapshot)
            {
                Stack.PopDiscard();
            }
        }

        if (CallStack.Count != frameSnapshot)
        {
            throw new InvalidOperationException(
                $"VM 同步重入后调用帧未恢复（期望={frameSnapshot}，实际={CallStack.Count}）");
        }

        if (outerFrame is not null &&
            (CallStack.Count == 0 || !ReferenceEquals(CallStack.Peek(), outerFrame) || outerFrame.IP != outerIp))
        {
            throw new InvalidOperationException("VM 同步重入后外层调用帧或指令指针受损");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return result;
    }

    /// <summary>
    /// 在当前虚拟机上同步执行一个函数值并返回结果（没有返回值时为 <c>null</c>），同时保证求值栈恢复原状。
    /// </summary>
    /// <remarks>
    /// <c>ExecuteFrame</c> 的 finally 只归还 locals 与帧，不回滚求值栈，因此被调用帧在表达式求值中途
    /// 抛异常时会把自己的中间值留在栈上，污染调用方后续的 Pop/Add。这里照抄
    /// <c>VirtualMachine.ExecuteFunction</c> 的“快照 + 回滚”范式。
    /// </remarks>
    private object? CallCallableSafely(object callable, object?[] args, SourcePosition position)
    {
        var snapshot = Stack.Count;
        var previousVm = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        using var nativeScope = Runtime.NativeCallContext.Push(NativeCalls);
        try
        {
            InvokeCallable(callable, args, position);
            return Stack.Count > snapshot ? Stack.PopObject() : null;
        }
        finally
        {
            // 无论正常返回还是抛异常，都把这次调用在求值栈上留下的中间值清掉
            while (Stack.Count > snapshot)
            {
                Stack.PopDiscard();
            }
            VMContext.CurrentVM = previousVm;
        }
    }

    /// <summary>
    /// 执行一个函数值并取出返回值。用于 worker 虚拟机上的一次性调用：worker 用完即弃，
    /// 因此不需要回滚求值栈。
    /// </summary>
    private object? CallCallableAndGetResult(object? callable, object?[] args)
    {
        using var outputScope = Output is null ? null : ExecutionOutput.PushOut(Output);
        InvokeCallable(callable, args, new SourcePosition());
        return Stack.Count > 0 ? Stack.PopObject() : null;
    }

    /// <summary>
    /// 调用一个虚拟机函数值（闭包或函数元数据）。
    /// </summary>
    private void InvokeCallable(object? callable, object?[] args, SourcePosition position)
    {
        switch (callable)
        {
            case VmStaticMethodValue staticMethod:
                // 静态类方法值：复用同一套限定名分发，结果压回求值栈供调用方读取
                Stack.PushObject(CallNativeFunction(staticMethod.QualifiedName, args));
                break;
            case ClosureValue closure:
            {
                var normalized = NormalizeArguments(closure.Function, args, position,
                    closure.CapturedVariables, closure.ConstantPool);
                ValidateParameterTypes(closure.Function, normalized, position);
                // 带上 ConstantPool：与 ExecuteCallDynamicInstruction 的动态调用路径一致
                // （CallFunctionObject 会丢掉它）。
                InvokeResolvedFunction(closure.Function, normalized, closure.CapturedVariables, closure.ConstantPool);
                break;
            }
            case FunctionMetadata function:
            {
                var normalized = NormalizeArguments(function, args, position);
                ValidateParameterTypes(function, normalized, position);
                InvokeResolvedFunction(function, normalized, null, null);
                break;
            }
            default:
                throw new TypeError(position, "function", GetValueTypeName(callable));
        }
    }
}
