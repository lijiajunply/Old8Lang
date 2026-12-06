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
| **Il_HotExecute** | **Closu(...)s_50k [25]** | **3,400.4 μs** | **37.31 μs** | **22.20 μs** |        **-** |      **-** |    **7.45 KB** |
| **Il_HotExecute** | **Closu(...)l_10k [24]** |   **242.6 μs** |  **1.11 μs** |  **0.73 μs** | **200.6836** | **0.4883** | **1642.34 KB** |
