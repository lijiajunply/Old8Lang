using BenchmarkDotNet.Attributes;
using Old8Lang.LangParser;
using LangParserClass = Old8Lang.LangParser.LangParser;

namespace Old8Lang.Benchmarks.Benchmarks.Parser;

/// <summary>主指标：108 份成功语料的分词、预分词解析与全流程。</summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 8)]
[MinIterationTime(200)]
public class ParserCorpusBatchBenchmark
{
    private ParserBenchmarkCorpus.CorpusFile[] _files = [];

    [GlobalSetup]
    public void Setup()
    {
        _files = ParserBenchmarkCorpus.SuccessCorpus.ToArray();
    }

    [Benchmark(Description = "Tokenize 108 文件")]
    public int TokenizeBatch108()
    {
        var total = 0;
        foreach (var file in _files)
        {
            var (tokens, _, _) = LangTokenizer.TokenizeWithDirectivesAndDocs(file.Source);
            total += tokens.Count;
        }

        return total;
    }

    [Benchmark(Description = "预分词解析 108 文件")]
    public int ParsePretokenizedBatch108()
    {
        var total = 0;
        foreach (var file in _files)
        {
            var parser = new LangParserClass(file.Tokens, file.Headers, file.Source, fileName: null);
            total += parser.ParseProgram().Count;
        }

        return total;
    }

    [Benchmark(Description = "全流程 108 文件")]
    public int FullPipelineBatch108()
    {
        var total = 0;
        foreach (var file in _files)
        {
            var (tokens, headers, _) = LangTokenizer.TokenizeWithDirectivesAndDocs(file.Source);
            var parser = new LangParserClass(tokens, headers, file.Source, fileName: null);
            total += parser.ParseProgram().Count;
        }

        return total;
    }
}

/// <summary>按规模递增的调用、声明、赋值、深层表达式、注释与长链输入。</summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 8)]
[MinIterationTime(200)]
public class ParserHotspotBenchmark
{
    private string _source = "";

    [ParamsSource(nameof(HotspotFiles))]
    public string FileName { get; set; } = "";

    public static IEnumerable<string> HotspotFiles => ParserBenchmarkCorpus.HotspotNames;

    [GlobalSetup]
    public void Setup()
    {
        _source = ParserBenchmarkCorpus.ReadInput(FileName);
    }

    [Benchmark(Description = "热点输入全流程")]
    public int FullPipeline()
    {
        return ParserBenchmarkCorpus.ParseFullPipeline(_source);
    }
}

/// <summary>约 500 / 3000 / 5000 行的有效大文件全流程。</summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 8)]
[MinIterationTime(200)]
public class ParserLargeValidBenchmark
{
    private string _source = "";

    [ParamsSource(nameof(LargeFiles))]
    public string FileName { get; set; } = "";

    public static IEnumerable<string> LargeFiles => ParserBenchmarkCorpus.LargeValidNames;

    [GlobalSetup]
    public void Setup()
    {
        _source = ParserBenchmarkCorpus.ReadInput(FileName);
    }

    [Benchmark(Description = "有效大文件全流程")]
    public int FullPipeline()
    {
        return ParserBenchmarkCorpus.ParseFullPipeline(_source);
    }
}
