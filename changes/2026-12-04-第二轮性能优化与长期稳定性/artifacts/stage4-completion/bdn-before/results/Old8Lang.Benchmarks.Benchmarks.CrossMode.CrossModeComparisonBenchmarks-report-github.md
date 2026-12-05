```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-SFJWLG : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=25  IterationTime=250ms  LaunchCount=3  
WarmupCount=15  

```
| Method        | ScenarioName       | Mean       | Error   | StdDev   | Median     | Gen0     | Gen1     | Gen2    | Allocated |
|-------------- |------------------- |-----------:|--------:|---------:|-----------:|---------:|---------:|--------:|----------:|
| **Il_HotExecute** | **CollectionList_10k** |   **744.7 μs** | **5.81 μs** | **13.80 μs** |   **739.2 μs** | **207.3864** |  **62.5000** | **39.7727** |   **1.78 MB** |
| **Il_HotExecute** | **Stage4_Filter_5000** |   **319.8 μs** | **2.49 μs** |  **5.96 μs** |   **318.3 μs** | **190.0510** |  **48.4694** |       **-** |   **1.52 MB** |
| **Il_HotExecute** | **Stage4_Object_5000** | **1,202.3 μs** | **7.06 μs** | **17.58 μs** | **1,198.3 μs** | **538.4615** | **168.2692** |       **-** |   **4.32 MB** |
