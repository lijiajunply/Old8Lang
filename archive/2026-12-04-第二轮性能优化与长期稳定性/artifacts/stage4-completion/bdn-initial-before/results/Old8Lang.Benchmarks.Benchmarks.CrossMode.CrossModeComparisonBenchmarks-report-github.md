```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-ROROYX : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=15  IterationTime=100ms  LaunchCount=3  
WarmupCount=5  

```
| Method        | ScenarioName       | Mean       | Error     | StdDev    | Median     | Gen0     | Gen1     | Gen2    | Allocated |
|-------------- |------------------- |-----------:|----------:|----------:|-----------:|---------:|---------:|--------:|----------:|
| **Il_HotExecute** | **CollectionList_10k** |   **987.0 μs** | **192.91 μs** | **352.74 μs** |   **749.7 μs** | **203.1250** |  **62.5000** | **31.2500** |   **1.78 MB** |
| **Il_HotExecute** | **Stage4_Filter_5000** |   **365.8 μs** |  **34.67 μs** |  **61.63 μs** |   **335.7 μs** | **187.5000** |  **52.0833** |       **-** |   **1.52 MB** |
| **Il_HotExecute** | **Stage4_Object_5000** | **1,232.1 μs** |  **39.98 μs** |  **74.11 μs** | **1,210.0 μs** | **531.2500** | **156.2500** |       **-** |   **4.32 MB** |
