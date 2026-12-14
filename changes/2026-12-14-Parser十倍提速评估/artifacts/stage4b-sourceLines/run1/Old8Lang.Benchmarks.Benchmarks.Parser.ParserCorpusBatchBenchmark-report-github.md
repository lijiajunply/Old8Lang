```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-BKIKWR : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

MinIterationTime=200ms  IterationCount=8  WarmupCount=3  

```
| Method            | Mean       | Error     | StdDev    | Gen0     | Gen1    | Allocated |
|------------------ |-----------:|----------:|----------:|---------:|--------:|----------:|
| &#39;Tokenize 108 文件&#39; |   576.4 μs |  17.58 μs |   7.81 μs | 320.3125 | 39.0625 |    2.6 MB |
| &#39;预分词解析 108 文件&#39;    |   975.2 μs | 219.98 μs | 115.05 μs | 281.2500 | 31.2500 |   2.29 MB |
| &#39;全流程 108 文件&#39;      | 1,748.6 μs | 840.68 μs | 373.27 μs | 609.3750 | 93.7500 |    4.9 MB |
