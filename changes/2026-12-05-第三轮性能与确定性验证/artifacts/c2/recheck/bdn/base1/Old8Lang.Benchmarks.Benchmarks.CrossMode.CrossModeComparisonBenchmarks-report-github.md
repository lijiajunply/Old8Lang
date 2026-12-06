```

BenchmarkDotNet v0.15.8, macOS 27.2.1 (26B131) [Darwin 27.2.0]
Apple M4, 1 CPU, 10 logical and 10 physical cores
.NET SDK 11.0.100
  [Host]     : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a
  Job-YFEFPZ : .NET 10.0.0 (10.0.0, 10.0.25.52411), Arm64 RyuJIT armv8.0-a

IterationCount=10  WarmupCount=3  

```
| Method        | ScenarioName         | Mean     | Error     | StdDev    | Gen0     | Allocated  |
|-------------- |--------------------- |---------:|----------:|----------:|---------:|-----------:|
| **Il_HotExecute** | **Closu(...)s_50k [25]** | **3.512 ms** | **0.0241 ms** | **0.0159 ms** |        **-** |    **7.47 KB** |
| **Il_HotExecute** | **Closu(...)l_10k [24]** | **1.531 ms** | **0.0131 ms** | **0.0087 ms** | **171.8750** | **1407.93 KB** |
