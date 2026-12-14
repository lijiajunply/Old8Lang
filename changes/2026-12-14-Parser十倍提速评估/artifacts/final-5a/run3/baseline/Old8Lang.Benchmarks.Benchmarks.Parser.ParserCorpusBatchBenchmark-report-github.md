```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-BKIKWR : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

MinIterationTime=200ms  IterationCount=8  WarmupCount=3  

```
| Method            | Mean       | Error       | StdDev    | Gen0     | Gen1     | Allocated |
|------------------ |-----------:|------------:|----------:|---------:|---------:|----------:|
| &#39;Tokenize 108 文件&#39; |   592.2 μs |    13.05 μs |   6.83 μs | 320.3125 |  31.2500 |   2.61 MB |
| &#39;预分词解析 108 文件&#39;    | 2,365.5 μs |   296.97 μs | 155.32 μs | 500.0000 |  78.1250 |    4.1 MB |
| &#39;全流程 108 文件&#39;      | 3,870.9 μs | 1,705.22 μs | 891.86 μs | 812.5000 | 187.5000 |   6.71 MB |
