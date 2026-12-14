```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-BKIKWR : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

MinIterationTime=200ms  IterationCount=8  WarmupCount=3  

```
| Method            | Mean       | Error       | StdDev    | Gen0     | Gen1    | Allocated |
|------------------ |-----------:|------------:|----------:|---------:|--------:|----------:|
| &#39;Tokenize 108 文件&#39; |   561.0 μs |    16.07 μs |   8.41 μs | 320.3125 | 39.0625 |    2.6 MB |
| &#39;预分词解析 108 文件&#39;    | 1,323.6 μs |   856.39 μs | 447.91 μs | 312.5000 | 46.8750 |   2.62 MB |
| &#39;全流程 108 文件&#39;      | 2,874.4 μs | 1,776.52 μs | 929.15 μs | 625.0000 | 93.7500 |   5.23 MB |
