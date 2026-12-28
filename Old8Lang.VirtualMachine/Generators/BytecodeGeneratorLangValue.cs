using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.VM;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Bytecode.Generators;

/// <summary>
/// 生成器对象（字节码虚拟机模式）
/// 表示一个可以暂停和恢复执行的生成器函数
/// </summary>
public class BytecodeGeneratorLangValue(int generatorId, VirtualMachine vm, SourcePosition position = default)
    : LangValueType(position), IEnumerable<LangValueType>, IDisposable
{
    /// <summary>生成器ID</summary>
    public int GeneratorId { get; } = generatorId;

    /// <summary>虚拟机引用</summary>
    private readonly VirtualMachine _vm = vm;

    /// <summary>当前值</summary>
    public LangValueType? Current { get; private set; }

    /// <summary>
    /// 当前 yield 值在虚拟机栈上的原生表示。
    /// </summary>
    /// <remarks>
    /// <see cref="Current"/> 是给语言层看的包装视图；for-in 迭代要消费原生表示，
    /// 否则 <c>yield {1, 2}</c> 之后循环体拿到的是包装类型而不是列表。
    /// </remarks>
    private object? _currentRaw;

    /// <summary>生成器是否已完成</summary>
    public bool IsCompleted { get; private set; }

    /// <summary>
    /// 推进生成器到下一个yield点
    /// </summary>
    /// <returns>如果成功yield返回true，如果生成器已完成返回false</returns>
    public bool MoveNext()
    {
        if (IsCompleted)
            return false;

        // 调用虚拟机的ResumeGenerator方法来恢复生成器执行
        var result = _vm.ResumeGenerator(GeneratorId);

        if (result != null)
        {
            Current = result;
            _currentRaw = VirtualMachine.UnwrapToVmValue(result);
            return true;
        }
        else
        {
            IsCompleted = true;
            Current = null;
            _currentRaw = null;
            return false;
        }
    }

    public override string ToString() => $"Generator({GeneratorId})";

    public override TResult Accept<TResult>(AST.Visitor.IVisitor<TResult> visitor)
    {
        // GeneratorLangValue 是运行时值，不参与 Visitor 遍历
        throw new NotSupportedException("GeneratorLangValue 不支持 Visitor 模式遍历");
    }

    public override object GetValue() => this;
    /// <summary>
    /// 释放生成器：未完成时在虚拟机中展开挂起点的 finally（for-in 提前退出、
    /// return/throw 与枚举器释放路径都会经此触发）。
    /// </summary>
    public void Dispose()
    {
        if (IsCompleted)
            return;

        try
        {
            _vm.DisposeGenerator(GeneratorId);
        }
        finally
        {
            IsCompleted = true;
            Current = null;
            _currentRaw = null;
        }
    }

    // IEnumerable实现，支持for-in循环。
    // 不用 C# 迭代器包装：VM 需要识别 for-in 持有的生成器枚举器，以便按内到外顺序
    // 迭代释放嵌套生成器，同时避免深层释放递归爆栈。
    public IEnumerator<LangValueType> GetEnumerator() => new ValueEnumerator(this);

    IEnumerator IEnumerable.GetEnumerator() => new RawEnumerator(this);

    /// <summary>for-in 迭代器（产出原始 VM 值）；供虚拟机识别嵌套生成器。</summary>
    internal sealed class RawEnumerator(BytecodeGeneratorLangValue owner) : IEnumerator, IDisposable
    {
        public BytecodeGeneratorLangValue Owner { get; } = owner;
        public object? Current => Owner._currentRaw;
        public bool MoveNext() => Owner.MoveNext();
        public void Reset() => throw new NotSupportedException();
        public void Dispose() => Owner.Dispose();
    }

    /// <summary>语言层泛型迭代器，产出包装后的 LangValueType。</summary>
    private sealed class ValueEnumerator(BytecodeGeneratorLangValue owner) : IEnumerator<LangValueType>
    {
        public LangValueType Current => owner.Current!;
        object? IEnumerator.Current => Current;
        public bool MoveNext() => owner.MoveNext();
        public void Reset() => throw new NotSupportedException();
        public void Dispose() => owner.Dispose();
    }

    // 不支持的操作
    public override LangValueType Plus(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "生成器对象不支持加法操作");

    public override LangValueType Minus(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "生成器对象不支持减法操作");

    public override LangValueType Times(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "生成器对象不支持乘法操作");

    public override LangValueType Divide(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "生成器对象不支持除法操作");

    public override LangValueType Mod(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "生成器对象不支持取模操作");

    public override LangValueType Power(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "生成器对象不支持幂运算");

    public override bool Less(LangValueType? otherValue)
        => throw new InvalidOperationError(this, "生成器对象不支持比较操作");

    public override bool Greater(LangValueType? otherValue)
        => throw new InvalidOperationError(this, "生成器对象不支持比较操作");

    public override bool LessEqual(LangValueType? otherValue)
        => throw new InvalidOperationError(this, "生成器对象不支持比较操作");

    public override bool GreaterEqual(LangValueType? otherValue)
        => throw new InvalidOperationError(this, "生成器对象不支持比较操作");

    public override bool Equal(LangValueType? otherValueType)
        => otherValueType is BytecodeGeneratorLangValue other && GeneratorId == other.GeneratorId;

    public override LangValueType Converse(LangValueType otherLangValueType, VariateManager manager)
        => throw new TypeError(this, "生成器对象不支持类型转换");
}
