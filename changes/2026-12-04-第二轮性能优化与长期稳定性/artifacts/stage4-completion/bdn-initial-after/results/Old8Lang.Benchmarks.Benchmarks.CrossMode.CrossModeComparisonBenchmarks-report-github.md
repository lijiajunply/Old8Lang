```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-ROROYX : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=15  IterationTime=100ms  LaunchCount=3  
WarmupCount=5  

```
| Method        | ScenarioName       | Mean       | Error    | StdDev   | Gen0     | Gen1     | Gen2    | Allocated  |
|-------------- |------------------- |-----------:|---------:|---------:|---------:|---------:|--------:|-----------:|
| **Il_HotExecute** | **CollectionList_10k** |   **238.6 μs** |  **1.42 μs** |  **2.64 μs** |  **82.0313** |  **39.0625** | **39.0625** |  **726.69 KB** |
| **Il_HotExecute** | **Stage4_Filter_5000** |   **205.5 μs** |  **2.95 μs** |  **5.61 μs** | **129.0323** |  **42.3387** |       **-** |  **1060.8 KB** |
| **Il_HotExecute** | **Stage4_Object_5000** | **1,085.3 μs** | **25.98 μs** | **48.15 μs** | **468.7500** | **156.2500** |       **-** | **3880.29 KB** |
