using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Runtime;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 解释器侧的异步序列值：每次枚举建立独立会话，异步 for-in 逐项等待。
/// 同步消费（<see cref="GetItems"/>）用于既有列表接口的阻塞桥接。
/// </summary>
public partial class AsyncSequenceLangValue(
    Func<CancellationToken, IAsyncEnumerable<object?>> enumerate,
    SourcePosition position = default)
    : LangValueType(position), ILangList, IAsyncSequenceProvider, IAsyncEnumerable<LangValueType>
{
    private readonly Func<CancellationToken, IAsyncEnumerable<object?>> _enumerate = enumerate;

    public IAsyncEnumerable<object?> EnumerateAsync(CancellationToken cancellationToken) =>
        _enumerate(cancellationToken);

    public async IAsyncEnumerator<LangValueType> GetAsyncEnumerator(
        CancellationToken cancellationToken = default)
    {
        await foreach (var item in _enumerate(cancellationToken)
                           .WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            yield return item as LangValueType ?? LangValueType.ObjToValue(item, Position);
        }
    }

    public IEnumerable<LangValueType> GetItems() => BlockingItems(CancellationToken.None);

    private IEnumerable<LangValueType> BlockingItems(CancellationToken cancellationToken)
    {
        var enumerator = GetAsyncEnumerator(cancellationToken);
        try
        {
            while (enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
            {
                yield return enumerator.Current;
            }
        }
        finally
        {
            enumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    public int GetLength() => -1;

    public LangValueType Slice(int start, int end, int step) =>
        throw new NotSupportedException("异步序列不支持切片，请先用 ToListAsync 收集");

    public void SetSlice(int start, int end, IEnumerable<LangValueType> values) =>
        throw new NotSupportedException("异步序列不支持切片赋值");

    public void Set(LangValueType index, LangValueType value) =>
        throw new NotSupportedException("异步序列不支持按索引赋值");

    public bool In(LangValueType value)
    {
        foreach (var item in GetItems())
        {
            if (item.Equal(value))
            {
                return true;
            }
        }

        return false;
    }

    public IEnumerator<LangValueType> GetEnumerator() => GetItems().GetEnumerator();

    public override object GetValue() => this;

    public override string ToString() => "AsyncSequence(...)";
}
