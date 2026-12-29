using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Testing.Coverage;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    /// <summary>正在收集覆盖率时不为空；为空时生成的代码不变</summary>
    private readonly CoverageCollector? _coverage;

    private static CoverageCollector? BeginCoverage(string sourcePath, BlockStatement program)
    {
        var coverage = CoverageCollector.Current;
        coverage?.AddSource(sourcePath, program);
        return coverage;
    }

    /// <summary>在可执行语句之前插入一次行覆盖计数</summary>
    private void EmitCoverageHit(CSharpSourceWriter writer, OldStatement statement)
    {
        // 返回类型试生成的文本会被丢弃，不占用运行期编号。
        if (_trialSignature is not null) return;
        if (_coverage?.FindLine(statement) is { } line)
        {
            writer.WriteLine($"global::Old8Lang.Runtime.IlSupport.IlCoverage.Hit({IlCoverage.Register(line)});");
        }
    }
}
