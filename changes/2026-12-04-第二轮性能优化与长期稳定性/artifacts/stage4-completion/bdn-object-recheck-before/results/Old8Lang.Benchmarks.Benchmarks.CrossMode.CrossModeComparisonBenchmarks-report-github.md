```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-SFJWLG : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=25  IterationTime=250ms  LaunchCount=3  
WarmupCount=15  

```
| Method        | ScenarioName       | Mean     | Error     | StdDev    | Gen0     | Gen1     | Allocated |
|-------------- |------------------- |---------:|----------:|----------:|---------:|---------:|----------:|
| Il_HotExecute | Stage4_Object_5000 | 1.390 ms | 0.0495 ms | 0.1204 ms | 541.6667 | 166.6667 |   4.32 MB |
