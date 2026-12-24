using Old8Lang.Testing.Coverage;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// IL 模式的行覆盖计数：转译时为每条语句分配编号，生成的代码按编号计数
/// </summary>
/// <remarks>
/// 编号写在生成的源码里，因此带计数的代码与普通代码的编译缓存键天然不同；
/// 同一脚本每次从相同的编号开始，磁盘缓存中的程序集可以重复使用。
/// </remarks>
public static class IlCoverage
{
    private static readonly Lock Gate = new();
    private static CoverageLine[] _lines = [];
    private static int _count;

    public static int Register(CoverageLine line)
    {
        lock (Gate)
        {
            if (_count == _lines.Length)
            {
                var larger = new CoverageLine[Math.Max(256, _count * 2)];
                _lines.CopyTo(larger, 0);
                Volatile.Write(ref _lines, larger);
            }

            _lines[_count] = line;
            return _count++;
        }
    }

    public static void Hit(int id) => Volatile.Read(ref _lines)[id].Hit();
}
