```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-YFEFPZ : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=10  WarmupCount=3  

```
| Method        | ScenarioName         | Mean       | Error    | StdDev   | Gen0     | Gen1   | Allocated  |
|-------------- |--------------------- |-----------:|---------:|---------:|---------:|-------:|-----------:|
| **Il_HotExecute** | **Closu(...)s_50k [25]** | **3,417.8 μs** | **42.03 μs** | **27.80 μs** |        **-** |      **-** |    **7.45 KB** |
| **Il_HotExecute** | **Closu(...)l_10k [24]** |   **232.1 μs** |  **1.35 μs** |  **0.89 μs** | **200.9277** | **0.7324** | **1642.34 KB** |
