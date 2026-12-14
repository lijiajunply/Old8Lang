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
| &#39;Tokenize 108 文件&#39; |   597.5 μs |  51.87 μs |  27.13 μs | 320.3125 |  39.0625 |    2.6 MB |
| &#39;预分词解析 108 文件&#39;    |   968.2 μs | 134.96 μs |  70.59 μs | 281.2500 |  39.0625 |   2.29 MB |
| &#39;全流程 108 文件&#39;      | 1,719.2 μs | 238.69 μs | 124.84 μs | 609.3750 | 109.3750 |    4.9 MB |
