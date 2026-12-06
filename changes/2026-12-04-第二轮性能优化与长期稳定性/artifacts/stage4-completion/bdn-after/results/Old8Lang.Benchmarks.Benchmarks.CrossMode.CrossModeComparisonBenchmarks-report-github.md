```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-SFJWLG : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=25  IterationTime=250ms  LaunchCount=3  
WarmupCount=15  

```
| Method        | ScenarioName       | Mean       | Error     | StdDev    | Median     | Gen0     | Gen1     | Gen2    | Allocated  |
|-------------- |------------------- |-----------:|----------:|----------:|-----------:|---------:|---------:|--------:|-----------:|
| **Il_HotExecute** | **CollectionList_10k** |   **235.4 μs** |   **0.86 μs** |   **2.05 μs** |   **235.1 μs** |  **83.0224** |  **41.0448** | **41.0448** |  **726.69 KB** |
| **Il_HotExecute** | **Stage4_Filter_5000** |   **202.8 μs** |   **0.90 μs** |   **2.11 μs** |   **202.2 μs** | **129.0064** |  **41.6667** |       **-** | **1060.79 KB** |
| **Il_HotExecute** | **Stage4_Object_5000** | **1,444.0 μs** | **224.37 μs** | **541.88 μs** | **1,139.5 μs** | **458.3333** | **145.8333** |       **-** | **3880.27 KB** |
