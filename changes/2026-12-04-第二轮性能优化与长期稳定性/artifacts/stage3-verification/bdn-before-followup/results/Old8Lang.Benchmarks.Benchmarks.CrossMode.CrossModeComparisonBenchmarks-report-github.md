```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-ROROYX : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=15  IterationTime=100ms  LaunchCount=3  
WarmupCount=5  

```
| Method        | ScenarioName         | Mean       | Error     | StdDev    | Gen0     | Allocated  |
|-------------- |--------------------- |-----------:|----------:|----------:|---------:|-----------:|
| **Il_HotExecute** | **Closu(...)s_50k [25]** | **3,991.8 μs** | **187.63 μs** | **318.62 μs** |        **-** |    **7.54 KB** |
| **Il_HotExecute** | **Closu(...)e_50k [27]** |   **987.2 μs** |   **4.63 μs** |   **8.11 μs** | **562.5000** | **4689.84 KB** |
| **Il_HotExecute** | **Closu(...)l_10k [24]** | **1,607.6 μs** |   **9.33 μs** |  **17.52 μs** | **218.7500** | **1876.74 KB** |
