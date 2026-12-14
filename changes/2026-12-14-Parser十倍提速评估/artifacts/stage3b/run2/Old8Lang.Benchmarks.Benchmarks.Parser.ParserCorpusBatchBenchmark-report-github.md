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
| &#39;Tokenize 108 文件&#39; |   622.4 μs |  74.62 μs |  39.03 μs | 320.3125 |  31.2500 |   2.61 MB |
| &#39;预分词解析 108 文件&#39;    | 1,373.2 μs | 206.31 μs | 107.90 μs | 359.3750 |  78.1250 |    2.9 MB |
| &#39;全流程 108 文件&#39;      | 1,937.3 μs | 294.29 μs | 153.92 μs | 687.5000 | 125.0000 |   5.51 MB |
