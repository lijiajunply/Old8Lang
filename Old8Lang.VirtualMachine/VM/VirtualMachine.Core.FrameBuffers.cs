using System.Buffers;
using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>调用帧与局部变量缓冲区的租借、归还。</summary>
partial class VirtualMachine
{
    /// <summary>
    /// 从常量池获取常量
    /// </summary>
    public object? GetConstant(int index)
    {
        if (index < 0 || index >= _bytecodeFile.ConstantPool.Count)
        {
            return null;
        }
        return _bytecodeFile.ConstantPool.GetConstant(index);
    }

    /// <summary>
    /// 从线程本地池租借 CallFrame（如池为空则新建），并用指定参数初始化
    /// </summary>
    private static CallFrame RentCallFrame(FunctionMetadata function, VmValue[] locals, int localCount, bool usesPooledLocals)
    {
        var pool = s_threadFramePool;
        if (pool is { Count: > 0 })
        {
            var frame = pool.Pop();
            frame.ReinitializeFromPool(function, locals, localCount, usesPooledLocals);
            return frame;
        }

        return new CallFrame(function, locals, localCount, usesPooledLocals);
    }

    /// <summary>
    /// 将 CallFrame 归还到线程本地池（上限 32 个，超出则丢弃）
    /// </summary>
    private static void ReturnCallFrame(CallFrame frame)
    {
        frame.ClearForPool();
        var pool = s_threadFramePool ??= new Stack<CallFrame>(32);
        if (pool.Count < 32)
        {
            pool.Push(frame);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static VmValue[] RentLocalsBuffer(int localCount)
    {
        if (localCount <= 0)
        {
            return [];
        }

        if (localCount <= ThreadLocalLocalsBucketSize)
        {
            var pool = s_threadLocalsPool;
            if (pool is { Count: > 0 })
            {
                return pool.Pop();
            }

            return new VmValue[ThreadLocalLocalsBucketSize];
        }

        var buffer = ArrayPool<VmValue>.Shared.Rent(localCount);
        Array.Clear(buffer, 0, localCount);
        return buffer;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReturnLocalsBuffer(CallFrame frame)
    {
        if (!frame.UsesPooledLocals || frame.LocalCount <= 0)
        {
            return;
        }

        Array.Clear(frame.Locals, 0, frame.LocalCount);
        if (frame.Locals.Length == ThreadLocalLocalsBucketSize)
        {
            var pool = s_threadLocalsPool ??= new Stack<VmValue[]>(32);
            if (pool.Count < 32)
            {
                pool.Push(frame.Locals);
            }
            return;
        }

        ArrayPool<VmValue>.Shared.Return(frame.Locals, clearArray: false);
    }
}
