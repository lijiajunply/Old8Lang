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
| **Il_HotExecute** | **Closu(...)s_50k [25]** | **3,854.0 μs** | **108.74 μs** | **196.09 μs** | **3,736.2 μs** |        **-** |    **7.54 KB** |
| **Il_HotExecute** | **Closu(...)e_50k [27]** |   **367.2 μs** |   **2.34 μs** |   **4.03 μs** |   **367.1 μs** |        **-** |    **1.76 KB** |
| **Il_HotExecute** | **Closu(...)l_10k [24]** | **1,656.4 μs** |  **38.92 μs** |  **67.14 μs** | **1,627.7 μs** | **218.7500** | **1876.74 KB** |
