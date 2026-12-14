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
| &#39;Tokenize 108 文件&#39; |   578.6 μs |    16.16 μs |   8.45 μs | 320.3125 | 39.0625 |    2.6 MB |
| &#39;预分词解析 108 文件&#39;    |   934.9 μs |   109.01 μs |  57.01 μs | 281.2500 | 39.0625 |   2.29 MB |
| &#39;全流程 108 文件&#39;      | 2,905.9 μs | 1,393.03 μs | 728.58 μs | 593.7500 | 93.7500 |   4.92 MB |
