```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-BKIKWR : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

MinIterationTime=200ms  IterationCount=8  WarmupCount=3  

```
| Method            | Mean       | Error     | StdDev    | Gen0     | Gen1     | Allocated |
|------------------ |-----------:|----------:|----------:|---------:|---------:|----------:|
| &#39;Tokenize 108 文件&#39; |   589.4 μs |  17.59 μs |   9.20 μs | 320.3125 |  31.2500 |   2.61 MB |
| &#39;预分词解析 108 文件&#39;    | 1,004.7 μs | 111.47 μs |  58.30 μs | 320.3125 |  46.8750 |   2.62 MB |
| &#39;全流程 108 文件&#39;      | 1,774.9 μs | 199.20 μs | 104.18 μs | 640.6250 | 109.3750 |   5.23 MB |
