using System.Collections.Concurrent;
using Old8Lang.AST;
using Old8Lang.AST.Statement;

namespace Old8Lang.Testing.Coverage;

/// <summary>一个可执行行的执行次数。</summary>
public sealed class CoverageLine(int number)
{
    private int _hits;

    /// <summary>行号，从 1 开始。</summary>
    public int Number { get; } = number;

    public int Hits => Volatile.Read(ref _hits);

    /// <summary>记录一次执行；异步函数可能在其他线程运行，因此使用原子操作</summary>
    public void Hit() => Interlocked.Increment(ref _hits);
}

/// <summary>
/// 按文件和行收集执行次数。可执行行由语法树决定，从未调用的函数也会出现在结果中
/// </summary>
/// <param name="rootDirectory">项目根目录：用于计算相对路径，并排除其中的 <c>packages/</c> 依赖。</param>
public sealed class CoverageCollector(string rootDirectory)
{
    private static readonly AsyncLocal<CoverageCollector?> Active = new();

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<int, CoverageLine>> _files = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<OldStatement, CoverageLine> _statements = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// 当前正在收集的目标；为空表示未开启。编译型后端据此决定是否插入计数，运行时按需加载的模块同样有效
    /// </summary>
    public static CoverageCollector? Current => Active.Value;

    /// <summary>是否至少成功解析过一个源文件</summary>
    public bool HasSources => !_files.IsEmpty;

    public string RootDirectory { get; } = Path.GetFullPath(rootDirectory);

    /// <summary>在返回值释放之前，把本实例设为 <see cref="Current"/></summary>
    public IDisposable Activate()
    {
        var previous = Active.Value;
        Active.Value = this;
        return new Scope(previous);
    }

    /// <summary>语句所在的行；不可执行或来自依赖包时为空</summary>
    public CoverageLine? FindLine(OldStatement statement) => _statements.GetValueOrDefault(statement);

    /// <summary>
    /// 登记一个源文件的可执行语句；依赖包、目录模块和没有真实文件的内建代码会忽略
    /// </summary>
    public void AddSource(string? filePath, BlockStatement program)
    {
        if (string.IsNullOrEmpty(filePath) || filePath.StartsWith('<') || Directory.Exists(filePath))
        {
            return;
        }

        var relativePath = Path.GetRelativePath(RootDirectory, Path.GetFullPath(filePath)).Replace('\\', '/');
        if (IsDependency(relativePath))
        {
            return;
        }

        var lines = _files.GetOrAdd(relativePath, static _ => new ConcurrentDictionary<int, CoverageLine>());
        foreach (var statement in ExecutableStatements.Collect(program))
        {
            _statements[statement] = lines.GetOrAdd(statement.Position.Line, static number => new CoverageLine(number));
        }
    }

    /// <summary>按路径排序的文件及其可执行行；没有可执行行的文件不列出</summary>
    public IReadOnlyList<(string Path, IReadOnlyList<CoverageLine> Lines)> GetFiles() =>
    [
        .. _files.Where(file => !file.Value.IsEmpty).OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => (file.Key, (IReadOnlyList<CoverageLine>)[.. file.Value.Values.OrderBy(line => line.Number)]))
    ];

    private sealed class Scope(CoverageCollector? previous) : IDisposable
    {
        public void Dispose() => Active.Value = previous;
    }

    private static bool IsDependency(string relativePath) =>
        relativePath.StartsWith("packages/", StringComparison.Ordinal) ||
        relativePath.Contains("/.old8lang/packages/", StringComparison.Ordinal);
}
