```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-ROROYX : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=15  IterationTime=100ms  LaunchCount=3  
WarmupCount=5  

```
| Method        | ScenarioName         | Mean     | Error     | StdDev    | Median   | Gen0     | Allocated |
|-------------- |--------------------- |---------:|----------:|----------:|---------:|---------:|----------:|
| **Il_HotExecute** | **Closu(...)s_50k [25]** | **7.483 ms** | **0.8256 ms** | **1.5097 ms** | **8.332 ms** | **428.5714** |   **3.82 MB** |
| **Il_HotExecute** | **Closu(...)e_50k [27]** | **6.646 ms** | **1.6789 ms** | **3.1119 ms** | **4.648 ms** | **900.0000** |   **7.25 MB** |
| **Il_HotExecute** | **Closu(...)l_10k [24]** | **2.832 ms** | **0.0400 ms** | **0.0700 ms** | **2.811 ms** | **625.0000** |   **5.19 MB** |
