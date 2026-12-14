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
| &#39;Tokenize 108 文件&#39; |   633.2 μs |    49.17 μs |  21.83 μs | 312.5000 |  31.2500 |   2.61 MB |
| &#39;预分词解析 108 文件&#39;    | 2,478.5 μs |   588.41 μs | 261.26 μs | 500.0000 |  78.1250 |   4.04 MB |
| &#39;全流程 108 文件&#39;      | 3,625.9 μs | 1,083.37 μs | 481.02 μs | 812.5000 | 156.2500 |   6.66 MB |
