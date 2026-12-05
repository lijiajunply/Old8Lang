```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-ROROYX : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=15  IterationTime=100ms  LaunchCount=3  
WarmupCount=5  

```
| Method        | ScenarioName         | Mean       | Error     | StdDev    | Median     | Gen0     | Allocated  |
|-------------- |--------------------- |-----------:|----------:|----------:|-----------:|---------:|-----------:|
| **Il_HotExecute** | **Closu(...)s_50k [25]** | **3,770.9 μs** | **114.95 μs** | **204.32 μs** | **3,660.7 μs** |        **-** |    **7.54 KB** |
| **Il_HotExecute** | **Closu(...)e_50k [27]** |   **367.7 μs** |   **3.82 μs** |   **6.58 μs** |   **363.5 μs** |        **-** |    **1.75 KB** |
| **Il_HotExecute** | **Closu(...)l_10k [24]** | **1,613.4 μs** |  **10.86 μs** |  **19.86 μs** | **1,614.2 μs** | **218.7500** | **1876.74 KB** |
